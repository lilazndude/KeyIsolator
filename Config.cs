using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace KeyIsolator
{
    public enum ActionKind
    {
        VoicemeeterMacroButton = 0,
        Hotkey = 1,
        BlockOnly = 2
    }

    public enum VoicemeeterTriggerMode
    {
        PushHold = 0,   // Down -> 1.0, Up -> 0.0 (best for VoiceMeeter PUSH BUTTON)
        PulseTap = 1,   // Down -> 1.0 then auto 0.0 after PulseMs (one-shot soundboard clips)
        Toggle = 2      // Down -> flips current state 0.0 <-> 1.0 (for 2-POSITIONS buttons)
    }

    public sealed class KeyMappingEntry
    {
        public string KeyId { get; set; }
        public string KeyName { get; set; }
        public ActionKind ActionType { get; set; }
        public int VoicemeeterButton { get; set; } // 1..80
        public string Hotkey { get; set; }         // e.g. "F13", "Shift+F13", "Ctrl+Alt+F24"
        public string Label { get; set; }

        public string TargetSummary
        {
            get
            {
                switch (ActionType)
                {
                    case ActionKind.VoicemeeterMacroButton:
                        return "VoiceMeeter Button #" + VoicemeeterButton;
                    case ActionKind.Hotkey:
                        return string.IsNullOrEmpty(Hotkey) ? "(None)" : Hotkey;
                    default:
                        return "Block Only";
                }
            }
        }
    }

    public sealed class AppConfig
    {
        public string IsolatedDevicePath { get; set; }
        public string IsolatedDeviceName { get; set; }
        public bool IsolationEnabled { get; set; }
        public bool BlockUnmappedKeys { get; set; }
        public bool IgnoreKeyAutoRepeat { get; set; }
        public bool UseRightModifiersForHotkeys { get; set; }
        public VoicemeeterTriggerMode VoicemeeterMode { get; set; }
        public int VoicemeeterPulseMs { get; set; }
        public bool MinimizeToTray { get; set; }
        public List<KeyMappingEntry> Mappings { get; set; }

        public AppConfig()
        {
            IsolatedDevicePath = string.Empty;
            IsolatedDeviceName = string.Empty;
            IsolationEnabled = false;
            BlockUnmappedKeys = true;
            IgnoreKeyAutoRepeat = true;
            UseRightModifiersForHotkeys = true;
            VoicemeeterMode = VoicemeeterTriggerMode.PushHold;
            VoicemeeterPulseMs = 80;
            MinimizeToTray = true;
            Mappings = KeyCatalog.BuildVoicemeeter80Preset();
        }

        public static string DefaultConfigPath
        {
            get
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(exeDir, "keyisolator.config.json");
            }
        }

        public static AppConfig Load(string path = null)
        {
            string target = path ?? DefaultConfigPath;
            try
            {
                if (File.Exists(target))
                {
                    string json = File.ReadAllText(target, Encoding.UTF8);
                    var ser = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 * 8 };
                    var cfg = ser.Deserialize<AppConfig>(json);
                    if (cfg != null)
                    {
                        if (cfg.Mappings == null) cfg.Mappings = new List<KeyMappingEntry>();
                        if (cfg.VoicemeeterPulseMs < 20) cfg.VoicemeeterPulseMs = 80;
                        return cfg;
                    }
                }
            }
            catch
            {
                // Fall back to fresh default config if file is corrupt
            }
            return new AppConfig();
        }

        public void Save(string path = null)
        {
            string target = path ?? DefaultConfigPath;
            var ser = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 * 8 };
            string compact = ser.Serialize(this);
            string pretty = PrettyPrintJson(compact);
            File.WriteAllText(target, pretty, Encoding.UTF8);
        }

        private static string PrettyPrintJson(string json)
        {
            var sb = new StringBuilder(json.Length * 2);
            int indent = 0;
            bool inString = false;
            bool escaped = false;

            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (escaped)
                {
                    sb.Append(c);
                    escaped = false;
                    continue;
                }
                if (c == '\\' && inString)
                {
                    sb.Append(c);
                    escaped = true;
                    continue;
                }
                if (c == '"')
                {
                    inString = !inString;
                    sb.Append(c);
                    continue;
                }
                if (inString)
                {
                    sb.Append(c);
                    continue;
                }

                switch (c)
                {
                    case '{':
                    case '[':
                        sb.Append(c);
                        sb.AppendLine();
                        indent++;
                        sb.Append(' ', indent * 2);
                        break;
                    case '}':
                    case ']':
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(' ', indent * 2);
                        sb.Append(c);
                        break;
                    case ',':
                        sb.Append(c);
                        sb.AppendLine();
                        sb.Append(' ', indent * 2);
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(c)) sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
