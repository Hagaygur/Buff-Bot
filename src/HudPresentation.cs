using System;
using System.Collections.Generic;
using System.Globalization;

namespace VoK.BuffBot;

public readonly record struct TabularSlotLayout(
    string Text,
    double SlotWidthPx,
    double ContentWidthPx,
    double RightAlignedOffsetPx);

// Guarantees 0.000 px horizontal layout jitter across countdown transitions
// (999s -> 0.1s and 59:59 -> 0.1s) in both GDI+ (DH 4) and Dear ImGui (DH 5).
public static class TabularMetrics
{
    public const string SecondsTemplate = "999.9s";
    public const string MinutesTemplate = "59:59";

    public static string FormatRemainingCompact(double? remainingSeconds, bool isPermanent = false, bool isPaused = false)
    {
        if (isPermanent)
            return "PERM";
        if (isPaused)
            return "PAUSE";
        if (!remainingSeconds.HasValue || !double.IsFinite(remainingSeconds.Value))
            return "--";

        double rem = Math.Max(0.0, remainingSeconds.Value);
        if (rem < 59.95)
        {
            double roundedTenth = Math.Round(rem, 1, MidpointRounding.AwayFromZero);
            return string.Create(CultureInfo.InvariantCulture, $"{roundedTenth:0.0}s");
        }

        if (rem < 3600.0)
        {
            int totalWholeSeconds = (int)Math.Floor(rem + 0.05);
            if (totalWholeSeconds >= 3600)
                return "1h00m";

            int minutes = totalWholeSeconds / 60;
            int seconds = totalWholeSeconds % 60;
            return string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds:00}");
        }

        int totalHours = (int)Math.Floor(rem / 3600.0);
        int remMinutes = (int)Math.Floor((rem % 3600.0) / 60.0);
        return string.Create(CultureInfo.InvariantCulture, $"{totalHours}h{remMinutes:00}m");
    }

    public static string FormatSecondsFixed(double seconds)
    {
        double clamped = double.IsFinite(seconds) ? Math.Max(0.0, seconds) : 0.0;
        double rounded = Math.Round(clamped, 1, MidpointRounding.AwayFromZero);
        return string.Create(CultureInfo.InvariantCulture, $"{rounded:0.0}s");
    }

    public static double MeasureTabularTextWidth(string text, double digitWidthPx, double punctuationWidthPx)
    {
        if (string.IsNullOrEmpty(text))
            return 0.0;

        double dw = double.IsFinite(digitWidthPx) && digitWidthPx > 0.0 ? digitWidthPx : 8.0;
        double pw = double.IsFinite(punctuationWidthPx) && punctuationWidthPx > 0.0 ? punctuationWidthPx : dw * 0.55;

        double width = 0.0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is >= '0' and <= '9')
                width += dw;
            else if (c is ':' or '.' or '-')
                width += pw;
            else
                width += dw * 0.72;
        }

        return width;
    }

    public static double FixedCountdownSlotWidthPx(double digitWidthPx, double punctuationWidthPx)
    {
        double secWidth = MeasureTabularTextWidth(SecondsTemplate, digitWidthPx, punctuationWidthPx);
        double minWidth = MeasureTabularTextWidth(MinutesTemplate, digitWidthPx, punctuationWidthPx);
        return Math.Max(secWidth, minWidth);
    }

    public static TabularSlotLayout LayoutCountdownSlot(
        string formattedText,
        double digitWidthPx,
        double punctuationWidthPx)
    {
        double slotWidth = FixedCountdownSlotWidthPx(digitWidthPx, punctuationWidthPx);
        double contentWidth = MeasureTabularTextWidth(formattedText, digitWidthPx, punctuationWidthPx);
        double rightOffset = Math.Max(0.0, slotWidth - contentWidth);
        return new TabularSlotLayout(formattedText, slotWidth, contentWidth, rightOffset);
    }
}

public sealed record HudChipView(
    string BuffId,
    string Label,
    string TimerText,
    BuffCategory Category,
    BuffStateKind State,
    CastReadinessKind Readiness,
    int AccentColorArgb,
    bool IsPrimary,
    bool IsActionable);

public sealed record HudRenderFrame(
    bool Visible,
    HudDisplayStyle Style,
    string PrimaryTitle,
    string PrimaryTimerText,
    string SecondaryLine,
    string HotkeyHint,
    int ExtraQueueCount,
    int BackgroundColorArgb,
    int BorderColorArgb,
    int PrimaryTextColorArgb,
    int MutedTextColorArgb,
    int AccentColorArgb,
    int OpacityByte,
    int FontSizePixels,
    bool ShouldPulseBorder,
    double PulseAlpha,
    double CountdownSlotWidthPx,
    HudChipView[] Chips,
    double? ProgressFraction = null,
    bool IsAmbientHealthy = false,
    string? NextRefreshHint = null);

public static class HudPresentation
{
    public const int MinOpacity = 20;
    public const int MaxOpacity = 255;
    public const int MinFontSizePixels = 10;
    public const int MaxFontSizePixels = 36;
    public const int MaxVisibleChips = 6;

    public static HudRenderFrame Compute(
        BuffHudSnapshot snapshot,
        Settings settings,
        bool demo = false,
        bool editing = false,
        double digitWidthPx = 8.4,
        double punctuationWidthPx = 4.6)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(settings);

        var palette = UiThemePalette.For(settings.Theme);
        int opacity = Math.Clamp(settings.HudOpacity, MinOpacity, MaxOpacity);
        int fontSize = Math.Clamp(settings.FontSizePixels, MinFontSizePixels, MaxFontSizePixels);
        double slotWidth = TabularMetrics.FixedCountdownSlotWidthPx(digitWidthPx, punctuationWidthPx);

        BuffHudSnapshot effective = (demo || editing) && !snapshot.Visible
            ? CreateDemoSnapshot(settings)
            : snapshot;

        bool visible = demo || editing || effective.Visible;
        if (!visible)
        {
            return new HudRenderFrame(
                false,
                settings.HudStyle,
                "",
                "",
                "",
                "",
                0,
                palette.GlassBackgroundArgb,
                palette.OutlineArgb,
                palette.TextPrimaryArgb,
                palette.TextMutedArgb,
                palette.PrimaryArgb,
                opacity,
                fontSize,
                false,
                0.0,
                slotWidth,
                Array.Empty<HudChipView>());
        }

        var visibleQueue = FilterQueueForHud(effective.Queue, settings);
        QueuedBuffItem? primary = SelectHudPrimary(effective.PrimaryItem, visibleQueue);
        BuffRuntimeStatus? closestActive = FindClosestRefreshStatus(effective, settings);
        string hotkeyHint = settings.CastNextUnifiedHotkey.IsEmpty
            ? ""
            : settings.CastNextUnifiedHotkey.Format();

        string primaryTitle;
        string primaryTimer;
        string secondaryLine;
        int accentArgb;
        double? progressFraction = null;
        bool isAmbientHealthy = false;
        string? nextRefreshHint = null;

        if (primary is not null)
        {
            var st = primary.Status;
            primaryTitle = st.Definition.DisplayName;
            primaryTimer = FormatStatusBadge(st);
            accentArgb = st.Readiness == CastReadinessKind.PendingCast
                ? palette.PendingAccentArgb
                : palette.AccentForCategory(st.Definition.Category);

            if (st.RemainingSeconds is > 0.0
                && st.DurationSeconds is > 0.0
                && double.IsFinite(st.RemainingSeconds.Value)
                && double.IsFinite(st.DurationSeconds.Value))
            {
                progressFraction = Math.Clamp(st.RemainingSeconds.Value / st.DurationSeconds.Value, 0.0, 1.0);
            }

            int extra = Math.Max(0, visibleQueue.Count - 1);
            string tag = st.Definition.Category.ShortTag();
            string castHint = string.IsNullOrEmpty(hotkeyHint) ? st.Definition.FormatCastSource() : hotkeyHint;
            secondaryLine = extra > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{tag}  +{extra} more  [{castHint}]")
                : string.Create(CultureInfo.InvariantCulture, $"{tag}  {primary.ReasonText}  [{castHint}]");

            if (st.State == BuffStateKind.Missing && closestActive is not null)
            {
                nextRefreshHint = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Next: {closestActive.Definition.DisplayName} {TabularMetrics.FormatRemainingCompact(closestActive.RemainingSeconds)}");
                secondaryLine = string.IsNullOrEmpty(secondaryLine)
                    ? nextRefreshHint
                    : secondaryLine + " • " + nextRefreshHint;
            }
        }
        else
        {
            isAmbientHealthy = true;
            accentArgb = palette.ActiveAccentArgb;

            if (closestActive is not null)
            {
                primaryTitle = closestActive.Definition.DisplayName;
                primaryTimer = TabularMetrics.FormatRemainingCompact(closestActive.RemainingSeconds);
                if (closestActive.DurationSeconds is > 0.0 && double.IsFinite(closestActive.DurationSeconds.Value))
                {
                    progressFraction = Math.Clamp(
                        closestActive.RemainingSeconds!.Value / closestActive.DurationSeconds.Value,
                        0.0,
                        1.0);
                }
                secondaryLine = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Next refresh • {effective.ActiveCount}/{effective.TotalEnabledCount} active");
            }
            else
            {
                primaryTitle = "All Buffs Active";
                primaryTimer = string.Create(CultureInfo.InvariantCulture, $"{effective.ActiveCount}/{effective.TotalEnabledCount}");
                secondaryLine = effective.StatusLine;
            }
        }

        if (effective.CastSequence is { Active: true } seq)
        {
            secondaryLine = seq.StatusText;
        }
        else if (effective.IsActivelyCasting)
        {
            secondaryLine = string.IsNullOrEmpty(secondaryLine) ? "Casting..." : secondaryLine + "  |  Casting...";
        }
        else if (effective.GlobalCooldownRemainingSeconds > BuffCooldownTracker.GlobalGateEpsilonSeconds)
        {
            string gcdCue = string.Create(CultureInfo.InvariantCulture, $"GCD {effective.GlobalCooldownRemainingSeconds:0.0}s");
            secondaryLine = string.IsNullOrEmpty(secondaryLine) ? gcdCue : secondaryLine + "  |  " + gcdCue;
        }

        if (editing)
            secondaryLine = string.IsNullOrEmpty(secondaryLine) ? "DRAG TO MOVE" : secondaryLine + "  |  DRAG";

        int effectiveOpacity = (isAmbientHealthy && !demo && !editing && effective.CastSequence is not { Active: true })
            ? Math.Clamp((int)Math.Round(opacity * 0.62), MinOpacity, MaxOpacity)
            : opacity;

        int bgArgb = ApplyAlpha(palette.GlassBackgroundArgb, effectiveOpacity);
        int borderArgb = effective.ShouldPulseBorder
            ? ApplyAlpha(palette.EssentialAccentArgb, (int)Math.Round(Math.Clamp(effective.PulseAlpha, 0.0, 1.0) * 255.0))
            : ApplyAlpha(palette.OutlineArgb, Math.Min(255, effectiveOpacity + 20));

        var chips = new List<HudChipView>(Math.Min(visibleQueue.Count, MaxVisibleChips));
        for (int i = 0; i < visibleQueue.Count && chips.Count < MaxVisibleChips; i++)
        {
            var q = visibleQueue[i];
            var st = q.Status;
            int chipAccent = st.Readiness == CastReadinessKind.PendingCast
                ? palette.PendingAccentArgb
                : palette.AccentForCategory(st.Definition.Category);

            chips.Add(new HudChipView(
                st.Definition.Id,
                st.Definition.DisplayName,
                FormatStatusBadge(st),
                st.Definition.Category,
                st.State,
                st.Readiness,
                chipAccent,
                ReferenceEquals(q, primary),
                q.IsActionableNow));
        }

        return new HudRenderFrame(
            true,
            settings.HudStyle,
            primaryTitle,
            primaryTimer,
            secondaryLine,
            hotkeyHint,
            Math.Max(0, visibleQueue.Count - 1),
            bgArgb,
            borderArgb,
            palette.TextPrimaryArgb,
            palette.TextMutedArgb,
            accentArgb,
            effectiveOpacity,
            fontSize,
            effective.ShouldPulseBorder,
            effective.PulseAlpha,
            slotWidth,
            chips.ToArray(),
            progressFraction,
            isAmbientHealthy,
            nextRefreshHint);
    }

    public static BuffRuntimeStatus? FindClosestRefreshStatus(BuffHudSnapshot snapshot, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(settings);

        if (snapshot.AllStatuses is null || snapshot.AllStatuses.Length == 0)
            return null;

        BuffRuntimeStatus? best = null;
        double bestTimeUntilRefresh = double.PositiveInfinity;
        double bestRemaining = double.PositiveInfinity;
        int bestCategoryPriority = int.MaxValue;

        for (int i = 0; i < snapshot.AllStatuses.Length; i++)
        {
            var st = snapshot.AllStatuses[i];
            if (st is null || !st.Definition.Enabled || st.State != BuffStateKind.Active)
                continue;

            var category = st.Definition.Category;
            if (category == BuffCategory.Optional && !settings.ShowOptionalOnHud)
                continue;
            if (category == BuffCategory.PreFight && !snapshot.PreFightArmed)
                continue;

            if (st.IsPermanent || st.IsPaused || !st.RemainingSeconds.HasValue)
                continue;

            double rem = st.RemainingSeconds.Value;
            if (!double.IsFinite(rem) || rem <= 0.0)
                continue;

            double earlyRefresh = BuffQueueEngine.ResolveEarlyRefreshSeconds(st.Definition, st.DurationSeconds, settings);
            double timeUntilRefresh = rem - earlyRefresh;
            int catPriority = CategoryPriority(category);

            bool isBetter;
            if (best is null)
            {
                isBetter = true;
            }
            else if (Math.Abs(timeUntilRefresh - bestTimeUntilRefresh) > 1e-9)
            {
                isBetter = timeUntilRefresh < bestTimeUntilRefresh;
            }
            else if (Math.Abs(rem - bestRemaining) > 1e-9)
            {
                isBetter = rem < bestRemaining;
            }
            else
            {
                isBetter = catPriority < bestCategoryPriority;
            }

            if (isBetter)
            {
                best = st;
                bestTimeUntilRefresh = timeUntilRefresh;
                bestRemaining = rem;
                bestCategoryPriority = catPriority;
            }
        }

        return best;
    }

    private static int CategoryPriority(BuffCategory category) => category switch
    {
        BuffCategory.Essential => 0,
        BuffCategory.PreFight => 1,
        BuffCategory.Optional => 2,
        _ => 3
    };

    public static BuffHudSnapshot CreateDemoSnapshot(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var dw = new BuffDefinition("death-ward", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1);
        var disp = new BuffDefinition("displacement", "Displacement", BuffCategory.Essential, Hotbar: 1, Slot: 2);
        var haste = new BuffDefinition("haste", "Haste", BuffCategory.Optional, Hotbar: 1, Slot: 3);

        var s1 = new BuffRuntimeStatus(dw, BuffStateKind.Missing, CastReadinessKind.Ready, null, null, false, 0, 0.0, null, 0.0, 0.0, "");
        var s2 = new BuffRuntimeStatus(disp, BuffStateKind.Expiring, CastReadinessKind.Ready, 8.4, 90.0, false, 0, 0.0, null, 0.0, 0.0, "Displacement");
        var s3 = new BuffRuntimeStatus(haste, BuffStateKind.Expiring, CastReadinessKind.Ready, 11.2, 60.0, false, 0, 0.0, null, 0.0, 0.0, "Haste");

        var q1 = new QueuedBuffItem(s1, 0, true, "Missing");
        var q2 = new QueuedBuffItem(s2, 1, true, "Expiring (8.4s)");
        var q3 = new QueuedBuffItem(s3, 2, true, "Expiring (11.2s)");

        return new BuffHudSnapshot(
            Visible: true,
            SuppressActive: false,
            SuppressReason: "",
            PreFightArmed: false,
            PreFightRemainingSeconds: 0.0,
            PrimaryItem: q1,
            Queue: [q1, q2, q3],
            AllStatuses: [s1, s2, s3],
            TotalEnabledCount: 3,
            ActiveCount: 0,
            EssentialMissingCount: 2,
            OptionalMissingCount: 1,
            PreFightMissingCount: 0,
            EssentialNewlyExpiredAt: 0.0,
            ShouldPulseBorder: true,
            PulseAlpha: 0.72,
            StatusLine: "Preview: Core 2 | Opt 1");
    }

    public static (int X, int Y) ComputeWindowPosition(
        int screenLeft,
        int screenTop,
        int screenWidth,
        int screenHeight,
        int windowWidth,
        int windowHeight,
        double normalizedX,
        double normalizedY)
    {
        double nx = double.IsFinite(normalizedX) ? Math.Clamp(normalizedX, 0.0, 1.0) : 0.82;
        double ny = double.IsFinite(normalizedY) ? Math.Clamp(normalizedY, 0.0, 1.0) : 0.16;
        int x = screenLeft + (int)Math.Round(nx * Math.Max(0, screenWidth - windowWidth));
        int y = screenTop + (int)Math.Round(ny * Math.Max(0, screenHeight - windowHeight));
        return (x, y);
    }

    private static List<QueuedBuffItem> FilterQueueForHud(QueuedBuffItem[] queue, Settings settings)
    {
        var list = new List<QueuedBuffItem>(queue.Length);
        for (int i = 0; i < queue.Length; i++)
        {
            var item = queue[i];
            if (!settings.ShowOptionalOnHud && item.Status.Definition.Category == BuffCategory.Optional)
                continue;
            list.Add(item);
        }
        return list;
    }

    private static QueuedBuffItem? SelectHudPrimary(QueuedBuffItem? snapshotPrimary, List<QueuedBuffItem> visibleQueue)
    {
        if (visibleQueue.Count == 0)
            return null;

        if (snapshotPrimary is not null)
        {
            for (int i = 0; i < visibleQueue.Count; i++)
            {
                if (ReferenceEquals(visibleQueue[i], snapshotPrimary))
                    return snapshotPrimary;
            }
        }

        for (int i = 0; i < visibleQueue.Count; i++)
        {
            if (visibleQueue[i].IsActionableNow)
                return visibleQueue[i];
        }

        return visibleQueue[0];
    }

    private static string FormatStatusBadge(BuffRuntimeStatus st) => st.State switch
    {
        BuffStateKind.Missing => st.Readiness == CastReadinessKind.CooldownUnreadable ? "CD?" : "MISS",
        BuffStateKind.PendingCast => TabularMetrics.FormatSecondsFixed(st.PendingCastRemainingSeconds),
        BuffStateKind.Snoozed => TabularMetrics.FormatSecondsFixed(st.SnoozeRemainingSeconds),
        BuffStateKind.Expiring when st.Readiness == CastReadinessKind.CooldownUnreadable => "CD?",
        _ => TabularMetrics.FormatRemainingCompact(st.RemainingSeconds, st.IsPermanent, st.IsPaused)
    };

    private static int ApplyAlpha(int argb, int alpha)
    {
        int clamped = Math.Clamp(alpha, 0, 255);
        return (clamped << 24) | (argb & 0x00FFFFFF);
    }
}

// Anti-jitter dynamic text fitter shared by DH 5 (Dear ImGui) and DH 4 (WinForms/GDI+).
// Uses canonical digit replacement ('0'..'9' -> '8'), quantized 2.5% scale steps, immediate shrink
// to prevent overflow, and a 5% upward hysteresis deadband so ticking timers produce 0.000 jitter.
public sealed class DynamicTextFitter
{
    public const float DefaultMinScale = 0.62f;
    public const float DefaultMaxScale = 1.0f;
    public const float DefaultQuantStep = 0.025f;
    public const float DefaultHysteresisUp = 0.05f;
    private const int MaxTrackedSlots = 128;

    private readonly Dictionary<string, float> _slotScales = new(StringComparer.Ordinal);

    public static string CanonicalizeDigits(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";

        bool hasNonEightDigit = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is >= '0' and <= '9' && c != '8')
            {
                hasNonEightDigit = true;
                break;
            }
        }

        if (!hasNonEightDigit)
            return text;

        return string.Create(text.Length, text, static (span, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                span[i] = c is >= '0' and <= '9' ? '8' : c;
            }
        });
    }

    public float ComputeScale(
        string slotKey,
        string? text,
        float availableWidthPx,
        Func<string, float, float> measureCanonicalWidthAtScale,
        float minScale = DefaultMinScale,
        float maxScale = DefaultMaxScale,
        float quantStep = DefaultQuantStep,
        float hysteresisUp = DefaultHysteresisUp)
    {
        ArgumentNullException.ThrowIfNull(measureCanonicalWidthAtScale);

        float lo = float.IsFinite(minScale) ? Math.Clamp(minScale, 0.25f, 1.0f) : DefaultMinScale;
        float hi = float.IsFinite(maxScale) ? Math.Clamp(maxScale, lo, 2.0f) : DefaultMaxScale;
        float step = float.IsFinite(quantStep) && quantStep > 0.001f ? quantStep : DefaultQuantStep;
        float hyst = float.IsFinite(hysteresisUp) && hysteresisUp >= 0.0f ? hysteresisUp : DefaultHysteresisUp;

        string canonical = CanonicalizeDigits(text);
        if (canonical.Length == 0 || !float.IsFinite(availableWidthPx) || availableWidthPx <= 0f)
            return hi;

        float baseW = measureCanonicalWidthAtScale(canonical, hi);
        float rawTarget;
        if (!float.IsFinite(baseW) || baseW <= availableWidthPx)
        {
            rawTarget = hi;
        }
        else
        {
            rawTarget = Math.Clamp((availableWidthPx / baseW) * hi, lo, hi);
        }

        float quantized = QuantizeDown(rawTarget, step, lo, hi);

        // Verify fitted width against non-linear font hinting; step down until it fits or hits minScale.
        int guard = 0;
        while (quantized > lo + 0.0001f && guard++ < 24)
        {
            float w = measureCanonicalWidthAtScale(canonical, quantized);
            if (!float.IsFinite(w) || w <= availableWidthPx + 0.01f)
                break;
            quantized = Math.Max(lo, QuantizeDown(quantized - step, step, lo, hi));
        }

        string key = string.IsNullOrEmpty(slotKey) ? "_default" : slotKey;
        if (_slotScales.TryGetValue(key, out float prev))
        {
            prev = Math.Clamp(prev, lo, hi);
            if (quantized < prev - 0.0001f)
            {
                // Shrink immediately to guarantee zero overflow.
                _slotScales[key] = quantized;
                return quantized;
            }

            if (quantized > prev + 0.0001f)
            {
                if (quantized >= prev + hyst - 0.0001f)
                {
                    _slotScales[key] = quantized;
                    return quantized;
                }

                // Hold previous smaller scale inside the upward hysteresis deadband.
                return prev;
            }

            return prev;
        }

        if (_slotScales.Count >= MaxTrackedSlots)
            _slotScales.Clear();
        _slotScales[key] = quantized;
        return quantized;
    }

    public float FitFontSize(
        string slotKey,
        string? text,
        float baseFontPx,
        float availableWidthPx,
        Func<string, float, float> measureAtFontPx,
        float minScale = DefaultMinScale,
        float quantStep = DefaultQuantStep,
        float hysteresisUp = DefaultHysteresisUp)
    {
        ArgumentNullException.ThrowIfNull(measureAtFontPx);
        if (!float.IsFinite(baseFontPx) || baseFontPx <= 1f)
            return baseFontPx;

        float scale = ComputeScale(
            slotKey,
            text,
            availableWidthPx,
            (canon, sc) => measureAtFontPx(canon, baseFontPx * sc),
            minScale,
            1.0f,
            quantStep,
            hysteresisUp);
        return baseFontPx * scale;
    }

    public void Reset() => _slotScales.Clear();

    private static float QuantizeDown(float value, float step, float minVal, float maxVal)
    {
        if (value >= maxVal - 0.0001f)
            return maxVal;
        if (value <= minVal + 0.0001f)
            return minVal;

        float steps = MathF.Floor((value + 0.0001f) / step);
        return Math.Clamp(steps * step, minVal, maxVal);
    }
}

// Ratchet width smoother for peripheral HUD boxes: expands immediately to fit new text,
// shrinks only when canonical target width stays >= shrinkThresholdPx smaller for >= shrinkDelaySeconds
// (or when styleKey changes / viewport shrinks maxWidth).
public sealed class RatchetWidthSmoother
{
    public const float DefaultShrinkThresholdPx = 12f;
    public const double DefaultShrinkDelaySeconds = 1.2;

    private int _lastStyleKey = int.MinValue;
    private float _currentWidth;
    private double _shrinkCandidateSince = double.NegativeInfinity;

    public float Update(
        int styleKey,
        float targetWidthPx,
        float minWidthPx,
        float maxWidthPx,
        double nowSeconds,
        float shrinkThresholdPx = DefaultShrinkThresholdPx,
        double shrinkDelaySeconds = DefaultShrinkDelaySeconds)
    {
        float hi = Math.Max(1f, float.IsFinite(maxWidthPx) ? maxWidthPx : 600f);
        float lo = Math.Clamp(float.IsFinite(minWidthPx) ? minWidthPx : 100f, 1f, hi);
        float target = Math.Clamp(float.IsFinite(targetWidthPx) ? targetWidthPx : lo, lo, hi);
        double now = double.IsFinite(nowSeconds) ? nowSeconds : 0.0;

        if (_lastStyleKey != styleKey || _currentWidth <= 0f)
        {
            _lastStyleKey = styleKey;
            _currentWidth = target;
            _shrinkCandidateSince = double.NegativeInfinity;
            return _currentWidth;
        }

        // Always clamp immediately if viewport maxWidth shrunk.
        if (_currentWidth > hi)
            _currentWidth = hi;

        if (target >= _currentWidth - 0.01f)
        {
            _currentWidth = target;
            _shrinkCandidateSince = double.NegativeInfinity;
            return _currentWidth;
        }

        float delta = _currentWidth - target;
        if (delta < shrinkThresholdPx)
        {
            _shrinkCandidateSince = double.NegativeInfinity;
            return _currentWidth;
        }

        if (!double.IsFinite(_shrinkCandidateSince))
        {
            _shrinkCandidateSince = now;
            return _currentWidth;
        }

        if ((now - _shrinkCandidateSince) >= shrinkDelaySeconds)
        {
            _currentWidth = target;
            _shrinkCandidateSince = double.NegativeInfinity;
        }

        return _currentWidth;
    }

    public void Reset()
    {
        _lastStyleKey = int.MinValue;
        _currentWidth = 0f;
        _shrinkCandidateSince = double.NegativeInfinity;
    }
}
