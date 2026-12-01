using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using ImGuiNET;

namespace VoK.BuffBot;

// 100% Lock-Free, Zero-I/O, Zero-unsafe Dear ImGui UI for Buff Bot (DH 5 Beta).
// Reads only Volatile snapshots from Dh5BuffEngine and enforces strict try/finally symmetry
// on every ImGui Begin/End, BeginChild/EndChild, PushID/PopID, PushStyleColor/PopStyleColor,
// PushItemWidth/PopItemWidth, PushFont/PopFont, and BeginTabBar/EndTabBar.
internal sealed class Dh5BuffBotUi : IDisposable
{
    private const double PreviewDurationSeconds = 6.0;
    private const double HudEditDurationSeconds = 5.0;

    private static readonly string[] HudStyleLabels =
    [
        "Compact Pill (Single Focus)",
        "Chip Strip (Multi-Buff Row)"
    ];

    private static readonly string[] ThemeLabels =
    [
        UiThemePalette.EberronGold.DisplayName,
        UiThemePalette.CannithArcane.DisplayName,
        UiThemePalette.FeywildTwilight.DisplayName
    ];

    private static readonly string[] CategoryShortLabels =
    [
        "Core",
        "Secondary",
        "Pre-Fight"
    ];

    private static readonly string[] AbilityCategoryLabels =
    [
        "All",
        "Hotbar",
        "Spells",
        "Enhancements/Destinies",
        "Feats"
    ];

    private readonly Dh5Plugin _plugin;
    private readonly Dh5BuffEngine _engine;

    private UiThemePalette _palette = UiThemePalette.EberronGold;

    // Micro-HUD edit / preview / drag state (zero disk I/O until mouse release)
    private double _previewUntil = double.NegativeInfinity;
    private double _hudEditUntil = double.NegativeInfinity;
    private bool _hudDragging;
    private Vector2 _hudDragStartMouse;
    private Vector2 _hudDragStartPos;
    private bool _hudDragPreviewActive;
    private double _hudPreviewX;
    private double _hudPreviewY;

    // Hotkey capture state
    private int _recordingHotkeyIndex = -1;
    private bool _lastHotkeyCaptureActive;
    private string _hotkeyFeedback = "";

    // Tab 2: Build Search & Virtualized Picker cache (lock-free, rebuilt only when ref or filter changes)
    private string _abilitySearchQuery = "";
    private int _abilityCategoryFilter;
    private bool _abilityBeneficialOnly = true;
    private Dh5BuffEngine.BuildAbilityEntry[]? _lastScannedAbilitiesRef;
    private string _lastFilterQuery = "";
    private int _lastFilterCategory = -1;
    private bool _lastFilterBeneficial = true;
    private Dh5BuffEngine.BuildAbilityEntry[] _cachedFilteredAbilities = Array.Empty<Dh5BuffEngine.BuildAbilityEntry>();

    // Quick manual add inputs
    private string _manualName = "";
    private int _manualHotbar = 1;
    private int _manualSlot = 1;
    private int _manualCategoryIndex;

    private string? _lastCharacterKey;
    private bool _disposed;

    public Dh5BuffBotUi(Dh5Plugin plugin, Dh5BuffEngine engine)
    {
        _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _lastCharacterKey = _engine.ActiveCharacterKey;
    }

    public void RenderFrame()
    {
        if (_disposed)
            return;

        double now = _engine.CurrentNow;
        Settings settings = _engine.ReadSettingsSnapshot();
        BuffHudSnapshot snapshot = _engine.GetHudSnapshot();

        string? currentCharKey = _engine.ActiveCharacterKey;
        if (!string.Equals(currentCharKey, _lastCharacterKey, StringComparison.Ordinal))
        {
            _lastCharacterKey = currentCharKey;
            _recordingHotkeyIndex = -1;
            _lastScannedAbilitiesRef = null;
            _hudDragging = false;
            _hudDragPreviewActive = false;
        }

        bool windowVisible = _plugin.WindowVisible;
        if (!windowVisible)
        {
            _recordingHotkeyIndex = -1;
        }

        SyncHotkeyCaptureActive(windowVisible && _recordingHotkeyIndex >= 0);
        _palette = UiThemePalette.For(settings.Theme);

        // 1. Always-on Peripheral Micro-HUD (never gated on WindowVisible)
        RenderMicroHud(snapshot, settings, now);

        // 2. 4-Tab Config & Picker Window (strictly gated on WindowVisible)
        if (windowVisible)
        {
            RenderConfigWindow(snapshot, settings, now);
            SyncHotkeyCaptureActive(_plugin.WindowVisible && _recordingHotkeyIndex >= 0);
        }
    }

    private void SyncHotkeyCaptureActive(bool active)
    {
        if (_lastHotkeyCaptureActive != active)
        {
            _lastHotkeyCaptureActive = active;
            _engine.HotkeyCaptureActive = active;
        }
    }

    // =========================================================================
    // Peripheral Micro-HUD (CompactPill & ChipStrip)
    // =========================================================================

    private void RenderMicroHud(BuffHudSnapshot snapshot, Settings settings, double now)
    {
        bool previewing = now < _previewUntil;
        bool editing = now < _hudEditUntil;

        if (!editing && _hudDragPreviewActive && !_hudDragging)
        {
            _engine.SaveHudPosition(_hudPreviewX, _hudPreviewY);
            _hudDragPreviewActive = false;
        }

        var font = ImGui.GetFont();
        float hudFontSize = Math.Clamp(settings.FontSizePixels, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels);
        float digitWidth = MeasureDigitWidth(font, hudFontSize);
        float punctWidth = MeasureTextSize(font, hudFontSize, ":").X;

        HudRenderFrame frame = HudPresentation.Compute(
            snapshot,
            settings,
            demo: previewing,
            editing: editing,
            digitWidthPx: digitWidth,
            punctuationWidthPx: punctWidth);

        if (!frame.Visible)
            return;

        var viewport = ImGui.GetMainViewport();
        Vector2 vpPos = viewport.Pos;
        Vector2 vpSize = viewport.Size;
        if (vpSize.X < 64f || vpSize.Y < 64f)
            return;

        double normX = _hudDragPreviewActive ? _hudPreviewX : settings.HudX;
        double normY = _hudDragPreviewActive ? _hudPreviewY : settings.HudY;

        if (frame.Style == HudDisplayStyle.ChipStrip && frame.Chips.Length > 0)
        {
            RenderChipStripHud(frame, snapshot, settings, font, hudFontSize, digitWidth, punctWidth, vpPos, vpSize, normX, normY, editing);
        }
        else
        {
            RenderCompactPillHud(frame, snapshot, settings, font, hudFontSize, digitWidth, punctWidth, vpPos, vpSize, normX, normY, editing);
        }
    }

    private void RenderCompactPillHud(
        HudRenderFrame frame,
        BuffHudSnapshot snapshot,
        Settings settings,
        ImFontPtr font,
        float fontSize,
        float digitWidth,
        float punctWidth,
        Vector2 vpPos,
        Vector2 vpSize,
        double normX,
        double normY,
        bool editing)
    {
        // Compact peripheral pill: ~28-30px height at default 14px font.
        float pillHeight = Math.Clamp(fontSize + 15f, 28f, 44f);
        float accentBarWidth = 3f;
        float padX = 9f;
        float gap = 8f;

        string title = string.IsNullOrWhiteSpace(frame.PrimaryTitle) ? "Buff Bot" : frame.PrimaryTitle;
        string timerText = frame.PrimaryTimerText ?? "";
        var timerSlot = TabularMetrics.LayoutCountdownSlot(timerText, digitWidth, punctWidth);
        string extraBadge = frame.ExtraQueueCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"+{frame.ExtraQueueCount}")
            : "";
        string prepLabel = snapshot.PreFightArmed
            ? string.Create(CultureInfo.InvariantCulture, $"Prep {snapshot.PreFightRemainingSeconds:0.0}s")
            : "Prep";

        float titleW = Math.Clamp(MeasureTextSize(font, fontSize, title).X, 42f, 210f);
        float extraW = extraBadge.Length > 0 ? MeasureTextSize(font, fontSize * 0.88f, extraBadge).X + 10f : 0f;
        float prepW = MeasureTextSize(font, fontSize * 0.85f, snapshot.PreFightArmed ? "Prep 999.9s" : "Prep").X + 12f;

        float pillWidth = accentBarWidth + padX + titleW + gap + (float)timerSlot.SlotWidthPx
            + (extraW > 0f ? gap + extraW : 0f)
            + gap + prepW + padX;
        pillWidth = Math.Clamp(pillWidth, 160f, Math.Min(520f, vpSize.X - 16f));

        var (winX, winY) = HudPresentation.ComputeWindowPosition(
            (int)Math.Round(vpPos.X),
            (int)Math.Round(vpPos.Y),
            (int)Math.Round(vpSize.X),
            (int)Math.Round(vpSize.Y),
            (int)Math.Round(pillWidth),
            (int)Math.Round(pillHeight),
            normX,
            normY);

        Vector2 topLeft = new(winX, winY);
        Vector2 size = new(pillWidth, pillHeight);

        ImGui.SetNextWindowPos(topLeft, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);

        ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration
            | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav
            | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoScrollWithMouse;

        bool opened = ImGui.Begin("##BuffBot_MicroHud_Pill", flags);
        try
        {
            if (!opened)
                return;

            var dl = ImGui.GetWindowDrawList();
            Vector2 p0 = ImGui.GetWindowPos();
            Vector2 p1 = p0 + size;
            float rounding = 6f;

            // Background glass pill
            dl.AddRectFilled(p0, p1, ArgbToImU32(frame.BackgroundColorArgb), rounding);

            // 3px left accent bar
            dl.AddRectFilled(
                new Vector2(p0.X, p0.Y + 2f),
                new Vector2(p0.X + accentBarWidth, p1.Y - 2f),
                ArgbToImU32(frame.AccentColorArgb),
                2f);

            // Border (soft 1.8s sine-wave pulse for 4.0s when Essential newly expires)
            float borderThickness = frame.ShouldPulseBorder ? 1.8f : (editing ? 1.6f : 1.0f);
            uint borderCol = editing
                ? ArgbToImU32(_palette.PrimaryArgb)
                : ArgbToImU32(frame.BorderColorArgb);
            dl.AddRect(p0, p1, borderCol, rounding, borderThickness, ImDrawFlags.None);

            float textY = p0.Y + Math.Max(2f, (pillHeight - fontSize) * 0.5f);
            float cursorX = p0.X + accentBarWidth + padX;

            // Primary buff name (clipped to titleW so long names never bleed over the countdown slot)
            dl.PushClipRect(new Vector2(cursorX, p0.Y), new Vector2(cursorX + titleW, p1.Y), true);
            try
            {
                dl.AddText(font, fontSize, new Vector2(cursorX, textY), ArgbToImU32(frame.PrimaryTextColorArgb), title);
            }
            finally
            {
                dl.PopClipRect();
            }
            cursorX += titleW + gap;

            // 0.000 px zero-jitter tabular countdown slot (right-aligned inside fixed slot)
            float timerX = cursorX + (float)timerSlot.RightAlignedOffsetPx;
            dl.AddText(font, fontSize, new Vector2(timerX, textY), ArgbToImU32(frame.AccentColorArgb), timerSlot.Text);
            cursorX += (float)timerSlot.SlotWidthPx;

            // +N queued badge
            if (extraW > 0f)
            {
                cursorX += gap;
                float badgeH = Math.Max(16f, pillHeight - 10f);
                float badgeY = p0.Y + (pillHeight - badgeH) * 0.5f;
                Vector2 b0 = new(cursorX, badgeY);
                Vector2 b1 = new(cursorX + extraW, badgeY + badgeH);
                dl.AddRectFilled(b0, b1, ArgbToImU32(WithAlpha(_palette.SurfaceControlArgb, Math.Min(240, frame.OpacityByte + 15))), 4f);
                dl.AddText(
                    font,
                    fontSize * 0.85f,
                    new Vector2(cursorX + 5f, p0.Y + (pillHeight - fontSize * 0.85f) * 0.5f),
                    ArgbToImU32(frame.MutedTextColorArgb),
                    extraBadge);
                cursorX += extraW;
            }

            // Tiny [Prep] button on the right
            cursorX += gap;
            float prepBtnH = Math.Max(18f, pillHeight - 8f);
            float prepBtnY = p0.Y + (pillHeight - prepBtnH) * 0.5f;
            Vector2 prepMin = new(cursorX, prepBtnY);
            Vector2 prepMax = new(cursorX + prepW, prepBtnY + prepBtnH);

            bool prepHovered = IsMouseInRect(prepMin, prepMax);
            uint prepBg = snapshot.PreFightArmed
                ? ArgbToImU32(WithAlpha(_palette.PreFightAccentArgb, prepHovered ? 235 : 195))
                : ArgbToImU32(WithAlpha(_palette.SurfaceControlArgb, prepHovered ? 235 : 185));
            uint prepTextCol = snapshot.PreFightArmed
                ? ArgbToImU32(_palette.SurfaceBaseArgb)
                : ArgbToImU32(_palette.TextPrimaryArgb);

            dl.AddRectFilled(prepMin, prepMax, prepBg, 4f);
            dl.AddText(
                font,
                fontSize * 0.82f,
                new Vector2(prepMin.X + 6f, p0.Y + (pillHeight - fontSize * 0.82f) * 0.5f),
                prepTextCol,
                prepLabel);

            // Interactive hitboxes & drag-to-move (saving ONLY on mouse release)
            HandleHudInteraction(
                p0,
                p1,
                prepMin,
                prepMax,
                vpPos,
                vpSize,
                size,
                editing,
                onMainLeftClick: () => _ = _engine.CastNextBuff(categoryFilter: null),
                onMainRightClick: () => _ = _engine.SnoozePrimaryBuff(),
                onPrepClick: () => _engine.TogglePreFight(),
                tooltipText: BuildPillTooltip(frame, snapshot, settings, editing));
        }
        finally
        {
            ImGui.End();
        }
    }

    private void RenderChipStripHud(
        HudRenderFrame frame,
        BuffHudSnapshot snapshot,
        Settings settings,
        ImFontPtr font,
        float fontSize,
        float digitWidth,
        float punctWidth,
        Vector2 vpPos,
        Vector2 vpSize,
        double normX,
        double normY,
        bool editing)
    {
        float chipHeight = Math.Clamp(fontSize + 15f, 28f, 42f);
        float chipGap = 6f;
        float accentW = 3f;
        float padX = 8f;
        float slotW = (float)TabularMetrics.FixedCountdownSlotWidthPx(digitWidth, punctWidth);

        string prepLabel = snapshot.PreFightArmed
            ? string.Create(CultureInfo.InvariantCulture, $"Prep {snapshot.PreFightRemainingSeconds:0.0}s")
            : "Prep";
        float prepW = MeasureTextSize(font, fontSize * 0.85f, snapshot.PreFightArmed ? "Prep 999.9s" : "Prep").X + 12f;

        var chipWidths = new float[frame.Chips.Length];
        float totalW = 0f;
        for (int i = 0; i < frame.Chips.Length; i++)
        {
            float nameW = Math.Clamp(MeasureTextSize(font, fontSize, frame.Chips[i].Label).X, 36f, 140f);
            chipWidths[i] = accentW + padX + nameW + 6f + slotW + padX;
            totalW += chipWidths[i] + chipGap;
        }
        totalW += prepW;
        totalW = Math.Clamp(totalW, 140f, Math.Min(920f, vpSize.X - 16f));

        var (winX, winY) = HudPresentation.ComputeWindowPosition(
            (int)Math.Round(vpPos.X),
            (int)Math.Round(vpPos.Y),
            (int)Math.Round(vpSize.X),
            (int)Math.Round(vpSize.Y),
            (int)Math.Round(totalW),
            (int)Math.Round(chipHeight),
            normX,
            normY);

        Vector2 topLeft = new(winX, winY);
        Vector2 size = new(totalW, chipHeight);

        ImGui.SetNextWindowPos(topLeft, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);

        ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration
            | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing
            | ImGuiWindowFlags.NoNav
            | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoScrollWithMouse;

        bool opened = ImGui.Begin("##BuffBot_MicroHud_Strip", flags);
        try
        {
            if (!opened)
                return;

            var dl = ImGui.GetWindowDrawList();
            Vector2 p0 = ImGui.GetWindowPos();
            Vector2 p1 = p0 + size;
            float x = p0.X;
            float textY = p0.Y + Math.Max(2f, (chipHeight - fontSize) * 0.5f);

            string? clickedLeftBuffId = null;
            string? clickedRightBuffId = null;

            for (int i = 0; i < frame.Chips.Length; i++)
            {
                var chip = frame.Chips[i];
                float w = chipWidths[i];
                if (x + w > p1.X - prepW - chipGap)
                    break;

                Vector2 c0 = new(x, p0.Y);
                Vector2 c1 = new(x + w, p0.Y + chipHeight);
                dl.AddRectFilled(c0, c1, ArgbToImU32(frame.BackgroundColorArgb), 5f);
                dl.AddRectFilled(new Vector2(c0.X, c0.Y + 2f), new Vector2(c0.X + accentW, c1.Y - 2f), ArgbToImU32(chip.AccentColorArgb), 2f);

                uint cBorder = (chip.IsPrimary && frame.ShouldPulseBorder)
                    ? ArgbToImU32(frame.BorderColorArgb)
                    : ArgbToImU32(WithAlpha(_palette.OutlineArgb, Math.Min(255, frame.OpacityByte + 15)));
                dl.AddRect(c0, c1, editing ? ArgbToImU32(_palette.PrimaryArgb) : cBorder, 5f, chip.IsPrimary && frame.ShouldPulseBorder ? 1.8f : 1.0f, ImDrawFlags.None);

                float nameX = c0.X + accentW + padX;
                float nameW = Math.Max(0f, w - (accentW + padX + 6f + slotW + padX));
                dl.PushClipRect(new Vector2(nameX, c0.Y), new Vector2(nameX + nameW, c1.Y), true);
                try
                {
                    dl.AddText(font, fontSize, new Vector2(nameX, textY), ArgbToImU32(frame.PrimaryTextColorArgb), chip.Label);
                }
                finally
                {
                    dl.PopClipRect();
                }

                var slot = TabularMetrics.LayoutCountdownSlot(chip.TimerText, digitWidth, punctWidth);
                dl.AddText(font, fontSize, new Vector2(nameX + nameW + 6f + (float)slot.RightAlignedOffsetPx, textY), ArgbToImU32(chip.AccentColorArgb), slot.Text);

                if (!editing && !_hudDragging && IsMouseInRect(c0, c1))
                {
                    if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                        clickedLeftBuffId = chip.BuffId;
                    else if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                        clickedRightBuffId = chip.BuffId;
                }

                x += w + chipGap;
            }

            Vector2 prepMin = new(x, p0.Y + 2f);
            Vector2 prepMax = new(Math.Min(p1.X, x + prepW), p0.Y + chipHeight - 2f);
            bool prepHovered = IsMouseInRect(prepMin, prepMax);
            uint prepBg = snapshot.PreFightArmed
                ? ArgbToImU32(WithAlpha(_palette.PreFightAccentArgb, prepHovered ? 235 : 195))
                : ArgbToImU32(WithAlpha(_palette.SurfaceControlArgb, prepHovered ? 235 : 185));
            uint prepTextCol = snapshot.PreFightArmed
                ? ArgbToImU32(_palette.SurfaceBaseArgb)
                : ArgbToImU32(_palette.TextPrimaryArgb);
            dl.AddRectFilled(prepMin, prepMax, prepBg, 4f);
            dl.AddText(font, fontSize * 0.82f, new Vector2(prepMin.X + 7f, p0.Y + (chipHeight - fontSize * 0.82f) * 0.5f), prepTextCol, prepLabel);

            HandleHudInteraction(
                p0,
                p1,
                prepMin,
                prepMax,
                vpPos,
                vpSize,
                size,
                editing,
                onMainLeftClick: () =>
                {
                    if (!string.IsNullOrEmpty(clickedLeftBuffId))
                        _ = _engine.CastBuffById(clickedLeftBuffId);
                    else
                        _ = _engine.CastNextBuff(categoryFilter: null);
                },
                onMainRightClick: () =>
                {
                    if (!string.IsNullOrEmpty(clickedRightBuffId))
                        _ = _engine.SnoozeBuffById(clickedRightBuffId);
                    else
                        _ = _engine.SnoozePrimaryBuff();
                },
                onPrepClick: () => _engine.TogglePreFight(),
                tooltipText: BuildPillTooltip(frame, snapshot, settings, editing));
        }
        finally
        {
            ImGui.End();
        }
    }

    private void HandleHudInteraction(
        Vector2 p0,
        Vector2 p1,
        Vector2 prepMin,
        Vector2 prepMax,
        Vector2 vpPos,
        Vector2 vpSize,
        Vector2 hudSize,
        bool editing,
        Action onMainLeftClick,
        Action onMainRightClick,
        Action onPrepClick,
        string tooltipText)
    {
        var io = ImGui.GetIO();
        bool inHud = IsMouseInRect(p0, p1);
        bool inPrep = IsMouseInRect(prepMin, prepMax);
        bool dragAllowed = editing || io.KeyAlt;

        if (_hudDragging)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                Vector2 delta = io.MousePos - _hudDragStartMouse;
                float availW = Math.Max(1f, vpSize.X - hudSize.X);
                float availH = Math.Max(1f, vpSize.Y - hudSize.Y);
                float nextX = Math.Clamp(_hudDragStartPos.X + delta.X, vpPos.X, vpPos.X + availW);
                float nextY = Math.Clamp(_hudDragStartPos.Y + delta.Y, vpPos.Y, vpPos.Y + availH);
                _hudPreviewX = (nextX - vpPos.X) / availW;
                _hudPreviewY = (nextY - vpPos.Y) / availH;
                _hudDragPreviewActive = true;
            }
            else
            {
                _hudDragging = false;
                if (_hudDragPreviewActive)
                {
                    _engine.SaveHudPosition(_hudPreviewX, _hudPreviewY);
                    _hudDragPreviewActive = false;
                }
            }
            return;
        }

        if (!inHud)
            return;

        if (dragAllowed && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _hudDragging = true;
            _hudDragStartMouse = io.MousePos;
            _hudDragStartPos = p0;
            return;
        }

        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            if (inPrep)
                onPrepClick();
            else
                onMainLeftClick();
        }
        else if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) && !inPrep)
        {
            onMainRightClick();
        }

        if (ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && !string.IsNullOrEmpty(tooltipText))
        {
            ImGui.SetTooltip(tooltipText);
        }
    }

    private static string BuildPillTooltip(HudRenderFrame frame, BuffHudSnapshot snapshot, Settings settings, bool editing)
    {
        if (editing)
            return "Drag to reposition Micro-HUD (saves on release).";

        string hint = string.IsNullOrEmpty(frame.HotkeyHint) ? "Left-click" : $"{frame.HotkeyHint} / Left-click";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{frame.PrimaryTitle}\n{frame.SecondaryLine}\n{hint}: Cast next | Right-click: Snooze {settings.SnoozeSeconds:0.0}s | Alt+Drag: Move");
    }

    // =========================================================================
    // 4-Tab Configuration & Picker Window
    // =========================================================================

    private void RenderConfigWindow(BuffHudSnapshot snapshot, Settings settings, double now)
    {
        int pushedColors = PushThemeColors();
        try
        {
            ImGui.SetNextWindowSize(new Vector2(760f, 540f), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSizeConstraints(new Vector2(620f, 420f), new Vector2(1400f, 960f));

            bool visible = _plugin.WindowVisible;
            bool opened = ImGui.Begin("Buff Bot — Self-Buff Queue & Micro-HUD###BuffBotMainWindow", ref visible);
            try
            {
                _plugin.WindowVisible = visible;
                if (!opened)
                    return;

                RenderWindowHeader(snapshot, settings);
                ImGui.Separator();

                if (ImGui.BeginTabBar("##BuffBotTabs"))
                {
                    try
                    {
                        if (ImGui.BeginTabItem("1. Watched Buffs & Queue"))
                        {
                            try { RenderWatchedBuffsTab(snapshot, settings); }
                            finally { ImGui.EndTabItem(); }
                        }

                        if (ImGui.BeginTabItem("2. Add Buffs (Active & Build Search)"))
                        {
                            try { RenderAddBuffsTab(settings); }
                            finally { ImGui.EndTabItem(); }
                        }

                        if (ImGui.BeginTabItem("3. Micro-HUD & Behavior"))
                        {
                            try { RenderHudBehaviorTab(settings, now); }
                            finally { ImGui.EndTabItem(); }
                        }

                        if (ImGui.BeginTabItem("4. Hotkeys & Commands"))
                        {
                            try { RenderHotkeysCommandsTab(settings); }
                            finally { ImGui.EndTabItem(); }
                        }
                    }
                    finally
                    {
                        ImGui.EndTabBar();
                    }
                }
            }
            finally
            {
                ImGui.End();
            }
        }
        finally
        {
            ImGui.PopStyleColor(pushedColors);
        }
    }

    private void RenderWindowHeader(BuffHudSnapshot snapshot, Settings settings)
    {
        Vector4 statusCol = snapshot.SuppressActive
            ? ArgbToVec4(_palette.TextMutedArgb)
            : (snapshot.EssentialMissingCount > 0
                ? ArgbToVec4(_palette.EssentialAccentArgb)
                : ArgbToVec4(_palette.ActiveAccentArgb));

        ImGui.TextColored(statusCol, snapshot.StatusLine);
        ImGui.SameLine(0f, 16f);

        string charProfile = _engine.ActiveCharacterKey ?? "Shared Profile";
        ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), $"Profile: {charProfile}");

        string lastMsg = _engine.LastActionMessage;
        if (!string.IsNullOrWhiteSpace(lastMsg))
        {
            ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), $"Last action: {lastMsg}");
        }
    }

    // -------------------------------------------------------------------------
    // Tab 1: Watched Buffs & Queue
    // -------------------------------------------------------------------------

    private void RenderWatchedBuffsTab(BuffHudSnapshot snapshot, Settings settings)
    {
        if (ImGui.Button("Cast Next Ready"))
        {
            _ = _engine.CastNextBuff(categoryFilter: null);
        }
        ImGui.SameLine(0f, 8f);
        if (snapshot.PreFightArmed)
        {
            if (ImGui.Button(string.Create(CultureInfo.InvariantCulture, $"Cancel Pre-Fight ({snapshot.PreFightRemainingSeconds:0.0}s)")))
                _engine.CancelPreFight();
        }
        else
        {
            if (ImGui.Button("Arm Pre-Fight"))
                _engine.ArmPreFight();
        }
        ImGui.SameLine(0f, 8f);
        if (ImGui.Button("Clear Snoozes"))
        {
            _engine.ClearAllSnoozes();
        }

        ImGui.Spacing();

        var statusById = new Dictionary<string, BuffRuntimeStatus>(snapshot.AllStatuses.Length, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < snapshot.AllStatuses.Length; i++)
            statusById[snapshot.AllStatuses[i].Definition.Id] = snapshot.AllStatuses[i];

        try
        {
            if (ImGui.BeginChild("##WatchedBuffsList", new Vector2(0f, 0f), ImGuiChildFlags.Borders))
            {
                if (settings.Buffs.Length == 0)
                {
                    ImGui.TextColored(
                        ArgbToVec4(_palette.TextMutedArgb),
                        "No watched buffs configured yet. Open '2. Add Buffs (Active & Build Search)' to add buffs in 1 click.");
                }
                else
                {
                    RenderCategoryGroup(BuffCategory.Essential, settings.Buffs, statusById);
                    RenderCategoryGroup(BuffCategory.PreFight, settings.Buffs, statusById);
                    RenderCategoryGroup(BuffCategory.Optional, settings.Buffs, statusById);
                }
            }
        }
        finally
        {
            ImGui.EndChild();
        }
    }

    private void RenderCategoryGroup(
        BuffCategory category,
        BuffDefinition[] allBuffs,
        Dictionary<string, BuffRuntimeStatus> statusById)
    {
        var group = new List<BuffDefinition>();
        for (int i = 0; i < allBuffs.Length; i++)
        {
            if (allBuffs[i].Category == category)
                group.Add(allBuffs[i]);
        }

        ImGui.Spacing();
        ImGui.TextColored(ArgbToVec4(_palette.AccentForCategory(category)), $"{category.DisplayName()} ({group.Count})");
        ImGui.Separator();

        if (group.Count == 0)
        {
            ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), "  (none)");
            return;
        }

        for (int i = 0; i < group.Count; i++)
        {
            var def = group[i];
            statusById.TryGetValue(def.Id, out var status);

            ImGui.PushID(def.Id);
            try
            {
                bool enabled = def.Enabled;
                if (ImGui.Checkbox("##en", ref enabled))
                    _engine.SetBuffEnabled(def.Id, enabled);

                ImGui.SameLine(0f, 6f);
                var (badgeText, badgeColor) = FormatLiveStatusBadge(def, status);
                ImGui.TextColored(badgeColor, badgeText);

                ImGui.SameLine(0f, 8f);
                ImGui.Text(def.DisplayName);

                ImGui.SameLine(0f, 8f);
                ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), $"[{def.FormatCastSource()}]");

                ImGui.SameLine(0f, 8f);
                int catIdx = (int)def.Category;
                ImGui.PushItemWidth(100f);
                try
                {
                    if (ImGui.Combo("##cat", ref catIdx, CategoryShortLabels, CategoryShortLabels.Length))
                        _engine.SetBuffCategory(def.Id, (BuffCategory)catIdx);
                }
                finally
                {
                    ImGui.PopItemWidth();
                }

                ImGui.SameLine(0f, 6f);
                if (ImGui.SmallButton("^"))
                    _engine.MoveBuff(def.Id, -1);

                ImGui.SameLine(0f, 3f);
                if (ImGui.SmallButton("v"))
                    _engine.MoveBuff(def.Id, 1);

                ImGui.SameLine(0f, 6f);
                if (ImGui.SmallButton("Cast"))
                    _ = _engine.CastBuffById(def.Id);

                ImGui.SameLine(0f, 4f);
                if (ImGui.SmallButton("X"))
                    _engine.RemoveBuff(def.Id);
            }
            finally
            {
                ImGui.PopID();
            }
        }
    }

    private (string Badge, Vector4 Color) FormatLiveStatusBadge(BuffDefinition def, BuffRuntimeStatus? status)
    {
        if (!def.Enabled)
            return ("[OFF]", ArgbToVec4(_palette.TextMutedArgb));

        if (status is null)
            return ("[--]", ArgbToVec4(_palette.TextMutedArgb));

        if (status.Readiness == CastReadinessKind.Snoozed || status.State == BuffStateKind.Snoozed)
            return (string.Create(CultureInfo.InvariantCulture, $"[SNOOZED {status.SnoozeRemainingSeconds:0.0}s]"), ArgbToVec4(_palette.TextMutedArgb));

        if (status.Readiness == CastReadinessKind.PendingCast || status.State == BuffStateKind.PendingCast)
            return (string.Create(CultureInfo.InvariantCulture, $"[CASTING {status.PendingCastRemainingSeconds:0.0}s]"), ArgbToVec4(_palette.PendingAccentArgb));

        if (status.State == BuffStateKind.Active)
        {
            string label = status.IsPermanent
                ? "[PERM]"
                : string.Create(CultureInfo.InvariantCulture, $"[ACTIVE {TabularMetrics.FormatRemainingCompact(status.RemainingSeconds, false)}]");
            return (label, ArgbToVec4(_palette.ActiveAccentArgb));
        }

        if (status.Readiness == CastReadinessKind.OnCooldown)
            return (string.Create(CultureInfo.InvariantCulture, $"[CD {status.CooldownRemainingSeconds:0.0}s]"), ArgbToVec4(_palette.PendingAccentArgb));

        if (status.Readiness == CastReadinessKind.NoCharges)
            return ("[0 CHG]", ArgbToVec4(_palette.PreFightAccentArgb));

        if (status.Readiness == CastReadinessKind.LowSpellPoints)
            return ("[LOW SP]", ArgbToVec4(_palette.PreFightAccentArgb));

        if (status.State == BuffStateKind.Expiring)
            return (string.Create(CultureInfo.InvariantCulture, $"[EXPIRING {TabularMetrics.FormatRemainingCompact(status.RemainingSeconds, false)}]"), ArgbToVec4(_palette.EssentialAccentArgb));

        if (status.State == BuffStateKind.Suppressed)
            return ("[PAUSED]", ArgbToVec4(_palette.TextMutedArgb));

        return ("[MISSING]", ArgbToVec4(_palette.PreFightAccentArgb));
    }

    // -------------------------------------------------------------------------
    // Tab 2: Add Buffs (Active Buffs & Searchable Build/Trees/Feats/Hotbars)
    // -------------------------------------------------------------------------

    private void RenderAddBuffsTab(Settings settings)
    {
        // Section 1: Currently Active Buffs
        ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), "Currently Active Buffs (1-Click Capture)");
        bool activeRunning = _engine.IsActiveScanRunning;
        if (ImGui.Button(activeRunning ? "Scanning Active..." : "Refresh Active Buffs") && !activeRunning)
        {
            _engine.TriggerActiveBuffScan();
        }
        ImGui.SameLine(0f, 10f);
        bool hideGuild = settings.HideGuildShipBuffsInPicker;
        if (ImGui.Checkbox("Hide Guild Ship Buffs", ref hideGuild))
        {
            var copy = settings.Copy();
            copy.HideGuildShipBuffsInPicker = hideGuild;
            _engine.SaveSettings(copy);
        }
        ImGui.SameLine(0f, 10f);
        ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), _engine.ActiveScanStatus);

        var candidates = _engine.GetActiveBuffCandidates();
        try
        {
            if (ImGui.BeginChild("##ActiveBuffPicker", new Vector2(0f, 130f), ImGuiChildFlags.Borders))
            {
                int shown = 0;
                for (int i = 0; i < candidates.Length; i++)
                {
                    var c = candidates[i];
                    if (hideGuild && c.IsGuildBuff)
                        continue;

                    shown++;
                    ImGui.PushID(i + 10000);
                    try
                    {
                        if (ImGui.SmallButton("+ Core"))
                            AddActiveCandidate(c, BuffCategory.Essential);
                        ImGui.SameLine(0f, 4f);
                        if (ImGui.SmallButton("+ Sec"))
                            AddActiveCandidate(c, BuffCategory.Optional);
                        ImGui.SameLine(0f, 4f);
                        if (ImGui.SmallButton("+ Prep"))
                            AddActiveCandidate(c, BuffCategory.PreFight);

                        ImGui.SameLine(0f, 8f);
                        string durBadge = TabularMetrics.FormatRemainingCompact(c.RemainingSeconds, c.IsPermanent);
                        ImGui.TextColored(ArgbToVec4(_palette.ActiveAccentArgb), $"[{durBadge}]");
                        ImGui.SameLine(0f, 6f);
                        ImGui.Text(c.Name);
                        ImGui.SameLine(0f, 8f);
                        ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), $"({c.MatchedSourceLabel})");
                        if (c.IsGuildBuff)
                        {
                            ImGui.SameLine(0f, 6f);
                            ImGui.TextColored(ArgbToVec4(_palette.OptionalAccentArgb), "[Guild]");
                        }
                    }
                    finally
                    {
                        ImGui.PopID();
                    }
                }

                if (shown == 0)
                {
                    ImGui.TextColored(
                        ArgbToVec4(_palette.TextMutedArgb),
                        candidates.Length == 0
                            ? "Click 'Refresh Active Buffs' while buffed in-game to capture your active buffs in 1 click."
                            : "All detected active effects are Guild Ship Buffs (uncheck 'Hide Guild Ship Buffs' to view).");
                }
            }
        }
        finally
        {
            ImGui.EndChild();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // Section 2: Searchable Build, Trees, Feats & Hotbars Picker (Virtualized O(1))
        ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), "Searchable Build, Trees, Feats & Hotbars Picker");
        bool buildRunning = _engine.IsBuildScanRunning;
        if (ImGui.Button(buildRunning ? "Scanning Build..." : "Scan Build, Trees, Feats & Hotbars") && !buildRunning)
        {
            _engine.TriggerBuildAbilityScan();
        }
        ImGui.SameLine(0f, 10f);
        ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), _engine.BuildScanStatus);

        ImGui.PushItemWidth(250f);
        try
        {
            ImGui.InputTextWithHint(
                "##BuffAbilitySearch",
                "Search 500+ skills (death ward, displacement, haste, rage)...",
                ref _abilitySearchQuery,
                128u);
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        ImGui.SameLine(0f, 8f);
        ImGui.Checkbox("Beneficial / Self Only", ref _abilityBeneficialOnly);
        ImGui.SameLine(0f, 8f);
        ImGui.PushItemWidth(160f);
        try
        {
            ImGui.Combo("##BuffAbilityCategory", ref _abilityCategoryFilter, AbilityCategoryLabels, AbilityCategoryLabels.Length);
        }
        finally
        {
            ImGui.PopItemWidth();
        }

        var allAbilities = _engine.GetScannedBuildAbilities();
        if (!ReferenceEquals(allAbilities, _lastScannedAbilitiesRef)
            || !string.Equals(_abilitySearchQuery, _lastFilterQuery, StringComparison.Ordinal)
            || _abilityCategoryFilter != _lastFilterCategory
            || _abilityBeneficialOnly != _lastFilterBeneficial)
        {
            _lastScannedAbilitiesRef = allAbilities;
            _lastFilterQuery = _abilitySearchQuery;
            _lastFilterCategory = _abilityCategoryFilter;
            _lastFilterBeneficial = _abilityBeneficialOnly;
            _cachedFilteredAbilities = Dh5BuffEngine.FilterBuildAbilities(
                allAbilities,
                _abilitySearchQuery,
                _abilityCategoryFilter,
                _abilityBeneficialOnly);
        }

        var filtered = _cachedFilteredAbilities;
        ImGui.TextColored(
            ArgbToVec4(_palette.TextMutedArgb),
            string.Create(CultureInfo.InvariantCulture, $"Showing {filtered.Length} of {allAbilities.Length} scanned abilities"));

        try
        {
            if (ImGui.BeginChild("##BuffBuildPickerList", new Vector2(0f, 170f), ImGuiChildFlags.Borders))
            {
                if (filtered.Length == 0)
                {
                    ImGui.TextColored(
                        ArgbToVec4(_palette.TextMutedArgb),
                        allAbilities.Length == 0
                            ? "Click 'Scan Build, Trees, Feats & Hotbars' to browse your character's castable skills."
                            : "No abilities match the current search or filter.");
                }
                else
                {
                    // Pure-managed O(1) virtualized scroll clipping with end-anchor Dummy(Vector2.Zero).
                    float rowPitch = Math.Max(ImGui.GetTextLineHeightWithSpacing() + 2f, 20f);
                    float startY = ImGui.GetCursorPosY();
                    float scrollY = ImGui.GetScrollY();
                    float viewHeight = ImGui.GetWindowHeight();
                    int firstVisible = Math.Clamp((int)(scrollY / rowPitch) - 2, 0, filtered.Length);
                    int visibleCount = (int)Math.Ceiling(viewHeight / rowPitch) + 5;
                    int lastVisible = Math.Clamp(firstVisible + visibleCount, firstVisible, filtered.Length);

                    for (int i = firstVisible; i < lastVisible; i++)
                    {
                        ImGui.SetCursorPosY(startY + (i * rowPitch));
                        var ability = filtered[i];
                        ImGui.PushID(i);
                        try
                        {
                            if (ImGui.SmallButton("+ Core"))
                                AddBuildAbility(ability, BuffCategory.Essential);
                            ImGui.SameLine(0f, 4f);
                            if (ImGui.SmallButton("+ Sec"))
                                AddBuildAbility(ability, BuffCategory.Optional);
                            ImGui.SameLine(0f, 4f);
                            if (ImGui.SmallButton("+ Prep"))
                                AddBuildAbility(ability, BuffCategory.PreFight);

                            ImGui.SameLine(0f, 8f);
                            Vector4 tagCol = ability.Category switch
                            {
                                Dh5BuffEngine.BuildAbilityCategory.Hotbar => ArgbToVec4(_palette.PrimaryArgb),
                                Dh5BuffEngine.BuildAbilityCategory.Spell => ArgbToVec4(_palette.ActiveAccentArgb),
                                Dh5BuffEngine.BuildAbilityCategory.Enhancement => ArgbToVec4(_palette.SecondaryArgb),
                                _ => ArgbToVec4(_palette.PreFightAccentArgb)
                            };
                            ImGui.TextColored(tagCol, $"[{ability.SourceLabel}]");
                            ImGui.SameLine(0f, 6f);
                            ImGui.Text(ability.Name);

                            if (ability.BaseCooldownSeconds > 0.0 || ability.SpCost > 0)
                            {
                                ImGui.SameLine(0f, 8f);
                                string metaHint = FormatAbilityMeta(ability);
                                ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), $"({metaHint})");
                            }
                        }
                        finally
                        {
                            ImGui.PopID();
                        }
                    }

                    ImGui.SetCursorPosY(startY + (filtered.Length * rowPitch));
                    ImGui.Dummy(Vector2.Zero);
                }
            }
        }
        finally
        {
            ImGui.EndChild();
        }

        // Quick manual hotbar add
        ImGui.Spacing();
        ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), "Manual Hotbar Add:");
        ImGui.PushItemWidth(170f);
        try { ImGui.InputTextWithHint("##ManualName", "Buff name...", ref _manualName, 80u); }
        finally { ImGui.PopItemWidth(); }

        ImGui.SameLine(0f, 6f);
        ImGui.PushItemWidth(75f);
        try { ImGui.InputInt("Bar##ManualBar", ref _manualHotbar); }
        finally { ImGui.PopItemWidth(); }
        _manualHotbar = Math.Clamp(_manualHotbar, 1, 20);

        ImGui.SameLine(0f, 6f);
        ImGui.PushItemWidth(75f);
        try { ImGui.InputInt("Slot##ManualSlot", ref _manualSlot); }
        finally { ImGui.PopItemWidth(); }
        _manualSlot = Math.Clamp(_manualSlot, 1, 10);

        ImGui.SameLine(0f, 6f);
        ImGui.PushItemWidth(100f);
        try { ImGui.Combo("##ManualCat", ref _manualCategoryIndex, CategoryShortLabels, CategoryShortLabels.Length); }
        finally { ImGui.PopItemWidth(); }

        ImGui.SameLine(0f, 6f);
        if (ImGui.Button("Add") && !string.IsNullOrWhiteSpace(_manualName))
        {
            var def = new BuffDefinition(
                Id: _manualName.Trim(),
                DisplayName: _manualName.Trim(),
                Category: (BuffCategory)_manualCategoryIndex,
                Hotbar: _manualHotbar,
                Slot: _manualSlot);
            _engine.AddOrUpdateBuff(def);
            _manualName = "";
        }
    }

    private void AddActiveCandidate(Dh5BuffEngine.ActiveBuffCandidate c, BuffCategory category)
    {
        int[]? dids = c.EffectDid > 0 ? [c.EffectDid] : null;
        var def = new BuffDefinition(
            Id: c.Name,
            DisplayName: c.Name,
            Category: category,
            Hotbar: c.MatchedHotbar,
            Slot: c.MatchedSlot,
            ActionDid: c.MatchedHotbar > 0 ? 0u : c.MatchedActionDid,
            EffectDids: dids);
        _engine.AddOrUpdateBuff(def);
    }

    private void AddBuildAbility(Dh5BuffEngine.BuildAbilityEntry a, BuffCategory category)
    {
        var def = new BuffDefinition(
            Id: a.Name,
            DisplayName: a.Name,
            Category: category,
            Hotbar: a.Hotbar,
            Slot: a.Slot,
            ActionDid: a.Hotbar > 0 ? 0u : a.ActionDid);
        _engine.AddOrUpdateBuff(def);
    }

    private static string FormatAbilityMeta(Dh5BuffEngine.BuildAbilityEntry a)
    {
        if (a.BaseCooldownSeconds > 0.0 && a.SpCost > 0)
            return string.Create(CultureInfo.InvariantCulture, $"CD {a.BaseCooldownSeconds:0.0}s, {a.SpCost} SP");
        if (a.BaseCooldownSeconds > 0.0)
            return string.Create(CultureInfo.InvariantCulture, $"CD {a.BaseCooldownSeconds:0.0}s");
        return string.Create(CultureInfo.InvariantCulture, $"{a.SpCost} SP");
    }

    // -------------------------------------------------------------------------
    // Tab 3: Micro-HUD & Behavior
    // -------------------------------------------------------------------------

    private void RenderHudBehaviorTab(Settings settings, double now)
    {
        bool dirty = false;
        Settings next = settings.Copy();

        bool pluginEnabled = next.PluginEnabled;
        if (ImGui.Checkbox("Plugin Enabled", ref pluginEnabled)) { next.PluginEnabled = pluginEnabled; dirty = true; }
        ImGui.SameLine(0f, 18f);
        bool hudEnabled = next.HudEnabled;
        if (ImGui.Checkbox("Micro-HUD Enabled", ref hudEnabled)) { next.HudEnabled = hudEnabled; dirty = true; }
        ImGui.SameLine(0f, 18f);
        bool autoHide = next.AutoHideWhenAllActive;
        if (ImGui.Checkbox("Auto-Hide When All Active", ref autoHide)) { next.AutoHideWhenAllActive = autoHide; dirty = true; }

        int styleIdx = (int)next.HudStyle;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.Combo("Micro-HUD Style", ref styleIdx, HudStyleLabels, HudStyleLabels.Length))
            {
                next.HudStyle = (HudDisplayStyle)styleIdx;
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        int themeIdx = (int)next.Theme;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.Combo("Theme (DDO x M3)", ref themeIdx, ThemeLabels, ThemeLabels.Length))
            {
                next.Theme = (UiTheme)themeIdx;
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        int opacity = next.HudOpacity;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderInt("HUD Opacity", ref opacity, HudPresentation.MinOpacity, HudPresentation.MaxOpacity))
            {
                next.HudOpacity = opacity;
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        int fontPx = next.FontSizePixels;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderInt("HUD Font Size (px)", ref fontPx, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels))
            {
                next.FontSizePixels = fontPx;
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        ImGui.Spacing();
        if (ImGui.Button("Edit Micro-HUD Position (5s)"))
        {
            _hudEditUntil = now + HudEditDurationSeconds;
            _previewUntil = Math.Max(_previewUntil, now + HudEditDurationSeconds);
        }
        ImGui.SameLine(0f, 8f);
        if (ImGui.Button("Preview Micro-HUD (6s)"))
        {
            _previewUntil = now + PreviewDurationSeconds;
        }
        ImGui.SameLine(0f, 8f);
        if (ImGui.Button("Reset HUD Position"))
        {
            _engine.ResetHudPosition();
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        float earlyRefresh = (float)next.EarlyRefreshSeconds;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderFloat("Early Refresh (short buffs, s)", ref earlyRefresh, 0f, 60f, "%.1f s"))
            {
                next.EarlyRefreshSeconds = Math.Round(earlyRefresh, 1);
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        float longEarly = (float)next.LongBuffEarlyRefreshSeconds;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderFloat("Long-Buff Early Refresh (s)", ref longEarly, 0f, 120f, "%.1f s"))
            {
                next.LongBuffEarlyRefreshSeconds = Math.Round(longEarly, 1);
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        float grace = (float)next.PendingCastGraceSeconds;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderFloat("Pending-Cast Grace (s)", ref grace, 0.5f, 8.0f, "%.1f s"))
            {
                next.PendingCastGraceSeconds = Math.Round(grace, 1);
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        float prepWin = (float)next.PreFightWindowSeconds;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderFloat("Pre-Fight Window (s)", ref prepWin, 5f, 120f, "%.1f s"))
            {
                next.PreFightWindowSeconds = Math.Round(prepWin, 1);
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        float snoozeSec = (float)next.SnoozeSeconds;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderFloat("Right-Click Snooze (s)", ref snoozeSec, 5f, 300f, "%.1f s"))
            {
                next.SnoozeSeconds = Math.Round(snoozeSec, 1);
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }

        ImGui.Spacing();
        bool suppressTown = next.SuppressInTown;
        if (ImGui.Checkbox("Suppress In Town", ref suppressTown)) { next.SuppressInTown = suppressTown; dirty = true; }
        ImGui.SameLine(0f, 18f);
        bool suppressDead = next.SuppressWhileDead;
        if (ImGui.Checkbox("Suppress While Dead", ref suppressDead)) { next.SuppressWhileDead = suppressDead; dirty = true; }

        bool showOpt = next.ShowOptionalOnHud;
        if (ImGui.Checkbox("Show Secondary Buffs on HUD", ref showOpt)) { next.ShowOptionalOnHud = showOpt; dirty = true; }
        ImGui.SameLine(0f, 18f);
        bool autoLearn = next.AutoLearnEffectDids;
        if (ImGui.Checkbox("Auto-Learn Effect DIDs on Cast", ref autoLearn)) { next.AutoLearnEffectDids = autoLearn; dirty = true; }

        bool unifiedOpt = next.UnifiedHotkeyIncludesOptional;
        if (ImGui.Checkbox("Unified Hotkey Includes Secondary", ref unifiedOpt)) { next.UnifiedHotkeyIncludesOptional = unifiedOpt; dirty = true; }
        ImGui.SameLine(0f, 18f);
        bool unifiedPrep = next.UnifiedHotkeyIncludesPreFightWhenArmed;
        if (ImGui.Checkbox("Unified Hotkey Includes Armed Pre-Fight", ref unifiedPrep)) { next.UnifiedHotkeyIncludesPreFightWhenArmed = unifiedPrep; dirty = true; }

        bool soundExpire = next.SoundOnEssentialExpire;
        if (ImGui.Checkbox("Gentle Chime on Core Buff Expiry", ref soundExpire)) { next.SoundOnEssentialExpire = soundExpire; dirty = true; }

        if (dirty)
            _engine.SaveSettings(next);
    }

    // -------------------------------------------------------------------------
    // Tab 4: Hotkeys & Commands
    // -------------------------------------------------------------------------

    private void RenderHotkeysCommandsTab(Settings settings)
    {
        ImGui.TextColored(
            ArgbToVec4(_palette.TextMutedArgb),
            "100% manual player-triggered: 1 hotkey press = 1 self-buff cast. Press Esc to cancel or Backspace to unbind.");
        if (!string.IsNullOrEmpty(_hotkeyFeedback))
            ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), _hotkeyFeedback);

        ImGui.Spacing();

        RenderHotkeyRow(0, "Cast Next (Unified Queue)", settings.CastNextUnifiedHotkey, settings, (s, b) => s.CastNextUnifiedHotkey = b);
        RenderHotkeyRow(1, "Cast Next Core (Essential)", settings.CastNextEssentialHotkey, settings, (s, b) => s.CastNextEssentialHotkey = b);
        RenderHotkeyRow(2, "Cast Next Secondary (Optional)", settings.CastNextOptionalHotkey, settings, (s, b) => s.CastNextOptionalHotkey = b);
        RenderHotkeyRow(3, "Cast Next Pre-Fight (Arms Window)", settings.CastNextPreFightHotkey, settings, (s, b) => s.CastNextPreFightHotkey = b);
        RenderHotkeyRow(4, "Snooze Current Queued Buff", settings.SnoozeCurrentHotkey, settings, (s, b) => s.SnoozeCurrentHotkey = b);
        RenderHotkeyRow(5, "Toggle Buff Bot ON/OFF", settings.TogglePluginHotkey, settings, (s, b) => s.TogglePluginHotkey = b);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), "In-Game Chat Commands (/bb or /buffbot)");
        ImGui.BulletText("/bb status           — Show active/missing buff counts and theme");
        ImGui.BulletText("/bb cast             — Cast the #1 ready buff in your queue");
        ImGui.BulletText("/bb core             — Cast the #1 ready Core (Always On) buff");
        ImGui.BulletText("/bb opt              — Cast the #1 ready Secondary buff");
        ImGui.BulletText("/bb prep [off|cast]  — Arm Pre-Fight window, cancel it, or cast a Pre-Fight buff");
        ImGui.BulletText("/bb snooze [clear]   — Snooze the primary queued buff (or clear all snoozes)");
        ImGui.BulletText("/bb town             — Toggle Suppress In Town");
        ImGui.BulletText("/bb hud [pill|strip|reset] — Toggle HUD or switch CompactPill / ChipStrip");
        ImGui.BulletText("/bb theme <eberron|cannith|feywild> — Switch DDO x M3 theme");
        ImGui.BulletText("/bb help             — Print command summary in chat");
    }

    private void RenderHotkeyRow(
        int index,
        string label,
        HotkeyBinding current,
        Settings settings,
        Action<Settings, HotkeyBinding> applyBinding)
    {
        bool recording = _recordingHotkeyIndex == index;
        ImGui.PushID(index + 500);
        try
        {
            ImGui.AlignTextToFramePadding();
            ImGui.Text(label);
            ImGui.SameLine(260f);

            string btnText = recording ? "Press key chord... (Esc)" : current.Format();
            if (ImGui.Button(btnText, new Vector2(180f, 0f)))
            {
                _recordingHotkeyIndex = recording ? -1 : index;
                _hotkeyFeedback = "";
            }

            ImGui.SameLine(0f, 8f);
            if (ImGui.SmallButton("Clear"))
            {
                var copy = settings.Copy();
                applyBinding(copy, HotkeyBinding.Empty);
                _engine.SaveSettings(copy);
                if (recording) _recordingHotkeyIndex = -1;
                _hotkeyFeedback = $"Cleared hotkey for '{label}'.";
            }

            if (recording)
            {
                if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
                {
                    _recordingHotkeyIndex = -1;
                    _hotkeyFeedback = "Hotkey capture cancelled.";
                }
                else if (ImGui.IsKeyPressed(ImGuiKey.Backspace, false)
                    && !ImGui.GetIO().KeyCtrl && !ImGui.GetIO().KeyShift && !ImGui.GetIO().KeyAlt)
                {
                    var copy = settings.Copy();
                    applyBinding(copy, HotkeyBinding.Empty);
                    _engine.SaveSettings(copy);
                    _recordingHotkeyIndex = -1;
                    _hotkeyFeedback = $"Unbound '{label}'.";
                }
                else if (TryCaptureImGuiHotkey(out var captured))
                {
                    var copy = settings.Copy();
                    applyBinding(copy, captured);
                    _engine.SaveSettings(copy);
                    _recordingHotkeyIndex = -1;
                    _hotkeyFeedback = $"Bound '{label}' to {captured.Format()}.";
                }
            }
        }
        finally
        {
            ImGui.PopID();
        }
    }

    private static bool TryCaptureImGuiHotkey(out HotkeyBinding binding)
    {
        var io = ImGui.GetIO();
        bool ctrl = io.KeyCtrl;
        bool shift = io.KeyShift;
        bool alt = io.KeyAlt;

        for (int i = 0; i < 26; i++)
        {
            if (ImGui.IsKeyPressed((ImGuiKey)((int)ImGuiKey.A + i), false))
            {
                binding = new HotkeyBinding(0x41 + i, ctrl, shift, alt);
                return true;
            }
        }

        for (int i = 0; i < 10; i++)
        {
            if (ImGui.IsKeyPressed((ImGuiKey)((int)ImGuiKey._0 + i), false))
            {
                binding = new HotkeyBinding(0x30 + i, ctrl, shift, alt);
                return true;
            }
            if (ImGui.IsKeyPressed((ImGuiKey)((int)ImGuiKey.Keypad0 + i), false))
            {
                binding = new HotkeyBinding(0x60 + i, ctrl, shift, alt);
                return true;
            }
        }

        for (int i = 0; i < 12; i++)
        {
            if (ImGui.IsKeyPressed((ImGuiKey)((int)ImGuiKey.F1 + i), false))
            {
                binding = new HotkeyBinding(0x70 + i, ctrl, shift, alt);
                return true;
            }
        }

        (ImGuiKey Key, int Vk)[] extras =
        [
            (ImGuiKey.Space, 0x20), (ImGuiKey.Insert, 0x2D), (ImGuiKey.Delete, 0x2E),
            (ImGuiKey.Home, 0x24), (ImGuiKey.End, 0x23), (ImGuiKey.PageUp, 0x21), (ImGuiKey.PageDown, 0x22),
            (ImGuiKey.Semicolon, 0xBA), (ImGuiKey.Equal, 0xBB), (ImGuiKey.Comma, 0xBC),
            (ImGuiKey.Minus, 0xBD), (ImGuiKey.Period, 0xBE), (ImGuiKey.Slash, 0xBF),
            (ImGuiKey.GraveAccent, 0xC0), (ImGuiKey.LeftBracket, 0xDB), (ImGuiKey.Backslash, 0xDC),
            (ImGuiKey.RightBracket, 0xDD), (ImGuiKey.Apostrophe, 0xDE)
        ];

        for (int i = 0; i < extras.Length; i++)
        {
            if (ImGui.IsKeyPressed(extras[i].Key, false))
            {
                binding = new HotkeyBinding(extras[i].Vk, ctrl, shift, alt);
                return true;
            }
        }

        binding = HotkeyBinding.Empty;
        return false;
    }

    // =========================================================================
    // Styling & Measurement Helpers
    // =========================================================================

    private int PushThemeColors()
    {
        ImGui.PushStyleColor(ImGuiCol.WindowBg, ArgbToVec4(_palette.SurfaceBaseArgb, 0.96f));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, ArgbToVec4(_palette.SurfaceContainerArgb, 0.96f));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, ArgbToVec4(_palette.SurfaceControlArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, ArgbToVec4(_palette.SurfaceHoverArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.Button, ArgbToVec4(_palette.SurfaceControlArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ArgbToVec4(_palette.SurfaceHoverArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ArgbToVec4(_palette.PrimaryArgb, 0.45f));
        ImGui.PushStyleColor(ImGuiCol.Header, ArgbToVec4(_palette.SurfaceControlArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, ArgbToVec4(_palette.SurfaceHoverArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.Tab, ArgbToVec4(_palette.SurfaceControlArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.TabHovered, ArgbToVec4(_palette.SurfaceHoverArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.TabSelected, ArgbToVec4(_palette.PrimaryArgb, 0.35f));
        ImGui.PushStyleColor(ImGuiCol.Border, ArgbToVec4(_palette.OutlineArgb, 0.90f));
        ImGui.PushStyleColor(ImGuiCol.Text, ArgbToVec4(_palette.TextPrimaryArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.CheckMark, ArgbToVec4(_palette.PrimaryArgb, 1.00f));
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, ArgbToVec4(_palette.PrimaryArgb, 0.90f));
        return 16;
    }

    private static float MeasureDigitWidth(ImFontPtr font, float pixelSize)
    {
        float maxW = 0f;
        for (char c = '0'; c <= '9'; c++)
        {
            float w = MeasureTextSize(font, pixelSize, c.ToString()).X;
            if (w > maxW) maxW = w;
        }
        return maxW > 0f ? maxW : pixelSize * 0.58f;
    }

    private static Vector2 MeasureTextSize(ImFontPtr font, float pixelSize, string text)
    {
        ImGui.PushFont(font, pixelSize);
        try
        {
            return ImGui.CalcTextSize(text);
        }
        finally
        {
            ImGui.PopFont();
        }
    }

    private static bool IsMouseInRect(Vector2 min, Vector2 max)
    {
        Vector2 m = ImGui.GetIO().MousePos;
        return m.X >= min.X && m.X <= max.X && m.Y >= min.Y && m.Y <= max.Y;
    }

    private static int WithAlpha(int argb, int alpha) =>
        (Math.Clamp(alpha, 0, 255) << 24) | (argb & 0x00FFFFFF);

    private static Vector4 ArgbToVec4(int argb, float? alphaOverride = null)
    {
        float a = alphaOverride ?? (((argb >> 24) & 0xFF) / 255f);
        float r = ((argb >> 16) & 0xFF) / 255f;
        float g = ((argb >> 8) & 0xFF) / 255f;
        float b = (argb & 0xFF) / 255f;
        return new Vector4(r, g, b, a);
    }

    private static uint ArgbToImU32(int argb)
    {
        uint a = (uint)((argb >> 24) & 0xFF);
        uint r = (uint)((argb >> 16) & 0xFF);
        uint g = (uint)((argb >> 8) & 0xFF);
        uint b = (uint)(argb & 0xFF);
        return (a << 24) | (b << 16) | (g << 8) | r;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _engine.HotkeyCaptureActive = false;
    }
}
