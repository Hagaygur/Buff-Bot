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
    HudChipView[] Chips);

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
        string hotkeyHint = settings.CastNextUnifiedHotkey.IsEmpty
            ? ""
            : settings.CastNextUnifiedHotkey.Format();

        string primaryTitle;
        string primaryTimer;
        string secondaryLine;
        int accentArgb;

        if (primary is not null)
        {
            var st = primary.Status;
            primaryTitle = st.Definition.DisplayName;
            primaryTimer = FormatStatusBadge(st);
            accentArgb = st.Readiness == CastReadinessKind.PendingCast
                ? palette.PendingAccentArgb
                : palette.AccentForCategory(st.Definition.Category);

            int extra = Math.Max(0, visibleQueue.Count - 1);
            string tag = st.Definition.Category.ShortTag();
            string castHint = string.IsNullOrEmpty(hotkeyHint) ? st.Definition.FormatCastSource() : hotkeyHint;
            secondaryLine = extra > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{tag}  +{extra} more  [{castHint}]")
                : string.Create(CultureInfo.InvariantCulture, $"{tag}  {primary.ReasonText}  [{castHint}]");
        }
        else
        {
            primaryTitle = "All Buffs Active";
            primaryTimer = string.Create(CultureInfo.InvariantCulture, $"{effective.ActiveCount}/{effective.TotalEnabledCount}");
            secondaryLine = effective.StatusLine;
            accentArgb = palette.ActiveAccentArgb;
        }

        if (editing)
            secondaryLine = string.IsNullOrEmpty(secondaryLine) ? "DRAG TO MOVE" : secondaryLine + "  |  DRAG";

        int bgArgb = ApplyAlpha(palette.GlassBackgroundArgb, opacity);
        int borderArgb = effective.ShouldPulseBorder
            ? ApplyAlpha(palette.EssentialAccentArgb, (int)Math.Round(Math.Clamp(effective.PulseAlpha, 0.0, 1.0) * 255.0))
            : ApplyAlpha(palette.OutlineArgb, Math.Min(255, opacity + 20));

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
            opacity,
            fontSize,
            effective.ShouldPulseBorder,
            effective.PulseAlpha,
            slotWidth,
            chips.ToArray());
    }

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
        BuffStateKind.Missing => "MISS",
        BuffStateKind.PendingCast => TabularMetrics.FormatSecondsFixed(st.PendingCastRemainingSeconds),
        BuffStateKind.Snoozed => TabularMetrics.FormatSecondsFixed(st.SnoozeRemainingSeconds),
        _ => TabularMetrics.FormatRemainingCompact(st.RemainingSeconds, st.IsPermanent)
    };

    private static int ApplyAlpha(int argb, int alpha)
    {
        int clamped = Math.Clamp(alpha, 0, 255);
        return (clamped << 24) | (argb & 0x00FFFFFF);
    }
}
