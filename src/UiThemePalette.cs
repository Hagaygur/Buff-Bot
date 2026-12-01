using System;

namespace VoK.BuffBot;

// Pure portable DDO x Material Design 3 dark tonal surface palette table shared
// across DH 4 (WinForms/GDI+) and DH 5 Beta (Dear ImGui) with calm, unobtrusive
// peripheral glass styling.
public sealed record UiThemePalette(
    UiTheme Theme,
    string Key,
    string DisplayName,
    int SurfaceBaseArgb,
    int SurfaceContainerArgb,
    int SurfaceControlArgb,
    int SurfaceHoverArgb,
    int GlassBackgroundArgb,
    int OutlineArgb,
    int PrimaryArgb,
    int SecondaryArgb,
    int TextPrimaryArgb,
    int TextMutedArgb,
    int EssentialAccentArgb,
    int PreFightAccentArgb,
    int OptionalAccentArgb,
    int ActiveAccentArgb,
    int PendingAccentArgb)
{
    public static readonly UiThemePalette EberronGold = new(
        UiTheme.EberronGold,
        "eberron",
        "Eberron Obsidian & Gold",
        SurfaceBaseArgb: unchecked((int)0xFF111318),
        SurfaceContainerArgb: unchecked((int)0xFF1A1D24),
        SurfaceControlArgb: unchecked((int)0xFF222630),
        SurfaceHoverArgb: unchecked((int)0xFF2C313E),
        GlassBackgroundArgb: unchecked((int)0xD214171E),
        OutlineArgb: unchecked((int)0xFF4A5368),
        PrimaryArgb: unchecked((int)0xFFE2B75B),
        SecondaryArgb: unchecked((int)0xFF56CCF2),
        TextPrimaryArgb: unchecked((int)0xFFECEEF4),
        TextMutedArgb: unchecked((int)0xFFA9B1C3),
        EssentialAccentArgb: unchecked((int)0xFFE2B75B),
        PreFightAccentArgb: unchecked((int)0xFFE07A5F),
        OptionalAccentArgb: unchecked((int)0xFF6BAED6),
        ActiveAccentArgb: unchecked((int)0xFF63C78A),
        PendingAccentArgb: unchecked((int)0xFF8FA2BD));

    public static readonly UiThemePalette CannithArcane = new(
        UiTheme.CannithArcane,
        "cannith",
        "House Cannith Arcane Forge",
        SurfaceBaseArgb: unchecked((int)0xFF0E141D),
        SurfaceContainerArgb: unchecked((int)0xFF151E2B),
        SurfaceControlArgb: unchecked((int)0xFF1D293A),
        SurfaceHoverArgb: unchecked((int)0xFF27364B),
        GlassBackgroundArgb: unchecked((int)0xD2101824),
        OutlineArgb: unchecked((int)0xFF455D7A),
        PrimaryArgb: unchecked((int)0xFF56CCF2),
        SecondaryArgb: unchecked((int)0xFFD4A359),
        TextPrimaryArgb: unchecked((int)0xFFEAF2FA),
        TextMutedArgb: unchecked((int)0xFF9EB2C8),
        EssentialAccentArgb: unchecked((int)0xFF56CCF2),
        PreFightAccentArgb: unchecked((int)0xFFE5A44D),
        OptionalAccentArgb: unchecked((int)0xFF7FA6C7),
        ActiveAccentArgb: unchecked((int)0xFF5AD1A4),
        PendingAccentArgb: unchecked((int)0xFF85A0BD));

    public static readonly UiThemePalette FeywildTwilight = new(
        UiTheme.FeywildTwilight,
        "feywild",
        "Feywild Eldritch Twilight",
        SurfaceBaseArgb: unchecked((int)0xFF15111E),
        SurfaceContainerArgb: unchecked((int)0xFF1E182B),
        SurfaceControlArgb: unchecked((int)0xFF282039),
        SurfaceHoverArgb: unchecked((int)0xFF332949),
        GlassBackgroundArgb: unchecked((int)0xD2171223),
        OutlineArgb: unchecked((int)0xFF584875),
        PrimaryArgb: unchecked((int)0xFFCDA4FF),
        SecondaryArgb: unchecked((int)0xFF6EE7B7),
        TextPrimaryArgb: unchecked((int)0xFFF2ECF9),
        TextMutedArgb: unchecked((int)0xFFB8ABC9),
        EssentialAccentArgb: unchecked((int)0xFFCDA4FF),
        PreFightAccentArgb: unchecked((int)0xFFF29C7E),
        OptionalAccentArgb: unchecked((int)0xFF88B4E8),
        ActiveAccentArgb: unchecked((int)0xFF6EE7B7),
        PendingAccentArgb: unchecked((int)0xFFA395BA));

    public static readonly UiThemePalette[] All = [EberronGold, CannithArcane, FeywildTwilight];

    public static UiThemePalette For(UiTheme theme) => theme switch
    {
        UiTheme.CannithArcane => CannithArcane,
        UiTheme.FeywildTwilight => FeywildTwilight,
        _ => EberronGold
    };

    public int AccentForCategory(BuffCategory category) => category switch
    {
        BuffCategory.Essential => EssentialAccentArgb,
        BuffCategory.PreFight => PreFightAccentArgb,
        BuffCategory.Optional => OptionalAccentArgb,
        _ => PrimaryArgb
    };

    public static bool TryParse(string? raw, out UiTheme theme)
    {
        string normalized = (raw ?? "").Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "eberron":
            case "eberrongold":
            case "eberron-gold":
            case "gold":
            case "0":
                theme = UiTheme.EberronGold;
                return true;
            case "cannith":
            case "cannitharcane":
            case "cannith-arcane":
            case "arcane":
            case "1":
                theme = UiTheme.CannithArcane;
                return true;
            case "feywild":
            case "feywildtwilight":
            case "feywild-twilight":
            case "twilight":
            case "2":
                theme = UiTheme.FeywildTwilight;
                return true;
            default:
                theme = UiTheme.EberronGold;
                return false;
        }
    }
}
