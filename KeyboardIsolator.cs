using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace KeyIsolator
{
    internal sealed class KeyboardIsolator : IDisposable
    {
        private struct RawKeyRecord
        {
            public IntPtr DeviceHandle;
            public string DevicePath;
            public ushort ScanCode;
            public bool IsExtended;
            public ushort VKey;
            public bool IsUp;
            public long TimestampTicks;
        }

        private readonly Control _hostControl;
        private readonly IntPtr _hwnd;
        private readonly VoicemeeterBridge _vmBridge;
        private AppConfig _config;

        private NativeMethods.LowLevelKeyboardProc _hookProcDelegate;
        private IntPtr _hookHandle = IntPtr.Zero;

        private readonly Dictionary<IntPtr, string> _devicePathCache = new Dictionary<IntPtr, string>();
        private readonly List<RawKeyRecord> _rawQueue = new List<RawKeyRecord>(32);
        private readonly Dictionary<string, KeyMappingEntry> _mappingByKeyId = new Dictionary<string, KeyMappingEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _heldKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private IntPtr _isolatedHandle = IntPtr.Zero;
        private bool _detectKeyboardMode;
        private bool _captureKeyMode;

        public event Action<string, string> KeyboardDetected;      // (devicePath, friendlyName)
        public event Action<string, string> KeyCaptured;           // (keyId, keyName)
        public event Action<string> LogMessage;
        public event Action FailsafeTriggered;

        public bool IsDetectingKeyboard { get { return _detectKeyboardMode; } }
        public bool IsCapturingKey { get { return _captureKeyMode; } }

        public KeyboardIsolator(Control hostControl, AppConfig config, VoicemeeterBridge vmBridge)
        {
            _hostControl = hostControl;
            _hwnd = hostControl.Handle;
            _config = config;
            _vmBridge = vmBridge;
            RebuildLookup();
        }

        public void Start()
        {
            RegisterRawInput();
            InstallHook();
            ResolveIsolatedHandle();
        }

        public void UpdateConfig(AppConfig config)
        {
            _config = config;
            _isolatedHandle = IntPtr.Zero;
            _heldKeys.Clear();
            RebuildLookup();
            ResolveIsolatedHandle();
        }

        public void RebuildLookup()
        {
            _mappingByKeyId.Clear();
            if (_config == null || _config.Mappings == null) return;
            foreach (var m in _config.Mappings)
            {
                if (!string.IsNullOrEmpty(m.KeyId))
                    _mappingByKeyId[m.KeyId] = m;
            }
        }

        public void BeginDetectKeyboard()
        {
            _captureKeyMode = false;
            _detectKeyboardMode = true;
            Log("Waiting for any keypress on the keyboard you want to isolate...");
        }

        public void CancelDetectKeyboard()
        {
            _detectKeyboardMode = false;
        }

        public void BeginCaptureKey()
        {
            _detectKeyboardMode = false;
            _captureKeyMode = true;
            Log("Press any key on your isolated keyboard to capture it...");
        }

        public void CancelCaptureKey()
        {
            _captureKeyMode = false;
        }

        public void ResolveIsolatedHandle()
        {
            _isolatedHandle = IntPtr.Zero;
            if (string.IsNullOrEmpty(_config.IsolatedDevicePath)) return;

            var keyboards = NativeMethods.EnumerateKeyboards();
            foreach (var kb in keyboards)
            {
                _devicePathCache[kb.Handle] = kb.DevicePath;
                if (string.Equals(kb.DevicePath, _config.IsolatedDevicePath, StringComparison.OrdinalIgnoreCase))
                {
                    _isolatedHandle = kb.Handle;
                    break;
                }
            }
        }

        /// <summary>
        /// Must be called from the host form's WndProc whenever m.Msg == WM_INPUT.
        /// </summary>
        public void ProcessRawInputMessage(IntPtr lParam)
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

                // Synthetic SendInput events arrive with hDevice == IntPtr.Zero; skip them.
                if (raw.header.hDevice == IntPtr.Zero)
                    return;

                ushort vk = raw.keyboard.VKey;
                if (vk == 0xFF) return; // Windows keyboard overrun / prefix sentinel

                ushort scan = (ushort)(raw.keyboard.MakeCode & 0xFF);
                bool isE0 = (raw.keyboard.Flags & NativeMethods.RI_KEY_E0) != 0;
                bool isUp = (raw.keyboard.Flags & NativeMethods.RI_KEY_BREAK) != 0;

                // Ignore fake E0 LShift prefixes emitted by hardware before PrintScreen/Numpad
                if (scan == 0x2A && isE0) return;

                string path = GetCachedDevicePath(raw.header.hDevice);

                long now = Stopwatch.GetTimestamp();
                PruneOldRawEvents(now);

                _rawQueue.Add(new RawKeyRecord
                {
                    DeviceHandle = raw.header.hDevice,
                    DevicePath = path,
                    ScanCode = scan,
                    IsExtended = isE0,
                    VKey = vk,
                    IsUp = isUp,
                    TimestampTicks = now
                });

                if (_detectKeyboardMode && !isUp && !string.IsNullOrEmpty(path))
                {
                    _detectKeyboardMode = false;
                    string friendly = NativeMethods.GetFriendlyDeviceName(path);
                    _isolatedHandle = raw.header.hDevice;
                    string capturedPath = path;
                    _hostControl.BeginInvoke(new Action(() =>
                    {
                        var handler = KeyboardDetected;
                        if (handler != null) handler(capturedPath, friendly);
                    }));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0)
                return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);

            var info = (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));

            // Never intercept injected input (including our own F13-F24 SendInput output)
            if ((info.flags & NativeMethods.LLKHF_INJECTED) != 0 || info.dwExtraInfo == NativeMethods.MAGIC_EXTRA_INFO)
                return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);

            int msgId = wParam.ToInt32();
            bool isUp = (msgId == NativeMethods.WM_KEYUP || msgId == NativeMethods.WM_SYSKEYUP || (info.flags & NativeMethods.LLKHF_UP) != 0);

            // Emergency fail-safe: Ctrl+Alt+Shift+Pause immediately disables isolation from ANY keyboard
            if (!isUp && info.vkCode == 0x13 && IsModifierDown(KeyCatalog.VK_CONTROL) && IsModifierDown(KeyCatalog.VK_MENU) && IsModifierDown(KeyCatalog.VK_SHIFT))
            {
                if (_config.IsolationEnabled)
                {
                    _config.IsolationEnabled = false;
                    _heldKeys.Clear();
                    _hostControl.BeginInvoke(new Action(() =>
                    {
                        Log("[FAILSAFE] Isolation paused via Ctrl+Alt+Shift+Pause.");
                        var handler = FailsafeTriggered;
                        if (handler != null) handler();
                    }));
                }
                return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
            }

            bool needCorrelation = _detectKeyboardMode || _captureKeyMode || (_config.IsolationEnabled && !string.IsNullOrEmpty(_config.IsolatedDevicePath));
            if (!needCorrelation)
                return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);

            ushort scan = (ushort)(info.scanCode & 0xFF);
            bool isExt = (info.flags & NativeMethods.LLKHF_EXTENDED) != 0;
            ushort vk = (ushort)(info.vkCode & 0xFFFF);

            // Match this hook event to the corresponding WM_INPUT event (pumping WM_INPUT synchronously if needed)
            bool wasDetecting = _detectKeyboardMode;
            RawKeyRecord matched;
            bool found = TryFindAndConsumeRawEvent(scan, isExt, vk, isUp, out matched);

            if (wasDetecting || _detectKeyboardMode)
            {
                // Swallow the key tap used during detection so it doesn't type into anything
                return (IntPtr)1;
            }

            if (!found)
                return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);

            if (!IsIsolatedDevice(matched.DeviceHandle, matched.DevicePath))
                return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);

            // Key belongs to the isolated keyboard!
            string keyId = KeyCatalog.MakeKeyId(scan, isExt);
            string keyName = KeyCatalog.GetDisplayName(keyId, vk);

            if (_captureKeyMode)
            {
                if (!isUp)
                {
                    _captureKeyMode = false;
                    _hostControl.BeginInvoke(new Action(() =>
                    {
                        var handler = KeyCaptured;
                        if (handler != null) handler(keyId, keyName);
                    }));
                }
                return (IntPtr)1;
            }

            KeyMappingEntry entry;
            _mappingByKeyId.TryGetValue(keyId, out entry);

            if (entry == null)
            {
                if (_config.BlockUnmappedKeys)
                {
                    if (!isUp && (!_config.IgnoreKeyAutoRepeat || _heldKeys.Add(keyId)))
                    {
                        string kn = keyName;
                        _hostControl.BeginInvoke(new Action(() => Log("[BLOCKED] " + kn + " (unmapped)")));
                    }
                    else if (isUp)
                    {
                        _heldKeys.Remove(keyId);
                    }
                    return (IntPtr)1;
                }
                return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
            }

            // Key is mapped -> always block its native keystroke
            if (!isUp)
            {
                bool alreadyHeld = !_heldKeys.Add(keyId);
                if (alreadyHeld && _config.IgnoreKeyAutoRepeat)
                    return (IntPtr)1;

                KeyMappingEntry capturedEntry = entry;
                _hostControl.BeginInvoke(new Action(() => ExecuteMappingDown(capturedEntry)));
            }
            else
            {
                _heldKeys.Remove(keyId);
                KeyMappingEntry capturedEntry = entry;
                _hostControl.BeginInvoke(new Action(() => ExecuteMappingUp(capturedEntry)));
            }

            return (IntPtr)1;
        }

        public void ExecuteMappingTest(KeyMappingEntry entry)
        {
            if (entry == null) return;
            if (entry.ActionType == ActionKind.VoicemeeterMacroButton)
            {
                string detail;
                // For Test button in UI, use PulseTap if currently in PushHold so button doesn't stay stuck down
                var mode = _config.VoicemeeterMode == VoicemeeterTriggerMode.PushHold
                    ? VoicemeeterTriggerMode.PulseTap
                    : _config.VoicemeeterMode;
                bool ok = _vmBridge.TriggerButtonDown(entry.VoicemeeterButton, mode, _config.VoicemeeterPulseMs, out detail);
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
            switch (entry.ActionType)
            {
                case ActionKind.VoicemeeterMacroButton:
                {
                    string detail;
                    bool ok = _vmBridge.TriggerButtonDown(entry.VoicemeeterButton, _config.VoicemeeterMode, _config.VoicemeeterPulseMs, out detail);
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

            // Press modifiers
            for (int i = 0; i < modVks.Count; i++)
                inputs.Add(BuildKeyInput(modVks[i], false));

            // Tap F13..F24
            inputs.Add(BuildKeyInput(slot.TargetVk, false));
            inputs.Add(BuildKeyInput(slot.TargetVk, true));

            // Release modifiers in reverse order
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

        private bool TryFindAndConsumeRawEvent(ushort scan, bool isExt, ushort vk, bool isUp, out RawKeyRecord matched)
        {
            // First drain any already-queued WM_INPUT messages
            DrainRawInputQueue();
            if (TryPopRawEvent(scan, isExt, vk, isUp, out matched))
                return true;

            // WM_INPUT occasionally trails WH_KEYBOARD_LL by ~0.1-2ms; wait briefly (max 8ms)
            long start = Stopwatch.GetTimestamp();
            long maxTicks = (Stopwatch.Frequency * 8) / 1000;
            while (Stopwatch.GetTimestamp() - start < maxTicks)
            {
                if (DrainRawInputQueue() && TryPopRawEvent(scan, isExt, vk, isUp, out matched))
                    return true;
                Thread.SpinWait(60);
            }

            matched = default(RawKeyRecord);
            return false;
        }

        private bool DrainRawInputQueue()
        {
            bool any = false;
            NativeMethods.MSG msg;
            while (NativeMethods.PeekMessage(out msg, _hwnd, NativeMethods.WM_INPUT, NativeMethods.WM_INPUT, NativeMethods.PM_REMOVE))
            {
                ProcessRawInputMessage(msg.lParam);
                any = true;
            }
            return any;
        }

        private bool TryPopRawEvent(ushort scan, bool isExt, ushort vk, bool isUp, out RawKeyRecord matched)
        {
            long now = Stopwatch.GetTimestamp();
            PruneOldRawEvents(now);

            // Pass 1: exact match on scanCode + extended + up/down
            for (int i = 0; i < _rawQueue.Count; i++)
            {
                var r = _rawQueue[i];
                if (r.IsUp == isUp && r.ScanCode == scan && r.IsExtended == isExt)
                {
                    matched = r;
                    _rawQueue.RemoveAt(i);
                    return true;
                }
            }

            // Pass 2: fallback match on normalized VKey + up/down (handles Pause/Shift/Ctrl VK quirks)
            ushort normVk = NormalizeModifierVk(vk);
            for (int i = 0; i < _rawQueue.Count; i++)
            {
                var r = _rawQueue[i];
                if (r.IsUp == isUp && NormalizeModifierVk(r.VKey) == normVk)
                {
                    matched = r;
                    _rawQueue.RemoveAt(i);
                    return true;
                }
            }

            matched = default(RawKeyRecord);
            return false;
        }

        private static ushort NormalizeModifierVk(ushort vk)
        {
            if (vk == KeyCatalog.VK_LSHIFT || vk == KeyCatalog.VK_RSHIFT) return KeyCatalog.VK_SHIFT;
            if (vk == KeyCatalog.VK_LCONTROL || vk == KeyCatalog.VK_RCONTROL) return KeyCatalog.VK_CONTROL;
            if (vk == KeyCatalog.VK_LMENU || vk == KeyCatalog.VK_RMENU) return KeyCatalog.VK_MENU;
            return vk;
        }

        private void PruneOldRawEvents(long nowTicks)
        {
            long maxAge = (Stopwatch.Frequency * 120) / 1000; // 120ms
            for (int i = _rawQueue.Count - 1; i >= 0; i--)
            {
                if (nowTicks - _rawQueue[i].TimestampTicks > maxAge)
                    _rawQueue.RemoveAt(i);
            }
        }

        private bool IsIsolatedDevice(IntPtr hDevice, string devicePath)
        {
            if (_isolatedHandle != IntPtr.Zero && hDevice == _isolatedHandle)
                return true;

            if (!string.IsNullOrEmpty(_config.IsolatedDevicePath) &&
                string.Equals(devicePath, _config.IsolatedDevicePath, StringComparison.OrdinalIgnoreCase))
            {
                _isolatedHandle = hDevice;
                return true;
            }

            return false;
        }

        private string GetCachedDevicePath(IntPtr hDevice)
        {
            string path;
            if (_devicePathCache.TryGetValue(hDevice, out path))
                return path;

            path = NativeMethods.GetRawDevicePath(hDevice);
            if (!string.IsNullOrEmpty(path))
                _devicePathCache[hDevice] = path;
            return path;
        }

        private static bool IsModifierDown(int vk)
        {
            return (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        private void RegisterRawInput()
        {
            var rid = new NativeMethods.RAWINPUTDEVICE[]
            {
                new NativeMethods.RAWINPUTDEVICE
                {
                    usUsagePage = 0x01, // Generic Desktop Controls
                    usUsage = 0x06,     // Keyboard
                    dwFlags = NativeMethods.RIDEV_INPUTSINK,
                    hwndTarget = _hwnd
                }
            };

            if (!NativeMethods.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTDEVICE))))
            {
                int err = Marshal.GetLastWin32Error();
                throw new InvalidOperationException("RegisterRawInputDevices failed with Win32 error " + err);
            }
        }

        private void InstallHook()
        {
            _hookProcDelegate = HookCallback;
            using (Process proc = Process.GetCurrentProcess())
            using (ProcessModule mod = proc.MainModule)
            {
                IntPtr hMod = NativeMethods.GetModuleHandle(mod != null ? mod.ModuleName : null);
                _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _hookProcDelegate, hMod, 0);
            }

            if (_hookHandle == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                throw new InvalidOperationException("SetWindowsHookEx failed with Win32 error " + err);
            }
        }

        private void Log(string msg)
        {
            var handler = LogMessage;
            if (handler != null) handler(msg);
        }

        public void Dispose()
        {
            if (_hookHandle != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
        }
    }
}
