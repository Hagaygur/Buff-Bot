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
        "Chip Strip (Multi-Buff Row)",
        "Radial Ring (Arc + Buff Name)"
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

    private static readonly string[] ExtendShortLabels =
    [
        "Std",
        "On",
        "Off"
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
    private readonly DynamicTextFitter _textFitter = new();
    private readonly RatchetWidthSmoother _hudWidthSmoother = new();

    private UiThemePalette _palette = UiThemePalette.EberronGold;
    private float _lastHudFontSize = -1f;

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
            _textFitter.Reset();
            _hudWidthSmoother.Reset();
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
        if (Math.Abs(hudFontSize - _lastHudFontSize) > 0.01f)
        {
            _lastHudFontSize = hudFontSize;
            _textFitter.Reset();
            _hudWidthSmoother.Reset();
        }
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

        if (frame.Style == HudDisplayStyle.RadialRing)
        {
            RenderRadialRingHud(frame, snapshot, settings, font, hudFontSize, digitWidth, punctWidth, vpPos, vpSize, normX, normY, editing, now);
        }
        else if (frame.Style == HudDisplayStyle.ChipStrip && frame.Chips.Length > 0)
        {
            RenderChipStripHud(frame, snapshot, settings, font, hudFontSize, digitWidth, punctWidth, vpPos, vpSize, normX, normY, editing, now);
        }
        else
        {
            RenderCompactPillHud(frame, snapshot, settings, font, hudFontSize, digitWidth, punctWidth, vpPos, vpSize, normX, normY, editing, now);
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
        bool editing,
        double now)
    {
        // Compact peripheral pill: ~28-30px height at default 14px font.
        float pillHeight = Math.Clamp(fontSize + 15f, 28f, 48f);
        float accentBarWidth = 3f;
        float padX = 9f;
        float gap = 8f;

        bool seqActive = snapshot.CastSequence is { Active: true };
        bool showGcdIndicator = !seqActive
            && (snapshot.IsActivelyCasting || snapshot.GlobalCooldownRemainingSeconds > BuffCooldownTracker.GlobalGateEpsilonSeconds);

        string title = seqActive
            ? snapshot.CastSequence!.StatusText
            : (string.IsNullOrWhiteSpace(frame.PrimaryTitle) ? "Buff Bot" : frame.PrimaryTitle);
        string timerText = frame.PrimaryTimerText ?? "";
        var timerSlot = TabularMetrics.LayoutCountdownSlot(timerText, digitWidth, punctWidth);
        string extraBadge = frame.ExtraQueueCount > 0
            ? string.Create(CultureInfo.InvariantCulture, $"+{frame.ExtraQueueCount}")
            : "";
        string gcdBadge = showGcdIndicator
            ? (snapshot.IsActivelyCasting
                ? "CAST"
                : string.Create(CultureInfo.InvariantCulture, $"GCD {snapshot.GlobalCooldownRemainingSeconds:0.0}s"))
            : "";
        string rightBtnLabel = seqActive
            ? "Stop"
            : (snapshot.PreFightArmed
                ? string.Create(CultureInfo.InvariantCulture, $"Prep {snapshot.PreFightRemainingSeconds:0.0}s")
                : "Prep");

        // Compute fixed right-hand widths FIRST using canonical digit templates (0.000 px jitter).
        float microRingSlotW = 16f;
        float microRingGap = 5f;
        float timerCanonW = MeasureTextSize(font, fontSize, DynamicTextFitter.CanonicalizeDigits(timerText)).X;
        float timerSlotW = Math.Max((float)timerSlot.SlotWidthPx, timerCanonW + 2f);
        float badgeFontSize = fontSize * 0.85f;
        float smallBtnFontSize = fontSize * 0.82f;
        float extraW = extraBadge.Length > 0
            ? MeasureTextSize(font, badgeFontSize, DynamicTextFitter.CanonicalizeDigits(extraBadge)).X + 12f
            : 0f;
        float gcdW = showGcdIndicator
            ? MeasureTextSize(font, smallBtnFontSize, "GCD 8.8s").X + 12f
            : 0f;
        string rightBtnTemplate = seqActive
            ? "Stop"
            : (snapshot.PreFightArmed ? "Prep 888.8s" : "Prep");
        float prepW = MeasureTextSize(font, smallBtnFontSize, rightBtnTemplate).X + 14f;

        float rightTotalW = gap + microRingSlotW + microRingGap + timerSlotW
            + (extraW > 0f ? gap + extraW : 0f)
            + (gcdW > 0f ? gap + gcdW : 0f)
            + gap + prepW;

        string titleCanon = DynamicTextFitter.CanonicalizeDigits(title);
        float desiredTitleW = seqActive
            ? Math.Max(MeasureTextSize(font, fontSize, titleCanon).X + 4f, MeasureTextSize(font, fontSize, "Casting 88/88 • Animation 8.8s").X + 4f)
            : Math.Max(42f, MeasureTextSize(font, fontSize, titleCanon).X + 4f);

        float maxPillW = Math.Max(176f, Math.Min(640f, vpSize.X - 16f));
        float targetPillW = accentBarWidth + padX + desiredTitleW + rightTotalW + padX;
        float pillWidth = _hudWidthSmoother.Update(
            (int)HudDisplayStyle.CompactPill,
            targetPillW,
            minWidthPx: 176f,
            maxWidthPx: maxPillW,
            nowSeconds: now);

        float innerWidth = Math.Max(40f, pillWidth - accentBarWidth - padX - padX);
        float availTitleW = Math.Max(40f, innerWidth - rightTotalW);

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

            float cursorX = p0.X + accentBarWidth + padX;

            // Primary buff name dynamically scaled & clipped to exact availTitleW
            DrawFittedText(
                dl,
                font,
                slotKey: "pill.title",
                text: title,
                baseFontSize: fontSize,
                boxMin: new Vector2(cursorX, p0.Y + 1f),
                boxMax: new Vector2(cursorX + availTitleW, p1.Y - 1f),
                color: ArgbToImU32(frame.PrimaryTextColorArgb),
                alignX: 0f,
                minScale: 0.62f);
            cursorX += availTitleW + gap;

            // Fixed 16px micro-radial arc slot right before tabular countdown (0.000 px horizontal jitter)
            Vector2 microCenter = new(cursorX + microRingSlotW * 0.5f, p0.Y + pillHeight * 0.5f);
            float microRadius = 6f;
            uint microTrackCol = ArgbToImU32(WithAlpha(_palette.OutlineArgb, Math.Clamp(frame.OpacityByte / 2, 42, 125)));
            dl.AddCircle(microCenter, microRadius, microTrackCol, 24, 1.8f);
            if (frame.ProgressFraction is double microFrac && double.IsFinite(microFrac) && microFrac > 0.001)
            {
                float clampedFrac = (float)Math.Clamp(microFrac, 0.0, 1.0);
                float startAngle = -MathF.PI * 0.5f;
                float endAngle = startAngle + (MathF.PI * 2f * clampedFrac);
                int arcAlpha = frame.IsAmbientHealthy ? Math.Clamp(frame.OpacityByte + 35, 110, 210) : 240;
                dl.PathClear();
                dl.PathArcTo(microCenter, microRadius, startAngle, endAngle, 24);
                dl.PathStroke(ArgbToImU32(WithAlpha(frame.AccentColorArgb, arcAlpha)), 1.8f, ImDrawFlags.None);
            }
            cursorX += microRingSlotW + microRingGap;

            // 0.000 px zero-jitter tabular countdown slot (right-aligned & dynamically fitted inside fixed slot)
            DrawFittedText(
                dl,
                font,
                slotKey: "pill.timer",
                text: timerSlot.Text,
                baseFontSize: fontSize,
                boxMin: new Vector2(cursorX, p0.Y + 1f),
                boxMax: new Vector2(cursorX + timerSlotW, p1.Y - 1f),
                color: ArgbToImU32(frame.AccentColorArgb),
                alignX: 1f,
                minScale: 0.65f);
            cursorX += timerSlotW;

            // +N queued badge
            if (extraW > 0f)
            {
                cursorX += gap;
                float badgeH = Math.Max(16f, pillHeight - 10f);
                float badgeY = p0.Y + (pillHeight - badgeH) * 0.5f;
                Vector2 b0 = new(cursorX, badgeY);
                Vector2 b1 = new(Math.Min(p1.X - padX, cursorX + extraW), badgeY + badgeH);
                dl.AddRectFilled(b0, b1, ArgbToImU32(WithAlpha(_palette.SurfaceControlArgb, Math.Min(240, frame.OpacityByte + 15))), 4f);
                DrawFittedText(
                    dl,
                    font,
                    slotKey: "pill.extra",
                    text: extraBadge,
                    baseFontSize: badgeFontSize,
                    boxMin: new Vector2(b0.X + 3f, b0.Y),
                    boxMax: new Vector2(b1.X - 3f, b1.Y),
                    color: ArgbToImU32(frame.MutedTextColorArgb),
                    alignX: 0.5f,
                    minScale: 0.65f);
                cursorX += extraW;
            }

            // Subtle fixed-template GCD/CAST badge (0.000 px jitter)
            if (gcdW > 0f)
            {
                cursorX += gap;
                float gcdH = Math.Max(16f, pillHeight - 10f);
                float gcdY = p0.Y + (pillHeight - gcdH) * 0.5f;
                Vector2 g0 = new(cursorX, gcdY);
                Vector2 g1 = new(Math.Min(p1.X - padX, cursorX + gcdW), gcdY + gcdH);
                dl.AddRectFilled(g0, g1, ArgbToImU32(WithAlpha(_palette.SurfaceControlArgb, Math.Min(240, frame.OpacityByte + 15))), 4f);
                DrawFittedText(
                    dl,
                    font,
                    slotKey: "pill.gcd",
                    text: gcdBadge,
                    baseFontSize: smallBtnFontSize,
                    boxMin: new Vector2(g0.X + 3f, g0.Y),
                    boxMax: new Vector2(g1.X - 3f, g1.Y),
                    color: ArgbToImU32(_palette.PendingAccentArgb),
                    alignX: 0.5f,
                    minScale: 0.65f);
                cursorX += gcdW;
            }

            // Tiny [Prep] or [Stop] button pinned cleanly inside right edge
            float prepBtnH = Math.Max(18f, pillHeight - 8f);
            float prepBtnY = p0.Y + (pillHeight - prepBtnH) * 0.5f;
            float prepLeft = Math.Min(cursorX + gap, p1.X - padX - prepW);
            Vector2 prepMin = new(Math.Max(p0.X + accentBarWidth + 4f, prepLeft), prepBtnY);
            Vector2 prepMax = new(Math.Min(p1.X - padX, prepMin.X + prepW), prepBtnY + prepBtnH);

            bool prepHovered = IsMouseInRect(prepMin, prepMax);
            uint prepBg = seqActive
                ? ArgbToImU32(WithAlpha(_palette.EssentialAccentArgb, prepHovered ? 245 : 210))
                : (snapshot.PreFightArmed
                    ? ArgbToImU32(WithAlpha(_palette.PreFightAccentArgb, prepHovered ? 235 : 195))
                    : ArgbToImU32(WithAlpha(_palette.SurfaceControlArgb, prepHovered ? 235 : 185)));
            uint prepTextCol = (seqActive || snapshot.PreFightArmed)
                ? ArgbToImU32(_palette.SurfaceBaseArgb)
                : ArgbToImU32(_palette.TextPrimaryArgb);

            dl.AddRectFilled(prepMin, prepMax, prepBg, 4f);
            DrawFittedText(
                dl,
                font,
                slotKey: "pill.prep",
                text: rightBtnLabel,
                baseFontSize: smallBtnFontSize,
                boxMin: new Vector2(prepMin.X + 4f, prepMin.Y),
                boxMax: new Vector2(prepMax.X - 4f, prepMax.Y),
                color: prepTextCol,
                alignX: 0.5f,
                minScale: 0.65f);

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
                onMainLeftClick: () =>
                {
                    if (settings.SingleButtonCastAll)
                        _ = _engine.StartOrToggleCastAll(categoryFilter: null, respectUnifiedScopeSettings: true);
                    else
                        _ = _engine.CastNextBuff(categoryFilter: null);
                },
                onMainRightClick: () => _ = _engine.SnoozePrimaryBuff(),
                onPrepClick: () =>
                {
                    if (seqActive)
                        _ = _engine.CancelCastAll("Cancelled from Micro-HUD");
                    else
                        _engine.TogglePreFight();
                },
                tooltipText: BuildPillTooltip(frame, snapshot, settings, editing));
        }
        finally
        {
            ImGui.End();
        }
    }

    private void RenderRadialRingHud(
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
        bool editing,
        double now)
    {
        // Compact peripheral radial widget: ring + dynamically fitted buff name/subtitle + compact [Prep]/[Stop].
        float ringDiameter = Math.Clamp(fontSize * 3.85f, 52f, 68f);
        float widgetHeight = ringDiameter + 12f;
        float accentBarWidth = 3f;
        float padX = 9f;
        float gap = 9f;

        bool seqActive = snapshot.CastSequence is { Active: true };
        bool showGcdIndicator = !seqActive
            && (snapshot.IsActivelyCasting || snapshot.GlobalCooldownRemainingSeconds > BuffCooldownTracker.GlobalGateEpsilonSeconds);

        string title = seqActive
            ? snapshot.CastSequence!.StatusText
            : (string.IsNullOrWhiteSpace(frame.PrimaryTitle) ? "Buff Bot" : frame.PrimaryTitle);
        string timerText = frame.PrimaryTimerText ?? "";

        string subtitle;
        if (seqActive)
        {
            subtitle = "Cast All active";
        }
        else if (!string.IsNullOrEmpty(frame.NextRefreshHint))
        {
            subtitle = frame.NextRefreshHint;
        }
        else if (frame.ExtraQueueCount > 0)
        {
            subtitle = string.Create(CultureInfo.InvariantCulture, $"+{frame.ExtraQueueCount} more");
        }
        else if (showGcdIndicator)
        {
            subtitle = snapshot.IsActivelyCasting
                ? "Casting..."
                : string.Create(CultureInfo.InvariantCulture, $"GCD {snapshot.GlobalCooldownRemainingSeconds:0.0}s");
        }
        else if (frame.IsAmbientHealthy)
        {
            subtitle = "Next refresh";
        }
        else
        {
            subtitle = frame.SecondaryLine;
        }

        string rightBtnLabel = seqActive
            ? "Stop"
            : (snapshot.PreFightArmed
                ? string.Create(CultureInfo.InvariantCulture, $"Prep {snapshot.PreFightRemainingSeconds:0.0}s")
                : "Prep");
        string rightBtnTemplate = seqActive
            ? "Stop"
            : (snapshot.PreFightArmed ? "Prep 888.8s" : "Prep");

        float subFontSize = Math.Clamp(fontSize * 0.82f, 9f, 20f);
        float smallBtnFontSize = fontSize * 0.82f;
        float prepW = MeasureTextSize(font, smallBtnFontSize, rightBtnTemplate).X + 14f;

        float desiredTitleW = MeasureTextSize(font, fontSize, DynamicTextFitter.CanonicalizeDigits(title)).X + 4f;
        float desiredSubW = string.IsNullOrEmpty(subtitle)
            ? 0f
            : MeasureTextSize(font, subFontSize, DynamicTextFitter.CanonicalizeDigits(subtitle)).X + 4f;
        float desiredInfoColW = Math.Max(Math.Clamp(fontSize * 9.5f, 124f, 180f), Math.Max(desiredTitleW, desiredSubW));

        float maxWidgetW = Math.Max(240f, Math.Min(560f, vpSize.X - 16f));
        float targetWidgetW = accentBarWidth + padX + ringDiameter + gap + desiredInfoColW + gap + prepW + padX;
        float widgetWidth = _hudWidthSmoother.Update(
            (int)HudDisplayStyle.RadialRing,
            targetWidgetW,
            minWidthPx: 240f,
            maxWidthPx: maxWidgetW,
            nowSeconds: now);

        var (winX, winY) = HudPresentation.ComputeWindowPosition(
            (int)Math.Round(vpPos.X),
            (int)Math.Round(vpPos.Y),
            (int)Math.Round(vpSize.X),
            (int)Math.Round(vpSize.Y),
            (int)Math.Round(widgetWidth),
            (int)Math.Round(widgetHeight),
            normX,
            normY);

        Vector2 topLeft = new(winX, winY);
        Vector2 size = new(widgetWidth, widgetHeight);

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

        bool opened = ImGui.Begin("##BuffBot_MicroHud_Radial", flags);
        try
        {
            if (!opened)
                return;

            var dl = ImGui.GetWindowDrawList();
            Vector2 p0 = ImGui.GetWindowPos();
            Vector2 p1 = p0 + size;
            float rounding = 8f;

            // Glass background + subtle 3px left accent bar + border
            dl.AddRectFilled(p0, p1, ArgbToImU32(frame.BackgroundColorArgb), rounding);
            dl.AddRectFilled(
                new Vector2(p0.X, p0.Y + 3f),
                new Vector2(p0.X + accentBarWidth, p1.Y - 3f),
                ArgbToImU32(frame.AccentColorArgb),
                2f);

            float borderThickness = frame.ShouldPulseBorder ? 1.8f : (editing ? 1.6f : 1.0f);
            uint borderCol = editing
                ? ArgbToImU32(_palette.PrimaryArgb)
                : ArgbToImU32(frame.BorderColorArgb);
            dl.AddRect(p0, p1, borderCol, rounding, borderThickness, ImDrawFlags.None);

            // Radial progress ring
            float ringRadius = (ringDiameter * 0.5f) - 2f;
            Vector2 ringCenter = new(p0.X + accentBarWidth + padX + (ringDiameter * 0.5f), p0.Y + (widgetHeight * 0.5f));
            uint discCol = ArgbToImU32(WithAlpha(_palette.SurfaceBaseArgb, Math.Clamp(frame.OpacityByte, 75, 215)));
            uint trackCol = ArgbToImU32(WithAlpha(_palette.OutlineArgb, Math.Clamp(frame.OpacityByte / 2, 48, 130)));
            int arcAlpha = frame.IsAmbientHealthy ? Math.Clamp(frame.OpacityByte + 40, 120, 215) : 245;
            uint arcCol = ArgbToImU32(WithAlpha(frame.AccentColorArgb, arcAlpha));

            dl.AddCircleFilled(ringCenter, ringRadius, discCol, 36);
            dl.AddCircle(ringCenter, ringRadius, trackCol, 36, 3.0f);

            if (frame.ProgressFraction is double frac && double.IsFinite(frac) && frac > 0.001)
            {
                float clampedFrac = (float)Math.Clamp(frac, 0.0, 1.0);
                float startAngle = -MathF.PI * 0.5f;
                float endAngle = startAngle + (MathF.PI * 2f * clampedFrac);
                dl.PathClear();
                dl.PathArcTo(ringCenter, ringRadius, startAngle, endAngle, 36);
                dl.PathStroke(arcCol, 3.0f, ImDrawFlags.None);
            }
            else if (!frame.IsAmbientHealthy)
            {
                dl.AddCircle(ringCenter, ringRadius, arcCol, 36, 2.8f);
            }

            // Dynamically fitted countdown inside the ring's inscribed chord width (never touches circle stroke!)
            float baseTimerFontSize = Math.Clamp(fontSize * 0.84f, 10f, 20f);
            float inscribedChordW = Math.Max(16f, (ringRadius - 4f) * 1.68f);
            DrawFittedText(
                dl,
                font,
                slotKey: "radial.timer",
                text: timerText,
                baseFontSize: baseTimerFontSize,
                boxMin: new Vector2(ringCenter.X - (inscribedChordW * 0.5f), ringCenter.Y - ringRadius + 3f),
                boxMax: new Vector2(ringCenter.X + (inscribedChordW * 0.5f), ringCenter.Y + ringRadius - 3f),
                color: ArgbToImU32(frame.AccentColorArgb),
                alignX: 0.5f,
                minScale: 0.50f);

            // Dynamically fitted buff name + subtitle right beside the ring
            float infoX = p0.X + accentBarWidth + padX + ringDiameter + gap;
            float prepX = Math.Max(infoX + 48f + gap, p1.X - padX - prepW);
            float availInfoW = Math.Max(48f, prepX - gap - infoX);

            float fittedTitlePx = _textFitter.FitFontSize(
                "radial.title",
                title,
                fontSize,
                availInfoW,
                (canon, px) => MeasureTextSize(font, px, canon).X,
                minScale: 0.62f);
            float fittedSubPx = string.IsNullOrEmpty(subtitle)
                ? 0f
                : _textFitter.FitFontSize(
                    "radial.subtitle",
                    subtitle,
                    subFontSize,
                    availInfoW,
                    (canon, px) => MeasureTextSize(font, px, canon).X,
                    minScale: 0.62f);

            float lineGap = string.IsNullOrEmpty(subtitle) ? 0f : 3f;
            float blockHeight = fittedTitlePx + lineGap + fittedSubPx;
            float titleY = p0.Y + Math.Max(4f, (widgetHeight - blockHeight) * 0.5f);
            float subY = titleY + fittedTitlePx + lineGap;

            dl.PushClipRect(new Vector2(infoX, p0.Y + 2f), new Vector2(infoX + availInfoW, p1.Y - 2f), true);
            try
            {
                dl.AddText(font, fittedTitlePx, new Vector2(infoX, titleY), ArgbToImU32(frame.PrimaryTextColorArgb), title);
                if (!string.IsNullOrEmpty(subtitle))
                {
                    dl.AddText(font, fittedSubPx, new Vector2(infoX, subY), ArgbToImU32(frame.MutedTextColorArgb), subtitle);
                }
            }
            finally
            {
                dl.PopClipRect();
            }

            // Compact [Prep] or [Stop] button pinned cleanly inside right edge
            float prepBtnH = Math.Max(20f, fontSize + 8f);
            float prepBtnY = p0.Y + (widgetHeight - prepBtnH) * 0.5f;
            Vector2 prepMin = new(prepX, prepBtnY);
            Vector2 prepMax = new(Math.Min(p1.X - padX, prepX + prepW), prepBtnY + prepBtnH);

            bool prepHovered = IsMouseInRect(prepMin, prepMax);
            uint prepBg = seqActive
                ? ArgbToImU32(WithAlpha(_palette.EssentialAccentArgb, prepHovered ? 245 : 210))
                : (snapshot.PreFightArmed
                    ? ArgbToImU32(WithAlpha(_palette.PreFightAccentArgb, prepHovered ? 235 : 195))
                    : ArgbToImU32(WithAlpha(_palette.SurfaceControlArgb, prepHovered ? 235 : 185)));
            uint prepTextCol = (seqActive || snapshot.PreFightArmed)
                ? ArgbToImU32(_palette.SurfaceBaseArgb)
                : ArgbToImU32(_palette.TextPrimaryArgb);

            dl.AddRectFilled(prepMin, prepMax, prepBg, 4f);
            DrawFittedText(
                dl,
                font,
                slotKey: "radial.prep",
                text: rightBtnLabel,
                baseFontSize: smallBtnFontSize,
                boxMin: new Vector2(prepMin.X + 4f, prepMin.Y),
                boxMax: new Vector2(prepMax.X - 4f, prepMax.Y),
                color: prepTextCol,
                alignX: 0.5f,
                minScale: 0.65f);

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
                    if (settings.SingleButtonCastAll)
                        _ = _engine.StartOrToggleCastAll(categoryFilter: null, respectUnifiedScopeSettings: true);
                    else
                        _ = _engine.CastNextBuff(categoryFilter: null);
                },
                onMainRightClick: () => _ = _engine.SnoozePrimaryBuff(),
                onPrepClick: () =>
                {
                    if (seqActive)
                        _ = _engine.CancelCastAll("Cancelled from Micro-HUD");
                    else
                        _engine.TogglePreFight();
                },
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
        bool editing,
        double now)
    {
        float chipHeight = Math.Clamp(fontSize + 15f, 28f, 46f);
        float chipGap = 6f;
        float accentW = 3f;
        float padX = 8f;
        float slotW = (float)TabularMetrics.FixedCountdownSlotWidthPx(digitWidth, punctWidth);
        float smallBtnFontSize = fontSize * 0.82f;

        bool seqActive = snapshot.CastSequence is { Active: true };
        string prepLabel = seqActive
            ? "Stop"
            : (snapshot.PreFightArmed
                ? string.Create(CultureInfo.InvariantCulture, $"Prep {snapshot.PreFightRemainingSeconds:0.0}s")
                : "Prep");
        string prepTemplate = seqActive ? "Stop" : (snapshot.PreFightArmed ? "Prep 888.8s" : "Prep");
        float prepW = MeasureTextSize(font, smallBtnFontSize, prepTemplate).X + 14f;

        int chipCount = frame.Chips.Length;
        var chipWidths = new float[chipCount];
        float chipsDesiredSum = 0f;
        float minChipW = accentW + padX + 34f + 6f + slotW + padX;
        for (int i = 0; i < chipCount; i++)
        {
            string canonLabel = DynamicTextFitter.CanonicalizeDigits(frame.Chips[i].Label);
            float nameW = Math.Clamp(MeasureTextSize(font, fontSize, canonLabel).X + 4f, 36f, 165f);
            chipWidths[i] = accentW + padX + nameW + 6f + slotW + padX;
            chipsDesiredSum += chipWidths[i];
        }

        float gapsTotal = chipCount * chipGap;
        float maxStripW = Math.Max(140f, Math.Min(920f, vpSize.X - 16f));
        float rawTotalW = chipsDesiredSum + gapsTotal + prepW;

        // If the strip would exceed viewport maxStripW, scale chip widths proportionally so [Prep] NEVER overflows p1.X!
        if (rawTotalW > maxStripW && chipsDesiredSum > 0f)
        {
            float availForChips = Math.Max(minChipW, maxStripW - prepW - gapsTotal);
            float ratio = availForChips / chipsDesiredSum;
            float scaledSum = 0f;
            for (int i = 0; i < chipCount; i++)
            {
                chipWidths[i] = Math.Max(minChipW, chipWidths[i] * ratio);
                scaledSum += chipWidths[i];
            }
            rawTotalW = Math.Min(maxStripW, scaledSum + gapsTotal + prepW);
        }

        float totalW = _hudWidthSmoother.Update(
            (int)HudDisplayStyle.ChipStrip,
            rawTotalW,
            minWidthPx: 140f,
            maxWidthPx: maxStripW,
            nowSeconds: now);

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
            float chipsRightLimit = p1.X - prepW - chipGap;

            string? clickedLeftBuffId = null;
            string? clickedRightBuffId = null;

            for (int i = 0; i < chipCount; i++)
            {
                var chip = frame.Chips[i];
                float w = chipWidths[i];
                if (x + w > chipsRightLimit + 0.5f)
                {
                    float remaining = chipsRightLimit - x;
                    if (remaining < minChipW * 0.75f)
                        break;
                    w = remaining;
                }

                Vector2 c0 = new(x, p0.Y);
                Vector2 c1 = new(x + w, p0.Y + chipHeight);
                dl.AddRectFilled(c0, c1, ArgbToImU32(frame.BackgroundColorArgb), 5f);
                dl.AddRectFilled(new Vector2(c0.X, c0.Y + 2f), new Vector2(c0.X + accentW, c1.Y - 2f), ArgbToImU32(chip.AccentColorArgb), 2f);

                uint cBorder = (chip.IsPrimary && frame.ShouldPulseBorder)
                    ? ArgbToImU32(frame.BorderColorArgb)
                    : ArgbToImU32(WithAlpha(_palette.OutlineArgb, Math.Min(255, frame.OpacityByte + 15)));
                dl.AddRect(c0, c1, editing ? ArgbToImU32(_palette.PrimaryArgb) : cBorder, 5f, chip.IsPrimary && frame.ShouldPulseBorder ? 1.8f : 1.0f, ImDrawFlags.None);

                float nameX = c0.X + accentW + padX;
                float timerRight = c1.X - padX;
                float timerLeft = Math.Max(nameX + 20f, timerRight - slotW);
                float nameW = Math.Max(16f, timerLeft - 6f - nameX);

                DrawFittedText(
                    dl,
                    font,
                    slotKey: string.Create(CultureInfo.InvariantCulture, $"strip.chip.{i}"),
                    text: chip.Label,
                    baseFontSize: fontSize,
                    boxMin: new Vector2(nameX, c0.Y + 1f),
                    boxMax: new Vector2(nameX + nameW, c1.Y - 1f),
                    color: ArgbToImU32(frame.PrimaryTextColorArgb),
                    alignX: 0f,
                    minScale: 0.65f);

                var slot = TabularMetrics.LayoutCountdownSlot(chip.TimerText, digitWidth, punctWidth);
                DrawFittedText(
                    dl,
                    font,
                    slotKey: string.Create(CultureInfo.InvariantCulture, $"strip.timer.{i}"),
                    text: slot.Text,
                    baseFontSize: fontSize,
                    boxMin: new Vector2(timerLeft, c0.Y + 1f),
                    boxMax: new Vector2(timerRight, c1.Y - 1f),
                    color: ArgbToImU32(chip.AccentColorArgb),
                    alignX: 1f,
                    minScale: 0.65f);

                if (!editing && !_hudDragging && IsMouseInRect(c0, c1))
                {
                    if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                        clickedLeftBuffId = chip.BuffId;
                    else if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                        clickedRightBuffId = chip.BuffId;
                }

                x += w + chipGap;
            }

            float prepLeft = Math.Min(x, p1.X - prepW);
            Vector2 prepMin = new(Math.Max(p0.X, prepLeft), p0.Y + 2f);
            Vector2 prepMax = new(Math.Min(p1.X, prepMin.X + prepW), p0.Y + chipHeight - 2f);
            bool prepHovered = IsMouseInRect(prepMin, prepMax);
            uint prepBg = seqActive
                ? ArgbToImU32(WithAlpha(_palette.EssentialAccentArgb, prepHovered ? 245 : 210))
                : (snapshot.PreFightArmed
                    ? ArgbToImU32(WithAlpha(_palette.PreFightAccentArgb, prepHovered ? 235 : 195))
                    : ArgbToImU32(WithAlpha(_palette.SurfaceControlArgb, prepHovered ? 235 : 185)));
            uint prepTextCol = (seqActive || snapshot.PreFightArmed)
                ? ArgbToImU32(_palette.SurfaceBaseArgb)
                : ArgbToImU32(_palette.TextPrimaryArgb);
            dl.AddRectFilled(prepMin, prepMax, prepBg, 4f);
            DrawFittedText(
                dl,
                font,
                slotKey: "strip.prep",
                text: prepLabel,
                baseFontSize: smallBtnFontSize,
                boxMin: new Vector2(prepMin.X + 4f, prepMin.Y),
                boxMax: new Vector2(prepMax.X - 4f, prepMax.Y),
                color: prepTextCol,
                alignX: 0.5f,
                minScale: 0.65f);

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
                    else if (settings.SingleButtonCastAll)
                        _ = _engine.StartOrToggleCastAll(categoryFilter: null, respectUnifiedScopeSettings: true);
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
                onPrepClick: () =>
                {
                    if (seqActive)
                        _ = _engine.CancelCastAll("Cancelled from Micro-HUD");
                    else
                        _engine.TogglePreFight();
                },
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
        string clickAction = settings.SingleButtonCastAll ? "Cast all (toggle)" : "Cast next";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{frame.PrimaryTitle}\n{frame.SecondaryLine}\n{hint}: {clickAction} | Right-click: Snooze {settings.SnoozeSeconds:0.0}s | Alt+Drag: Move");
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
        if (ImGui.Button("Cast All"))
        {
            _ = _engine.StartOrToggleCastAll(categoryFilter: null);
        }
        ImGui.SameLine(0f, 6f);
        if (ImGui.Button("Cast All Core"))
        {
            _ = _engine.StartOrToggleCastAll(BuffCategory.Essential);
        }
        ImGui.SameLine(0f, 6f);
        if (ImGui.Button("Cast All Secondary"))
        {
            _ = _engine.StartOrToggleCastAll(BuffCategory.Optional);
        }
        ImGui.SameLine(0f, 6f);
        if (ImGui.Button("Cast All Pre-Fight"))
        {
            _ = _engine.StartOrToggleCastAll(BuffCategory.PreFight);
        }

        if (snapshot.CastSequence is { Active: true } seq)
        {
            ImGui.SameLine(0f, 8f);
            if (ImGui.Button("Stop"))
                _ = _engine.CancelCastAll("Stopped from UI");
            ImGui.SameLine(0f, 8f);
            ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), seq.StatusText);
        }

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
        bool isRecording = _engine.IsRecordingBuffRoutine;
        int recordedCount = _engine.RecordedBuffCountThisSession;
        string recordBtnLabel = isRecording
            ? string.Create(CultureInfo.InvariantCulture, $"Stop Recording ({recordedCount})")
            : "Record My Buffs";
        string recordCanonicalLabel = DynamicTextFitter.CanonicalizeDigits(recordBtnLabel);
        float pad2 = ImGui.GetStyle().FramePadding.X * 2f + 10f;
        float desiredRecordBtnW = Math.Max(
            ImGui.CalcTextSize("Stop Recording (88)").X + pad2,
            ImGui.CalcTextSize(recordCanonicalLabel).X + pad2);
        if (ImGui.GetContentRegionAvail().X >= desiredRecordBtnW + 8f)
            ImGui.SameLine(0f, 8f);
        float recordBtnW = Math.Min(desiredRecordBtnW, Math.Max(120f, ImGui.GetContentRegionAvail().X));
        int pushedRecordColors = 0;
        try
        {
            if (isRecording)
            {
                ImGui.PushStyleColor(ImGuiCol.Button, ArgbToVec4(_palette.EssentialAccentArgb));
                pushedRecordColors++;
                ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ArgbToVec4(_palette.PrimaryArgb));
                pushedRecordColors++;
                ImGui.PushStyleColor(ImGuiCol.ButtonActive, ArgbToVec4(_palette.EssentialAccentArgb));
                pushedRecordColors++;
                ImGui.PushStyleColor(ImGuiCol.Text, ArgbToVec4(_palette.SurfaceBaseArgb));
                pushedRecordColors++;
            }

            if (ImGui.Button(recordBtnLabel, new Vector2(recordBtnW, 0f)))
                _ = _engine.ToggleRecordBuffRoutine();
        }
        finally
        {
            if (pushedRecordColors > 0)
                ImGui.PopStyleColor(pushedRecordColors);
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(isRecording
                ? "Recording active: cast your buffs normally on your hotbars to auto-add them and learn their effects, cooldown timers, and cast windups.\nClick to stop (or run /bb record off). Auto-stops after 5m inactivity."
                : "Record My Buffs (/bb record): cast your buffs normally on your hotbars and Buff Bot will automatically add them (Core vs Pre-Fight <=60s) and learn their effect IDs, cooldown timers, and cast windups.");
        }
        string extendLabel = snapshot.CharacterHasExtend ? "Extend Feat: Detected" : "Extend Feat: Not Trained";
        float extendLabelW = ImGui.CalcTextSize(extendLabel).X;
        if (ImGui.GetContentRegionAvail().X >= extendLabelW + 12f)
            ImGui.SameLine(0f, 12f);
        ImGui.TextColored(
            ArgbToVec4(snapshot.CharacterHasExtend ? _palette.ActiveAccentArgb : _palette.TextMutedArgb),
            extendLabel);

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
                    RenderCategoryGroup(BuffCategory.Essential, settings.Buffs, statusById, snapshot.CharacterHasExtend);
                    RenderCategoryGroup(BuffCategory.PreFight, settings.Buffs, statusById, snapshot.CharacterHasExtend);
                    RenderCategoryGroup(BuffCategory.Optional, settings.Buffs, statusById, snapshot.CharacterHasExtend);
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
        Dictionary<string, BuffRuntimeStatus> statusById,
        bool characterHasExtend)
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
                int learnedTimerCount = def.LearnedTimerPropIds?.Length ?? 0;
                if (ImGui.IsItemHovered() && (learnedTimerCount > 0 || def.LearnedCastWindupSeconds > 0.0))
                {
                    string readinessTip = learnedTimerCount > 0 && def.LearnedCastWindupSeconds > 0.0
                        ? string.Create(CultureInfo.InvariantCulture, $"Learned timers: {learnedTimerCount} | Learned cast windup: {def.LearnedCastWindupSeconds:0.00}s")
                        : (learnedTimerCount > 0
                            ? string.Create(CultureInfo.InvariantCulture, $"Learned cooldown timers: {learnedTimerCount}")
                            : string.Create(CultureInfo.InvariantCulture, $"Learned cast windup: {def.LearnedCastWindupSeconds:0.00}s"));
                    ImGui.SetTooltip(readinessTip);
                }

                ImGui.SameLine(0f, 8f);
                ImGui.Text(def.DisplayName);

                ImGui.SameLine(0f, 8f);
                ImGui.TextColored(ArgbToVec4(_palette.TextMutedArgb), $"[{def.FormatCastSource()}]");
                if (ImGui.IsItemHovered() && (learnedTimerCount > 0 || def.LearnedCastWindupSeconds > 0.0))
                {
                    string sourceTip = learnedTimerCount > 0 && def.LearnedCastWindupSeconds > 0.0
                        ? string.Create(CultureInfo.InvariantCulture, $"{def.FormatCastSource()}\nLearned cooldown timers: {learnedTimerCount}\nLearned cast windup: {def.LearnedCastWindupSeconds:0.00}s")
                        : (learnedTimerCount > 0
                            ? string.Create(CultureInfo.InvariantCulture, $"{def.FormatCastSource()}\nLearned cooldown timers: {learnedTimerCount}")
                            : string.Create(CultureInfo.InvariantCulture, $"{def.FormatCastSource()}\nLearned cast windup: {def.LearnedCastWindupSeconds:0.00}s"));
                    ImGui.SetTooltip(sourceTip);
                }

                var style = ImGui.GetStyle();
                float framePad2 = style.FramePadding.X * 2f;
                float comboArrowW = ImGui.GetFrameHeight();

                ImGui.SameLine(0f, 8f);
                int catIdx = (int)def.Category;
                float catComboW = Math.Max(96f, ImGui.CalcTextSize("Secondary").X + framePad2 + comboArrowW + 8f);
                ImGui.PushItemWidth(catComboW);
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
                bool? supportsExtend = _engine.GetBuffSupportsExtend(def.Id);
                bool extendDisabled;
                string extendTooltip;
                if (!characterHasExtend)
                {
                    extendDisabled = true;
                    extendTooltip = "Requires the Extend Spell feat on this character.";
                }
                else if (!def.IsHotbar)
                {
                    extendDisabled = true;
                    extendTooltip = "Bind this buff to a Hotbar/Slot to override Extend per-buff.";
                }
                else if (supportsExtend == false && def.ExtendMode == BuffExtendMode.Standard)
                {
                    extendDisabled = true;
                    extendTooltip = "This ability does not accept Extend Spell.";
                }
                else
                {
                    extendDisabled = false;
                    extendTooltip = "Per-buff Extend Spell override (Std = global toggle, On = Always On, Off = Always Off).";
                }

                int extendIdx = Math.Clamp((int)def.ExtendMode, 0, ExtendShortLabels.Length - 1);
                float extComboW = Math.Max(58f, ImGui.CalcTextSize("Std").X + framePad2 + comboArrowW + 6f);
                ImGui.BeginDisabled(extendDisabled);
                try
                {
                    ImGui.PushItemWidth(extComboW);
                    try
                    {
                        if (ImGui.Combo("##ext", ref extendIdx, ExtendShortLabels, ExtendShortLabels.Length))
                            _ = _engine.SetBuffExtendMode(def.Id, (BuffExtendMode)extendIdx);
                    }
                    finally
                    {
                        ImGui.PopItemWidth();
                    }
                }
                finally
                {
                    ImGui.EndDisabled();
                }
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(extendTooltip);

                ImGui.SameLine(0f, 6f);
                float animOverride = (float)def.CastAnimationOverrideSeconds;
                float animDragW = Math.Max(62f, ImGui.CalcTextSize("9.99s").X + framePad2 + 12f);
                ImGui.PushItemWidth(animDragW);
                try
                {
                    if (ImGui.DragFloat("##anim", ref animOverride, 0.05f, 0.0f, 6.0f, animOverride <= 0.001f ? "Auto" : "%.2fs"))
                        _engine.SetBuffCastAnimationOverride(def.Id, Math.Round(animOverride, 2));
                }
                finally
                {
                    ImGui.PopItemWidth();
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Per-buff cast animation override in seconds (0 / Auto = use global Cast Animation Delay).");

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
                : string.Create(CultureInfo.InvariantCulture, $"[ACTIVE {TabularMetrics.FormatRemainingCompact(status.RemainingSeconds, false, status.IsPaused)}]");
            return (label, ArgbToVec4(_palette.ActiveAccentArgb));
        }

        if (status.Readiness == CastReadinessKind.OnCooldown)
            return (string.Create(CultureInfo.InvariantCulture, $"[CD {status.CooldownRemainingSeconds:0.0}s]"), ArgbToVec4(_palette.PendingAccentArgb));

        if (status.Readiness == CastReadinessKind.CooldownUnreadable)
            return ("[CD?]", ArgbToVec4(_palette.PreFightAccentArgb));

        if (status.Readiness == CastReadinessKind.NoCharges)
            return ("[0 CHG]", ArgbToVec4(_palette.PreFightAccentArgb));

        if (status.Readiness == CastReadinessKind.LowSpellPoints)
            return ("[LOW SP]", ArgbToVec4(_palette.PreFightAccentArgb));

        if (status.State == BuffStateKind.Expiring)
            return (string.Create(CultureInfo.InvariantCulture, $"[EXPIRING {TabularMetrics.FormatRemainingCompact(status.RemainingSeconds, false, status.IsPaused)}]"), ArgbToVec4(_palette.EssentialAccentArgb));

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
        float lineStep = ImGui.GetTextLineHeightWithSpacing();
        float activeChildH = Math.Max(130f, lineStep * 6.5f);
        try
        {
            if (ImGui.BeginChild("##ActiveBuffPicker", new Vector2(0f, activeChildH), ImGuiChildFlags.Borders))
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

        float buildChildH = Math.Max(170f, lineStep * 8.5f);
        try
        {
            if (ImGui.BeginChild("##BuffBuildPickerList", new Vector2(0f, buildChildH), ImGuiChildFlags.Borders))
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
        var addStyle = ImGui.GetStyle();
        float addFramePad2 = addStyle.FramePadding.X * 2f;
        float addComboArrow = ImGui.GetFrameHeight();
        float barInputW = MathF.Ceiling(
            ImGui.CalcTextSize("88").X
            + (addComboArrow * 2f)
            + (addStyle.ItemInnerSpacing.X * 2f)
            + addFramePad2
            + 14f);
        float catInputW = Math.Max(100f, ImGui.CalcTextSize("Secondary").X + addFramePad2 + addComboArrow + 10f);

        ImGui.PushItemWidth(Math.Max(170f, ImGui.CalcTextSize("Greater Liquid Courage").X + addFramePad2 + 12f));
        try { ImGui.InputTextWithHint("##ManualName", "Buff name...", ref _manualName, 80u); }
        finally { ImGui.PopItemWidth(); }

        ImGui.SameLine(0f, 6f);
        ImGui.PushItemWidth(barInputW);
        try { ImGui.InputInt("Bar##ManualBar", ref _manualHotbar); }
        finally { ImGui.PopItemWidth(); }
        _manualHotbar = Math.Clamp(_manualHotbar, 1, 20);

        ImGui.SameLine(0f, 6f);
        ImGui.PushItemWidth(barInputW);
        try { ImGui.InputInt("Slot##ManualSlot", ref _manualSlot); }
        finally { ImGui.PopItemWidth(); }
        _manualSlot = Math.Clamp(_manualSlot, 1, 10);

        ImGui.SameLine(0f, 6f);
        ImGui.PushItemWidth(catInputW);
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
        ImGui.Separator();
        ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), "Global Cooldown & Cast Pacing (Cast All)");

        bool singleButtonCastAll = next.SingleButtonCastAll;
        if (ImGui.Checkbox("Single-button casts full queue one after another", ref singleButtonCastAll))
        {
            next.SingleButtonCastAll = singleButtonCastAll;
            dirty = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Default ON: one press of Ctrl+Shift+B (or 1 Micro-HUD click) casts all missing/expiring buffs sequentially at human speed; press again to stop.\nUncheck for 1 buff per tap (dedicated Cast All hotkeys/buttons still cast sequentially).");

        float castAnimDelay = (float)next.CastAnimationDelaySeconds;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderFloat("Cast Animation Delay (s)", ref castAnimDelay, 0.0f, 4.0f, "%.2f s"))
            {
                next.CastAnimationDelaySeconds = Math.Round(castAnimDelay, 2);
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Pacing delay after each confirmed cast before the next buff fires.\nRecommended: ~0.65s with Quicken, ~1.25s standard casting, ~1.80s for scrolls/clickies.");

        float gcdFloor = (float)next.GlobalCooldownFloorSeconds;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderFloat("Global Cooldown Floor (s)", ref gcdFloor, 0.0f, 3.0f, "%.2f s"))
            {
                next.GlobalCooldownFloorSeconds = Math.Round(gcdFloor, 2);
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Minimum local GCD floor combined with DDO's live server Spell/Action GCD timers.");

        float retryInterval = (float)next.CastRetryIntervalSeconds;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderFloat("Cast Retry Interval (s)", ref retryInterval, 0.25f, 2.0f, "%.2f s"))
            {
                next.CastRetryIntervalSeconds = Math.Round(retryInterval, 2);
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("How often Cast All retries the current buff until DH confirms it was actually clicked/accepted.");

        int maxRetries = next.MaxRetriesPerBuff;
        ImGui.PushItemWidth(240f);
        try
        {
            if (ImGui.SliderInt("Max Retries Per Buff", ref maxRetries, 2, 30))
            {
                next.MaxRetriesPerBuff = maxRetries;
                dirty = true;
            }
        }
        finally { ImGui.PopItemWidth(); }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Maximum attempts before Cast All skips an unresponsive buff (default 10 = 5.0s at 0.5s retries).");

        bool respectGcdSingle = next.RespectGlobalCooldownOnSingleCast;
        if (ImGui.Checkbox("Respect GCD on Single Cast", ref respectGcdSingle))
        {
            next.RespectGlobalCooldownOnSingleCast = respectGcdSingle;
            dirty = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("When enabled, single-tap Cast Next waits instead of firing while DDO's GCD or casting animation is active.");

        ImGui.SameLine(0f, 18f);
        bool stopOnUserAction = next.StopCastAllOnUserAction;
        if (ImGui.Checkbox("Stop Cast All on User Action", ref stopOnUserAction))
        {
            next.StopCastAllOnUserAction = stopOnUserAction;
            dirty = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Immediately hard-stop Cast All when you move, attack, click another hotbar slot, or press a key.");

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
        ImGui.PushStyleColor(ImGuiCol.Text, ArgbToVec4(_palette.TextMutedArgb));
        try
        {
            ImGui.TextWrapped(
                "By default, primary hotkeys cast the full queue sequentially one after another (press again or move/press any key to stop). Disable Single-Button Cast All in Micro-HUD & Behavior for 1-buff-per-tap. Press Esc to cancel or Backspace to unbind.");
        }
        finally
        {
            ImGui.PopStyleColor();
        }
        if (!string.IsNullOrEmpty(_hotkeyFeedback))
            ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), _hotkeyFeedback);

        ImGui.Spacing();

        float labelColWidth = Math.Max(
            260f,
            ImGui.CalcTextSize("Cast Next Pre-Fight (Arms Window)").X + ImGui.GetStyle().ItemSpacing.X * 2f + 12f);

        RenderHotkeyRow(0, "Cast Next (Unified Queue)", settings.CastNextUnifiedHotkey, settings, labelColWidth, (s, b) => s.CastNextUnifiedHotkey = b);
        RenderHotkeyRow(1, "Cast Next Core (Essential)", settings.CastNextEssentialHotkey, settings, labelColWidth, (s, b) => s.CastNextEssentialHotkey = b);
        RenderHotkeyRow(2, "Cast Next Secondary (Optional)", settings.CastNextOptionalHotkey, settings, labelColWidth, (s, b) => s.CastNextOptionalHotkey = b);
        RenderHotkeyRow(3, "Cast Next Pre-Fight (Arms Window)", settings.CastNextPreFightHotkey, settings, labelColWidth, (s, b) => s.CastNextPreFightHotkey = b);
        RenderHotkeyRow(4, "Snooze Current Queued Buff", settings.SnoozeCurrentHotkey, settings, labelColWidth, (s, b) => s.SnoozeCurrentHotkey = b);
        RenderHotkeyRow(5, "Toggle Buff Bot ON/OFF", settings.TogglePluginHotkey, settings, labelColWidth, (s, b) => s.TogglePluginHotkey = b);

        ImGui.Spacing();
        ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), "Paced Cast All / Cast Category Hotkeys");
        RenderHotkeyRow(6, "Cast All (Unified Queue)", settings.CastAllHotkey, settings, labelColWidth, (s, b) => s.CastAllHotkey = b);
        RenderHotkeyRow(7, "Cast All Core (Essential)", settings.CastAllEssentialHotkey, settings, labelColWidth, (s, b) => s.CastAllEssentialHotkey = b);
        RenderHotkeyRow(8, "Cast All Secondary (Optional)", settings.CastAllOptionalHotkey, settings, labelColWidth, (s, b) => s.CastAllOptionalHotkey = b);
        RenderHotkeyRow(9, "Cast All Pre-Fight (Arms Window)", settings.CastAllPreFightHotkey, settings, labelColWidth, (s, b) => s.CastAllPreFightHotkey = b);
        RenderHotkeyRow(10, "Cancel Active Cast All", settings.CancelCastAllHotkey, settings, labelColWidth, (s, b) => s.CancelCastAllHotkey = b);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(ArgbToVec4(_palette.PrimaryArgb), "In-Game Chat Commands (/bb or /buffbot)");
        ImGui.BulletText("/bb status                   — Show active/missing buff counts and theme");
        ImGui.BulletText("/bb cast                     — Cast the #1 ready buff in your queue");
        ImGui.BulletText("/bb castall [core|opt|prep]  — Start/toggle paced Cast All (unified or by category)");
        ImGui.BulletText("/bb single [on|off]          — Toggle single-button sequential Cast All mode (default ON)");
        ImGui.BulletText("/bb stop                     — Stop an active Cast All sequence immediately");
        ImGui.BulletText("/bb record [on|off]          — Toggle 'Record My Buffs' learning mode (alias: /bb learn)");
        ImGui.BulletText("/bb extend <buff|index> <on|off|std> — Set per-buff Extend metamagic (requires Extend feat)");
        ImGui.BulletText("/bb retry <0.25-2.0>         — Set Cast All retry interval (seconds)");
        ImGui.BulletText("/bb delay <0.0-4.0>          — Set global Cast Animation Delay (seconds)");
        ImGui.BulletText("/bb gcd <0.0-3.0>            — Set Global Cooldown Floor (seconds)");
        ImGui.BulletText("/bb core                     — Cast the #1 ready Core (Always On) buff");
        ImGui.BulletText("/bb opt                      — Cast the #1 ready Secondary buff");
        ImGui.BulletText("/bb prep [off|cast]          — Arm Pre-Fight window, cancel it, or cast a Pre-Fight buff");
        ImGui.BulletText("/bb snooze [clear]           — Snooze the primary queued buff (or clear all snoozes)");
        ImGui.BulletText("/bb town [on|off]           — Toggle or set Suppress In Town");
        ImGui.BulletText("/bb hud [on|off|pill|strip|radial|autohide [on|off]|reset] — Control Micro-HUD");
        ImGui.BulletText("/bb theme <eberron|cannith|feywild> — Switch DDO x M3 theme");
        ImGui.BulletText("/bb help                     — Print command summary in chat");
    }

    private void RenderHotkeyRow(
        int index,
        string label,
        HotkeyBinding current,
        Settings settings,
        float labelColWidth,
        Action<Settings, HotkeyBinding> applyBinding)
    {
        bool recording = _recordingHotkeyIndex == index;
        ImGui.PushID(index + 500);
        try
        {
            ImGui.AlignTextToFramePadding();
            ImGui.Text(label);
            ImGui.SameLine(labelColWidth);

            string btnText = recording ? "Press key chord... (Esc)" : current.Format();
            float framePad2 = ImGui.GetStyle().FramePadding.X * 2f;
            float minBtnW = ImGui.CalcTextSize("Press key chord... (Esc)").X + framePad2 + 12f;
            float btnW = Math.Max(minBtnW, ImGui.CalcTextSize(btnText).X + framePad2 + 12f);
            if (ImGui.Button(btnText, new Vector2(btnW, 0f)))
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

    private void DrawFittedText(
        ImDrawListPtr dl,
        ImFontPtr font,
        string slotKey,
        string text,
        float baseFontSize,
        Vector2 boxMin,
        Vector2 boxMax,
        uint color,
        float alignX = 0f,
        float minScale = DynamicTextFitter.DefaultMinScale)
    {
        if (string.IsNullOrEmpty(text))
            return;

        float availW = Math.Max(1f, boxMax.X - boxMin.X);
        float availH = Math.Max(1f, boxMax.Y - boxMin.Y);
        float fittedPx = _textFitter.FitFontSize(
            slotKey,
            text,
            baseFontSize,
            availW,
            (canon, px) => MeasureTextSize(font, px, canon).X,
            minScale: minScale);

        Vector2 measured = MeasureTextSize(font, fittedPx, text);
        float clampedAlign = Math.Clamp(alignX, 0f, 1f);
        float x = boxMin.X + Math.Max(0f, (availW - measured.X) * clampedAlign);
        float y = boxMin.Y + Math.Max(0f, (availH - measured.Y) * 0.5f);

        dl.PushClipRect(boxMin, boxMax, true);
        try
        {
            dl.AddText(font, fittedPx, new Vector2(x, y), color, text);
        }
        finally
        {
            dl.PopClipRect();
        }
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

    // Exact 1:1 Dear ImGui 1.92 measurement matching dl.AddText(font, pixelSize, ...):
    // font.CalcTextSizeA evaluates at raw pixelSize without PushFont's FontScaleMain * FontScaleDpi multiplier!
    private static Vector2 MeasureTextSize(ImFontPtr font, float pixelSize, string text)
    {
        if (string.IsNullOrEmpty(text))
            return new Vector2(0f, pixelSize);
        return font.CalcTextSizeA(pixelSize, float.MaxValue, 0f, text);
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
