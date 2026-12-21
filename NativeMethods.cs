using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace KeyIsolator
{
    internal static class NativeMethods
    {
        public const int WM_INPUT_DEVICE_CHANGE = 0x00FE;
        public const int WM_INPUT = 0x00FF;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;

        public const int GIDC_ARRIVAL = 1;
        public const int GIDC_REMOVAL = 2;

        public const int WH_KEYBOARD_LL = 13;
        public const uint LLKHF_EXTENDED = 0x01;
        public const uint LLKHF_INJECTED = 0x10;
        public const uint LLKHF_UP = 0x80;

        public const uint RID_INPUT = 0x10000003;
        public const uint RIDI_DEVICENAME = 0x20000007;
        public const uint RIDEV_INPUTSINK = 0x00000100;
        public const uint RIDEV_DEVNOTIFY = 0x00002000;
        public const uint RIM_TYPEKEYBOARD = 1;

        public const ushort RI_KEY_MAKE = 0;
        public const ushort RI_KEY_BREAK = 1;
        public const ushort RI_KEY_E0 = 2;
        public const ushort RI_KEY_E1 = 4;

        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        public const uint PAGE_READWRITE = 0x04;
        public const uint FILE_MAP_ALL_ACCESS = 0xF001F;
        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        public static readonly IntPtr HWND_MESSAGE = new IntPtr(-3);

        public static readonly IntPtr MAGIC_EXTRA_INFO = new IntPtr(0x4B49534F); // "KISO"

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICELIST
        {
            public IntPtr hDevice;
            public uint dwType;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWKEYBOARD
        {
            public ushort MakeCode;
            public ushort Flags;
            public ushort Reserved;
            public ushort VKey;
            public uint Message;
            public uint ExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUT_KEYBOARD
        {
            public RAWINPUTHEADER header;
            public RAWKEYBOARD keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        // Must match hook_dll/keyisolator_hook.rs byte-for-byte (32 bytes)
        [StructLayout(LayoutKind.Sequential)]
        public struct RawEventSlot
        {
            public ulong seq;
            public ulong tick_ms;
            public uint vk;
            public uint scan_code;
            public uint flags;
            public uint reserved;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterRawInputDevices(
            RAWINPUTDEVICE[] pRawInputDevices,
            uint uiNumDevices,
            uint cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetRawInputData(
            IntPtr hRawInput,
            uint uiCommand,
            IntPtr pData,
            ref uint pcbSize,
            uint cbSizeHeader);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetRawInputDeviceList(
            IntPtr pRawInputDeviceList,
            ref uint puiNumDevices,
            uint cbSize);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern uint GetRawInputDeviceInfo(
            IntPtr hDevice,
            uint uiCommand,
            IntPtr pData,
            ref uint pcbSize);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(
            int idHook,
            LowLevelKeyboardProc lpfn,
            IntPtr hMod,
            uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(
            IntPtr hhk,
            int nCode,
            IntPtr wParam,
            IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(
            uint nInputs,
            INPUT[] pInputs,
            int cbSize);

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFileMapping(
            IntPtr hFile,
            IntPtr lpFileMappingAttributes,
            uint flProtect,
            uint dwMaximumSizeHigh,
            uint dwMaximumSizeLow,
            string lpName);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr MapViewOfFile(
            IntPtr hFileMappingObject,
            uint dwDesiredAccess,
            uint dwFileOffsetHigh,
            uint dwFileOffsetLow,
            UIntPtr dwNumberOfBytesToMap);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        public static string GetRawDevicePath(IntPtr hDevice)
        {
            if (hDevice == IntPtr.Zero) return string.Empty;
            uint size = 0;
            GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, IntPtr.Zero, ref size);
            if (size == 0) return string.Empty;

            IntPtr buffer = Marshal.AllocHGlobal((int)(size * 2));
            try
            {
                uint res = GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, buffer, ref size);
                if (res == uint.MaxValue || res == 0) return string.Empty;
                return Marshal.PtrToStringUni(buffer) ?? string.Empty;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public static bool IsBluetoothPath(string rawDevicePath)
        {
            if (string.IsNullOrEmpty(rawDevicePath)) return false;
            return rawDevicePath.IndexOf("00001124-0000-1000-8000-00805F9B34FB", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   rawDevicePath.IndexOf("BTHENUM", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   rawDevicePath.IndexOf("BTHLEDEVICE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   rawDevicePath.IndexOf("00001812-0000-1000-8000-00805F9B34FB", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string GetFriendlyDeviceName(string rawDevicePath)
        {
            if (string.IsNullOrEmpty(rawDevicePath))
                return "Unknown Keyboard";

            string trimmed = rawDevicePath;
            if (trimmed.StartsWith(@"\\?\")) trimmed = trimmed.Substring(4);
            string[] parts = trimmed.Split('#');
            string vidPid = ExtractVidPid(rawDevicePath);
            bool isBt = IsBluetoothPath(rawDevicePath);

            if (parts.Length >= 3)
            {
                string regPath = @"SYSTEM\CurrentControlSet\Enum\" + parts[0] + @"\" + parts[1] + @"\" + parts[2];
                try
                {
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(regPath))
                    {
                        if (key != null)
                        {
                            string friendly = key.GetValue("FriendlyName") as string;
                            string desc = key.GetValue("DeviceDesc") as string;
                            string label = !string.IsNullOrWhiteSpace(friendly) ? friendly : desc;
                            if (!string.IsNullOrWhiteSpace(label))
                            {
                                int semi = label.LastIndexOf(';');
                                if (semi >= 0 && semi + 1 < label.Length)
                                    label = label.Substring(semi + 1);
                                label = label.Trim();

                                if (isBt && label.IndexOf("Bluetooth", StringComparison.OrdinalIgnoreCase) < 0)
                                    label += " (Bluetooth)";
                                else if (!string.IsNullOrEmpty(vidPid))
                                    label = string.Format("{0} ({1})", label, vidPid);

                                return label;
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore registry permission errors
                }
            }

            if (isBt) return "Bluetooth HID Keyboard";
            if (!string.IsNullOrEmpty(vidPid)) return "HID Keyboard (" + vidPid + ")";
            if (rawDevicePath.IndexOf("RDP", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Remote Desktop Virtual Keyboard";

            return rawDevicePath.Length > 48 ? rawDevicePath.Substring(0, 48) + "..." : rawDevicePath;
        }

        public static string ExtractVidPid(string rawDevicePath)
        {
            if (string.IsNullOrEmpty(rawDevicePath)) return string.Empty;
            string upper = rawDevicePath.ToUpperInvariant();
            int vidIdx = upper.IndexOf("VID_");
            int pidIdx = upper.IndexOf("PID_");
            if (vidIdx >= 0 && pidIdx >= 0 && vidIdx + 8 <= upper.Length && pidIdx + 8 <= upper.Length)
            {
                return upper.Substring(vidIdx, 8) + "&" + upper.Substring(pidIdx, 8);
            }
            return string.Empty;
        }

        public static List<KeyboardDeviceInfo> EnumerateKeyboards()
        {
            var result = new List<KeyboardDeviceInfo>();
            uint deviceCount = 0;
            uint structSize = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));

            if (GetRawInputDeviceList(IntPtr.Zero, ref deviceCount, structSize) != 0 || deviceCount == 0)
                return result;

            IntPtr pList = Marshal.AllocHGlobal((int)(deviceCount * structSize));
            try
            {
                uint res = GetRawInputDeviceList(pList, ref deviceCount, structSize);
                if (res == uint.MaxValue) return result;

                for (int i = 0; i < res; i++)
                {
                    IntPtr itemPtr = new IntPtr(pList.ToInt64() + i * structSize);
                    var item = (RAWINPUTDEVICELIST)Marshal.PtrToStructure(itemPtr, typeof(RAWINPUTDEVICELIST));
                    if (item.dwType == RIM_TYPEKEYBOARD)
                    {
                        string path = GetRawDevicePath(item.hDevice);
                        if (string.IsNullOrEmpty(path)) continue;
                        result.Add(new KeyboardDeviceInfo
                        {
                            Handle = item.hDevice,
                            DevicePath = path,
                            FriendlyName = GetFriendlyDeviceName(path)
                        });
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(pList);
            }

            return result;
        }
    }

    public sealed class KeyboardDeviceInfo
    {
        public IntPtr Handle { get; set; }
        public string DevicePath { get; set; }
        public string FriendlyName { get; set; }

        public string ShortInstanceTag
        {
            get
            {
                if (string.IsNullOrEmpty(DevicePath)) return "";
                string[] parts = DevicePath.Split('#');
                if (parts.Length >= 3)
                {
                    string inst = parts[2];
                    return inst.Length > 10 ? inst.Substring(0, 10) : inst;
                }
                return "";
            }
        }

        public override string ToString()
        {
            if (!string.IsNullOrEmpty(ShortInstanceTag))
                return string.Format("{0}  [{1}]", FriendlyName, ShortInstanceTag);
            return FriendlyName;
        }
    }
}
