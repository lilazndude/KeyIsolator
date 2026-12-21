using System;
using System.Collections.Generic;

namespace KeyIsolator
{
    public sealed class PhysicalKeyDef
    {
        public string KeyId { get; set; }
        public string DisplayName { get; set; }
        public ushort ScanCode { get; set; }
        public bool IsExtended { get; set; }

        public PhysicalKeyDef(string keyId, string displayName, ushort scanCode, bool isExtended)
        {
            KeyId = keyId;
            DisplayName = displayName;
            ScanCode = scanCode;
            IsExtended = isExtended;
        }
    }

    public sealed class HotkeySlot
    {
        public int Index { get; set; }
        public string DisplayName { get; set; }
        public ushort TargetVk { get; set; }
        public bool Shift { get; set; }
        public bool Ctrl { get; set; }
        public bool Alt { get; set; }

        public string ToCanonicalString()
        {
            var parts = new List<string>();
            if (Ctrl) parts.Add("Ctrl");
            if (Alt) parts.Add("Alt");
            if (Shift) parts.Add("Shift");
            parts.Add("F" + (TargetVk - 0x7C + 13));
            return string.Join("+", parts.ToArray());
        }
    }

    internal static class KeyCatalog
    {
        // Virtual key constants for F13-F24 and modifiers
        public const ushort VK_F13 = 0x7C;
        public const ushort VK_F24 = 0x87;
        public const ushort VK_LSHIFT = 0xA0;
        public const ushort VK_RSHIFT = 0xA1;
        public const ushort VK_LCONTROL = 0xA2;
        public const ushort VK_RCONTROL = 0xA3;
        public const ushort VK_LMENU = 0xA4;
        public const ushort VK_RMENU = 0xA5;

        public const ushort VK_SHIFT = 0x10;
        public const ushort VK_CONTROL = 0x11;
        public const ushort VK_MENU = 0x12;

        /// <summary>
        /// Ordered list of 84 physical keys across a standard ANSI keyboard (function row, number row,
        /// QWERTY/ASDF/ZXCV rows, navigation cluster, and numpad) using hardware scan codes + E0 flags
        /// so NumLock state or Shift state never changes a key's identity.
        /// </summary>
        public static readonly List<PhysicalKeyDef> StandardKeys = new List<PhysicalKeyDef>
        {
            // Row 1: Function keys (13 keys)
            new PhysicalKeyDef("SC_01_0", "Esc", 0x01, false),
            new PhysicalKeyDef("SC_3B_0", "F1", 0x3B, false),
            new PhysicalKeyDef("SC_3C_0", "F2", 0x3C, false),
            new PhysicalKeyDef("SC_3D_0", "F3", 0x3D, false),
            new PhysicalKeyDef("SC_3E_0", "F4", 0x3E, false),
            new PhysicalKeyDef("SC_3F_0", "F5", 0x3F, false),
            new PhysicalKeyDef("SC_40_0", "F6", 0x40, false),
            new PhysicalKeyDef("SC_41_0", "F7", 0x41, false),
            new PhysicalKeyDef("SC_42_0", "F8", 0x42, false),
            new PhysicalKeyDef("SC_43_0", "F9", 0x43, false),
            new PhysicalKeyDef("SC_44_0", "F10", 0x44, false),
            new PhysicalKeyDef("SC_57_0", "F11", 0x57, false),
            new PhysicalKeyDef("SC_58_0", "F12", 0x58, false),

            // Row 2: Number row (14 keys)
            new PhysicalKeyDef("SC_29_0", "` (~)", 0x29, false),
            new PhysicalKeyDef("SC_02_0", "1", 0x02, false),
            new PhysicalKeyDef("SC_03_0", "2", 0x03, false),
            new PhysicalKeyDef("SC_04_0", "3", 0x04, false),
            new PhysicalKeyDef("SC_05_0", "4", 0x05, false),
            new PhysicalKeyDef("SC_06_0", "5", 0x06, false),
            new PhysicalKeyDef("SC_07_0", "6", 0x07, false),
            new PhysicalKeyDef("SC_08_0", "7", 0x08, false),
            new PhysicalKeyDef("SC_09_0", "8", 0x09, false),
            new PhysicalKeyDef("SC_0A_0", "9", 0x0A, false),
            new PhysicalKeyDef("SC_0B_0", "0", 0x0B, false),
            new PhysicalKeyDef("SC_0C_0", "-", 0x0C, false),
            new PhysicalKeyDef("SC_0D_0", "=", 0x0D, false),
            new PhysicalKeyDef("SC_0E_0", "Backspace", 0x0E, false),

            // Row 3: QWERTY row (14 keys)
            new PhysicalKeyDef("SC_0F_0", "Tab", 0x0F, false),
            new PhysicalKeyDef("SC_10_0", "Q", 0x10, false),
            new PhysicalKeyDef("SC_11_0", "W", 0x11, false),
            new PhysicalKeyDef("SC_12_0", "E", 0x12, false),
            new PhysicalKeyDef("SC_13_0", "R", 0x13, false),
            new PhysicalKeyDef("SC_14_0", "T", 0x14, false),
            new PhysicalKeyDef("SC_15_0", "Y", 0x15, false),
            new PhysicalKeyDef("SC_16_0", "U", 0x16, false),
            new PhysicalKeyDef("SC_17_0", "I", 0x17, false),
            new PhysicalKeyDef("SC_18_0", "O", 0x18, false),
            new PhysicalKeyDef("SC_19_0", "P", 0x19, false),
            new PhysicalKeyDef("SC_1A_0", "[", 0x1A, false),
            new PhysicalKeyDef("SC_1B_0", "]", 0x1B, false),
            new PhysicalKeyDef("SC_2B_0", "\\", 0x2B, false),

            // Row 4: ASDF row (13 keys)
            new PhysicalKeyDef("SC_3A_0", "CapsLock", 0x3A, false),
            new PhysicalKeyDef("SC_1E_0", "A", 0x1E, false),
            new PhysicalKeyDef("SC_1F_0", "S", 0x1F, false),
            new PhysicalKeyDef("SC_20_0", "D", 0x20, false),
            new PhysicalKeyDef("SC_21_0", "F", 0x21, false),
            new PhysicalKeyDef("SC_22_0", "G", 0x22, false),
            new PhysicalKeyDef("SC_23_0", "H", 0x23, false),
            new PhysicalKeyDef("SC_24_0", "J", 0x24, false),
            new PhysicalKeyDef("SC_25_0", "K", 0x25, false),
            new PhysicalKeyDef("SC_26_0", "L", 0x26, false),
            new PhysicalKeyDef("SC_27_0", ";", 0x27, false),
            new PhysicalKeyDef("SC_28_0", "'", 0x28, false),
            new PhysicalKeyDef("SC_1C_0", "Enter", 0x1C, false),

            // Row 5: ZXCV row (10 keys, excluding Shift/Ctrl/Alt by default or included below)
            new PhysicalKeyDef("SC_2C_0", "Z", 0x2C, false),
            new PhysicalKeyDef("SC_2D_0", "X", 0x2D, false),
            new PhysicalKeyDef("SC_2E_0", "C", 0x2E, false),
            new PhysicalKeyDef("SC_2F_0", "V", 0x2F, false),
            new PhysicalKeyDef("SC_30_0", "B", 0x30, false),
            new PhysicalKeyDef("SC_31_0", "N", 0x31, false),
            new PhysicalKeyDef("SC_32_0", "M", 0x32, false),
            new PhysicalKeyDef("SC_33_0", ",", 0x33, false),
            new PhysicalKeyDef("SC_34_0", ".", 0x34, false),
            new PhysicalKeyDef("SC_35_0", "/", 0x35, false),

            // Row 6: Space & Nav cluster (11 keys -> reaches 75)
            new PhysicalKeyDef("SC_39_0", "Space", 0x39, false),
            new PhysicalKeyDef("SC_52_1", "Insert", 0x52, true),
            new PhysicalKeyDef("SC_47_1", "Home", 0x47, true),
            new PhysicalKeyDef("SC_49_1", "PageUp", 0x49, true),
            new PhysicalKeyDef("SC_53_1", "Delete", 0x53, true),
            new PhysicalKeyDef("SC_4F_1", "End", 0x4F, true),
            new PhysicalKeyDef("SC_51_1", "PageDown", 0x51, true),
            new PhysicalKeyDef("SC_48_1", "Up", 0x48, true),
            new PhysicalKeyDef("SC_50_1", "Down", 0x50, true),
            new PhysicalKeyDef("SC_4B_1", "Left", 0x4B, true),
            new PhysicalKeyDef("SC_4D_1", "Right", 0x4D, true),

            // Numpad (16 keys -> total 91 keys, easily covers 80!)
            new PhysicalKeyDef("SC_52_0", "Num 0", 0x52, false),
            new PhysicalKeyDef("SC_4F_0", "Num 1", 0x4F, false),
            new PhysicalKeyDef("SC_50_0", "Num 2", 0x50, false),
            new PhysicalKeyDef("SC_51_0", "Num 3", 0x51, false),
            new PhysicalKeyDef("SC_4B_0", "Num 4", 0x4B, false),
            new PhysicalKeyDef("SC_4C_0", "Num 5", 0x4C, false),
            new PhysicalKeyDef("SC_4D_0", "Num 6", 0x4D, false),
            new PhysicalKeyDef("SC_47_0", "Num 7", 0x47, false),
            new PhysicalKeyDef("SC_48_0", "Num 8", 0x48, false),
            new PhysicalKeyDef("SC_49_0", "Num 9", 0x49, false),
            new PhysicalKeyDef("SC_35_1", "Num /", 0x35, true),
            new PhysicalKeyDef("SC_37_0", "Num *", 0x37, false),
            new PhysicalKeyDef("SC_4A_0", "Num -", 0x4A, false),
            new PhysicalKeyDef("SC_4E_0", "Num +", 0x4E, false),
            new PhysicalKeyDef("SC_53_0", "Num .", 0x53, false),
            new PhysicalKeyDef("SC_1C_1", "Num Enter", 0x1C, true),

            // Extra modifier keys if user captures them manually
            new PhysicalKeyDef("SC_2A_0", "Left Shift", 0x2A, false),
            new PhysicalKeyDef("SC_36_0", "Right Shift", 0x36, false),
            new PhysicalKeyDef("SC_1D_0", "Left Ctrl", 0x1D, false),
            new PhysicalKeyDef("SC_1D_1", "Right Ctrl", 0x1D, true),
            new PhysicalKeyDef("SC_38_0", "Left Alt", 0x38, false),
            new PhysicalKeyDef("SC_38_1", "Right Alt", 0x38, true),
        };

        private static readonly Dictionary<string, PhysicalKeyDef> _byKeyId;
        public static readonly List<HotkeySlot> AllHotkeySlots;

        static KeyCatalog()
        {
            _byKeyId = new Dictionary<string, PhysicalKeyDef>(StringComparer.OrdinalIgnoreCase);
            foreach (var def in StandardKeys)
            {
                _byKeyId[def.KeyId] = def;
            }

            // Build all 96 F13-F24 + modifier combinations
            AllHotkeySlots = new List<HotkeySlot>(96);
            var modCombos = new[]
            {
                new { Ctrl = false, Alt = false, Shift = false },
                new { Ctrl = false, Alt = false, Shift = true  },
                new { Ctrl = true,  Alt = false, Shift = false },
                new { Ctrl = false, Alt = true,  Shift = false },
                new { Ctrl = true,  Alt = false, Shift = true  },
                new { Ctrl = true,  Alt = true,  Shift = false },
                new { Ctrl = false, Alt = true,  Shift = true  },
                new { Ctrl = true,  Alt = true,  Shift = true  },
            };

            int idx = 0;
            foreach (var m in modCombos)
            {
                for (ushort vk = VK_F13; vk <= VK_F24; vk++)
                {
                    var slot = new HotkeySlot
                    {
                        Index = idx++,
                        TargetVk = vk,
                        Ctrl = m.Ctrl,
                        Alt = m.Alt,
                        Shift = m.Shift
                    };
                    slot.DisplayName = slot.ToCanonicalString();
                    AllHotkeySlots.Add(slot);
                }
            }
        }

        /// <summary>
        /// Builds a stable physical key identifier from scan code + extended flag.
        /// Scan codes are independent of NumLock, CapsLock, and keyboard layout.
        /// </summary>
        public static string MakeKeyId(ushort scanCode, bool isExtended)
        {
            return string.Format("SC_{0:X2}_{1}", scanCode & 0xFF, isExtended ? 1 : 0);
        }

        public static string GetDisplayName(string keyId, ushort fallbackVk)
        {
            PhysicalKeyDef def;
            if (!string.IsNullOrEmpty(keyId) && _byKeyId.TryGetValue(keyId, out def))
                return def.DisplayName;

            if (fallbackVk != 0)
                return string.Format("Key 0x{0:X2} ({1})", fallbackVk, keyId);

            return keyId ?? "Unknown";
        }

        public static HotkeySlot ParseHotkey(string spec)
        {
            if (string.IsNullOrWhiteSpace(spec)) return null;
            string[] tokens = spec.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            bool ctrl = false, alt = false, shift = false;
            ushort fKeyVk = 0;

            foreach (string raw in tokens)
            {
                string t = raw.Trim().ToUpperInvariant();
                if (t == "CTRL" || t == "CONTROL" || t == "RCTRL" || t == "LCTRL") ctrl = true;
                else if (t == "ALT" || t == "RALT" || t == "LALT") alt = true;
                else if (t == "SHIFT" || t == "RSHIFT" || t == "LSHIFT") shift = true;
                else if (t.StartsWith("F") && t.Length >= 2)
                {
                    int fNum;
                    if (int.TryParse(t.Substring(1), out fNum) && fNum >= 13 && fNum <= 24)
                    {
                        fKeyVk = (ushort)(VK_F13 + (fNum - 13));
                    }
                }
            }

            if (fKeyVk == 0) return null;

            return new HotkeySlot
            {
                Ctrl = ctrl,
                Alt = alt,
                Shift = shift,
                TargetVk = fKeyVk,
                DisplayName = spec
            };
        }

        /// <summary>
        /// Generates an 80-key preset mapped to VoiceMeeter MacroButtons 1..80.
        /// </summary>
        public static List<KeyMappingEntry> BuildVoicemeeter80Preset()
        {
            var list = new List<KeyMappingEntry>(80);
            int count = Math.Min(80, StandardKeys.Count);
            for (int i = 0; i < count; i++)
            {
                var k = StandardKeys[i];
                list.Add(new KeyMappingEntry
                {
                    KeyId = k.KeyId,
                    KeyName = k.DisplayName,
                    ActionType = ActionKind.VoicemeeterMacroButton,
                    VoicemeeterButton = i + 1, // 1-based UI display (1..80)
                    Hotkey = AllHotkeySlots[i].DisplayName,
                    Label = "Sound " + (i + 1)
                });
            }
            return list;
        }

        /// <summary>
        /// Generates an 80-key preset mapped to F13-F24 + modifier hotkeys for universal soundboards.
        /// </summary>
        public static List<KeyMappingEntry> BuildHotkey80Preset()
        {
            var list = new List<KeyMappingEntry>(80);
            int count = Math.Min(80, StandardKeys.Count);
            for (int i = 0; i < count; i++)
            {
                var k = StandardKeys[i];
                list.Add(new KeyMappingEntry
                {
                    KeyId = k.KeyId,
                    KeyName = k.DisplayName,
                    ActionType = ActionKind.Hotkey,
                    VoicemeeterButton = i + 1,
                    Hotkey = AllHotkeySlots[i].DisplayName,
                    Label = "Hotkey " + (i + 1)
                });
            }
            return list;
        }
    }
}
