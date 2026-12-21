using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace KeyIsolator
{
    internal sealed class VoicemeeterBridge : IDisposable
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int LoginDelegate();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int LogoutDelegate();

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetVoicemeeterTypeDelegate(out int pType);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MacroButtonSetStatusDelegate(int nuLogicalButton, float fValue, int bitmode);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int MacroButtonGetStatusDelegate(int nuLogicalButton, out float pfValue, int bitmode);

        private IntPtr _dllHandle = IntPtr.Zero;
        private LoginDelegate _login;
        private LogoutDelegate _logout;
        private GetVoicemeeterTypeDelegate _getType;
        private MacroButtonSetStatusDelegate _setMacroStatus;
        private MacroButtonGetStatusDelegate _getMacroStatus;

        private bool _loggedIn;
        private readonly object _lock = new object();

        public bool IsDllLoaded { get { return _dllHandle != IntPtr.Zero; } }
        public bool IsConnected { get { return _loggedIn; } }
        public string DllPath { get; private set; }
        public string StatusText { get; private set; }

        public VoicemeeterBridge()
        {
            StatusText = "Not initialized";
        }

        public bool Connect()
        {
            lock (_lock)
            {
                DisconnectInternal();

                string dllPath = FindVoicemeeterDll();
                DllPath = dllPath;
                if (string.IsNullOrEmpty(dllPath))
                {
                    StatusText = "VoiceMeeter not installed (Hotkey mode ready)";
                    return false;
                }

                _dllHandle = NativeMethods.LoadLibrary(dllPath);
                if (_dllHandle == IntPtr.Zero)
                {
                    StatusText = "Failed to load VoicemeeterRemote DLL";
                    return false;
                }

                _login = GetExport<LoginDelegate>("VBVMR_Login");
                _logout = GetExport<LogoutDelegate>("VBVMR_Logout");
                _getType = GetExport<GetVoicemeeterTypeDelegate>("VBVMR_GetVoicemeeterType");
                _setMacroStatus = GetExport<MacroButtonSetStatusDelegate>("VBVMR_MacroButton_SetStatus");
                _getMacroStatus = GetExport<MacroButtonGetStatusDelegate>("VBVMR_MacroButton_GetStatus");

                if (_login == null || _logout == null || _setMacroStatus == null)
                {
                    StatusText = "VoicemeeterRemote DLL missing MacroButton exports";
                    DisconnectInternal();
                    return false;
                }

                int res = _login();
                if (res < 0)
                {
                    StatusText = "VoiceMeeter login failed (code " + res + ")";
                    DisconnectInternal();
                    return false;
                }

                _loggedIn = true;

                if (res == 1)
                {
                    StatusText = "Connected (launch VoiceMeeter + MacroButtons)";
                }
                else
                {
                    int vmType = 0;
                    string edition = "VoiceMeeter";
                    if (_getType != null && _getType(out vmType) == 0)
                    {
                        switch (vmType)
                        {
                            case 1: edition = "VoiceMeeter Standard"; break;
                            case 2: edition = "VoiceMeeter Banana"; break;
                            case 3: edition = "VoiceMeeter Potato"; break;
                            case 4: edition = "VoiceMeeter Standard x64"; break;
                            case 5: edition = "VoiceMeeter Banana x64"; break;
                            case 6: edition = "VoiceMeeter Potato x64"; break;
                            default: edition = "VoiceMeeter (type " + vmType + ")"; break;
                        }
                    }
                    StatusText = "Connected: " + edition;
                }

                return true;
            }
        }

        public bool TriggerButtonDown(int button1Based, VoicemeeterTriggerMode mode, int pulseMs, out string detail)
        {
            detail = string.Empty;
            if (button1Based < 1 || button1Based > 80)
            {
                detail = "Button out of range (1-80)";
                return false;
            }

            lock (_lock)
            {
                if (!_loggedIn && !Connect())
                {
                    detail = StatusText;
                    return false;
                }

                int idx = button1Based - 1; // 0..79
                int rc;

                if (mode == VoicemeeterTriggerMode.Toggle)
                {
                    float cur = 0f;
                    if (_getMacroStatus != null)
                        _getMacroStatus(idx, out cur, 0);
                    float next = cur > 0.5f ? 0.0f : 1.0f;
                    rc = _setMacroStatus(idx, next, 0);
                    detail = string.Format("VM Button #{0} -> {1}", button1Based, next > 0.5f ? "ON" : "OFF");
                    return rc == 0;
                }

                rc = _setMacroStatus(idx, 1.0f, 0);
                if (mode == VoicemeeterTriggerMode.PulseTap)
                {
                    int delay = Math.Max(20, Math.Min(2000, pulseMs));
                    detail = string.Format("VM Button #{0} PULSE ({1}ms)", button1Based, delay);
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        Thread.Sleep(delay);
                        lock (_lock)
                        {
                            if (_loggedIn && _setMacroStatus != null)
                            {
                                _setMacroStatus(idx, 0.0f, 0);
                            }
                        }
                    });
                    return rc == 0;
                }

                detail = string.Format("VM Button #{0} DOWN", button1Based);
                return rc == 0;
            }
        }

        public void TriggerButtonUp(int button1Based, VoicemeeterTriggerMode mode)
        {
            if (mode != VoicemeeterTriggerMode.PushHold) return;
            if (button1Based < 1 || button1Based > 80) return;

            lock (_lock)
            {
                if (!_loggedIn || _setMacroStatus == null) return;
                _setMacroStatus(button1Based - 1, 0.0f, 0);
            }
        }

        private T GetExport<T>(string name) where T : class
        {
            IntPtr proc = NativeMethods.GetProcAddress(_dllHandle, name);
            if (proc == IntPtr.Zero) return null;
            return Marshal.GetDelegateForFunctionPointer(proc, typeof(T)) as T;
        }

        private static string FindVoicemeeterDll()
        {
            string dllName = IntPtr.Size == 8 ? "VoicemeeterRemote64.dll" : "VoicemeeterRemote.dll";

            // 1. Check alongside KeyIsolator.exe
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, dllName);
            if (File.Exists(local)) return local;

            // 2. Check Windows Registry uninstall entries
            string[] regRoots = new[]
            {
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"
            };

            foreach (string rootPath in regRoots)
            {
                try
                {
                    using (RegistryKey root = Registry.LocalMachine.OpenSubKey(rootPath))
                    {
                        if (root == null) continue;
                        foreach (string subName in root.GetSubKeyNames())
                        {
                            if (subName.IndexOf("Voicemeeter", StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                            using (RegistryKey sub = root.OpenSubKey(subName))
                            {
                                if (sub == null) continue;
                                string uninst = sub.GetValue("UninstallString") as string;
                                string installLoc = sub.GetValue("InstallLocation") as string;

                                string candidateDir = !string.IsNullOrEmpty(installLoc)
                                    ? installLoc.Trim('"')
                                    : (!string.IsNullOrEmpty(uninst) ? Path.GetDirectoryName(uninst.Trim('"')) : null);

                                if (!string.IsNullOrEmpty(candidateDir))
                                {
                                    string p = Path.Combine(candidateDir, dllName);
                                    if (File.Exists(p)) return p;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore registry errors
                }
            }

            // 3. Standard default installation folders
            string[] defaults = new[]
            {
                @"C:\Program Files (x86)\VB\Voicemeeter\" + dllName,
                @"C:\Program Files\VB\Voicemeeter\" + dllName
            };
            foreach (string p in defaults)
            {
                if (File.Exists(p)) return p;
            }

            return null;
        }

        private void DisconnectInternal()
        {
            if (_loggedIn && _logout != null)
            {
                try { _logout(); } catch { }
            }
            _loggedIn = false;
            _login = null;
            _logout = null;
            _getType = null;
            _setMacroStatus = null;
            _getMacroStatus = null;

            if (_dllHandle != IntPtr.Zero)
            {
                try { NativeMethods.FreeLibrary(_dllHandle); } catch { }
                _dllHandle = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                DisconnectInternal();
            }
        }
    }
}
