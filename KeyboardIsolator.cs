using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace KeyIsolator
{
    internal sealed class KeyboardIsolator : IDisposable
    {
        // Shared memory layout matching hook_dll/keyisolator_hook.rs
        private const string SharedMemoryName = @"Local\KeyIsolator_SharedState_v1";
        private const uint SharedMagic = 0x4B49534F; // "KISO"
        private const int RingSize = 64;
        private const int HeaderBytes = 32;
        private const int SlotBytes = 32;
        private const int SharedTotalBytes = HeaderBytes + RingSize * SlotBytes;

        private const uint FlagExtended = 1u << 0;
        private const uint FlagUp = 1u << 1;
        private const uint FlagBlock = 1u << 2;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int InstallGlobalHooksDelegate(out IntPtr outKbHook, out IntPtr outMsgHook);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void UninstallGlobalHooksDelegate(IntPtr kbHook, IntPtr msgHook);

        private readonly Control _hostControl;
        private readonly VoicemeeterBridge _vmBridge;
        private volatile AppConfig _config;

        // Shared memory state read by KeyIsolatorHook64.dll across all 64-bit desktop apps
        private IntPtr _mapHandle = IntPtr.Zero;
        private IntPtr _sharedPtr = IntPtr.Zero;
        private ulong _seqCounter;

        // Native global hook DLL (WH_KEYBOARD + WH_GETMESSAGE)
        private IntPtr _hookDllHandle = IntPtr.Zero;
        private IntPtr _kbHookHandle = IntPtr.Zero;
        private IntPtr _msgHookHandle = IntPtr.Zero;
        private UninstallGlobalHooksDelegate _uninstallHooks;

        // Read-only WH_KEYBOARD_LL solely for emergency Ctrl+Alt+Shift+Pause fail-safe (never blocks WM_INPUT)
        private NativeMethods.LowLevelKeyboardProc _failsafeHookDelegate;
        private IntPtr _failsafeHookHandle = IntPtr.Zero;

        // High-priority dedicated Raw Input message-pump thread
        private Thread _rawThread;
        private RawInputWindow _rawWindow;
        private readonly ManualResetEventSlim _rawThreadReady = new ManualResetEventSlim(false);
        private volatile bool _disposing;

        private readonly object _stateLock = new object();
        private readonly Dictionary<IntPtr, string> _devicePathCache = new Dictionary<IntPtr, string>();
        private readonly Dictionary<IntPtr, string> _deviceNameCache = new Dictionary<IntPtr, string>();
        private Dictionary<string, KeyMappingEntry> _mappingByKeyId = new Dictionary<string, KeyMappingEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _heldKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private IntPtr _isolatedHandle = IntPtr.Zero;
        private volatile bool _detectKeyboardMode;
        private volatile bool _captureKeyMode;
        private volatile bool _debugLogAllKeyboards;

        public event Action<string, string> KeyboardDetected;
        public event Action<string, string> KeyCaptured;
        public event Action<string> LogMessage;
        public event Action FailsafeTriggered;
        public event Action DevicesChanged;

        public bool IsDetectingKeyboard { get { return _detectKeyboardMode; } }
        public bool IsCapturingKey { get { return _captureKeyMode; } }
        public bool HookDllLoaded { get { return _kbHookHandle != IntPtr.Zero || _msgHookHandle != IntPtr.Zero; } }

        public bool DebugLogAllKeyboards
        {
            get { return _debugLogAllKeyboards; }
            set { _debugLogAllKeyboards = value; }
        }

        public KeyboardIsolator(Control hostControl, AppConfig config, VoicemeeterBridge vmBridge)
        {
            _hostControl = hostControl;
            _config = config;
            _vmBridge = vmBridge;
            RebuildLookup();
        }

        public void Start()
        {
            InitializeSharedMemory();
            StartRawInputThread();
            LoadAndInstallHookDll();
            InstallFailsafeHook();
            ResolveIsolatedHandle();
            UpdateSharedActiveFlag();
        }

        public void UpdateConfig(AppConfig config)
        {
            _config = config;
            lock (_stateLock)
            {
                _isolatedHandle = IntPtr.Zero;
                _heldKeys.Clear();
            }
            RebuildLookup();
            ResolveIsolatedHandle();
            UpdateSharedActiveFlag();
        }

        public void RebuildLookup()
        {
            var next = new Dictionary<string, KeyMappingEntry>(StringComparer.OrdinalIgnoreCase);
            var cfg = _config;
            if (cfg != null && cfg.Mappings != null)
            {
                foreach (var m in cfg.Mappings)
                {
                    if (!string.IsNullOrEmpty(m.KeyId))
                        next[m.KeyId] = m;
                }
            }
            lock (_stateLock)
            {
                _mappingByKeyId = next;
            }
        }

        public void BeginDetectKeyboard()
        {
            _captureKeyMode = false;
            _detectKeyboardMode = true;
            UpdateSharedActiveFlag();
            Log("Waiting for any keypress on the USB or Bluetooth keyboard you want to isolate...");
        }

        public void CancelDetectKeyboard()
        {
            _detectKeyboardMode = false;
            UpdateSharedActiveFlag();
        }

        public void BeginCaptureKey()
        {
            _detectKeyboardMode = false;
            _captureKeyMode = true;
            UpdateSharedActiveFlag();
            Log("Press any key on your isolated keyboard to capture it...");
        }

        public void CancelCaptureKey()
        {
            _captureKeyMode = false;
            UpdateSharedActiveFlag();
        }

        public void ResolveIsolatedHandle()
        {
            var cfg = _config;
            string targetPath = cfg != null ? cfg.IsolatedDevicePath : string.Empty;
            IntPtr found = IntPtr.Zero;

            var keyboards = NativeMethods.EnumerateKeyboards();
            lock (_stateLock)
            {
                foreach (var kb in keyboards)
                {
                    _devicePathCache[kb.Handle] = kb.DevicePath;
                    _deviceNameCache[kb.Handle] = kb.FriendlyName;
                    if (!string.IsNullOrEmpty(targetPath) &&
                        string.Equals(kb.DevicePath, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        found = kb.Handle;
                    }
                }
                _isolatedHandle = found;
            }
        }

        private void InitializeSharedMemory()
        {
            _mapHandle = NativeMethods.CreateFileMapping(
                NativeMethods.INVALID_HANDLE_VALUE,
                IntPtr.Zero,
                NativeMethods.PAGE_READWRITE,
                0,
                (uint)SharedTotalBytes,
                SharedMemoryName);

            if (_mapHandle == IntPtr.Zero)
                throw new InvalidOperationException("CreateFileMapping failed with Win32 error " + Marshal.GetLastWin32Error());

            _sharedPtr = NativeMethods.MapViewOfFile(
                _mapHandle,
                NativeMethods.FILE_MAP_ALL_ACCESS,
                0,
                0,
                new UIntPtr((uint)SharedTotalBytes));

            if (_sharedPtr == IntPtr.Zero)
                throw new InvalidOperationException("MapViewOfFile failed with Win32 error " + Marshal.GetLastWin32Error());

            // Zero initialize then write header magic
            byte[] zeros = new byte[SharedTotalBytes];
            Marshal.Copy(zeros, 0, _sharedPtr, SharedTotalBytes);
            Marshal.WriteInt32(_sharedPtr, 0, unchecked((int)SharedMagic));
            Thread.MemoryBarrier();
        }

        private void UpdateSharedActiveFlag()
        {
            if (_sharedPtr == IntPtr.Zero) return;
            var cfg = _config;
            bool needActive = _detectKeyboardMode || _captureKeyMode ||
                              (cfg != null && cfg.IsolationEnabled && !string.IsNullOrEmpty(cfg.IsolatedDevicePath));
            Marshal.WriteInt32(_sharedPtr, 4, needActive ? 1 : 0);
            Thread.MemoryBarrier();
        }

        private void PublishRawDecision(ushort vk, ushort scan, bool isExt, bool isUp, bool shouldBlock)
        {
            if (_sharedPtr == IntPtr.Zero) return;

            ulong nowMs = NativeMethods.GetTickCount64();
            ulong nextSeq = _seqCounter + 1;
            int idx = (int)((nextSeq - 1) & (RingSize - 1));
            int offset = HeaderBytes + idx * SlotBytes;

            uint flags = (isExt ? FlagExtended : 0u) | (isUp ? FlagUp : 0u) | (shouldBlock ? FlagBlock : 0u);

            // Write slot fields, then seq, then latest_seq with memory barrier for lock-free reader
            Marshal.WriteInt64(_sharedPtr, offset + 8, unchecked((long)nowMs));
            Marshal.WriteInt32(_sharedPtr, offset + 16, vk);
            Marshal.WriteInt32(_sharedPtr, offset + 20, scan);
            Marshal.WriteInt32(_sharedPtr, offset + 24, unchecked((int)flags));
            Marshal.WriteInt32(_sharedPtr, offset + 28, 0);
            Thread.MemoryBarrier();
            Marshal.WriteInt64(_sharedPtr, offset + 0, unchecked((long)nextSeq));

            if (shouldBlock && !isUp)
            {
                Marshal.WriteInt64(_sharedPtr, 16, unchecked((long)(nowMs + 100)));
                Marshal.WriteInt32(_sharedPtr, 24, vk);
                Marshal.WriteInt32(_sharedPtr, 28, scan);
            }

            Thread.MemoryBarrier();
            _seqCounter = nextSeq;
            Marshal.WriteInt64(_sharedPtr, 8, unchecked((long)nextSeq));
        }

        private void StartRawInputThread()
        {
            _rawThread = new Thread(RawInputThreadMain)
            {
                Name = "KeyIsolator.RawInputThread",
                IsBackground = true,
                Priority = ThreadPriority.Highest
            };
            _rawThread.SetApartmentState(ApartmentState.STA);
            _rawThread.Start();
            _rawThreadReady.Wait(5000);
        }

        private void RawInputThreadMain()
        {
            try
            {
                _rawWindow = new RawInputWindow(this);
                var rid = new NativeMethods.RAWINPUTDEVICE[]
                {
                    new NativeMethods.RAWINPUTDEVICE
                    {
                        usUsagePage = 0x01, // Generic Desktop
                        usUsage = 0x06,     // Keyboard
                        dwFlags = NativeMethods.RIDEV_INPUTSINK | NativeMethods.RIDEV_DEVNOTIFY,
                        hwndTarget = _rawWindow.Handle
                    }
                };

                if (!NativeMethods.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTDEVICE))))
                {
                    int err = Marshal.GetLastWin32Error();
                    PostUi(() => Log("[ERROR] RegisterRawInputDevices failed: Win32 error " + err));
                }

                _rawThreadReady.Set();
                Application.Run();
            }
            catch (Exception ex)
            {
                _rawThreadReady.Set();
                PostUi(() => Log("[ERROR] Raw Input thread crashed: " + ex.Message));
            }
            finally
            {
                if (_rawWindow != null)
                {
                    _rawWindow.DestroyHandle();
                    _rawWindow = null;
                }
            }
        }

        private sealed class RawInputWindow : NativeWindow
        {
            private readonly KeyboardIsolator _owner;

            public RawInputWindow(KeyboardIsolator owner)
            {
                _owner = owner;
                var cp = new CreateParams
                {
                    Caption = "KeyIsolator_RawInputSink",
                    Parent = NativeMethods.HWND_MESSAGE
                };
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == NativeMethods.WM_INPUT)
                {
                    _owner.HandleRawInput(m.LParam);
                    return;
                }
                if (m.Msg == NativeMethods.WM_INPUT_DEVICE_CHANGE)
                {
                    _owner.HandleDeviceChange(m.WParam.ToInt32(), m.LParam);
                    return;
                }
                base.WndProc(ref m);
            }
        }

        private void HandleDeviceChange(int changeType, IntPtr hDevice)
        {
            string path = NativeMethods.GetRawDevicePath(hDevice);
            string friendly = !string.IsNullOrEmpty(path) ? NativeMethods.GetFriendlyDeviceName(path) : "Keyboard";
            lock (_stateLock)
            {
                if (changeType == NativeMethods.GIDC_ARRIVAL && !string.IsNullOrEmpty(path))
                {
                    _devicePathCache[hDevice] = path;
                    _deviceNameCache[hDevice] = friendly;
                }
                else if (changeType == NativeMethods.GIDC_REMOVAL)
                {
                    _devicePathCache.Remove(hDevice);
                    _deviceNameCache.Remove(hDevice);
                    if (_isolatedHandle == hDevice) _isolatedHandle = IntPtr.Zero;
                }
            }

            ResolveIsolatedHandle();
            PostUi(() =>
            {
                if (changeType == NativeMethods.GIDC_ARRIVAL)
                    Log("[DEVICE CONNECTED] " + friendly);
                else if (changeType == NativeMethods.GIDC_REMOVAL)
                    Log("[DEVICE REMOVED] " + friendly);

                var handler = DevicesChanged;
                if (handler != null) handler();
            });
        }

        private void HandleRawInput(IntPtr lParam)
        {
            uint size = 0;
            uint headerSize = (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTHEADER));
            NativeMethods.GetRawInputData(lParam, NativeMethods.RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (size == 0 || size > 4096) return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                uint read = NativeMethods.GetRawInputData(lParam, NativeMethods.RID_INPUT, buffer, ref size, headerSize);
                if (read == uint.MaxValue || read < Marshal.SizeOf(typeof(NativeMethods.RAWINPUT_KEYBOARD)))
                    return;

                var raw = (NativeMethods.RAWINPUT_KEYBOARD)Marshal.PtrToStructure(buffer, typeof(NativeMethods.RAWINPUT_KEYBOARD));
                if (raw.header.dwType != NativeMethods.RIM_TYPEKEYBOARD)
                    return;

                ushort vk = raw.keyboard.VKey;
                if (vk == 0xFF) return; // Windows prefix / overrun sentinel

                ushort scan = (ushort)(raw.keyboard.MakeCode & 0xFF);
                bool isE0 = (raw.keyboard.Flags & NativeMethods.RI_KEY_E0) != 0;
                bool isUp = (raw.keyboard.Flags & NativeMethods.RI_KEY_BREAK) != 0;

                // Ignore fake E0 LShift prefixes emitted before PrintScreen/Numpad
                if (scan == 0x2A && isE0) return;

                // Synthetic SendInput events arrive with hDevice == IntPtr.Zero: always allow through!
                if (raw.header.hDevice == IntPtr.Zero)
                {
                    PublishRawDecision(vk, scan, isE0, isUp, false);
                    return;
                }

                string path;
                string friendly;
                GetCachedDeviceInfo(raw.header.hDevice, out path, out friendly);

                // 1. Keyboard detection mode (works for USB AND Bluetooth!)
                if (_detectKeyboardMode)
                {
                    PublishRawDecision(vk, scan, isE0, isUp, true);
                    if (!isUp && !string.IsNullOrEmpty(path))
                    {
                        _detectKeyboardMode = false;
                        lock (_stateLock) { _isolatedHandle = raw.header.hDevice; }
                        UpdateSharedActiveFlag();
                        string capPath = path;
                        string capFriendly = friendly;
                        PostUi(() =>
                        {
                            var handler = KeyboardDetected;
                            if (handler != null) handler(capPath, capFriendly);
                        });
                    }
                    return;
                }

                string keyId = KeyCatalog.MakeKeyId(scan, isE0);
                string keyName = KeyCatalog.GetDisplayName(keyId, vk);
                bool isIsolated = IsIsolatedDevice(raw.header.hDevice, path);

                // Optional diagnostic monitor so user can verify both keyboards live
                if (_debugLogAllKeyboards && !isUp)
                {
                    string tag = isIsolated ? "ISOLATED" : "OTHER";
                    string msg = string.Format("[{0}] {1} -> {2} ({3})", tag, friendly, keyName, keyId);
                    PostUi(() => Log(msg));
                }

                if (!isIsolated)
                {
                    PublishRawDecision(vk, scan, isE0, isUp, false);
                    return;
                }

                // 2. Capture key mode for isolated keyboard
                if (_captureKeyMode)
                {
                    PublishRawDecision(vk, scan, isE0, isUp, true);
                    if (!isUp)
                    {
                        _captureKeyMode = false;
                        UpdateSharedActiveFlag();
                        string capId = keyId;
                        string capName = keyName;
                        PostUi(() =>
                        {
                            var handler = KeyCaptured;
                            if (handler != null) handler(capId, capName);
                        });
                    }
                    return;
                }

                var cfg = _config;
                if (cfg == null || !cfg.IsolationEnabled)
                {
                    PublishRawDecision(vk, scan, isE0, isUp, false);
                    return;
                }

                // 3. Active isolation for this keyboard
                KeyMappingEntry entry;
                bool alreadyHeld;
                lock (_stateLock)
                {
                    _mappingByKeyId.TryGetValue(keyId, out entry);
                    if (!isUp)
                        alreadyHeld = !_heldKeys.Add(keyId);
                    else
                    {
                        _heldKeys.Remove(keyId);
                        alreadyHeld = false;
                    }
                }

                bool shouldBlock = (entry != null) || cfg.BlockUnmappedKeys;
                PublishRawDecision(vk, scan, isE0, isUp, shouldBlock);

                if (!shouldBlock) return;

                if (entry == null)
                {
                    if (!isUp && (!cfg.IgnoreKeyAutoRepeat || !alreadyHeld))
                    {
                        string kn = keyName;
                        PostUi(() => Log("[BLOCKED] " + kn + " (unmapped)"));
                    }
                    return;
                }

                if (!isUp)
                {
                    if (alreadyHeld && cfg.IgnoreKeyAutoRepeat) return;
                    KeyMappingEntry capturedEntry = entry;
                    PostUi(() => ExecuteMappingDown(capturedEntry));
                }
                else
                {
                    KeyMappingEntry capturedEntry = entry;
                    PostUi(() => ExecuteMappingUp(capturedEntry));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private void LoadAndInstallHookDll()
        {
            try
            {
                string dllPath = ExtractOrLocateHookDll();
                if (string.IsNullOrEmpty(dllPath))
                {
                    Log("[WARNING] KeyIsolatorHook64.dll not found — key detection works, but blocking in desktop apps requires the hook DLL.");
                    return;
                }

                _hookDllHandle = NativeMethods.LoadLibrary(dllPath);
                if (_hookDllHandle == IntPtr.Zero)
                {
                    Log("[WARNING] Failed to load hook DLL (Win32 error " + Marshal.GetLastWin32Error() + ").");
                    return;
                }

                IntPtr pInstall = NativeMethods.GetProcAddress(_hookDllHandle, "InstallGlobalHooks");
                IntPtr pUninstall = NativeMethods.GetProcAddress(_hookDllHandle, "UninstallGlobalHooks");
                if (pInstall == IntPtr.Zero || pUninstall == IntPtr.Zero)
                {
                    Log("[WARNING] Hook DLL missing required exports.");
                    return;
                }

                var install = (InstallGlobalHooksDelegate)Marshal.GetDelegateForFunctionPointer(pInstall, typeof(InstallGlobalHooksDelegate));
                _uninstallHooks = (UninstallGlobalHooksDelegate)Marshal.GetDelegateForFunctionPointer(pUninstall, typeof(UninstallGlobalHooksDelegate));

                int ok = install(out _kbHookHandle, out _msgHookHandle);
                if (ok != 0)
                {
                    Log("Global WH_KEYBOARD + WH_GETMESSAGE isolation hooks active.");
                }
                else
                {
                    Log("[WARNING] InstallGlobalHooks returned 0 (Win32 error " + Marshal.GetLastWin32Error() + ").");
                }
            }
            catch (Exception ex)
            {
                Log("[WARNING] Hook DLL init error: " + ex.Message);
            }
        }

        private static string ExtractOrLocateHookDll()
        {
            // 1. Check next to KeyIsolator.exe first
            string sideBySide = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KeyIsolatorHook64.dll");
            if (File.Exists(sideBySide))
                return sideBySide;

            // 2. Extract embedded resource into %LOCALAPPDATA%\KeyIsolator\
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream stream = asm.GetManifestResourceStream("KeyIsolatorHook64.dll"))
            {
                if (stream == null) return null;

                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "KeyIsolator");
                Directory.CreateDirectory(dir);
                string target = Path.Combine(dir, "KeyIsolatorHook64_v11.dll");

                byte[] payload = new byte[stream.Length];
                int readTotal = 0;
                while (readTotal < payload.Length)
                {
                    int n = stream.Read(payload, readTotal, payload.Length - readTotal);
                    if (n <= 0) break;
                    readTotal += n;
                }

                try
                {
                    bool needWrite = !File.Exists(target) || new FileInfo(target).Length != payload.Length;
                    if (needWrite)
                        File.WriteAllBytes(target, payload);
                }
                catch
                {
                    // If already loaded by another process, reuse existing file if present
                    if (!File.Exists(target)) return null;
                }

                return target;
            }
        }

        private void InstallFailsafeHook()
        {
            _failsafeHookDelegate = FailsafeHookCallback;
            using (Process proc = Process.GetCurrentProcess())
            using (ProcessModule mod = proc.MainModule)
            {
                IntPtr hMod = NativeMethods.GetModuleHandle(mod != null ? mod.ModuleName : null);
                _failsafeHookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _failsafeHookDelegate, hMod, 0);
            }
        }

        /// <summary>
        /// Strictly read-only fail-safe listener: NEVER returns non-zero so WM_INPUT is never suppressed.
        /// </summary>
        private IntPtr FailsafeHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msgId = wParam.ToInt32();
                if (msgId == NativeMethods.WM_KEYDOWN || msgId == NativeMethods.WM_SYSKEYDOWN)
                {
                    var info = (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));
                    if (info.vkCode == 0x13 && IsModifierDown(KeyCatalog.VK_CONTROL) && IsModifierDown(KeyCatalog.VK_MENU) && IsModifierDown(KeyCatalog.VK_SHIFT))
                    {
                        var cfg = _config;
                        if (cfg != null && cfg.IsolationEnabled)
                        {
                            cfg.IsolationEnabled = false;
                            lock (_stateLock) { _heldKeys.Clear(); }
                            UpdateSharedActiveFlag();
                            PostUi(() =>
                            {
                                Log("[FAILSAFE] Isolation paused via Ctrl+Alt+Shift+Pause.");
                                var handler = FailsafeTriggered;
                                if (handler != null) handler();
                            });
                        }
                    }
                }
            }
            return NativeMethods.CallNextHookEx(_failsafeHookHandle, nCode, wParam, lParam);
        }

        public void ExecuteMappingTest(KeyMappingEntry entry)
        {
            if (entry == null) return;
            var cfg = _config;
            if (entry.ActionType == ActionKind.VoicemeeterMacroButton)
            {
                string detail;
                var mode = cfg.VoicemeeterMode == VoicemeeterTriggerMode.PushHold
                    ? VoicemeeterTriggerMode.PulseTap
                    : cfg.VoicemeeterMode;
                bool ok = _vmBridge.TriggerButtonDown(entry.VoicemeeterButton, mode, cfg.VoicemeeterPulseMs, out detail);
                Log((ok ? "[TEST OK] " : "[TEST ERR] ") + entry.KeyName + " -> " + detail);
            }
            else if (entry.ActionType == ActionKind.Hotkey)
            {
                bool ok = SendHotkeyString(entry.Hotkey);
                Log((ok ? "[TEST OK] " : "[TEST ERR] ") + entry.KeyName + " -> " + entry.Hotkey);
            }
            else
            {
                Log("[TEST] " + entry.KeyName + " is set to Block Only.");
            }
        }

        private void ExecuteMappingDown(KeyMappingEntry entry)
        {
            var cfg = _config;
            switch (entry.ActionType)
            {
                case ActionKind.VoicemeeterMacroButton:
                {
                    string detail;
                    bool ok = _vmBridge.TriggerButtonDown(entry.VoicemeeterButton, cfg.VoicemeeterMode, cfg.VoicemeeterPulseMs, out detail);
                    Log((ok ? "[BLOCKED] " : "[VM ERR] ") + entry.KeyName + " -> " + detail);
                    break;
                }
                case ActionKind.Hotkey:
                {
                    bool ok = SendHotkeyString(entry.Hotkey);
                    Log((ok ? "[BLOCKED] " : "[HOTKEY ERR] ") + entry.KeyName + " -> " + entry.Hotkey);
                    break;
                }
                default:
                {
                    Log("[BLOCKED] " + entry.KeyName + " (block only)");
                    break;
                }
            }
        }

        private void ExecuteMappingUp(KeyMappingEntry entry)
        {
            if (entry.ActionType == ActionKind.VoicemeeterMacroButton)
            {
                _vmBridge.TriggerButtonUp(entry.VoicemeeterButton, _config.VoicemeeterMode);
            }
        }

        private bool SendHotkeyString(string hotkeySpec)
        {
            var slot = KeyCatalog.ParseHotkey(hotkeySpec);
            if (slot == null) return false;

            bool useRight = _config.UseRightModifiersForHotkeys;
            var modVks = new List<ushort>(3);
            if (slot.Ctrl) modVks.Add(useRight ? KeyCatalog.VK_RCONTROL : KeyCatalog.VK_LCONTROL);
            if (slot.Alt) modVks.Add(useRight ? KeyCatalog.VK_RMENU : KeyCatalog.VK_LMENU);
            if (slot.Shift) modVks.Add(useRight ? KeyCatalog.VK_RSHIFT : KeyCatalog.VK_LSHIFT);

            var inputs = new List<NativeMethods.INPUT>(modVks.Count * 2 + 2);
            for (int i = 0; i < modVks.Count; i++)
                inputs.Add(BuildKeyInput(modVks[i], false));

            inputs.Add(BuildKeyInput(slot.TargetVk, false));
            inputs.Add(BuildKeyInput(slot.TargetVk, true));

            for (int i = modVks.Count - 1; i >= 0; i--)
                inputs.Add(BuildKeyInput(modVks[i], true));

            var arr = inputs.ToArray();
            uint sent = NativeMethods.SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            return sent == arr.Length;
        }

        private static NativeMethods.INPUT BuildKeyInput(ushort vk, bool keyUp)
        {
            uint flags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0;
            if (vk == KeyCatalog.VK_RCONTROL || vk == KeyCatalog.VK_RMENU)
                flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;

            ushort scan = (ushort)(NativeMethods.MapVirtualKey(vk, 0) & 0xFF);
            return new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                u = new NativeMethods.InputUnion
                {
                    ki = new NativeMethods.KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = scan,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = NativeMethods.MAGIC_EXTRA_INFO
                    }
                }
            };
        }

        private bool IsIsolatedDevice(IntPtr hDevice, string devicePath)
        {
            lock (_stateLock)
            {
                if (_isolatedHandle != IntPtr.Zero && hDevice == _isolatedHandle)
                    return true;

                var cfg = _config;
                if (cfg != null && !string.IsNullOrEmpty(cfg.IsolatedDevicePath) &&
                    string.Equals(devicePath, cfg.IsolatedDevicePath, StringComparison.OrdinalIgnoreCase))
                {
                    _isolatedHandle = hDevice;
                    return true;
                }
                return false;
            }
        }

        private void GetCachedDeviceInfo(IntPtr hDevice, out string path, out string friendly)
        {
            lock (_stateLock)
            {
                if (_devicePathCache.TryGetValue(hDevice, out path))
                {
                    if (!_deviceNameCache.TryGetValue(hDevice, out friendly))
                        friendly = NativeMethods.GetFriendlyDeviceName(path);
                    return;
                }
            }

            path = NativeMethods.GetRawDevicePath(hDevice);
            friendly = NativeMethods.GetFriendlyDeviceName(path);
            if (!string.IsNullOrEmpty(path))
            {
                lock (_stateLock)
                {
                    _devicePathCache[hDevice] = path;
                    _deviceNameCache[hDevice] = friendly;
                }
            }
        }

        private static bool IsModifierDown(int vk)
        {
            return (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        private void PostUi(Action action)
        {
            if (_disposing || _hostControl == null || _hostControl.IsDisposed || !_hostControl.IsHandleCreated)
                return;
            try
            {
                _hostControl.BeginInvoke(action);
            }
            catch
            {
                // Form closing
            }
        }

        private void Log(string msg)
        {
            var handler = LogMessage;
            if (handler != null) handler(msg);
        }

        public void Dispose()
        {
            _disposing = true;

            if (_sharedPtr != IntPtr.Zero)
            {
                Marshal.WriteInt32(_sharedPtr, 4, 0); // active = 0
                Thread.MemoryBarrier();
            }

            if (_uninstallHooks != null && (_kbHookHandle != IntPtr.Zero || _msgHookHandle != IntPtr.Zero))
            {
                try { _uninstallHooks(_kbHookHandle, _msgHookHandle); } catch { }
                _kbHookHandle = IntPtr.Zero;
                _msgHookHandle = IntPtr.Zero;
            }

            if (_failsafeHookHandle != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_failsafeHookHandle);
                _failsafeHookHandle = IntPtr.Zero;
            }

            if (_rawWindow != null && _rawWindow.Handle != IntPtr.Zero)
            {
                try { NativeMethods.PostMessage(_rawWindow.Handle, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero); } catch { }
            }

            if (_hookDllHandle != IntPtr.Zero)
            {
                try { NativeMethods.FreeLibrary(_hookDllHandle); } catch { }
                _hookDllHandle = IntPtr.Zero;
            }

            if (_sharedPtr != IntPtr.Zero)
            {
                NativeMethods.UnmapViewOfFile(_sharedPtr);
                _sharedPtr = IntPtr.Zero;
            }

            if (_mapHandle != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(_mapHandle);
                _mapHandle = IntPtr.Zero;
            }
        }
    }
}
