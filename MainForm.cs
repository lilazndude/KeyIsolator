using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KeyIsolator
{
    internal sealed class MainForm : Form
    {
        private readonly AppConfig _config;
        private readonly VoicemeeterBridge _vmBridge;
        private KeyboardIsolator _isolator;
        private readonly bool _startMinimized;

        // Theme colors
        private static readonly Color BgDark = Color.FromArgb(30, 31, 34);
        private static readonly Color BgPanel = Color.FromArgb(43, 45, 49);
        private static readonly Color BgInput = Color.FromArgb(56, 58, 64);
        private static readonly Color FgText = Color.FromArgb(242, 243, 245);
        private static readonly Color FgMuted = Color.FromArgb(165, 170, 178);
        private static readonly Color AccentBlue = Color.FromArgb(88, 101, 242);
        private static readonly Color AccentGreen = Color.FromArgb(35, 165, 90);
        private static readonly Color AccentRed = Color.FromArgb(218, 55, 60);
        private static readonly Color AccentAmber = Color.FromArgb(230, 155, 40);

        // Header controls
        private Label _lblStatusBadge;
        private Button _btnToggleIsolation;
        private Label _lblVmStatus;
        private Button _btnReconnectVm;

        // Device controls
        private ComboBox _cmbKeyboards;
        private Button _btnDetectKeyboard;
        private Button _btnRefreshDevices;

        // Options & presets
        private Button _btnPresetVm80;
        private Button _btnPresetHotkey80;
        private Button _btnCaptureKey;
        private Button _btnImport;
        private Button _btnExport;
        private CheckBox _chkBlockUnmapped;
        private CheckBox _chkIgnoreRepeat;
        private CheckBox _chkRightMods;
        private CheckBox _chkMinimizeTray;
        private CheckBox _chkLogAllKeyboards;
        private ComboBox _cmbVmMode;

        // Grid & filter
        private TextBox _txtSearch;
        private DataGridView _grid;
        private List<KeyMappingEntry> _filteredMappings = new List<KeyMappingEntry>();

        // Selected key editor
        private Label _lblEditKey;
        private ComboBox _cmbEditAction;
        private NumericUpDown _numEditVmBtn;
        private ComboBox _cmbEditHotkey;
        private TextBox _txtEditLabel;
        private Button _btnSaveEntry;
        private Button _btnTestEntry;
        private Button _btnDeleteEntry;
        private KeyMappingEntry _editingEntry;

        // Log
        private TextBox _txtLog;

        // Tray
        private NotifyIcon _trayIcon;
        private ToolStripMenuItem _trayToggleItem;
        private bool _reallyExiting;
        private bool _suppressUiEvents;

        public MainForm(bool startMinimized)
        {
            _startMinimized = startMinimized;
            _config = AppConfig.Load();
            _vmBridge = new VoicemeeterBridge();

            InitializeUi();
            InitializeTray();
            ApplyConfigToUi();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);

            _isolator = new KeyboardIsolator(this, _config, _vmBridge);
            _isolator.KeyboardDetected += OnKeyboardDetected;
            _isolator.KeyCaptured += OnKeyCaptured;
            _isolator.LogMessage += AppendLog;
            _isolator.FailsafeTriggered += OnFailsafeTriggered;
            _isolator.DevicesChanged += RefreshKeyboardList;
            _isolator.Start();

            RefreshKeyboardList();
            ReconnectVoicemeeter(false);
            UpdateIsolationVisuals();
            AppendLog("KeyIsolator ready. Config: " + AppConfig.DefaultConfigPath);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_startMinimized)
            {
                Hide();
            }
        }

        private void InitializeUi()
        {
            Text = "KeyIsolator - 2nd Keyboard Soundboard & VoiceMeeter 80-Key MacroPad";
            Size = new Size(1060, 740);
            MinimumSize = new Size(920, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgDark;
            ForeColor = FgText;
            Font = new Font("Segoe UI", 9.5f);
            Icon = CreateStatusIcon(false);

            // 1. Top Header Panel
            var pnlHeader = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = BgPanel, Padding = new Padding(14, 10, 14, 10) };

            var lblTitle = new Label
            {
                Text = "KeyIsolator",
                Font = new Font("Segoe UI", 14f, FontStyle.Bold),
                ForeColor = FgText,
                AutoSize = true,
                Location = new Point(14, 8)
            };
            var lblSub = new Label
            {
                Text = "Isolate a 2nd USB keyboard -> 80-Key VoiceMeeter MacroPad or F13-F24 Soundboard Hotkeys",
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = FgMuted,
                AutoSize = true,
                Location = new Point(16, 36)
            };

            _btnToggleIsolation = CreateStyledButton("Start Isolation", AccentGreen, 150, 38);
            _btnToggleIsolation.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnToggleIsolation.Location = new Point(pnlHeader.Width - 166, 13);
            _btnToggleIsolation.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            _btnToggleIsolation.Click += (s, e) => ToggleIsolation();

            _lblStatusBadge = new Label
            {
                Text = "PAUSED",
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = FgMuted,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(96, 26),
                BackColor = BgInput,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(pnlHeader.Width - 272, 19)
            };

            pnlHeader.Controls.AddRange(new Control[] { lblTitle, lblSub, _lblStatusBadge, _btnToggleIsolation });

            // 2. Device & VoiceMeeter Bar
            var pnlDevice = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = BgDark, Padding = new Padding(12, 8, 12, 4) };
            var grpDevice = new Panel { Dock = DockStyle.Fill, BackColor = BgPanel };

            var lblKb = new Label { Text = "Isolated Keyboard:", ForeColor = FgMuted, AutoSize = true, Location = new Point(12, 12) };
            _cmbKeyboards = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = BgInput,
                ForeColor = FgText,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(132, 9),
                Width = 420
            };
            _cmbKeyboards.SelectedIndexChanged += OnKeyboardDropdownChanged;

            _btnDetectKeyboard = CreateStyledButton("Detect 2nd Keyboard...", AccentBlue, 170, 27);
            _btnDetectKeyboard.Location = new Point(562, 8);
            _btnDetectKeyboard.Click += OnDetectKeyboardClick;

            _btnRefreshDevices = CreateStyledButton("Refresh", BgInput, 76, 27);
            _btnRefreshDevices.Location = new Point(740, 8);
            _btnRefreshDevices.Click += (s, e) => RefreshKeyboardList();

            var lblVm = new Label { Text = "VoiceMeeter:", ForeColor = FgMuted, AutoSize = true, Location = new Point(12, 42) };
            _lblVmStatus = new Label { Text = "Checking...", ForeColor = FgText, AutoSize = true, Location = new Point(132, 42) };

            _btnReconnectVm = CreateStyledButton("Reconnect VM", BgInput, 110, 24);
            _btnReconnectVm.Location = new Point(562, 39);
            _btnReconnectVm.Click += (s, e) => ReconnectVoicemeeter(true);

            var lblFailsafe = new Label
            {
                Text = "Emergency Pause: Ctrl+Alt+Shift+Pause",
                ForeColor = FgMuted,
                Font = new Font("Segoe UI", 8.25f),
                AutoSize = true,
                Location = new Point(682, 43)
            };

            grpDevice.Controls.AddRange(new Control[] { lblKb, _cmbKeyboards, _btnDetectKeyboard, _btnRefreshDevices, lblVm, _lblVmStatus, _btnReconnectVm, lblFailsafe });
            pnlDevice.Controls.Add(grpDevice);

            // 3. Presets & Options Bar
            var pnlControls = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = BgDark, Padding = new Padding(12, 4, 12, 6) };
            var grpControls = new Panel { Dock = DockStyle.Fill, BackColor = BgPanel };

            _btnPresetVm80 = CreateStyledButton("80-Key VoiceMeeter (1-80)", AccentBlue, 190, 27);
            _btnPresetVm80.Location = new Point(10, 8);
            _btnPresetVm80.Click += (s, e) => ApplyPreset(true);

            _btnPresetHotkey80 = CreateStyledButton("80-Key Hotkeys (F13-F24)", AccentBlue, 185, 27);
            _btnPresetHotkey80.Location = new Point(208, 8);
            _btnPresetHotkey80.Click += (s, e) => ApplyPreset(false);

            _btnCaptureKey = CreateStyledButton("Capture Key...", AccentAmber, 118, 27);
            _btnCaptureKey.Location = new Point(401, 8);
            _btnCaptureKey.Click += OnCaptureKeyClick;

            _btnImport = CreateStyledButton("Import JSON", BgInput, 96, 27);
            _btnImport.Location = new Point(527, 8);
            _btnImport.Click += OnImportClick;

            _btnExport = CreateStyledButton("Export JSON", BgInput, 96, 27);
            _btnExport.Location = new Point(631, 8);
            _btnExport.Click += OnExportClick;

            _txtSearch = new TextBox
            {
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(738, 9),
                Width = 270,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _txtSearch.HandleCreated += (s, e) => NativeMethods.SendMessage(_txtSearch.Handle, 0x1501, new IntPtr(1), "Filter keys or labels...");
            _txtSearch.TextChanged += (s, e) => RefreshGrid();

            _chkBlockUnmapped = new CheckBox { Text = "Block unmapped", ForeColor = FgText, AutoSize = true, Location = new Point(12, 41) };
            _chkIgnoreRepeat = new CheckBox { Text = "Ignore repeat", ForeColor = FgText, AutoSize = true, Location = new Point(140, 41) };
            _chkRightMods = new CheckBox { Text = "Right Ctrl/Alt/Shift", ForeColor = FgText, AutoSize = true, Location = new Point(254, 41) };
            _chkMinimizeTray = new CheckBox { Text = "Tray minimize", ForeColor = FgText, AutoSize = true, Location = new Point(394, 41) };
            _chkLogAllKeyboards = new CheckBox { Text = "Monitor all KBs", ForeColor = AccentAmber, AutoSize = true, Location = new Point(504, 41) };
            _chkLogAllKeyboards.CheckedChanged += (s, e) =>
            {
                if (_isolator != null) _isolator.DebugLogAllKeyboards = _chkLogAllKeyboards.Checked;
            };

            var lblVmMode = new Label { Text = "VM Trigger:", ForeColor = FgMuted, AutoSize = true, Location = new Point(628, 42) };
            _cmbVmMode = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = BgInput,
                ForeColor = FgText,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(706, 39),
                Width = 185
            };
            _cmbVmMode.Items.AddRange(new object[] { "Push / Hold (Down=1, Up=0)", "Pulse Tap (80ms one-shot)", "Toggle (Flip ON / OFF)" });

            EventHandler optChanged = (s, e) => SaveOptionsFromUi();
            _chkBlockUnmapped.CheckedChanged += optChanged;
            _chkIgnoreRepeat.CheckedChanged += optChanged;
            _chkRightMods.CheckedChanged += optChanged;
            _chkMinimizeTray.CheckedChanged += optChanged;
            _cmbVmMode.SelectedIndexChanged += optChanged;

            grpControls.Controls.AddRange(new Control[]
            {
                _btnPresetVm80, _btnPresetHotkey80, _btnCaptureKey, _btnImport, _btnExport, _txtSearch,
                _chkBlockUnmapped, _chkIgnoreRepeat, _chkRightMods, _chkMinimizeTray, _chkLogAllKeyboards, lblVmMode, _cmbVmMode
            });
            pnlControls.Controls.Add(grpControls);

            // 4. Bottom Log Panel
            var pnlLog = new Panel { Dock = DockStyle.Bottom, Height = 128, BackColor = BgDark, Padding = new Padding(12, 4, 12, 10) };
            var pnlLogInner = new Panel { Dock = DockStyle.Fill, BackColor = BgPanel, Padding = new Padding(6) };
            var pnlLogHeader = new Panel { Dock = DockStyle.Top, Height = 24, BackColor = BgPanel };
            var lblLogTitle = new Label { Text = "Live Activity Log", ForeColor = FgMuted, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), AutoSize = true, Location = new Point(2, 3) };
            var btnClearLog = CreateStyledButton("Clear", BgInput, 56, 20);
            btnClearLog.Font = new Font("Segoe UI", 8f);
            btnClearLog.Dock = DockStyle.Right;
            btnClearLog.Click += (s, e) => _txtLog.Clear();
            pnlLogHeader.Controls.AddRange(new Control[] { lblLogTitle, btnClearLog });

            _txtLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(24, 25, 28),
                ForeColor = Color.FromArgb(190, 225, 195),
                Font = new Font("Consolas", 8.75f),
                BorderStyle = BorderStyle.None
            };
            pnlLogInner.Controls.Add(_txtLog);
            pnlLogInner.Controls.Add(pnlLogHeader);
            pnlLog.Controls.Add(pnlLogInner);

            // 5. Center Content (Mapping Grid + Right Editor Panel)
            var pnlCenter = new Panel { Dock = DockStyle.Fill, BackColor = BgDark, Padding = new Padding(12, 2, 12, 4) };

            // Right Editor Panel
            var pnlEditor = new Panel { Dock = DockStyle.Right, Width = 290, BackColor = BgPanel, Padding = new Padding(12) };
            var lblEdTitle = new Label { Text = "Edit Selected Key", Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), ForeColor = FgText, AutoSize = true, Location = new Point(12, 10) };
            _lblEditKey = new Label { Text = "Select a row to edit", Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), ForeColor = AccentAmber, AutoSize = true, Location = new Point(12, 38) };

            var lblAct = new Label { Text = "Action Type:", ForeColor = FgMuted, AutoSize = true, Location = new Point(12, 70) };
            _cmbEditAction = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = BgInput,
                ForeColor = FgText,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(12, 90),
                Width = 262
            };
            _cmbEditAction.Items.AddRange(new object[] { "VoiceMeeter MacroButton (1-80)", "Hotkey (F13-F24 + Modifiers)", "Block Only (Disable Key)" });
            _cmbEditAction.SelectedIndexChanged += (s, e) => UpdateEditorFieldStates();

            var lblVmBtn = new Label { Text = "VoiceMeeter Button # (1 to 80):", ForeColor = FgMuted, AutoSize = true, Location = new Point(12, 126) };
            _numEditVmBtn = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 80,
                Value = 1,
                BackColor = BgInput,
                ForeColor = FgText,
                Location = new Point(12, 146),
                Width = 110
            };

            var lblHk = new Label { Text = "Output Hotkey (96 F13-F24 combos):", ForeColor = FgMuted, AutoSize = true, Location = new Point(12, 180) };
            _cmbEditHotkey = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = BgInput,
                ForeColor = FgText,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(12, 200),
                Width = 262
            };
            foreach (var slot in KeyCatalog.AllHotkeySlots)
                _cmbEditHotkey.Items.Add(slot.DisplayName);

            var lblNote = new Label { Text = "Label / Sound Name:", ForeColor = FgMuted, AutoSize = true, Location = new Point(12, 236) };
            _txtEditLabel = new TextBox
            {
                BackColor = BgInput,
                ForeColor = FgText,
                BorderStyle = BorderStyle.FixedSingle,
                Location = new Point(12, 256),
                Width = 262
            };

            _btnSaveEntry = CreateStyledButton("Apply Changes", AccentGreen, 126, 32);
            _btnSaveEntry.Location = new Point(12, 298);
            _btnSaveEntry.Click += OnSaveEntryClick;

            _btnTestEntry = CreateStyledButton("Test Action", AccentBlue, 126, 32);
            _btnTestEntry.Location = new Point(148, 298);
            _btnTestEntry.Click += OnTestEntryClick;

            _btnDeleteEntry = CreateStyledButton("Remove Mapping", AccentRed, 262, 28);
            _btnDeleteEntry.Location = new Point(12, 340);
            _btnDeleteEntry.Click += OnDeleteEntryClick;

            var lblTip = new Label
            {
                Text = "Tip: VoiceMeeter MacroButtons has 80 slots (1-80).\nOpen MacroButtons alongside VoiceMeeter and assign sound clips or commands to each slot — no hotkeys needed!",
                ForeColor = FgMuted,
                Font = new Font("Segoe UI", 8.25f),
                Location = new Point(12, 380),
                Size = new Size(264, 72)
            };

            pnlEditor.Controls.AddRange(new Control[]
            {
                lblEdTitle, _lblEditKey, lblAct, _cmbEditAction, lblVmBtn, _numEditVmBtn,
                lblHk, _cmbEditHotkey, lblNote, _txtEditLabel, _btnSaveEntry, _btnTestEntry, _btnDeleteEntry, lblTip
            });

            // Spacer between grid and editor
            var spacer = new Panel { Dock = DockStyle.Right, Width = 8, BackColor = BgDark };

            // Grid
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = BgPanel,
                BorderStyle = BorderStyle.None,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                GridColor = Color.FromArgb(62, 65, 72),
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                EnableHeadersVisualStyles = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(35, 37, 42);
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = FgMuted;
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _grid.ColumnHeadersHeight = 30;
            _grid.DefaultCellStyle.BackColor = BgPanel;
            _grid.DefaultCellStyle.ForeColor = FgText;
            _grid.DefaultCellStyle.SelectionBackColor = AccentBlue;
            _grid.DefaultCellStyle.SelectionForeColor = Color.White;
            _grid.RowTemplate.Height = 25;

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColIdx", HeaderText = "#", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColKey", HeaderText = "Physical Key", FillWeight = 22 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColAction", HeaderText = "Mode", FillWeight = 22 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTarget", HeaderText = "Target", FillWeight = 28 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColLabel", HeaderText = "Label / Sound", FillWeight = 28 });
            _grid.SelectionChanged += OnGridSelectionChanged;

            pnlCenter.Controls.Add(_grid);
            pnlCenter.Controls.Add(spacer);
            pnlCenter.Controls.Add(pnlEditor);

            // Add docked panels in proper Z-order
            Controls.Add(pnlCenter);
            Controls.Add(pnlLog);
            Controls.Add(pnlControls);
            Controls.Add(pnlDevice);
            Controls.Add(pnlHeader);
        }

        private void InitializeTray()
        {
            var menu = new ContextMenuStrip();
            var showItem = new ToolStripMenuItem("Open KeyIsolator", null, (s, e) => RestoreFromTray());
            _trayToggleItem = new ToolStripMenuItem("Start Isolation", null, (s, e) => ToggleIsolation());
            var exitItem = new ToolStripMenuItem("Exit", null, (s, e) => ExitApplication());
            menu.Items.AddRange(new ToolStripItem[] { showItem, _trayToggleItem, new ToolStripSeparator(), exitItem });

            _trayIcon = new NotifyIcon
            {
                Icon = CreateStatusIcon(false),
                Text = "KeyIsolator (Paused)",
                ContextMenuStrip = menu,
                Visible = true
            };
            _trayIcon.DoubleClick += (s, e) => RestoreFromTray();
        }

        private void ApplyConfigToUi()
        {
            _suppressUiEvents = true;
            _chkBlockUnmapped.Checked = _config.BlockUnmappedKeys;
            _chkIgnoreRepeat.Checked = _config.IgnoreKeyAutoRepeat;
            _chkRightMods.Checked = _config.UseRightModifiersForHotkeys;
            _chkMinimizeTray.Checked = _config.MinimizeToTray;
            _cmbVmMode.SelectedIndex = Math.Max(0, Math.Min(2, (int)_config.VoicemeeterMode));
            _suppressUiEvents = false;
            RefreshGrid();
        }

        private void RefreshKeyboardList()
        {
            _suppressUiEvents = true;
            _cmbKeyboards.Items.Clear();

            var keyboards = NativeMethods.EnumerateKeyboards();
            int selectedIdx = -1;

            for (int i = 0; i < keyboards.Count; i++)
            {
                _cmbKeyboards.Items.Add(keyboards[i]);
                if (!string.IsNullOrEmpty(_config.IsolatedDevicePath) &&
                    string.Equals(keyboards[i].DevicePath, _config.IsolatedDevicePath, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIdx = i;
                }
            }

            // If saved keyboard is currently unplugged, still display it so config isn't lost
            if (selectedIdx < 0 && !string.IsNullOrEmpty(_config.IsolatedDevicePath))
            {
                var offline = new KeyboardDeviceInfo
                {
                    Handle = IntPtr.Zero,
                    DevicePath = _config.IsolatedDevicePath,
                    FriendlyName = (string.IsNullOrEmpty(_config.IsolatedDeviceName) ? "Saved Keyboard" : _config.IsolatedDeviceName) + " (Offline)"
                };
                _cmbKeyboards.Items.Add(offline);
                selectedIdx = _cmbKeyboards.Items.Count - 1;
            }

            if (selectedIdx >= 0)
                _cmbKeyboards.SelectedIndex = selectedIdx;

            _suppressUiEvents = false;
            if (_isolator != null) _isolator.ResolveIsolatedHandle();
            AppendLog("Detected " + keyboards.Count + " HID keyboard interface(s).");
        }

        private void OnKeyboardDropdownChanged(object sender, EventArgs e)
        {
            if (_suppressUiEvents) return;
            var selected = _cmbKeyboards.SelectedItem as KeyboardDeviceInfo;
            if (selected == null) return;

            _config.IsolatedDevicePath = selected.DevicePath;
            _config.IsolatedDeviceName = selected.FriendlyName;
            _config.Save();
            if (_isolator != null) _isolator.UpdateConfig(_config);
            AppendLog("Selected isolated keyboard: " + selected.FriendlyName);
        }

        private void OnDetectKeyboardClick(object sender, EventArgs e)
        {
            if (_isolator == null) return;
            if (_isolator.IsDetectingKeyboard)
            {
                _isolator.CancelDetectKeyboard();
                _btnDetectKeyboard.Text = "Detect 2nd Keyboard...";
                _btnDetectKeyboard.BackColor = AccentBlue;
                return;
            }

            var keyboards = NativeMethods.EnumerateKeyboards();
            if (keyboards.Count <= 1)
            {
                var dr = MessageBox.Show(
                    "Only 1 HID keyboard was detected right now.\n\nIf you isolate your ONLY keyboard, you won't be able to type normally until you press Ctrl+Alt+Shift+Pause or click Stop Isolation.\n\nContinue detecting anyway?",
                    "Only One Keyboard Detected",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (dr != DialogResult.Yes) return;
            }

            _btnDetectKeyboard.Text = "Press any key on 2nd KB...";
            _btnDetectKeyboard.BackColor = AccentAmber;
            _isolator.BeginDetectKeyboard();
        }

        private void OnKeyboardDetected(string devicePath, string friendlyName)
        {
            _btnDetectKeyboard.Text = "Detect 2nd Keyboard...";
            _btnDetectKeyboard.BackColor = AccentBlue;

            _config.IsolatedDevicePath = devicePath;
            _config.IsolatedDeviceName = friendlyName;
            _config.Save();

            RefreshKeyboardList();
            if (_isolator != null) _isolator.UpdateConfig(_config);
            AppendLog("Locked onto keyboard: " + friendlyName);
        }

        private void OnCaptureKeyClick(object sender, EventArgs e)
        {
            if (_isolator == null) return;
            if (string.IsNullOrEmpty(_config.IsolatedDevicePath))
            {
                MessageBox.Show("Detect or select your 2nd keyboard first.", "No Keyboard Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_isolator.IsCapturingKey)
            {
                _isolator.CancelCaptureKey();
                _btnCaptureKey.Text = "Capture Key...";
                _btnCaptureKey.BackColor = AccentAmber;
                return;
            }

            _btnCaptureKey.Text = "Press key on 2nd KB...";
            _btnCaptureKey.BackColor = AccentRed;
            _isolator.BeginCaptureKey();
        }

        private void OnKeyCaptured(string keyId, string keyName)
        {
            _btnCaptureKey.Text = "Capture Key...";
            _btnCaptureKey.BackColor = AccentAmber;

            var existing = _config.Mappings.FirstOrDefault(m => string.Equals(m.KeyId, keyId, StringComparison.OrdinalIgnoreCase));
            if (existing == null)
            {
                int nextBtn = Math.Min(80, _config.Mappings.Count + 1);
                string nextHk = KeyCatalog.AllHotkeySlots[Math.Min(KeyCatalog.AllHotkeySlots.Count - 1, _config.Mappings.Count)].DisplayName;
                existing = new KeyMappingEntry
                {
                    KeyId = keyId,
                    KeyName = keyName,
                    ActionType = ActionKind.VoicemeeterMacroButton,
                    VoicemeeterButton = nextBtn,
                    Hotkey = nextHk,
                    Label = "Sound " + nextBtn
                };
                _config.Mappings.Add(existing);
                _config.Save();
                if (_isolator != null) _isolator.RebuildLookup();
                AppendLog("Added new key mapping: " + keyName + " (" + keyId + ")");
            }
            else
            {
                AppendLog("Selected existing mapping for key: " + keyName);
            }

            _txtSearch.Text = string.Empty;
            RefreshGrid(existing.KeyId);
        }

        private void ToggleIsolation()
        {
            if (!_config.IsolationEnabled && string.IsNullOrEmpty(_config.IsolatedDevicePath))
            {
                MessageBox.Show("Select or detect a 2nd keyboard before starting isolation.", "No Keyboard Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _config.IsolationEnabled = !_config.IsolationEnabled;
            _config.Save();
            if (_isolator != null) _isolator.UpdateConfig(_config);
            UpdateIsolationVisuals();
            AppendLog(_config.IsolationEnabled
                ? "Isolation STARTED for: " + _config.IsolatedDeviceName
                : "Isolation PAUSED.");
        }

        private void OnFailsafeTriggered()
        {
            _config.Save();
            UpdateIsolationVisuals();
        }

        private void UpdateIsolationVisuals()
        {
            bool active = _config.IsolationEnabled;
            _btnToggleIsolation.Text = active ? "Stop Isolation" : "Start Isolation";
            _btnToggleIsolation.BackColor = active ? AccentRed : AccentGreen;
            _lblStatusBadge.Text = active ? "ACTIVE" : "PAUSED";
            _lblStatusBadge.BackColor = active ? AccentGreen : BgInput;
            _lblStatusBadge.ForeColor = active ? Color.White : FgMuted;

            Icon newIcon = CreateStatusIcon(active);
            Icon = newIcon;
            if (_trayIcon != null)
            {
                _trayIcon.Icon = newIcon;
                _trayIcon.Text = active ? "KeyIsolator (ACTIVE)" : "KeyIsolator (Paused)";
                _trayToggleItem.Text = active ? "Pause Isolation" : "Start Isolation";
            }
        }

        private void ReconnectVoicemeeter(bool log)
        {
            bool ok = _vmBridge.Connect();
            _lblVmStatus.Text = _vmBridge.StatusText;
            _lblVmStatus.ForeColor = ok ? Color.FromArgb(95, 220, 135) : AccentAmber;
            if (log) AppendLog("VoiceMeeter: " + _vmBridge.StatusText);
        }

        private void ApplyPreset(bool voicemeeterMode)
        {
            string desc = voicemeeterMode
                ? "Replace all current mappings with 80 keys -> VoiceMeeter MacroButtons #1 through #80?"
                : "Replace all current mappings with 80 keys -> F13-F24 + Modifier hotkeys (for Soundpad, Voicemod, OBS, etc.)?";

            if (MessageBox.Show(desc, "Apply 80-Key Preset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            _config.Mappings = voicemeeterMode
                ? KeyCatalog.BuildVoicemeeter80Preset()
                : KeyCatalog.BuildHotkey80Preset();
            _config.Save();
            if (_isolator != null) _isolator.RebuildLookup();
            RefreshGrid();
            AppendLog(voicemeeterMode
                ? "Loaded 80-key VoiceMeeter MacroButtons (1-80) preset."
                : "Loaded 80-key F13-F24 Hotkeys preset.");
        }

        private void SaveOptionsFromUi()
        {
            if (_suppressUiEvents) return;
            _config.BlockUnmappedKeys = _chkBlockUnmapped.Checked;
            _config.IgnoreKeyAutoRepeat = _chkIgnoreRepeat.Checked;
            _config.UseRightModifiersForHotkeys = _chkRightMods.Checked;
            _config.MinimizeToTray = _chkMinimizeTray.Checked;
            _config.VoicemeeterMode = (VoicemeeterTriggerMode)Math.Max(0, _cmbVmMode.SelectedIndex);
            _config.Save();
            if (_isolator != null) _isolator.UpdateConfig(_config);
        }

        private void RefreshGrid(string selectKeyId = null)
        {
            string query = (_txtSearch.Text ?? string.Empty).Trim();
            _filteredMappings = _config.Mappings.Where(m =>
                string.IsNullOrEmpty(query) ||
                (m.KeyName != null && m.KeyName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                (m.Label != null && m.Label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                m.TargetSummary.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
            ).ToList();

            _grid.Rows.Clear();
            int rowToSelect = -1;

            for (int i = 0; i < _filteredMappings.Count; i++)
            {
                var m = _filteredMappings[i];
                string modeLabel = m.ActionType == ActionKind.VoicemeeterMacroButton
                    ? "VoiceMeeter"
                    : (m.ActionType == ActionKind.Hotkey ? "Hotkey" : "Block Only");

                int idx = _grid.Rows.Add(i + 1, m.KeyName, modeLabel, m.TargetSummary, m.Label);
                if (!string.IsNullOrEmpty(selectKeyId) &&
                    string.Equals(m.KeyId, selectKeyId, StringComparison.OrdinalIgnoreCase))
                {
                    rowToSelect = idx;
                }
            }

            if (rowToSelect >= 0 && rowToSelect < _grid.Rows.Count)
            {
                _grid.ClearSelection();
                _grid.Rows[rowToSelect].Selected = true;
                _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, rowToSelect - 3);
            }
            else if (_grid.Rows.Count > 0)
            {
                _grid.Rows[0].Selected = true;
            }
            else
            {
                LoadEntryIntoEditor(null);
            }
        }

        private void OnGridSelectionChanged(object sender, EventArgs e)
        {
            if (_grid.SelectedRows.Count == 0)
            {
                LoadEntryIntoEditor(null);
                return;
            }
            int idx = _grid.SelectedRows[0].Index;
            if (idx >= 0 && idx < _filteredMappings.Count)
                LoadEntryIntoEditor(_filteredMappings[idx]);
        }

        private void LoadEntryIntoEditor(KeyMappingEntry entry)
        {
            _editingEntry = entry;
            bool hasEntry = entry != null;
            _cmbEditAction.Enabled = hasEntry;
            _numEditVmBtn.Enabled = hasEntry;
            _cmbEditHotkey.Enabled = hasEntry;
            _txtEditLabel.Enabled = hasEntry;
            _btnSaveEntry.Enabled = hasEntry;
            _btnTestEntry.Enabled = hasEntry;
            _btnDeleteEntry.Enabled = hasEntry;

            if (!hasEntry)
            {
                _lblEditKey.Text = "No key selected";
                return;
            }

            _lblEditKey.Text = string.Format("Key: {0}  ({1})", entry.KeyName, entry.KeyId);
            _cmbEditAction.SelectedIndex = (int)entry.ActionType;
            _numEditVmBtn.Value = Math.Max(1, Math.Min(80, entry.VoicemeeterButton > 0 ? entry.VoicemeeterButton : 1));

            int hkIdx = _cmbEditHotkey.FindStringExact(entry.Hotkey ?? "F13");
            _cmbEditHotkey.SelectedIndex = hkIdx >= 0 ? hkIdx : 0;
            _txtEditLabel.Text = entry.Label ?? string.Empty;
            UpdateEditorFieldStates();
        }

        private void UpdateEditorFieldStates()
        {
            if (_editingEntry == null) return;
            var kind = (ActionKind)Math.Max(0, _cmbEditAction.SelectedIndex);
            _numEditVmBtn.Enabled = kind == ActionKind.VoicemeeterMacroButton;
            _cmbEditHotkey.Enabled = kind == ActionKind.Hotkey;
        }

        private void OnSaveEntryClick(object sender, EventArgs e)
        {
            if (_editingEntry == null) return;
            _editingEntry.ActionType = (ActionKind)Math.Max(0, _cmbEditAction.SelectedIndex);
            _editingEntry.VoicemeeterButton = (int)_numEditVmBtn.Value;
            _editingEntry.Hotkey = _cmbEditHotkey.SelectedItem as string ?? "F13";
            _editingEntry.Label = _txtEditLabel.Text.Trim();

            _config.Save();
            if (_isolator != null) _isolator.RebuildLookup();
            string keepId = _editingEntry.KeyId;
            RefreshGrid(keepId);
            AppendLog("Updated " + _editingEntry.KeyName + " -> " + _editingEntry.TargetSummary);
        }

        private void OnTestEntryClick(object sender, EventArgs e)
        {
            if (_editingEntry == null || _isolator == null) return;
            // Apply any unsaved edits in-place before testing
            OnSaveEntryClick(sender, e);
            _isolator.ExecuteMappingTest(_editingEntry);
        }

        private void OnDeleteEntryClick(object sender, EventArgs e)
        {
            if (_editingEntry == null) return;
            string name = _editingEntry.KeyName;
            _config.Mappings.Remove(_editingEntry);
            _config.Save();
            if (_isolator != null) _isolator.RebuildLookup();
            RefreshGrid();
            AppendLog("Removed mapping for: " + name);
        }

        private void OnExportClick(object sender, EventArgs e)
        {
            using (var dlg = new SaveFileDialog
            {
                Title = "Export KeyIsolator Profile",
                Filter = "JSON Profile (*.json)|*.json",
                FileName = "keyisolator-profile.json"
            })
            {
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    _config.Save(dlg.FileName);
                    AppendLog("Exported profile to: " + dlg.FileName);
                }
            }
        }

        private void OnImportClick(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Import KeyIsolator Profile",
                Filter = "JSON Profile (*.json)|*.json"
            })
            {
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    var loaded = AppConfig.Load(dlg.FileName);
                    if (loaded.Mappings != null && loaded.Mappings.Count > 0)
                    {
                        _config.Mappings = loaded.Mappings;
                        _config.BlockUnmappedKeys = loaded.BlockUnmappedKeys;
                        _config.IgnoreKeyAutoRepeat = loaded.IgnoreKeyAutoRepeat;
                        _config.UseRightModifiersForHotkeys = loaded.UseRightModifiersForHotkeys;
                        _config.VoicemeeterMode = loaded.VoicemeeterMode;
                        _config.Save();
                        ApplyConfigToUi();
                        if (_isolator != null) _isolator.UpdateConfig(_config);
                        AppendLog("Imported " + _config.Mappings.Count + " mappings from: " + Path.GetFileName(dlg.FileName));
                    }
                }
            }
        }

        private void AppendLog(string message)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendLog), message);
                return;
            }
            string line = string.Format("[{0:HH:mm:ss}] {1}{2}", DateTime.Now, message, Environment.NewLine);
            if (_txtLog.TextLength > 24000)
                _txtLog.Text = _txtLog.Text.Substring(_txtLog.TextLength - 12000);
            _txtLog.AppendText(line);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_reallyExiting && _config.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (_trayIcon != null)
                {
                    _trayIcon.ShowBalloonTip(1500, "KeyIsolator", "Running in the system tray. Double-click to reopen.", ToolTipIcon.Info);
                }
                return;
            }

            if (_isolator != null) { _isolator.Dispose(); _isolator = null; }
            if (_vmBridge != null) { _vmBridge.Dispose(); }
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); _trayIcon = null; }
            base.OnFormClosing(e);
        }

        private void RestoreFromTray()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void ExitApplication()
        {
            _reallyExiting = true;
            Close();
        }

        private static Button CreateStyledButton(string text, Color bg, int width, int height)
        {
            var btn = new Button
            {
                Text = text,
                BackColor = bg,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Size = new Size(width, height),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private static Icon CreateStatusIcon(bool active)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Color body = active ? AccentGreen : AccentBlue;
                using (var br = new SolidBrush(body))
                    g.FillEllipse(br, 2, 2, 28, 28);

                using (var pen = new Pen(Color.White, 2.2f))
                {
                    g.DrawRectangle(pen, 8, 11, 16, 10);
                    g.DrawLine(pen, 11, 14, 13, 14);
                    g.DrawLine(pen, 15, 14, 17, 14);
                    g.DrawLine(pen, 19, 14, 21, 14);
                    g.DrawLine(pen, 12, 18, 20, 18);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }
    }
}
