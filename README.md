# KeyIsolator

A free, portable, zero-dependency Windows utility that turns any **second USB keyboard** into an isolated **80-key VoiceMeeter MacroPad** or **Soundboard controller**—with no kernel drivers, no subscriptions, and no background runtimes to install.

![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0078D6)
![License](https://img.shields.io/badge/License-MIT-23A55A)
![Dependencies](https://img.shields.io/badge/Dependencies-None%20(.NET%204.8%20Built--In)-5865F2)

---

## Features

* **Per-Keyboard Isolation (USB & Bluetooth, No Kernel Drivers):** Uses a dedicated high-priority Windows Raw Input (`WM_INPUT` + hot-plug `RIDEV_DEVNOTIFY`) thread paired with an embedded 13 KB native `WH_KEYBOARD` + `WH_GETMESSAGE` hook DLL (`KeyIsolatorHook64.dll`) via lock-free shared memory. Works with both USB and Bluetooth keyboards—no Interception driver required.
* **Direct VoiceMeeter MacroButtons Support (Buttons 1–80):** Talks directly to `VoicemeeterRemote64.dll` via `VBVMR_MacroButton_SetStatus`—zero fake keystrokes, zero `Ctrl`/`Shift`/`Alt` modifier collisions while gaming, and supports **Push/Hold**, **Pulse (80ms one-shot)**, and **Toggle** modes.
* **Universal Soundboard Hotkeys (96 `F13`–`F24` Combos):** One-click 80-key preset using `F13`–`F24` + `Shift`/`Ctrl`/`Alt` (defaults to Right modifiers `RShift`/`RCtrl`/`RAlt` to avoid clashing with left-hand game binds). Works with **Soundpad**, **Voicemod**, **OBS**, **Discord Soundboard**, etc.
* **Mix & Match Per Key:** Customize any individual key to fire a VoiceMeeter MacroButton (`1`–`80`), send an `F13`–`F24` hotkey, or simply block the key.
* **One-Click Setup & Sharing:** Interactive **Detect 2nd Keyboard...** wizard, **Capture Key...** picker, live activity log, **Import/Export JSON** profiles, and system tray support.
* **Built-In Emergency Fail-Safe:** Press **`Ctrl + Alt + Shift + Pause`** on *any* keyboard to immediately pause isolation.

---

## Download & Installation

### Option A: Download Pre-Built Executable (Recommended)
1. Go to the [**Releases**](https://github.com/lilazndude/KeyIsolator/releases/latest) page.
2. Download **`KeyIsolator.exe`** into its own folder (e.g. `C:\Tools\KeyIsolator\`).
3. Double-click **`KeyIsolator.exe`** to run. *(Windows SmartScreen may show a warning for unsigned indie executables—click **More info → Run anyway**, or build it yourself in 2 seconds using Option B below.)*

### Option B: Build From Source (No Visual Studio Needed)
Every Windows 10 and Windows 11 PC already includes the compiler needed to build KeyIsolator:
1. Clone or download this repository.
2. Double-click **`build.bat`** (or run `build.bat` in Command Prompt / PowerShell).
3. It compiles **`KeyIsolator.exe`** (~68 KB) in about 1 second using Windows' built-in 64-bit `csc.exe`.

---

## Quick Start Guide

1. **Plug in your second USB keyboard** and launch **`KeyIsolator.exe`**.
2. Click **`Detect 2nd Keyboard...`** and tap any key on the keyboard you want to dedicate as your macro pad / soundboard.
   * KeyIsolator locks onto that specific keyboard's hardware ID and saves it to `keyisolator.config.json`.
   * Your primary keyboard stays completely untouched.
3. Choose a **1-click 80-key preset** (or customize individual keys):
   * **`80-Key VoiceMeeter (1-80)`** — maps 80 physical keys directly to VoiceMeeter MacroButtons `#1`–`#80`.
   * **`80-Key Hotkeys (F13-F24)`** — maps 80 physical keys to unique `F13`–`F24` (+ modifier) hotkeys.
4. Make sure **`Block unmapped keys`** is checked so stray keypresses on the second keyboard don't leak through.
5. Click **`Start Isolation`** (green button in the top-right).
6. Test it: open Notepad and press keys on both keyboards. Your main keyboard types normally, while the second keyboard logs `[BLOCKED]` in KeyIsolator's Live Activity Log and fires your mapped actions.

---

## Setting Up VoiceMeeter MacroButtons as an 80-Key Soundboard

KeyIsolator connects directly to VoiceMeeter's **MacroButtons** companion app (included with VoiceMeeter Banana & Potato, supporting up to **80 buttons**).

1. Launch **VoiceMeeter** (Banana or Potato) and open **Menu → Run MacroButtons on Voicemeeter start** (or launch `VoicemeeterMacroButtons.exe`).
2. In **KeyIsolator**, verify the VoiceMeeter status bar shows **`Connected: VoiceMeeter ...`** (click **Reconnect VM** if you opened VoiceMeeter after KeyIsolator).
3. Click **`80-Key VoiceMeeter (1-80)`** to map 80 keys directly to MacroButtons `#1` through `#80`.
4. Pick your preferred **VM Trigger** mode:
   * **Push / Hold (`Down=1, Up=0`):** Best for VoiceMeeter buttons set to `PUSH BUTTON`.
   * **Pulse Tap (`80ms one-shot`):** Best for triggering one-shot sound effects on key press without holding.
   * **Toggle (`Flip ON / OFF`):** Best for buttons set to `2 POSITIONS` (e.g., mic mute, voice effects, sound loops).
5. In **VoiceMeeter MacroButtons**, right-click any button slot (`#1`–`#80`) to configure what it does—for example:
   * **Play a sound via VoiceMeeter's built-in Recorder/Player** (in *Request for Button ON*):
     ```text
     Recorder.load="C:\Sounds\airhorn.mp3";
     Recorder.play=1;
     ```
     *(Route the Recorder output to your mic bus, e.g. `B1`, and your headphones, e.g. `A1`, so both you and Discord hear it.)*
   * **Stop playback** (assign to a dedicated key like `Esc`):
     ```text
     Recorder.stop=1;
     ```
   * **Or launch any external script / soundboard command:**
     ```text
     System.Execute("C:\path\to\script.exe","","");
     ```
6. You do **not** need to configure any keyboard shortcuts inside MacroButtons—KeyIsolator triggers buttons `#1`–`#80` directly through `VoicemeeterRemote64.dll`.

---

## Setting Up Universal Soundboards (Soundpad, Voicemod, OBS, Discord)

If you don't use VoiceMeeter (or want to share this with friends who use another soundboard):

1. In **KeyIsolator**, click **`80-Key Hotkeys (F13-F24)`**.
   * This maps 80 keys across `F13`–`F24` combined with `Shift`, `Ctrl`, and `Alt` (96 unique combinations available; `Win` is excluded so Windows never hijacks it).
   * Leave **`Use Right Ctrl/Alt/Shift`** checked to reduce conflicts with left-hand gaming keys (`LShift` sprint / `LCtrl` crouch).
2. Click **`Start Isolation`**.
3. Open your soundboard app (Soundpad, Voicemod, OBS, Discord Soundboard, etc.), click into a sound's **Hotkey / Bind** box, and press the desired key on your **second keyboard** (or click **Test Action** in KeyIsolator).
4. Your soundboard records the `F13`–`F24` combo while your main keyboard's normal keys (`Q`, `W`, `E`, etc.) remain completely unaffected.

---

## Tips, Shortcuts & Auto-Start

* **Emergency Pause (Always Available):** Press **`Ctrl + Alt + Shift + Pause`** on *any* keyboard to immediately turn isolation off.
* **Jump to / Add Any Key:** Click **`Capture Key...`** and tap any key on your second keyboard to jump straight to its row (or automatically add it if it isn't in the list yet).
* **Verify Both Keyboards Live:** Check **`Monitor all KBs`** to see every keypress from both keyboards labeled with its device name (`[ISOLATED]` vs `[OTHER]`) in the Live Activity Log.
* **Share Your Layout:** Click **`Export JSON`** to save your labels and mappings, and send the `.json` file alongside `KeyIsolator.exe` so friends can load it via **`Import JSON`**.
* **Start Minimized with Windows:**
  1. Press `Win + R`, type `shell:startup`, and press Enter.
  2. Create a shortcut to `KeyIsolator.exe` in that folder.
  3. Right-click the shortcut → **Properties** → add `--minimized` to the end of **Target** (e.g. `"C:\Tools\KeyIsolator\KeyIsolator.exe" --minimized`).
* **Portable Config:** All settings live in `keyisolator.config.json` right next to `KeyIsolator.exe`.

---

## Important Note on Anti-Cheat & Raw Input Games

KeyIsolator **intentionally does not install a kernel keyboard filter driver** (such as the Interception driver), because kernel anti-cheats like **BattlEye** (*Destiny 2*, *Rainbow Six Siege*), **Easy Anti-Cheat**, and **Riot Vanguard** actively flag or block those drivers.

Because KeyIsolator runs purely in Windows user-mode:
* **Desktop apps (Discord, Chrome, OBS, Notepad, VoiceMeeter, etc.)** and standard-input games: Second-keyboard keypresses are cleanly blocked and never leak.
* **Games that read hardware keyboards via DirectInput / Raw Input directly** (some competitive FPS titles): Windows delivers Raw Input straight to the game alongside user-mode hooks, so the game may still see the original raw keystroke even though KeyIsolator blocked it from Windows.
* **Need 100% hardware-level blocking in Raw Input FPS games without triggering anti-cheat?** Put a ~$18 **Adafruit Feather RP2040 with USB Host** running [HID Remapper](https://www.remapper.org) physically between the second keyboard and your PC so the PC never receives the original keystrokes in the first place.

---

## Project Structure

| File | Purpose |
| :--- | :--- |
| `Program.cs` | Single-instance entry point & `--minimized` startup flag |
| `NativeMethods.cs` | Win32 P/Invoke definitions (Raw Input, `WH_KEYBOARD_LL`, `SendInput`, device name lookup) |
| `KeyboardIsolator.cs` | Dedicated high-priority `WM_INPUT` thread, lock-free shared memory ring buffer, auto-extracted hook DLL loader & `SendInput` dispatcher |
| `hook_dll/keyisolator_hook.rs` | 13 KB `no_std` native x64 `WH_KEYBOARD` + `WH_GETMESSAGE` hook DLL (embedded inside `KeyIsolator.exe`) |
| `VoicemeeterBridge.cs` | Zero-dependency dynamic loader for `VoicemeeterRemote64.dll` (MacroButtons 1–80) |
| `KeyCatalog.cs` | Hardware scan-code key catalog (91 keys), 96 `F13`–`F24` hotkey combos & 80-key presets |
| `Config.cs` | Portable JSON configuration loader/saver (`keyisolator.config.json`) |
| `MainForm.cs` | Dark-themed WinForms UI, live activity log, key editor & system tray integration |
| `build.bat` | One-click build script using Windows' built-in 64-bit `csc.exe` |

---

## License

MIT License — free to use, modify, and distribute. See [LICENSE](LICENSE).
