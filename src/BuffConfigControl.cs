using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace VoK.BuffBot;

public sealed class BuffConfigControl : UserControl
{
    private readonly Dh4BuffEngine _engine;
    private readonly Action<bool> _setOverlayDemoMode;
    private readonly Action<bool> _setOverlayEditMode;
    private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;

    private bool _suppressUiEvents;
    private Settings _currentSettings;
    private BuffHudSnapshot _currentSnapshot;

    private readonly Panel _headerPanel;
    private readonly CheckBox _chkEnabled;
    private readonly Button _btnCastNext;
    private readonly Button _btnArmPrep;
    private readonly Button _btnSnooze;
    private readonly ComboBox _cmbTheme;
    private readonly Label _lblStatus;

    private readonly TabControl _tabs;

    // Tab 1: Buffs
    private readonly ListView _lvBuffs;
    private readonly ListViewGroup _grpCore;
    private readonly ListViewGroup _grpOptional;
    private readonly ListViewGroup _grpPreFight;
    private readonly TextBox _txtBuffName;
    private readonly ComboBox _cmbBuffCategory;
    private readonly NumericUpDown _numHotbar;
    private readonly NumericUpDown _numSlot;
    private readonly NumericUpDown _numEarlyRefresh;
    private readonly NumericUpDown _numCooldownOverride;
    private readonly CheckBox _chkBuffEnabled;
    private readonly Button _btnAddOrUpdateBuff;
    private readonly Button _btnRemoveBuff;

    private readonly ListBox _lbActiveImporter;
    private readonly CheckBox _chkHideGuildBuffs;
    private readonly Button _btnRefreshActive;
    private readonly Button _btnImportActive;
    private ActiveBuffObservation[] _importerCandidates = Array.Empty<ActiveBuffObservation>();

    // Tab 2: Hotkeys & Rules
    private readonly TextBox _txtHkUnified;
    private readonly TextBox _txtHkEssential;
    private readonly TextBox _txtHkOptional;
    private readonly TextBox _txtHkPreFight;
    private readonly TextBox _txtHkSnooze;
    private readonly TextBox _txtHkToggle;
    private readonly Button _btnApplyHotkeys;
    private readonly CheckBox _chkSuppressTown;
    private readonly CheckBox _chkSuppressDead;
    private readonly CheckBox _chkAutoLearn;
    private readonly CheckBox _chkUnifiedOpt;
    private readonly CheckBox _chkUnifiedPrep;
    private readonly NumericUpDown _numGlobalEarly;
    private readonly NumericUpDown _numLongEarly;
    private readonly NumericUpDown _numPendingGrace;
    private readonly NumericUpDown _numPreFightWindow;
    private readonly NumericUpDown _numSnoozeSeconds;

    // Tab 3: Micro-HUD
    private readonly CheckBox _chkHudEnabled;
    private readonly CheckBox _chkAutoHide;
    private readonly CheckBox _chkShowOptionalHud;
    private readonly CheckBox _chkExcludeCapture;
    private readonly ComboBox _cmbHudStyle;
    private readonly NumericUpDown _numHudOpacity;
    private readonly NumericUpDown _numFontSize;
    private readonly CheckBox _chkPreviewHud;
    private readonly CheckBox _chkEditPosition;

    // Footer command bar
    private readonly Panel _footerPanel;
    private readonly TextBox _txtCommand;
    private readonly Button _btnRunCommand;
    private readonly Label _lblCommandOutput;

    public BuffConfigControl(
        Dh4BuffEngine engine,
        Action<bool> setOverlayDemoMode,
        Action<bool> setOverlayEditMode)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _setOverlayDemoMode = setOverlayDemoMode ?? throw new ArgumentNullException(nameof(setOverlayDemoMode));
        _setOverlayEditMode = setOverlayEditMode ?? throw new ArgumentNullException(nameof(setOverlayEditMode));

        _currentSettings = _engine.GetSettingsSnapshot();
        _currentSnapshot = _engine.GetLastSnapshot();

        Dock = DockStyle.Fill;
        Font = new Font("Segoe UI", 9f, FontStyle.Regular);
        MinimumSize = new Size(560, 440);

        // Header bar
        _headerPanel = new Panel { Dock = DockStyle.Top, Height = 56, Padding = new Padding(10, 8, 10, 6) };
        _chkEnabled = new CheckBox { Text = "Enabled", AutoSize = true, Location = new Point(10, 8) };
        _btnCastNext = new Button { Text = "Cast Next", Size = new Size(82, 24), Location = new Point(88, 5), FlatStyle = FlatStyle.Flat };
        _btnArmPrep = new Button { Text = "Arm Prep", Size = new Size(78, 24), Location = new Point(176, 5), FlatStyle = FlatStyle.Flat };
        _btnSnooze = new Button { Text = "Snooze #1", Size = new Size(80, 24), Location = new Point(260, 5), FlatStyle = FlatStyle.Flat };
        _cmbTheme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 175, Location = new Point(348, 6) };
        foreach (var palette in UiThemePalette.All)
            _cmbTheme.Items.Add(palette.DisplayName);
        _lblStatus = new Label { AutoSize = false, Location = new Point(10, 34), Size = new Size(520, 18), Text = _currentSnapshot.StatusLine };

        _headerPanel.Controls.AddRange([_chkEnabled, _btnCastNext, _btnArmPrep, _btnSnooze, _cmbTheme, _lblStatus]);

        // Footer quick-command bar
        _footerPanel = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(10, 6, 10, 6) };
        _txtCommand = new TextBox { Location = new Point(10, 6), Width = 420, PlaceholderText = "/bb status | cast | prep | snooze | hud | theme ..." };
        _btnRunCommand = new Button { Text = "Run", Size = new Size(70, 23), Location = new Point(436, 5), FlatStyle = FlatStyle.Flat };
        _lblCommandOutput = new Label { AutoSize = false, Location = new Point(10, 31), Size = new Size(520, 18), Text = "Ready." };
        _footerPanel.Controls.AddRange([_txtCommand, _btnRunCommand, _lblCommandOutput]);

        // Tabs
        _tabs = new TabControl { Dock = DockStyle.Fill };

        // --- Tab 1: Buffs ---
        var tabBuffs = new TabPage("Watched Buffs");
        var splitBuffs = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 175 };

        _lvBuffs = new ListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            ShowGroups = true,
            MultiSelect = false
        };
        _lvBuffs.Columns.Add("Buff", 170);
        _lvBuffs.Columns.Add("Cast Source", 105);
        _lvBuffs.Columns.Add("State", 95);
        _lvBuffs.Columns.Add("DIDs", 110);

        _grpCore = new ListViewGroup(BuffCategory.Essential.DisplayName());
        _grpOptional = new ListViewGroup(BuffCategory.Optional.DisplayName());
        _grpPreFight = new ListViewGroup(BuffCategory.PreFight.DisplayName());
        _lvBuffs.Groups.AddRange([_grpCore, _grpOptional, _grpPreFight]);
        splitBuffs.Panel1.Controls.Add(_lvBuffs);

        var bottomBuffs = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterDistance = 300 };

        // Left: Buff Editor
        var pnlEditor = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
        int y = 6;
        pnlEditor.Controls.Add(new Label { Text = "Name:", Location = new Point(6, y + 3), AutoSize = true });
        _txtBuffName = new TextBox { Location = new Point(78, y), Width = 200 };
        y += 26;
        pnlEditor.Controls.Add(new Label { Text = "Group:", Location = new Point(6, y + 3), AutoSize = true });
        _cmbBuffCategory = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(78, y), Width = 200 };
        _cmbBuffCategory.Items.Add(BuffCategory.Essential.DisplayName());
        _cmbBuffCategory.Items.Add(BuffCategory.Optional.DisplayName());
        _cmbBuffCategory.Items.Add(BuffCategory.PreFight.DisplayName());
        _cmbBuffCategory.SelectedIndex = 0;
        y += 26;
        pnlEditor.Controls.Add(new Label { Text = "Hotbar:", Location = new Point(6, y + 3), AutoSize = true });
        _numHotbar = new NumericUpDown { Location = new Point(78, y), Width = 58, Minimum = 0, Maximum = 20, Value = 1 };
        pnlEditor.Controls.Add(new Label { Text = "Slot:", Location = new Point(146, y + 3), AutoSize = true });
        _numSlot = new NumericUpDown { Location = new Point(186, y), Width = 58, Minimum = 1, Maximum = 10, Value = 1 };
        y += 26;
        pnlEditor.Controls.Add(new Label { Text = "Early (s):", Location = new Point(6, y + 3), AutoSize = true });
        _numEarlyRefresh = new NumericUpDown { Location = new Point(78, y), Width = 58, Minimum = 0, Maximum = 600, DecimalPlaces = 1 };
        pnlEditor.Controls.Add(new Label { Text = "CD (s):", Location = new Point(142, y + 3), AutoSize = true });
        _numCooldownOverride = new NumericUpDown { Location = new Point(186, y), Width = 62, Minimum = 0, Maximum = 3600, DecimalPlaces = 1 };
        y += 26;
        _chkBuffEnabled = new CheckBox { Text = "Enabled", Checked = true, AutoSize = true, Location = new Point(6, y + 2) };
        _btnAddOrUpdateBuff = new Button { Text = "Save Buff", Size = new Size(88, 24), Location = new Point(92, y), FlatStyle = FlatStyle.Flat };
        _btnRemoveBuff = new Button { Text = "Remove", Size = new Size(76, 24), Location = new Point(186, y), FlatStyle = FlatStyle.Flat };
        pnlEditor.Controls.AddRange([_txtBuffName, _cmbBuffCategory, _numHotbar, _numSlot, _numEarlyRefresh, _numCooldownOverride, _chkBuffEnabled, _btnAddOrUpdateBuff, _btnRemoveBuff]);
        bottomBuffs.Panel1.Controls.Add(pnlEditor);

        // Right: Active Buffs Quick Importer
        var pnlImporter = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
        var lblImporter = new Label { Text = "Active Buffs Quick Importer", Dock = DockStyle.Top, Height = 18 };
        _chkHideGuildBuffs = new CheckBox { Text = "Hide Guild / Airship Buffs", Dock = DockStyle.Top, Height = 22 };
        _lbActiveImporter = new ListBox { Dock = DockStyle.Fill };
        var pnlImportBtns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 30, FlowDirection = FlowDirection.LeftToRight };
        _btnRefreshActive = new Button { Text = "Refresh", Size = new Size(72, 24), FlatStyle = FlatStyle.Flat };
        _btnImportActive = new Button { Text = "Import Selected", Size = new Size(112, 24), FlatStyle = FlatStyle.Flat };
        pnlImportBtns.Controls.AddRange([_btnRefreshActive, _btnImportActive]);
        pnlImporter.Controls.Add(_lbActiveImporter);
        pnlImporter.Controls.Add(_chkHideGuildBuffs);
        pnlImporter.Controls.Add(lblImporter);
        pnlImporter.Controls.Add(pnlImportBtns);
        bottomBuffs.Panel2.Controls.Add(pnlImporter);

        splitBuffs.Panel2.Controls.Add(bottomBuffs);
        tabBuffs.Controls.Add(splitBuffs);

        // --- Tab 2: Hotkeys & Rules ---
        var tabRules = new TabPage("Hotkeys & Rules") { AutoScroll = true };
        var pnlRules = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), AutoScroll = true };
        int ry = 8;
        _txtHkUnified = AddLabeledTextBox(pnlRules, "Unified Cast:", 10, ref ry);
        _txtHkEssential = AddLabeledTextBox(pnlRules, "Core Cast:", 10, ref ry);
        _txtHkOptional = AddLabeledTextBox(pnlRules, "Secondary Cast:", 10, ref ry);
        _txtHkPreFight = AddLabeledTextBox(pnlRules, "Pre-Fight Cast:", 10, ref ry);
        _txtHkSnooze = AddLabeledTextBox(pnlRules, "Snooze #1:", 10, ref ry);
        _txtHkToggle = AddLabeledTextBox(pnlRules, "Toggle Plugin:", 10, ref ry);
        _btnApplyHotkeys = new Button { Text = "Apply Hotkeys", Location = new Point(120, ry), Size = new Size(120, 25), FlatStyle = FlatStyle.Flat };
        pnlRules.Controls.Add(_btnApplyHotkeys);

        int col2X = 285;
        int cy = 8;
        _chkSuppressTown = new CheckBox { Text = "Suppress in Town", AutoSize = true, Location = new Point(col2X, cy) }; cy += 24;
        _chkSuppressDead = new CheckBox { Text = "Suppress While Dead", AutoSize = true, Location = new Point(col2X, cy) }; cy += 24;
        _chkAutoLearn = new CheckBox { Text = "Auto-Learn Effect DIDs", AutoSize = true, Location = new Point(col2X, cy) }; cy += 24;
        _chkUnifiedOpt = new CheckBox { Text = "Unified includes Secondary", AutoSize = true, Location = new Point(col2X, cy) }; cy += 24;
        _chkUnifiedPrep = new CheckBox { Text = "Unified includes Armed Prep", AutoSize = true, Location = new Point(col2X, cy) }; cy += 28;
        _numGlobalEarly = AddLabeledNumeric(pnlRules, "Early Refresh (s):", col2X, ref cy, 0, 300, 1);
        _numLongEarly = AddLabeledNumeric(pnlRules, "Long Buff Early (s):", col2X, ref cy, 0, 600, 1);
        _numPendingGrace = AddLabeledNumeric(pnlRules, "Pending Grace (s):", col2X, ref cy, 0.3m, 10, 1);
        _numPreFightWindow = AddLabeledNumeric(pnlRules, "Pre-Fight Window (s):", col2X, ref cy, 5, 180, 0);
        _numSnoozeSeconds = AddLabeledNumeric(pnlRules, "Snooze Duration (s):", col2X, ref cy, 5, 600, 0);
        pnlRules.Controls.AddRange([_chkSuppressTown, _chkSuppressDead, _chkAutoLearn, _chkUnifiedOpt, _chkUnifiedPrep]);
        tabRules.Controls.Add(pnlRules);

        // --- Tab 3: Micro-HUD ---
        var tabHud = new TabPage("Micro-HUD");
        var pnlHud = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        int hy = 10;
        _chkHudEnabled = new CheckBox { Text = "Show Peripheral Micro-HUD", AutoSize = true, Location = new Point(12, hy) }; hy += 26;
        _chkAutoHide = new CheckBox { Text = "Auto-Hide When All Buffs Active", AutoSize = true, Location = new Point(12, hy) }; hy += 26;
        _chkShowOptionalHud = new CheckBox { Text = "Show Secondary Buffs on HUD", AutoSize = true, Location = new Point(12, hy) }; hy += 26;
        _chkExcludeCapture = new CheckBox { Text = "Exclude HUD from Screen Capture (WDA)", AutoSize = true, Location = new Point(12, hy) }; hy += 30;
        pnlHud.Controls.Add(new Label { Text = "HUD Style:", Location = new Point(12, hy + 3), AutoSize = true });
        _cmbHudStyle = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(120, hy), Width = 160 };
        _cmbHudStyle.Items.Add("Compact Pill");
        _cmbHudStyle.Items.Add("Chip Strip");
        hy += 30;
        _numHudOpacity = AddLabeledNumeric(pnlHud, "Opacity (20-255):", 12, ref hy, HudPresentation.MinOpacity, HudPresentation.MaxOpacity, 0);
        _numFontSize = AddLabeledNumeric(pnlHud, "Font Size (10-36):", 12, ref hy, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels, 0);
        hy += 8;
        _chkPreviewHud = new CheckBox { Text = "Preview Sample HUD", AutoSize = true, Location = new Point(12, hy) }; hy += 26;
        _chkEditPosition = new CheckBox { Text = "Drag-to-Move Mode (saves on MouseUp)", AutoSize = true, Location = new Point(12, hy) };
        pnlHud.Controls.AddRange([_chkHudEnabled, _chkAutoHide, _chkShowOptionalHud, _chkExcludeCapture, _cmbHudStyle, _chkPreviewHud, _chkEditPosition]);
        tabHud.Controls.Add(pnlHud);

        _tabs.TabPages.AddRange([tabBuffs, tabRules, tabHud]);

        Controls.Add(_tabs);
        Controls.Add(_headerPanel);
        Controls.Add(_footerPanel);

        WireEvents();
        BindSettingsToUi(_currentSettings);
        ApplyTheme(_currentSettings.Theme);
        RefreshActiveImporter();
    }

    public void ApplySnapshot(BuffHudSnapshot snapshot, Settings settings)
    {
        if (IsDisposed)
            return;

        if (IsHandleCreated && InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(() => ApplySnapshot(snapshot, settings)));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }

        if (!IsHandleCreated && Environment.CurrentManagedThreadId != _ownerThreadId)
            return;

        _currentSnapshot = snapshot;
        _currentSettings = settings;
        _lblStatus.Text = snapshot.StatusLine;
        RefreshBuffListView();
    }

    public void ApplySettings(Settings settings)
    {
        if (IsDisposed)
            return;

        if (IsHandleCreated && InvokeRequired)
        {
            try
            {
                BeginInvoke(new Action(() => ApplySettings(settings)));
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }

        if (!IsHandleCreated && Environment.CurrentManagedThreadId != _ownerThreadId)
            return;

        _currentSettings = settings;
        BindSettingsToUi(settings);
        ApplyTheme(settings.Theme);
        RefreshActiveImporter();
    }

    public void ShowStatusMessage(string message)
    {
        if (IsDisposed)
            return;

        if (IsHandleCreated && InvokeRequired)
        {
            try { BeginInvoke(new Action(() => ShowStatusMessage(message))); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            return;
        }

        if (!IsHandleCreated && Environment.CurrentManagedThreadId != _ownerThreadId)
            return;

        _lblCommandOutput.Text = message;
    }

    private void WireEvents()
    {
        _chkEnabled.CheckedChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            _engine.UpdateSettings(s => s.PluginEnabled = _chkEnabled.Checked);
        };

        _btnCastNext.Click += (_, _) => _lblCommandOutput.Text = _engine.TryCastNext().Message;
        _btnArmPrep.Click += (_, _) => _lblCommandOutput.Text = _engine.TogglePreFight();
        _btnSnooze.Click += (_, _) => _lblCommandOutput.Text = _engine.SnoozePrimary();

        _cmbTheme.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressUiEvents || _cmbTheme.SelectedIndex < 0) return;
            var theme = UiThemePalette.All[_cmbTheme.SelectedIndex].Theme;
            _engine.UpdateSettings(s => s.Theme = theme);
        };

        _lvBuffs.SelectedIndexChanged += (_, _) => LoadSelectedBuffIntoEditor();
        _btnAddOrUpdateBuff.Click += (_, _) => SaveBuffFromEditor();
        _btnRemoveBuff.Click += (_, _) => RemoveSelectedBuff();

        _chkHideGuildBuffs.CheckedChanged += (_, _) =>
        {
            if (_suppressUiEvents) return;
            _engine.UpdateSettings(s => s.HideGuildShipBuffsInPicker = _chkHideGuildBuffs.Checked);
            RefreshActiveImporter();
        };
        _btnRefreshActive.Click += (_, _) => RefreshActiveImporter();
        _btnImportActive.Click += (_, _) => ImportSelectedActiveBuff();

        _btnApplyHotkeys.Click += (_, _) => ApplyHotkeysFromInputs();

        _chkSuppressTown.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.SuppressInTown = _chkSuppressTown.Checked); };
        _chkSuppressDead.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.SuppressWhileDead = _chkSuppressDead.Checked); };
        _chkAutoLearn.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.AutoLearnEffectDids = _chkAutoLearn.Checked); };
        _chkUnifiedOpt.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.UnifiedHotkeyIncludesOptional = _chkUnifiedOpt.Checked); };
        _chkUnifiedPrep.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.UnifiedHotkeyIncludesPreFightWhenArmed = _chkUnifiedPrep.Checked); };

        _numGlobalEarly.ValueChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.EarlyRefreshSeconds = (double)_numGlobalEarly.Value); };
        _numLongEarly.ValueChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.LongBuffEarlyRefreshSeconds = (double)_numLongEarly.Value); };
        _numPendingGrace.ValueChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.PendingCastGraceSeconds = (double)_numPendingGrace.Value); };
        _numPreFightWindow.ValueChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.PreFightWindowSeconds = (double)_numPreFightWindow.Value); };
        _numSnoozeSeconds.ValueChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.SnoozeSeconds = (double)_numSnoozeSeconds.Value); };

        _chkHudEnabled.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.HudEnabled = _chkHudEnabled.Checked); };
        _chkAutoHide.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.AutoHideWhenAllActive = _chkAutoHide.Checked); };
        _chkShowOptionalHud.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.ShowOptionalOnHud = _chkShowOptionalHud.Checked); };
        _chkExcludeCapture.CheckedChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.ExcludeFromCapture = _chkExcludeCapture.Checked); };
        _cmbHudStyle.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressUiEvents || _cmbHudStyle.SelectedIndex < 0) return;
            _engine.UpdateSettings(s => s.HudStyle = (HudDisplayStyle)_cmbHudStyle.SelectedIndex);
        };
        _numHudOpacity.ValueChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.HudOpacity = (int)_numHudOpacity.Value); };
        _numFontSize.ValueChanged += (_, _) => { if (!_suppressUiEvents) _engine.UpdateSettings(s => s.FontSizePixels = (int)_numFontSize.Value); };
        _chkPreviewHud.CheckedChanged += (_, _) =>
        {
            _setOverlayDemoMode(_chkPreviewHud.Checked);
            _engine.PollOnce();
        };
        _chkEditPosition.CheckedChanged += (_, _) =>
        {
            _setOverlayEditMode(_chkEditPosition.Checked);
            _engine.PollOnce();
        };

        _btnRunCommand.Click += (_, _) => ExecuteCommandBar();
        _txtCommand.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ExecuteCommandBar();
            }
        };
    }

    private void ExecuteCommandBar()
    {
        string input = _txtCommand.Text;
        if (string.IsNullOrWhiteSpace(input))
            return;

        string response = _engine.ExecuteCommand(input);
        _lblCommandOutput.Text = response;
        _txtCommand.Clear();
    }

    private void BindSettingsToUi(Settings s)
    {
        _suppressUiEvents = true;
        try
        {
            _chkEnabled.Checked = s.PluginEnabled;
            int themeIdx = Array.FindIndex(UiThemePalette.All, p => p.Theme == s.Theme);
            _cmbTheme.SelectedIndex = themeIdx >= 0 ? themeIdx : 0;

            _chkHideGuildBuffs.Checked = s.HideGuildShipBuffsInPicker;

            _txtHkUnified.Text = s.CastNextUnifiedHotkey.Format();
            _txtHkEssential.Text = s.CastNextEssentialHotkey.Format();
            _txtHkOptional.Text = s.CastNextOptionalHotkey.Format();
            _txtHkPreFight.Text = s.CastNextPreFightHotkey.Format();
            _txtHkSnooze.Text = s.SnoozeCurrentHotkey.Format();
            _txtHkToggle.Text = s.TogglePluginHotkey.Format();

            _chkSuppressTown.Checked = s.SuppressInTown;
            _chkSuppressDead.Checked = s.SuppressWhileDead;
            _chkAutoLearn.Checked = s.AutoLearnEffectDids;
            _chkUnifiedOpt.Checked = s.UnifiedHotkeyIncludesOptional;
            _chkUnifiedPrep.Checked = s.UnifiedHotkeyIncludesPreFightWhenArmed;

            SetNumericSafe(_numGlobalEarly, s.EarlyRefreshSeconds);
            SetNumericSafe(_numLongEarly, s.LongBuffEarlyRefreshSeconds);
            SetNumericSafe(_numPendingGrace, s.PendingCastGraceSeconds);
            SetNumericSafe(_numPreFightWindow, s.PreFightWindowSeconds);
            SetNumericSafe(_numSnoozeSeconds, s.SnoozeSeconds);

            _chkHudEnabled.Checked = s.HudEnabled;
            _chkAutoHide.Checked = s.AutoHideWhenAllActive;
            _chkShowOptionalHud.Checked = s.ShowOptionalOnHud;
            _chkExcludeCapture.Checked = s.ExcludeFromCapture;
            _cmbHudStyle.SelectedIndex = Math.Clamp((int)s.HudStyle, 0, _cmbHudStyle.Items.Count - 1);
            SetNumericSafe(_numHudOpacity, s.HudOpacity);
            SetNumericSafe(_numFontSize, s.FontSizePixels);

            RefreshBuffListView();
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void RefreshBuffListView()
    {
        string? selectedId = _lvBuffs.SelectedItems.Count > 0
            ? _lvBuffs.SelectedItems[0].Tag as string
            : null;

        var statusById = new Dictionary<string, BuffRuntimeStatus>(StringComparer.OrdinalIgnoreCase);
        foreach (var st in _currentSnapshot.AllStatuses)
            statusById[st.Definition.Id] = st;

        _lvBuffs.BeginUpdate();
        try
        {
            _lvBuffs.Items.Clear();
            foreach (var def in _currentSettings.Buffs)
            {
                string stateText = statusById.TryGetValue(def.Id, out var st)
                    ? st.State.ToString()
                    : (def.Enabled ? "Idle" : "Disabled");
                string didsText = def.EffectDids is { Length: > 0 } dids
                    ? string.Join(",", dids.Select(d => $"0x{d:X}"))
                    : "-";

                var item = new ListViewItem(def.DisplayName)
                {
                    Tag = def.Id,
                    Group = def.Category switch
                    {
                        BuffCategory.Optional => _grpOptional,
                        BuffCategory.PreFight => _grpPreFight,
                        _ => _grpCore
                    }
                };
                item.SubItems.Add(def.FormatCastSource());
                item.SubItems.Add(stateText);
                item.SubItems.Add(didsText);
                _lvBuffs.Items.Add(item);

                if (selectedId is not null && string.Equals(selectedId, def.Id, StringComparison.OrdinalIgnoreCase))
                    item.Selected = true;
            }
        }
        finally
        {
            _lvBuffs.EndUpdate();
        }
    }

    private void LoadSelectedBuffIntoEditor()
    {
        if (_lvBuffs.SelectedItems.Count == 0)
            return;

        string? id = _lvBuffs.SelectedItems[0].Tag as string;
        if (string.IsNullOrEmpty(id))
            return;

        BuffDefinition? def = _currentSettings.Buffs.FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase));
        if (def is null)
            return;

        _txtBuffName.Text = def.DisplayName;
        _cmbBuffCategory.SelectedIndex = Math.Clamp((int)def.Category, 0, 2);
        SetNumericSafe(_numHotbar, def.Hotbar);
        SetNumericSafe(_numSlot, Math.Max(1, def.Slot));
        SetNumericSafe(_numEarlyRefresh, def.EarlyRefreshSeconds);
        SetNumericSafe(_numCooldownOverride, def.CooldownOverrideSeconds);
        _chkBuffEnabled.Checked = def.Enabled;
    }

    private void SaveBuffFromEditor()
    {
        string name = _txtBuffName.Text.Trim();
        if (string.IsNullOrEmpty(name))
        {
            _lblCommandOutput.Text = "Enter a buff display name first.";
            return;
        }

        var category = (BuffCategory)Math.Clamp(_cmbBuffCategory.SelectedIndex, 0, 2);
        int hotbar = (int)_numHotbar.Value;
        int slot = (int)_numSlot.Value;
        double early = (double)_numEarlyRefresh.Value;
        double cd = (double)_numCooldownOverride.Value;
        bool enabled = _chkBuffEnabled.Checked;

        string? selectedId = _lvBuffs.SelectedItems.Count > 0 ? _lvBuffs.SelectedItems[0].Tag as string : null;

        _engine.UpdateSettings(s =>
        {
            var list = s.Buffs.ToList();
            int idx = !string.IsNullOrEmpty(selectedId)
                ? list.FindIndex(b => string.Equals(b.Id, selectedId, StringComparison.OrdinalIgnoreCase))
                : -1;

            if (idx >= 0)
            {
                var existing = list[idx];
                list[idx] = (existing with
                {
                    DisplayName = name,
                    Category = category,
                    Hotbar = hotbar,
                    Slot = slot,
                    EarlyRefreshSeconds = early,
                    CooldownOverrideSeconds = cd,
                    Enabled = enabled
                }).Normalize();
            }
            else
            {
                list.Add(new BuffDefinition(
                    name,
                    name,
                    category,
                    hotbar,
                    slot,
                    0u,
                    null,
                    early,
                    cd,
                    enabled).Normalize());
            }

            s.Buffs = list.ToArray();
        });

        _lblCommandOutput.Text = $"Saved buff '{name}'.";
    }

    private void RemoveSelectedBuff()
    {
        if (_lvBuffs.SelectedItems.Count == 0)
            return;

        string? id = _lvBuffs.SelectedItems[0].Tag as string;
        if (string.IsNullOrEmpty(id))
            return;

        _engine.UpdateSettings(s =>
        {
            s.Buffs = s.Buffs.Where(b => !string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase)).ToArray();
        });
        _lblCommandOutput.Text = $"Removed buff '{id}'.";
    }

    private void RefreshActiveImporter()
    {
        var all = _engine.GetLastActiveEffects();
        bool hideGuild = _currentSettings.HideGuildShipBuffsInPicker;

        var filtered = new List<ActiveBuffObservation>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var eff in all)
        {
            if (eff.IsHarmful)
                continue;
            if (hideGuild && eff.IsGuildBuff)
                continue;
            if (string.IsNullOrWhiteSpace(eff.Name))
                continue;
            if (seenNames.Add(eff.Name))
                filtered.Add(eff);
        }

        _importerCandidates = filtered.ToArray();
        _lbActiveImporter.BeginUpdate();
        try
        {
            _lbActiveImporter.Items.Clear();
            foreach (var eff in _importerCandidates)
            {
                string dur = TabularMetrics.FormatRemainingCompact(eff.RemainingSeconds, eff.IsPermanent, eff.IsPaused);
                _lbActiveImporter.Items.Add(string.Create(CultureInfo.InvariantCulture, $"{eff.Name} [{dur}]"));
            }
        }
        finally
        {
            _lbActiveImporter.EndUpdate();
        }
    }

    private void ImportSelectedActiveBuff()
    {
        int idx = _lbActiveImporter.SelectedIndex;
        if (idx < 0 || idx >= _importerCandidates.Length)
            return;

        ActiveBuffObservation eff = _importerCandidates[idx];
        var category = (BuffCategory)Math.Clamp(_cmbBuffCategory.SelectedIndex, 0, 2);

        _engine.UpdateSettings(s =>
        {
            var list = s.Buffs.ToList();
            int[]? dids = eff.EffectDid > 0 ? [eff.EffectDid] : null;
            list.Add(new BuffDefinition(
                eff.Name,
                eff.Name,
                category,
                Hotbar: (int)_numHotbar.Value,
                Slot: (int)_numSlot.Value,
                ActionDid: eff.SpellDid,
                EffectDids: dids).Normalize());
            s.Buffs = list.ToArray();
        });

        _lblCommandOutput.Text = $"Imported '{eff.Name}' into {category.DisplayName()}.";
    }

    private void ApplyHotkeysFromInputs()
    {
        if (!HotkeyBinding.TryParse(_txtHkUnified.Text, out var hkUnified)
            || !HotkeyBinding.TryParse(_txtHkEssential.Text, out var hkEssential)
            || !HotkeyBinding.TryParse(_txtHkOptional.Text, out var hkOptional)
            || !HotkeyBinding.TryParse(_txtHkPreFight.Text, out var hkPreFight)
            || !HotkeyBinding.TryParse(_txtHkSnooze.Text, out var hkSnooze)
            || !HotkeyBinding.TryParse(_txtHkToggle.Text, out var hkToggle))
        {
            _lblCommandOutput.Text = "Invalid hotkey format (examples: Ctrl+Shift+B, Alt+F1, None).";
            return;
        }

        _engine.UpdateSettings(s =>
        {
            s.CastNextUnifiedHotkey = hkUnified;
            s.CastNextEssentialHotkey = hkEssential;
            s.CastNextOptionalHotkey = hkOptional;
            s.CastNextPreFightHotkey = hkPreFight;
            s.SnoozeCurrentHotkey = hkSnooze;
            s.TogglePluginHotkey = hkToggle;
        });

        _lblCommandOutput.Text = "Hotkeys updated.";
    }

    private void ApplyTheme(UiTheme theme)
    {
        UiThemePalette p = UiThemePalette.For(theme);
        Color bgBase = Color.FromArgb(p.SurfaceBaseArgb);
        Color bgContainer = Color.FromArgb(p.SurfaceContainerArgb);
        Color bgControl = Color.FromArgb(p.SurfaceControlArgb);
        Color fgPrimary = Color.FromArgb(p.TextPrimaryArgb);
        Color fgMuted = Color.FromArgb(p.TextMutedArgb);
        Color accent = Color.FromArgb(p.PrimaryArgb);

        BackColor = bgBase;
        ForeColor = fgPrimary;

        ApplyThemeRecursive(this, bgBase, bgContainer, bgControl, fgPrimary, fgMuted, accent);
        _lblStatus.ForeColor = accent;
        _lblCommandOutput.ForeColor = fgMuted;
    }

    private static void ApplyThemeRecursive(
        Control root,
        Color bgBase,
        Color bgContainer,
        Color bgControl,
        Color fgPrimary,
        Color fgMuted,
        Color accent)
    {
        foreach (Control c in root.Controls)
        {
            switch (c)
            {
                case Button btn:
                    btn.BackColor = bgControl;
                    btn.ForeColor = fgPrimary;
                    btn.FlatAppearance.BorderColor = accent;
                    break;
                case TextBox or ComboBox or NumericUpDown or ListBox:
                    c.BackColor = bgControl;
                    c.ForeColor = fgPrimary;
                    break;
                case ListView lv:
                    lv.BackColor = bgContainer;
                    lv.ForeColor = fgPrimary;
                    break;
                case TabPage:
                    c.BackColor = bgBase;
                    c.ForeColor = fgPrimary;
                    break;
                case Panel or SplitContainer or SplitterPanel:
                    c.BackColor = bgContainer;
                    c.ForeColor = fgPrimary;
                    break;
                default:
                    c.ForeColor = fgPrimary;
                    break;
            }

            if (c.HasChildren)
                ApplyThemeRecursive(c, bgBase, bgContainer, bgControl, fgPrimary, fgMuted, accent);
        }
    }

    private static TextBox AddLabeledTextBox(Control parent, string label, int x, ref int y)
    {
        parent.Controls.Add(new Label { Text = label, Location = new Point(x, y + 3), AutoSize = true });
        var tb = new TextBox { Location = new Point(x + 110, y), Width = 140 };
        parent.Controls.Add(tb);
        y += 28;
        return tb;
    }

    private static NumericUpDown AddLabeledNumeric(Control parent, string label, int x, ref int y, decimal min, decimal max, int decimals)
    {
        parent.Controls.Add(new Label { Text = label, Location = new Point(x, y + 3), AutoSize = true });
        var num = new NumericUpDown
        {
            Location = new Point(x + 135, y),
            Width = 74,
            Minimum = min,
            Maximum = max,
            DecimalPlaces = decimals
        };
        parent.Controls.Add(num);
        y += 26;
        return num;
    }

    private static void SetNumericSafe(NumericUpDown control, double value)
    {
        decimal dec = (decimal)Math.Clamp(value, (double)control.Minimum, (double)control.Maximum);
        control.Value = dec;
    }
}
