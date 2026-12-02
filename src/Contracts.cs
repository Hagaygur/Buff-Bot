using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace VoK.BuffBot;

public enum BuffCategory
{
    Essential = 0,
    Optional = 1,
    PreFight = 2
}

public enum HudDisplayStyle
{
    CompactPill = 0,
    ChipStrip = 1,
    RadialRing = 2
}

public enum UiTheme
{
    EberronGold = 0,
    CannithArcane = 1,
    FeywildTwilight = 2
}

public enum BuffStateKind
{
    Active = 0,
    Expiring = 1,
    Missing = 2,
    PendingCast = 3,
    Snoozed = 4,
    Suppressed = 5
}

public enum CastReadinessKind
{
    Ready = 0,
    OnCooldown = 1,
    NoCharges = 2,
    LowSpellPoints = 3,
    PendingCast = 4,
    Snoozed = 5,
    Unconfigured = 6,
    CooldownUnreadable = 7
}

public enum ServerTimerStateKind
{
    NotOnCharacter = 0,
    Present = 1,
    ReadFailed = 2
}

public readonly record struct ServerTimerObservation(
    ServerTimerStateKind Kind,
    double RawEndsAt,
    string? Error = null)
{
    public static ServerTimerObservation NotOnCharacter => new(ServerTimerStateKind.NotOnCharacter, 0.0, null);
    public static ServerTimerObservation Present(double endsAt) => new(ServerTimerStateKind.Present, endsAt, null);
    public static ServerTimerObservation ReadFailed(string? error) => new(ServerTimerStateKind.ReadFailed, 0.0, error);
}

public enum BuffExtendMode
{
    Standard = 0,
    AlwaysOn = 1,
    AlwaysOff = 2
}

public static class BuffExtendModeExtensions
{
    public static string ShortLabel(this BuffExtendMode mode) => mode switch
    {
        BuffExtendMode.AlwaysOn => "On",
        BuffExtendMode.AlwaysOff => "Off",
        _ => "Std"
    };

    public static string DisplayName(this BuffExtendMode mode) => mode switch
    {
        BuffExtendMode.AlwaysOn => "Always On",
        BuffExtendMode.AlwaysOff => "Always Off",
        _ => "Standard (Global)"
    };

    public static bool TryParse(string? raw, out BuffExtendMode mode)
    {
        mode = BuffExtendMode.Standard;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        switch (raw.Trim().ToLowerInvariant())
        {
            case "std":
            case "standard":
            case "default":
            case "global":
            case "auto":
                mode = BuffExtendMode.Standard;
                return true;
            case "on":
            case "alwayson":
            case "always-on":
            case "always_on":
            case "true":
            case "1":
                mode = BuffExtendMode.AlwaysOn;
                return true;
            case "off":
            case "alwaysoff":
            case "always-off":
            case "always_off":
            case "false":
            case "0":
                mode = BuffExtendMode.AlwaysOff;
                return true;
            default:
                return false;
        }
    }
}

public static class MetamagicHelper
{
    public const ushort MetamagicExtendMask = 0x0001;

    public static (ushort On, ushort Off) ComputeHotbarMetamagicsForExtend(
        ushort currentOn,
        ushort currentOff,
        BuffExtendMode mode)
    {
        ushort on;
        ushort off;
        switch (mode)
        {
            case BuffExtendMode.AlwaysOn:
                on = (ushort)(currentOn | MetamagicExtendMask);
                off = (ushort)((currentOff & ~MetamagicExtendMask) & ~on);
                break;
            case BuffExtendMode.AlwaysOff:
                on = (ushort)(currentOn & ~MetamagicExtendMask);
                off = (ushort)((currentOff | MetamagicExtendMask) & ~on);
                break;
            default:
                on = (ushort)(currentOn & ~MetamagicExtendMask);
                off = (ushort)((currentOff & ~MetamagicExtendMask) & ~on);
                break;
        }

        return (on, off);
    }

    public static BuffExtendMode ReadExtendModeFromHotbar(ushort metamagicsOn, ushort metamagicsOff)
    {
        if ((metamagicsOn & MetamagicExtendMask) != 0)
            return BuffExtendMode.AlwaysOn;
        if ((metamagicsOff & MetamagicExtendMask) != 0)
            return BuffExtendMode.AlwaysOff;
        return BuffExtendMode.Standard;
    }

    public static bool HotbarMatchesExtendMode(ushort metamagicsOn, ushort metamagicsOff, BuffExtendMode mode) =>
        ReadExtendModeFromHotbar(metamagicsOn, metamagicsOff) == mode && (metamagicsOn & metamagicsOff) == 0;
}

public static class BuffCategoryExtensions
{
    public static string DisplayName(this BuffCategory category) => category switch
    {
        BuffCategory.Essential => "Core (Always On)",
        BuffCategory.Optional => "Secondary (Nice to Have)",
        BuffCategory.PreFight => "Pre-Fight (Combat Prep)",
        _ => "Core (Always On)"
    };

    public static string ShortTag(this BuffCategory category) => category switch
    {
        BuffCategory.Essential => "CORE",
        BuffCategory.Optional => "OPT",
        BuffCategory.PreFight => "PREP",
        _ => "CORE"
    };
}

public sealed record HotkeyBinding(int VirtualKey, bool Ctrl, bool Shift, bool Alt)
{
    public static readonly HotkeyBinding Empty = new(0, false, false, false);

    public bool IsEmpty => VirtualKey <= 0;

    public string Format()
    {
        if (IsEmpty)
            return "None";

        var parts = new List<string>(4);
        if (Ctrl) parts.Add("Ctrl");
        if (Shift) parts.Add("Shift");
        if (Alt) parts.Add("Alt");
        parts.Add(FormatVirtualKey(VirtualKey));
        return string.Join("+", parts);
    }

    public static bool TryParse(string? raw, out HotkeyBinding binding)
    {
        binding = Empty;
        if (string.IsNullOrWhiteSpace(raw))
            return false;

        string trimmed = raw.Trim();
        if (trimmed.Equals("None", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Unbound", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Off", StringComparison.OrdinalIgnoreCase))
        {
            binding = Empty;
            return true;
        }

        // Preserve trailing "Num+" or "+" key tokens by splitting thoughtfully.
        var tokens = SplitHotkeyTokens(trimmed);
        if (tokens.Count == 0)
            return false;

        bool ctrl = false;
        bool shift = false;
        bool alt = false;
        int vk = 0;

        for (int i = 0; i < tokens.Count; i++)
        {
            string token = tokens[i].Trim();
            if (token.Length == 0)
                return false;

            bool isLast = i == tokens.Count - 1;
            if (!isLast)
            {
                if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)
                    || token.Equals("Control", StringComparison.OrdinalIgnoreCase))
                {
                    ctrl = true;
                    continue;
                }
                if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                {
                    shift = true;
                    continue;
                }
                if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                {
                    alt = true;
                    continue;
                }
                return false;
            }

            if (!TryParseVirtualKey(token, out vk) || vk <= 0 || vk > 0xFE || HotkeyMatcher.IsModifierKey(vk))
                return false;
        }

        if (vk <= 0)
            return false;

        binding = new HotkeyBinding(vk, ctrl, shift, alt);
        return true;
    }

    private static List<string> SplitHotkeyTokens(string input)
    {
        var result = new List<string>(4);
        int start = 0;
        for (int i = 0; i < input.Length; i++)
        {
            if (input[i] == '+')
            {
                // Allow "Num+" as final token (e.g. "Ctrl+Num+")
                if (i == input.Length - 1 && i > start && input[start..i].Trim().Equals("Num", StringComparison.OrdinalIgnoreCase))
                {
                    result.Add("Num+");
                    return result;
                }

                result.Add(input[start..i]);
                start = i + 1;
            }
        }

        if (start < input.Length)
            result.Add(input[start..]);
        else if (input.EndsWith("+", StringComparison.Ordinal))
            result.Add("");

        return result;
    }

    private static bool TryParseVirtualKey(string token, out int vk)
    {
        vk = 0;
        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z') { vk = c; return true; }
            if (c is >= '0' and <= '9') { vk = c; return true; }
            vk = c switch
            {
                ';' => 0xBA,
                '=' => 0xBB,
                ',' => 0xBC,
                '-' => 0xBD,
                '.' => 0xBE,
                '/' => 0xBF,
                '`' => 0xC0,
                '[' => 0xDB,
                '\\' => 0xDC,
                ']' => 0xDD,
                '\'' => 0xDE,
                _ => 0
            };
            return vk != 0;
        }

        if ((token[0] is 'F' or 'f')
            && int.TryParse(token.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int fn)
            && fn is >= 1 and <= 24)
        {
            vk = 0x6F + fn;
            return true;
        }

        if (token.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && token.Length == 4)
        {
            char sub = token[3];
            if (sub is >= '0' and <= '9') { vk = 0x60 + (sub - '0'); return true; }
            vk = sub switch
            {
                '*' => 0x6A,
                '+' => 0x6B,
                '-' => 0x6D,
                '.' => 0x6E,
                '/' => 0x6F,
                _ => 0
            };
            return vk != 0;
        }

        if (token.StartsWith("VK_0x", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(token.AsSpan(5), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int hexVk)
            && hexVk is > 0 and <= 0xFE)
        {
            vk = hexVk;
            return true;
        }

        vk = token.ToUpperInvariant() switch
        {
            "BACKSPACE" or "BACK" => 0x08,
            "TAB" => 0x09,
            "ENTER" or "RETURN" => 0x0D,
            "ESC" or "ESCAPE" => 0x1B,
            "SPACE" => 0x20,
            "PAGEUP" or "PGUP" => 0x21,
            "PAGEDOWN" or "PGDN" => 0x22,
            "END" => 0x23,
            "HOME" => 0x24,
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            "INSERT" or "INS" => 0x2D,
            "DELETE" or "DEL" => 0x2E,
            _ => 0
        };
        return vk != 0;
    }

    private static string FormatVirtualKey(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";
        if (vk is >= 0x60 and <= 0x69) return $"Num{vk - 0x60}";
        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2D => "Insert",
            0x2E => "Delete",
            0x6A => "Num*",
            0x6B => "Num+",
            0x6D => "Num-",
            0x6E => "Num.",
            0x6F => "Num/",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => string.Create(CultureInfo.InvariantCulture, $"VK_0x{vk:X2}")
        };
    }
}

public sealed class HotkeyMatcher
{
    private readonly double _dedupeWindowSeconds;
    private readonly Dictionary<HotkeyBinding, double> _lastTriggered = new();
    private readonly HashSet<int> _polledDownKeys = new();
    private readonly HashSet<int> _sdkDownKeys = new();

    public HotkeyMatcher(double dedupeWindowSeconds = 0.25)
    {
        _dedupeWindowSeconds = double.IsFinite(dedupeWindowSeconds)
            ? Math.Max(0.01, dedupeWindowSeconds)
            : 0.25;
    }

    public static bool IsModifierKey(int virtualKey) =>
        virtualKey is (>= 0x10 and <= 0x12) or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    public static bool Matches(HotkeyBinding? binding, int virtualKey, bool ctrl, bool shift, bool alt)
    {
        if (binding is null || binding.IsEmpty || virtualKey <= 0 || virtualKey > 0xFE || IsModifierKey(virtualKey))
            return false;

        return binding.VirtualKey == virtualKey
            && binding.Ctrl == ctrl
            && binding.Shift == shift
            && binding.Alt == alt;
    }

    public bool ShouldTrigger(HotkeyBinding? binding, int virtualKey, bool ctrl, bool shift, bool alt, double now)
    {
        if (!Matches(binding, virtualKey, ctrl, shift, alt) || !double.IsFinite(now))
            return false;

        if (_lastTriggered.TryGetValue(binding!, out double lastAt) && (now - lastAt) < _dedupeWindowSeconds)
            return false;

        _lastTriggered[binding!] = now;
        return true;
    }

    public bool UpdatePollKeyState(int virtualKey, bool isDown)
    {
        if (virtualKey <= 0 || virtualKey > 0xFE || IsModifierKey(virtualKey))
            return false;

        if (!isDown)
        {
            _polledDownKeys.Remove(virtualKey);
            return false;
        }

        return _polledDownKeys.Add(virtualKey);
    }

    public bool UpdateSdkKeyState(int virtualKey, bool isDown)
    {
        if (virtualKey <= 0 || virtualKey > 0xFE || IsModifierKey(virtualKey))
            return false;

        if (!isDown)
        {
            _sdkDownKeys.Remove(virtualKey);
            return false;
        }

        return _sdkDownKeys.Add(virtualKey);
    }

    public void ReleaseSdkKey(int virtualKey) => _sdkDownKeys.Remove(virtualKey);

    public void ClearPollState()
    {
        _polledDownKeys.Clear();
        _sdkDownKeys.Clear();
    }

    public void Reset()
    {
        _lastTriggered.Clear();
        _polledDownKeys.Clear();
        _sdkDownKeys.Clear();
    }
}

public sealed record BuffDefinition
{
    public const int MaxEffectDids = 16;
    public const int MaxLearnedTimerPropIds = 8;

    public string Id { get; init; }
    public string DisplayName { get; init; }
    public BuffCategory Category { get; init; }
    public int Hotbar { get; init; }
    public int Slot { get; init; }
    public uint ActionDid { get; init; }
    public int[]? EffectDids { get; init; }
    public double EarlyRefreshSeconds { get; init; }
    public double CooldownOverrideSeconds { get; init; }
    public bool Enabled { get; init; }
    public double CastAnimationOverrideSeconds { get; init; }
    public BuffExtendMode ExtendMode { get; init; }
    public uint[]? LearnedTimerPropIds { get; init; }
    public double LearnedCastWindupSeconds { get; init; }

    [JsonConstructor]
    public BuffDefinition(
        string Id,
        string DisplayName,
        BuffCategory Category = BuffCategory.Essential,
        int Hotbar = 0,
        int Slot = 1,
        uint ActionDid = 0,
        int[]? EffectDids = null,
        double EarlyRefreshSeconds = 0.0,
        double CooldownOverrideSeconds = 0.0,
        bool Enabled = true,
        double CastAnimationOverrideSeconds = 0.0,
        BuffExtendMode ExtendMode = BuffExtendMode.Standard,
        uint[]? LearnedTimerPropIds = null,
        double LearnedCastWindupSeconds = 0.0)
    {
        this.Id = Id;
        this.DisplayName = DisplayName;
        this.Category = Category;
        this.Hotbar = Hotbar;
        this.Slot = Slot;
        this.ActionDid = ActionDid;
        this.EffectDids = EffectDids;
        this.EarlyRefreshSeconds = EarlyRefreshSeconds;
        this.CooldownOverrideSeconds = CooldownOverrideSeconds;
        this.Enabled = Enabled;
        this.CastAnimationOverrideSeconds = CastAnimationOverrideSeconds;
        this.ExtendMode = ExtendMode;
        this.LearnedTimerPropIds = LearnedTimerPropIds;
        this.LearnedCastWindupSeconds = LearnedCastWindupSeconds;
    }

    public BuffDefinition(
        string id,
        string displayName,
        BuffCategory category,
        int hotbar,
        int slot,
        uint actionDid,
        int[]? effectDids,
        double earlyRefreshSeconds,
        double cooldownOverrideSeconds,
        bool enabled,
        double castAnimationOverrideSeconds,
        BuffExtendMode extendMode)
        : this(
            id,
            displayName,
            category,
            hotbar,
            slot,
            actionDid,
            effectDids,
            earlyRefreshSeconds,
            cooldownOverrideSeconds,
            enabled,
            castAnimationOverrideSeconds,
            extendMode,
            null,
            0.0)
    {
    }

    public bool IsHotbar => Hotbar is >= 1 and <= 20 && Slot is >= 1 and <= 10;
    public bool IsDirectAction => !IsHotbar && ActionDid > 0;
    public bool IsCastConfigured => IsHotbar || IsDirectAction;

    public BuffDefinition Normalize()
    {
        string cleanName = (DisplayName ?? "").Trim();
        if (cleanName.Length > 80)
            cleanName = cleanName[..80].Trim();

        string cleanId = SanitizeId(Id);
        if (string.IsNullOrEmpty(cleanId))
            cleanId = SanitizeId(cleanName);
        if (string.IsNullOrEmpty(cleanId))
            cleanId = "buff";

        if (string.IsNullOrEmpty(cleanName))
            cleanName = cleanId;

        BuffCategory category = Enum.IsDefined(Category) ? Category : BuffCategory.Essential;
        int hb = Math.Clamp(Hotbar, 0, 20);
        int sl = hb > 0 ? Math.Clamp(Slot, 1, 10) : Math.Clamp(Slot, 0, 10);

        double earlyRefresh = double.IsFinite(EarlyRefreshSeconds)
            ? Math.Clamp(Math.Round(EarlyRefreshSeconds, 2), 0.0, 600.0)
            : 0.0;
        double cdOverride = double.IsFinite(CooldownOverrideSeconds)
            ? Math.Clamp(Math.Round(CooldownOverrideSeconds, 2), 0.0, 3600.0)
            : 0.0;
        double animOverride = double.IsFinite(CastAnimationOverrideSeconds)
            ? Math.Clamp(Math.Round(CastAnimationOverrideSeconds, 2), 0.0, 6.0)
            : 0.0;
        BuffExtendMode extendMode = Enum.IsDefined(ExtendMode) ? ExtendMode : BuffExtendMode.Standard;

        int[] normalizedDids = NormalizeEffectDids(EffectDids);
        uint[] normalizedLearnedTimers = NormalizeLearnedTimerPropIds(LearnedTimerPropIds);
        double learnedWindup = double.IsFinite(LearnedCastWindupSeconds)
            ? Math.Clamp(Math.Round(LearnedCastWindupSeconds, 2), 0.0, 6.0)
            : 0.0;

        return new BuffDefinition(
            cleanId,
            cleanName,
            category,
            hb,
            sl,
            ActionDid,
            normalizedDids,
            earlyRefresh,
            cdOverride,
            Enabled,
            animOverride,
            extendMode,
            normalizedLearnedTimers,
            learnedWindup);
    }

    public BuffDefinition DeepCopy() => Normalize();

    public BuffDefinition WithLearnedEffectDid(int effectDid)
    {
        var norm = Normalize();
        if (effectDid <= 0)
            return norm;

        int[] existing = norm.EffectDids ?? Array.Empty<int>();
        if (existing.Length >= MaxEffectDids)
            return norm;

        for (int i = 0; i < existing.Length; i++)
        {
            if (existing[i] == effectDid)
                return norm;
        }

        var next = new int[existing.Length + 1];
        Array.Copy(existing, next, existing.Length);
        next[existing.Length] = effectDid;
        return norm with { EffectDids = next };
    }

    public BuffDefinition WithLearnedTimerPropIds(IEnumerable<uint>? timerIds)
    {
        var norm = Normalize();
        if (timerIds is null)
            return norm;

        uint[] existing = norm.LearnedTimerPropIds ?? Array.Empty<uint>();
        if (existing.Length >= MaxLearnedTimerPropIds)
            return norm;

        var seen = new HashSet<uint>(existing);
        var list = new List<uint>(Math.Min(MaxLearnedTimerPropIds, existing.Length + 4));
        list.AddRange(existing);
        bool added = false;

        foreach (uint tid in timerIds)
        {
            if (list.Count >= MaxLearnedTimerPropIds)
                break;
            if (tid != 0 && seen.Add(tid))
            {
                list.Add(tid);
                added = true;
            }
        }

        return added ? norm with { LearnedTimerPropIds = list.ToArray() } : norm;
    }

    public BuffDefinition WithLearnedCastWindup(double seconds)
    {
        var norm = Normalize();
        if (!double.IsFinite(seconds) || seconds <= 0.0)
            return norm;

        double clamped = Math.Clamp(Math.Round(seconds, 2), 0.0, 6.0);
        if (Math.Abs(clamped - norm.LearnedCastWindupSeconds) < 0.005)
            return norm;

        return norm with { LearnedCastWindupSeconds = clamped };
    }

    public string FormatCastSource()
    {
        if (IsHotbar)
            return string.Create(CultureInfo.InvariantCulture, $"Bar {Hotbar} Slot {Slot}");
        if (IsDirectAction)
            return string.Create(CultureInfo.InvariantCulture, $"Action 0x{ActionDid:X8}");
        return "Unconfigured";
    }

    private static int[] NormalizeEffectDids(int[]? raw)
    {
        if (raw is null || raw.Length == 0)
            return Array.Empty<int>();

        var seen = new HashSet<int>();
        var list = new List<int>(Math.Min(raw.Length, MaxEffectDids));
        for (int i = 0; i < raw.Length && list.Count < MaxEffectDids; i++)
        {
            int did = raw[i];
            if (did > 0 && seen.Add(did))
                list.Add(did);
        }

        return list.Count > 0 ? list.ToArray() : Array.Empty<int>();
    }

    private static uint[] NormalizeLearnedTimerPropIds(uint[]? raw)
    {
        if (raw is null || raw.Length == 0)
            return Array.Empty<uint>();

        var seen = new HashSet<uint>();
        var list = new List<uint>(Math.Min(raw.Length, MaxLearnedTimerPropIds));
        for (int i = 0; i < raw.Length && list.Count < MaxLearnedTimerPropIds; i++)
        {
            uint tid = raw[i];
            if (tid != 0 && seen.Add(tid))
                list.Add(tid);
        }

        return list.Count > 0 ? list.ToArray() : Array.Empty<uint>();
    }

    private static string SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        var sb = new StringBuilder(Math.Min(raw.Length, 64));
        bool lastDash = false;
        foreach (char ch in raw.Trim().ToLowerInvariant())
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                lastDash = false;
            }
            else if ((ch == '-' || ch == '_' || char.IsWhiteSpace(ch)) && !lastDash && sb.Length > 0)
            {
                sb.Append('-');
                lastDash = true;
            }

            if (sb.Length >= 64)
                break;
        }

        int end = sb.Length;
        while (end > 0 && sb[end - 1] == '-')
            end--;

        return end > 0 ? sb.ToString(0, end) : "";
    }
}

public sealed record ActiveBuffObservation(
    int EffectId,
    int EffectDid,
    string Name,
    double? RemainingSeconds,
    double? DurationSeconds,
    bool IsPermanent,
    bool IsPaused,
    bool IsHarmful = false,
    bool IsGuildBuff = false,
    int AblativeReduction = 0,
    uint SpellDid = 0,
    uint SourceDid = 0);

public sealed record ResolvedBuffActionMeta(
    uint ResolvedActionDid,
    uint[]? CooldownTimerPropIds = null,
    uint? ChargePropId = null,
    int SpellPointCost = 0,
    double KnownCooldownSeconds = 0.0,
    bool? SupportsExtend = null,
    bool MetadataReadFailed = false,
    int[]? GrantedEffectDids = null,
    bool IsToggleActiveOnEntity = false)
{
    public ResolvedBuffActionMeta(
        uint resolvedActionDid,
        uint[]? cooldownTimerPropIds,
        uint? chargePropId,
        int spellPointCost,
        double knownCooldownSeconds,
        bool? supportsExtend,
        bool metadataReadFailed)
        : this(resolvedActionDid, cooldownTimerPropIds, chargePropId, spellPointCost, knownCooldownSeconds, supportsExtend, metadataReadFailed, null, false)
    {
    }
}

public sealed record BuffRuntimeStatus(
    BuffDefinition Definition,
    BuffStateKind State,
    CastReadinessKind Readiness,
    double? RemainingSeconds,
    double? DurationSeconds,
    bool IsPermanent,
    int AblativeReduction,
    double CooldownRemainingSeconds,
    int? ChargesRemaining,
    double SnoozeRemainingSeconds,
    double PendingCastRemainingSeconds,
    string MatchedEffectName,
    bool IsPaused = false);

public sealed record QueuedBuffItem(
    BuffRuntimeStatus Status,
    int QueueIndex,
    bool IsActionableNow,
    string ReasonText);

public sealed record CastSequenceState(
    bool Active,
    BuffCategory? CategoryFilter,
    int CastCount,
    int RemainingCount,
    string StatusText,
    double NextCastWaitSeconds);

public sealed record BuffHudSnapshot(
    bool Visible,
    bool SuppressActive,
    string SuppressReason,
    bool PreFightArmed,
    double PreFightRemainingSeconds,
    QueuedBuffItem? PrimaryItem,
    QueuedBuffItem[] Queue,
    BuffRuntimeStatus[] AllStatuses,
    int TotalEnabledCount,
    int ActiveCount,
    int EssentialMissingCount,
    int OptionalMissingCount,
    int PreFightMissingCount,
    double EssentialNewlyExpiredAt,
    bool ShouldPulseBorder,
    double PulseAlpha,
    string StatusLine,
    double GlobalCooldownRemainingSeconds = 0.0,
    bool IsActivelyCasting = false,
    CastSequenceState? CastSequence = null,
    bool CharacterHasExtend = false);

public sealed record CastSelectionResult(
    QueuedBuffItem? Item,
    string Reason);

public sealed class BuffCooldownTracker
{
    public const uint ChargePropUsesRemaining = 0x10002253u;
    public const uint ChargePropChargesRemaining = 0x100041BDu;
    public const uint SpellGlobalCooldownTimerPropId = 0x10001DCEu;
    public const uint ActionGlobalCooldownTimerPropId = 0x10001DCFu;
    public const uint SpellCastStagePropId = 0x10000B7Bu;
    public const uint ActionCurrentEffectStagePropId = 0x10001A79u;
    public const uint ActionHoldDurationPropId = 0x10001B0Au;
    public const double ProgressBarSafetyCapSeconds = 10.0;
    public const double GlobalGateEpsilonSeconds = 0.05;
    public const double DefaultPendingCastGraceSeconds = 2.2;
    public const double DefaultSnoozeSeconds = 60.0;
    public const double MaxServerProjectionSeconds = 30.0;
    public const double ServerCooldownEpsilonSeconds = 0.05;
    public const double DefaultCastWindupBridgeSeconds = 1.25;
    public const double MinCastWindupBridgeSeconds = 0.25;
    public const double MaxCastWindupBridgeSeconds = 4.0;

    private readonly Dictionary<(int Hotbar, int Slot), double> _localHotbarUntil = new();
    private readonly Dictionary<uint, double> _localActionUntil = new();
    private readonly Dictionary<(int Hotbar, int Slot), (double Until, double RecordedAt)> _speculativeHotbarUntil = new();
    private readonly Dictionary<uint, (double Until, double RecordedAt)> _speculativeActionUntil = new();
    private readonly Dictionary<string, (int Hotbar, int Slot, uint ActionDid)> _pendingSpeculativeByBuffId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<uint, double> _serverTimerExpiry = new();
    private readonly Dictionary<uint, ServerTimerObservation> _serverTimerObservations = new();
    private readonly HashSet<uint> _hydratedServerTimers = new();
    private readonly Dictionary<uint, int> _chargeValues = new();
    private readonly HashSet<uint> _everPositiveChargeProps = new();
    private readonly Dictionary<(int Hotbar, int Slot), int> _hotbarItemCharges = new();
    private readonly Dictionary<string, double> _pendingCastUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _snoozeUntil = new(StringComparer.OrdinalIgnoreCase);

    private double _lastServerTimestamp;
    private double _lastServerSampleMono;
    private double _lastHydratedServerSampleMono = double.NegativeInfinity;
    private bool _lastHydrationFailed;

    public bool RequireHydratedTimers { get; set; }

    public double LastHydratedServerSampleMono => _lastHydratedServerSampleMono;
    public double LastGlobalHydratedSampleMono => _lastGlobalHydratedSampleMono;

    public bool TryGetServerTimerObservation(uint timerPropId, out ServerTimerObservation observation) =>
        _serverTimerObservations.TryGetValue(timerPropId, out observation);

    public static uint[] MergeTimerPropIds(uint[]? primary, uint[]? secondary)
    {
        int pLen = primary?.Length ?? 0;
        int sLen = secondary?.Length ?? 0;
        if (pLen == 0 && sLen == 0)
            return Array.Empty<uint>();

        var seen = new HashSet<uint>();
        var list = new List<uint>(pLen + sLen);
        if (primary is not null)
        {
            for (int i = 0; i < primary.Length; i++)
            {
                uint tid = primary[i];
                if (tid != 0 && seen.Add(tid))
                    list.Add(tid);
            }
        }
        if (secondary is not null)
        {
            for (int i = 0; i < secondary.Length; i++)
            {
                uint tid = secondary[i];
                if (tid != 0 && seen.Add(tid))
                    list.Add(tid);
            }
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<uint>();
    }

    public Dictionary<uint, double> SnapshotServerTimerExpiries()
    {
        var copy = new Dictionary<uint, double>(_serverTimerExpiry.Count + 2);
        foreach (var kv in _serverTimerExpiry)
        {
            if (kv.Key != 0 && double.IsFinite(kv.Value) && kv.Value > 0.0)
                copy[kv.Key] = kv.Value;
        }
        if (double.IsFinite(_serverSpellGcdExpiry) && _serverSpellGcdExpiry > 0.0)
            copy[SpellGlobalCooldownTimerPropId] = _serverSpellGcdExpiry;
        if (double.IsFinite(_serverActionGcdExpiry) && _serverActionGcdExpiry > 0.0)
            copy[ActionGlobalCooldownTimerPropId] = _serverActionGcdExpiry;
        return copy;
    }

    // Global Cast Gate state (server GCD timers + server cast/effect stages + progress bar + local animation/GCD floor + post-confirm windup bridge)
    private double _serverSpellGcdExpiry;
    private double _serverActionGcdExpiry;
    private double _lastGlobalServerNow;
    private double _lastGlobalSampleMono;
    private double _lastGlobalHydratedSampleMono = double.NegativeInfinity;
    private int? _spellCastStage;
    private int? _actionEffectStage;
    private bool _progressBarActive;
    private double _progressBarStartedAt = double.NegativeInfinity;
    private double _localAnimationUntil;
    private double _localGcdFloorUntil;
    private string? _windupBridgeBuffId;
    private double _windupBridgeConfirmMono = double.NegativeInfinity;
    private double _windupBridgeUntil = double.NegativeInfinity;
    private uint[]? _windupBridgeTimerPropIds;
    private HashSet<uint>? _windupBridgePostConfirmInactiveTimers;
    private bool _windupBridgeAllowServerGcdRelease = true;

    public void RecordLocalCooldown(int hotbar1, int slot1, uint actionDid, double cooldownSeconds, double now)
    {
        if (!double.IsFinite(cooldownSeconds) || cooldownSeconds <= 0.0 || !double.IsFinite(now))
            return;

        double clamped = Math.Clamp(cooldownSeconds, 0.05, 3600.0);
        double until = now + clamped;

        if (hotbar1 is >= 1 and <= 20 && slot1 is >= 1 and <= 10)
        {
            var key = (hotbar1, slot1);
            if (!_localHotbarUntil.TryGetValue(key, out double existing) || until > existing)
                _localHotbarUntil[key] = until;
        }

        if (actionDid > 0)
        {
            if (!_localActionUntil.TryGetValue(actionDid, out double existing) || until > existing)
                _localActionUntil[actionDid] = until;
        }
    }

    public void RecordSpeculativeCooldown(string buffId, int hotbar1, int slot1, uint actionDid, double cooldownSeconds, double now)
    {
        if (!double.IsFinite(cooldownSeconds) || cooldownSeconds <= 0.0 || !double.IsFinite(now))
            return;

        double clamped = Math.Clamp(cooldownSeconds, 0.05, 3600.0);
        double until = now + clamped;

        if (hotbar1 is >= 1 and <= 20 && slot1 is >= 1 and <= 10)
        {
            var key = (hotbar1, slot1);
            if (!_speculativeHotbarUntil.TryGetValue(key, out var existing) || until > existing.Until)
                _speculativeHotbarUntil[key] = (until, now);
        }

        if (actionDid > 0)
        {
            if (!_speculativeActionUntil.TryGetValue(actionDid, out var existing) || until > existing.Until)
                _speculativeActionUntil[actionDid] = (until, now);
        }

        if (!string.IsNullOrWhiteSpace(buffId))
            _pendingSpeculativeByBuffId[buffId] = (hotbar1, slot1, actionDid);
    }

    public void ConfirmSpeculativeCooldown(string buffId)
    {
        if (!string.IsNullOrWhiteSpace(buffId))
            _pendingSpeculativeByBuffId.Remove(buffId);
    }

    public void ClearSpeculativeCooldown(string buffId)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return;

        if (_pendingSpeculativeByBuffId.Remove(buffId, out var keys))
        {
            if (keys.Hotbar is >= 1 and <= 20 && keys.Slot is >= 1 and <= 10)
                _speculativeHotbarUntil.Remove((keys.Hotbar, keys.Slot));
            if (keys.ActionDid > 0)
                _speculativeActionUntil.Remove(keys.ActionDid);
        }
    }

    public void UpdateServerSnapshot(
        double serverTimestamp,
        IReadOnlyDictionary<uint, double>? timerExpiries,
        IReadOnlyDictionary<uint, int?>? chargeObservations,
        bool hydrationSucceeded,
        double now)
    {
        Dictionary<uint, ServerTimerObservation>? timerObs = null;
        if (timerExpiries is not null)
        {
            timerObs = new Dictionary<uint, ServerTimerObservation>(timerExpiries.Count);
            foreach (var kv in timerExpiries)
            {
                if (kv.Key == 0)
                    continue;
                if (!hydrationSucceeded)
                    timerObs[kv.Key] = ServerTimerObservation.ReadFailed("Timer hydration failed");
                else if (!double.IsFinite(kv.Value))
                    timerObs[kv.Key] = ServerTimerObservation.ReadFailed("Non-finite timer expiry");
                else if (kv.Value > 0.0)
                    timerObs[kv.Key] = ServerTimerObservation.Present(kv.Value);
                else
                    timerObs[kv.Key] = ServerTimerObservation.NotOnCharacter;
            }
        }

        UpdateServerTimerObservations(serverTimestamp, timerObs, chargeObservations, hydrationSucceeded, now);
    }

    public void UpdateServerTimerObservations(
        double serverTimestamp,
        IReadOnlyDictionary<uint, ServerTimerObservation>? timerObservations,
        IReadOnlyDictionary<uint, int?>? chargeObservations,
        bool hydrationSucceeded,
        double now)
    {
        if (double.IsFinite(serverTimestamp) && serverTimestamp > 0.0)
        {
            _lastServerTimestamp = serverTimestamp;
            _lastServerSampleMono = double.IsFinite(now) ? now : 0.0;
        }

        if (hydrationSucceeded && double.IsFinite(now))
        {
            _lastHydratedServerSampleMono = now;
        }

        _lastHydrationFailed = !hydrationSucceeded;

        if (timerObservations is not null)
        {
            foreach (var kv in timerObservations)
            {
                uint tid = kv.Key;
                if (tid == 0)
                    continue;

                var obs = kv.Value;
                if (obs.Kind == ServerTimerStateKind.Present && !double.IsFinite(obs.RawEndsAt))
                    obs = ServerTimerObservation.ReadFailed("Non-finite timer expiry");

                _serverTimerObservations[tid] = obs;
                switch (obs.Kind)
                {
                    case ServerTimerStateKind.Present:
                        if (hydrationSucceeded)
                            _hydratedServerTimers.Add(tid);
                        if (obs.RawEndsAt > 0.0)
                            _serverTimerExpiry[tid] = obs.RawEndsAt;
                        else
                            _serverTimerExpiry.Remove(tid);
                        break;

                    case ServerTimerStateKind.NotOnCharacter:
                        if (hydrationSucceeded)
                            _hydratedServerTimers.Add(tid);
                        _serverTimerExpiry.Remove(tid);
                        break;

                    case ServerTimerStateKind.ReadFailed:
                    default:
                        _hydratedServerTimers.Remove(tid);
                        _serverTimerExpiry.Remove(tid);
                        break;
                }
            }

            // Release active post-confirm windup bridge when:
            // - For unlearned fallback bridges (_windupBridgeAllowServerGcdRelease == true): a post-confirm hydrated tick
            //   observes shared server GCD (> 0.05s), handing off seamlessly to EvaluateGlobalCastGate's GCD tracking.
            // - For delayed-impact personal timers (e.g. Alchemist bottles with 0 shared GCD): a personal/learned timer was
            //   first observed inactive post-confirm (mid-throw) and subsequently transitions to active (> 0.05s) on impact.
            //   (Immediate personal timers that jump at t=0.1s with 0 shared GCD were never inactive post-confirm, so they
            //   do NOT prematurely cut off an in-flight cast animation before the buff lands!)
            if (_windupBridgeBuffId is not null
                && hydrationSucceeded
                && double.IsFinite(serverTimestamp) && serverTimestamp > 0.0
                && double.IsFinite(now) && now > _windupBridgeConfirmMono)
            {
                bool releaseBridge = false;
                if (_windupBridgeAllowServerGcdRelease
                    && ((timerObservations.TryGetValue(SpellGlobalCooldownTimerPropId, out var sgObs)
                            && sgObs.Kind == ServerTimerStateKind.Present
                            && sgObs.RawEndsAt > serverTimestamp + ServerCooldownEpsilonSeconds)
                        || (timerObservations.TryGetValue(ActionGlobalCooldownTimerPropId, out var agObs)
                            && agObs.Kind == ServerTimerStateKind.Present
                            && agObs.RawEndsAt > serverTimestamp + ServerCooldownEpsilonSeconds)))
                {
                    releaseBridge = true;
                }
                else if (_windupBridgeTimerPropIds is { Length: > 0 } bridgeTimers)
                {
                    for (int i = 0; i < bridgeTimers.Length; i++)
                    {
                        uint tid = bridgeTimers[i];
                        if (tid is SpellGlobalCooldownTimerPropId or ActionGlobalCooldownTimerPropId)
                            continue;
                        if (!timerObservations.TryGetValue(tid, out var btObs))
                            continue;

                        if (btObs.Kind == ServerTimerStateKind.NotOnCharacter
                            || (btObs.Kind == ServerTimerStateKind.Present
                                && double.IsFinite(btObs.RawEndsAt)
                                && btObs.RawEndsAt <= serverTimestamp + ServerCooldownEpsilonSeconds))
                        {
                            _windupBridgePostConfirmInactiveTimers ??= new HashSet<uint>();
                            _windupBridgePostConfirmInactiveTimers.Add(tid);
                        }
                        else if (btObs.Kind == ServerTimerStateKind.Present
                            && btObs.RawEndsAt > serverTimestamp + ServerCooldownEpsilonSeconds
                            && _windupBridgePostConfirmInactiveTimers is not null
                            && _windupBridgePostConfirmInactiveTimers.Contains(tid))
                        {
                            releaseBridge = true;
                            break;
                        }
                    }
                }

                if (releaseBridge)
                {
                    ClearCastWindupBridge();
                }
            }
        }

        if (chargeObservations is not null)
        {
            foreach (var kv in chargeObservations)
            {
                if (kv.Key == 0)
                    continue;

                if (kv.Value is int count)
                {
                    _chargeValues[kv.Key] = Math.Max(0, count);
                    if (count > 0)
                        _everPositiveChargeProps.Add(kv.Key);
                }
                else if (hydrationSucceeded && _everPositiveChargeProps.Contains(kv.Key))
                {
                    // Only treat an absent charge property as exhausted if we previously observed it positive.
                    _chargeValues[kv.Key] = 0;
                }
            }
        }
    }

    public void UpdateHotbarItemCharges(
        IReadOnlyDictionary<(int Hotbar, int Slot), int?>? itemCharges,
        bool replaceExisting = true)
    {
        if (replaceExisting)
            _hotbarItemCharges.Clear();

        if (itemCharges is null)
            return;

        foreach (var kv in itemCharges)
        {
            if (kv.Key.Hotbar is < 1 or > 20 || kv.Key.Slot is < 1 or > 10)
                continue;
            if (kv.Value is int count)
                _hotbarItemCharges[kv.Key] = Math.Max(0, count);
            else if (!replaceExisting)
                _hotbarItemCharges.Remove(kv.Key);
        }
    }

    public void RecordPendingCast(string buffId, double now, double graceSeconds = DefaultPendingCastGraceSeconds)
    {
        if (string.IsNullOrWhiteSpace(buffId) || !double.IsFinite(now))
            return;

        double grace = double.IsFinite(graceSeconds) ? Math.Clamp(graceSeconds, 0.1, 15.0) : DefaultPendingCastGraceSeconds;
        _pendingCastUntil[buffId] = now + grace;
    }

    public void ClearPendingCast(string buffId)
    {
        if (!string.IsNullOrWhiteSpace(buffId))
            _pendingCastUntil.Remove(buffId);
    }

    public double GetPendingCastRemaining(string buffId, double now)
    {
        if (string.IsNullOrWhiteSpace(buffId) || !double.IsFinite(now))
            return 0.0;

        if (_pendingCastUntil.TryGetValue(buffId, out double until))
        {
            double rem = until - now;
            if (rem > 0.0)
                return rem;
            _pendingCastUntil.Remove(buffId);
        }

        return 0.0;
    }

    public void Snooze(string buffId, double now, double durationSeconds = DefaultSnoozeSeconds)
    {
        if (string.IsNullOrWhiteSpace(buffId) || !double.IsFinite(now))
            return;

        double dur = double.IsFinite(durationSeconds) ? Math.Clamp(durationSeconds, 1.0, 3600.0) : DefaultSnoozeSeconds;
        _snoozeUntil[buffId] = now + dur;
    }

    public void ClearSnooze(string buffId)
    {
        if (!string.IsNullOrWhiteSpace(buffId))
            _snoozeUntil.Remove(buffId);
    }

    public void ClearAllSnoozes() => _snoozeUntil.Clear();

    public double GetSnoozeRemaining(string buffId, double now)
    {
        if (string.IsNullOrWhiteSpace(buffId) || !double.IsFinite(now))
            return 0.0;

        if (_snoozeUntil.TryGetValue(buffId, out double until))
        {
            double rem = until - now;
            if (rem > 0.0)
                return rem;
            _snoozeUntil.Remove(buffId);
        }

        return 0.0;
    }

    public CastReadinessKind EvaluateReadiness(
        BuffDefinition def,
        ResolvedBuffActionMeta? meta,
        int? currentSelfSp,
        double now,
        out double cooldownRemaining,
        out int? chargesRemaining,
        out double snoozeRemaining,
        out double pendingRemaining)
    {
        ArgumentNullException.ThrowIfNull(def);

        snoozeRemaining = GetSnoozeRemaining(def.Id, now);
        pendingRemaining = GetPendingCastRemaining(def.Id, now);
        ComputeCooldownState(def, meta, now, out cooldownRemaining, out bool cooldownUnreadable);
        chargesRemaining = ComputeObservedCharges(def, meta);

        if (snoozeRemaining > 0.0)
            return CastReadinessKind.Snoozed;

        if (pendingRemaining > 0.0)
            return CastReadinessKind.PendingCast;

        if (!def.IsCastConfigured)
            return CastReadinessKind.Unconfigured;

        if (cooldownRemaining > 0.0)
            return CastReadinessKind.OnCooldown;

        if (cooldownUnreadable)
            return CastReadinessKind.CooldownUnreadable;

        if (chargesRemaining is <= 0)
            return CastReadinessKind.NoCharges;

        if (currentSelfSp is int sp && meta is { SpellPointCost: > 0 } && sp < meta.SpellPointCost)
            return CastReadinessKind.LowSpellPoints;

        return CastReadinessKind.Ready;
    }

    public static bool IsSpellCastingStage(int? spellCastStage) => spellCastStage is > 0;

    public static bool IsActionAnimatingStage(int? actionEffectStage) =>
        actionEffectStage is 1 or 2 or 4 or 6 or 7 or 8 or 9;

    public void UpdateGlobalCastState(
        double serverSpellGcdExpiry,
        double serverActionGcdExpiry,
        double serverNow,
        int? spellCastStage,
        int? actionEffectStage,
        bool progressActive,
        double monotonicNow,
        bool hydrationSucceeded = true)
    {
        double now = double.IsFinite(monotonicNow) ? monotonicNow : 0.0;

        if (hydrationSucceeded && double.IsFinite(serverNow) && serverNow > 0.0)
        {
            _lastGlobalServerNow = serverNow;
            _lastGlobalSampleMono = now;
            _lastGlobalHydratedSampleMono = now;
            _serverSpellGcdExpiry = double.IsFinite(serverSpellGcdExpiry) && serverSpellGcdExpiry > 0.0
                ? serverSpellGcdExpiry
                : 0.0;
            _serverActionGcdExpiry = double.IsFinite(serverActionGcdExpiry) && serverActionGcdExpiry > 0.0
                ? serverActionGcdExpiry
                : 0.0;

            if (_windupBridgeBuffId is not null
                && _windupBridgeAllowServerGcdRelease
                && now > _windupBridgeConfirmMono)
            {
                double spellRem = _serverSpellGcdExpiry > serverNow ? _serverSpellGcdExpiry - serverNow : 0.0;
                double actionRem = _serverActionGcdExpiry > serverNow ? _serverActionGcdExpiry - serverNow : 0.0;
                if (Math.Max(spellRem, actionRem) > GlobalGateEpsilonSeconds)
                {
                    ClearCastWindupBridge();
                }
            }
        }
        else if (hydrationSucceeded)
        {
            if (double.IsFinite(serverSpellGcdExpiry) && serverSpellGcdExpiry <= 0.0)
                _serverSpellGcdExpiry = 0.0;
            if (double.IsFinite(serverActionGcdExpiry) && serverActionGcdExpiry <= 0.0)
                _serverActionGcdExpiry = 0.0;
        }

        if (hydrationSucceeded)
        {
            _spellCastStage = spellCastStage;
            _actionEffectStage = actionEffectStage;
        }

        SetProgressBarActive(progressActive, now);
    }

    public void RecordCastWindupBridge(
        string buffId,
        double confirmMono,
        double windupSeconds,
        IReadOnlyList<uint>? timerPropIds = null,
        bool allowServerGcdRelease = true,
        double? castStartMono = null)
    {
        if (string.IsNullOrWhiteSpace(buffId) || !double.IsFinite(confirmMono))
            return;

        double clamped = double.IsFinite(windupSeconds)
            ? Math.Clamp(windupSeconds, MinCastWindupBridgeSeconds, MaxCastWindupBridgeSeconds)
            : DefaultCastWindupBridgeSeconds;

        double anchorMono = castStartMono is double cs && double.IsFinite(cs)
            ? Math.Min(confirmMono, cs)
            : confirmMono;

        _windupBridgeBuffId = buffId;
        _windupBridgeConfirmMono = confirmMono;
        _windupBridgeUntil = Math.Max(confirmMono, anchorMono + clamped);
        _windupBridgeAllowServerGcdRelease = allowServerGcdRelease;
        _windupBridgePostConfirmInactiveTimers = null;

        if (timerPropIds is { Count: > 0 })
        {
            var list = new List<uint>(timerPropIds.Count);
            var seen = new HashSet<uint>();
            for (int i = 0; i < timerPropIds.Count; i++)
            {
                uint tid = timerPropIds[i];
                if (tid != 0 && seen.Add(tid))
                    list.Add(tid);
            }
            _windupBridgeTimerPropIds = list.Count > 0 ? list.ToArray() : null;
        }
        else
        {
            _windupBridgeTimerPropIds = null;
        }
    }

    public void ClearCastWindupBridge(string? buffId = null)
    {
        if (buffId is null
            || (_windupBridgeBuffId is not null && string.Equals(_windupBridgeBuffId, buffId, StringComparison.OrdinalIgnoreCase)))
        {
            _windupBridgeBuffId = null;
            _windupBridgeConfirmMono = double.NegativeInfinity;
            _windupBridgeUntil = double.NegativeInfinity;
            _windupBridgeTimerPropIds = null;
            _windupBridgePostConfirmInactiveTimers = null;
            _windupBridgeAllowServerGcdRelease = true;
        }
    }

    public bool HasActiveCastWindupBridge(double monotonicNow)
    {
        if (_windupBridgeBuffId is null || !double.IsFinite(_windupBridgeUntil) || !double.IsFinite(monotonicNow))
            return false;

        return (_windupBridgeUntil - monotonicNow) > GlobalGateEpsilonSeconds;
    }

    public bool IsCastWindupBridgeActiveFor(string buffId, double monotonicNow) =>
        !string.IsNullOrWhiteSpace(buffId)
        && _windupBridgeBuffId is not null
        && string.Equals(_windupBridgeBuffId, buffId, StringComparison.OrdinalIgnoreCase)
        && HasActiveCastWindupBridge(monotonicNow);

    public void SetProgressBarActive(bool active, double monotonicNow)
    {
        double now = double.IsFinite(monotonicNow) ? monotonicNow : 0.0;
        if (active)
        {
            if (!_progressBarActive)
            {
                _progressBarActive = true;
                _progressBarStartedAt = now;
            }
            else if (double.IsFinite(_progressBarStartedAt) && (now - _progressBarStartedAt) >= ProgressBarSafetyCapSeconds)
            {
                // 10.0s safety cap so a missed OnProgressStop can never wedge the global cast gate.
                _progressBarActive = false;
                _progressBarStartedAt = double.NegativeInfinity;
            }
        }
        else
        {
            _progressBarActive = false;
            _progressBarStartedAt = double.NegativeInfinity;
        }
    }

    public void RecordGlobalCastStarted(double monotonicNow, double animationDelaySeconds, double gcdFloorSeconds)
    {
        if (!double.IsFinite(monotonicNow))
            return;

        if (double.IsFinite(animationDelaySeconds) && animationDelaySeconds > 0.0)
        {
            double animUntil = monotonicNow + Math.Clamp(animationDelaySeconds, 0.0, 6.0);
            if (animUntil > _localAnimationUntil)
                _localAnimationUntil = animUntil;
        }

        if (double.IsFinite(gcdFloorSeconds) && gcdFloorSeconds > 0.0)
        {
            double gcdUntil = monotonicNow + Math.Clamp(gcdFloorSeconds, 0.0, 3.0);
            if (gcdUntil > _localGcdFloorUntil)
                _localGcdFloorUntil = gcdUntil;
        }
    }

    public double LastServerSpellGcdExpiry => _serverSpellGcdExpiry;
    public double LastServerActionGcdExpiry => _serverActionGcdExpiry;

    public bool IsServerCastAndGcdClear(double monotonicNow)
    {
        if (IsActivelyCasting(monotonicNow))
            return false;

        ComputeGlobalTimers(monotonicNow, out double serverSpellGcdRem, out double serverActionGcdRem, out _, out _);
        return Math.Max(serverSpellGcdRem, serverActionGcdRem) <= GlobalGateEpsilonSeconds;
    }

    public bool HasActiveServerGcdJump(double baselineSpellExpiry, double baselineActionExpiry, double monotonicNow)
    {
        ComputeGlobalTimers(monotonicNow, out double serverSpellGcdRem, out double serverActionGcdRem, out _, out _);
        bool spellJumped = serverSpellGcdRem > GlobalGateEpsilonSeconds
            && _serverSpellGcdExpiry > baselineSpellExpiry + GlobalGateEpsilonSeconds;
        bool actionJumped = serverActionGcdRem > GlobalGateEpsilonSeconds
            && _serverActionGcdExpiry > baselineActionExpiry + GlobalGateEpsilonSeconds;
        return spellJumped || actionJumped;
    }

    public bool IsActivelyCasting(double monotonicNow)
    {
        double now = double.IsFinite(monotonicNow) ? monotonicNow : 0.0;
        bool progressStillActive = _progressBarActive
            && double.IsFinite(_progressBarStartedAt)
            && (now - _progressBarStartedAt) < ProgressBarSafetyCapSeconds;
        return IsSpellCastingStage(_spellCastStage)
            || IsActionAnimatingStage(_actionEffectStage)
            || progressStillActive;
    }

    public double GetGlobalCooldownRemaining(double monotonicNow)
    {
        ComputeGlobalTimers(monotonicNow, out double serverSpellGcdRem, out double serverActionGcdRem, out double localAnimRem, out double localGcdFloorRem);
        double maxRem = Math.Max(Math.Max(serverSpellGcdRem, serverActionGcdRem), Math.Max(localAnimRem, localGcdFloorRem));
        return maxRem > GlobalGateEpsilonSeconds ? maxRem : 0.0;
    }

    public (bool CanCastNow, double WaitSeconds, string Reason) EvaluateGlobalCastGate(double monotonicNow)
    {
        double now = double.IsFinite(monotonicNow) ? monotonicNow : 0.0;
        ComputeGlobalTimers(now, out double serverSpellGcdRem, out double serverActionGcdRem, out double localAnimRem, out double localGcdFloorRem);

        double serverGcdRem = Math.Max(serverSpellGcdRem, serverActionGcdRem);
        double maxTimerRem = Math.Max(Math.Max(serverGcdRem, localAnimRem), localGcdFloorRem);

        if (IsActivelyCasting(now))
        {
            double wait = maxTimerRem > GlobalGateEpsilonSeconds ? maxTimerRem : 0.2;
            return (false, wait, "Casting...");
        }

        if (_windupBridgeBuffId is not null)
        {
            double bridgeRem = double.IsFinite(_windupBridgeUntil) && _windupBridgeUntil > now
                ? _windupBridgeUntil - now
                : 0.0;
            if (bridgeRem > GlobalGateEpsilonSeconds)
            {
                return (false, Math.Max(bridgeRem, maxTimerRem), "Casting...");
            }

            ClearCastWindupBridge();
        }

        if (maxTimerRem > GlobalGateEpsilonSeconds)
        {
            string reason;
            if (serverGcdRem >= localAnimRem && serverGcdRem >= localGcdFloorRem)
                reason = string.Create(CultureInfo.InvariantCulture, $"GCD {serverGcdRem:0.0}s");
            else if (localAnimRem >= localGcdFloorRem)
                reason = string.Create(CultureInfo.InvariantCulture, $"Animation {localAnimRem:0.0}s");
            else
                reason = string.Create(CultureInfo.InvariantCulture, $"GCD {localGcdFloorRem:0.0}s");

            return (false, maxTimerRem, reason);
        }

        return (true, 0.0, "");
    }

    private void ComputeGlobalTimers(
        double monotonicNow,
        out double serverSpellGcdRem,
        out double serverActionGcdRem,
        out double localAnimRem,
        out double localGcdFloorRem)
    {
        double now = double.IsFinite(monotonicNow) ? monotonicNow : 0.0;
        serverSpellGcdRem = 0.0;
        serverActionGcdRem = 0.0;

        if (_lastGlobalServerNow > 0.0)
        {
            double elapsed = now > _lastGlobalSampleMono
                ? Math.Min(now - _lastGlobalSampleMono, MaxServerProjectionSeconds)
                : 0.0;
            double serverNow = _lastGlobalServerNow + elapsed;
            if (_serverSpellGcdExpiry > serverNow)
                serverSpellGcdRem = _serverSpellGcdExpiry - serverNow;
            if (_serverActionGcdExpiry > serverNow)
                serverActionGcdRem = _serverActionGcdExpiry - serverNow;
        }

        localAnimRem = _localAnimationUntil > now ? _localAnimationUntil - now : 0.0;
        localGcdFloorRem = _localGcdFloorUntil > now ? _localGcdFloorUntil - now : 0.0;
    }

    public void Reset()
    {
        _localHotbarUntil.Clear();
        _localActionUntil.Clear();
        _speculativeHotbarUntil.Clear();
        _speculativeActionUntil.Clear();
        _pendingSpeculativeByBuffId.Clear();
        _serverTimerExpiry.Clear();
        _serverTimerObservations.Clear();
        _hydratedServerTimers.Clear();
        _chargeValues.Clear();
        _everPositiveChargeProps.Clear();
        _hotbarItemCharges.Clear();
        _pendingCastUntil.Clear();
        _snoozeUntil.Clear();
        _lastServerTimestamp = 0.0;
        _lastServerSampleMono = 0.0;
        _lastHydratedServerSampleMono = double.NegativeInfinity;
        _lastHydrationFailed = false;
        _serverSpellGcdExpiry = 0.0;
        _serverActionGcdExpiry = 0.0;
        _lastGlobalServerNow = 0.0;
        _lastGlobalSampleMono = 0.0;
        _lastGlobalHydratedSampleMono = double.NegativeInfinity;
        _spellCastStage = null;
        _actionEffectStage = null;
        _progressBarActive = false;
        _progressBarStartedAt = double.NegativeInfinity;
        _localAnimationUntil = 0.0;
        _localGcdFloorUntil = 0.0;
        ClearCastWindupBridge();
    }

    private void ComputeCooldownState(BuffDefinition def, ResolvedBuffActionMeta? meta, double now, out double remaining, out bool unreadable)
    {
        remaining = 0.0;
        unreadable = false;
        if (!double.IsFinite(now))
            return;

        // 1. Explicit local cooldowns (user CooldownOverrideSeconds or direct RecordLocalCooldown calls)
        if (def.IsHotbar
            && _localHotbarUntil.TryGetValue((def.Hotbar, def.Slot), out double hbUntil)
            && hbUntil > now)
        {
            remaining = Math.Max(remaining, hbUntil - now);
        }

        if (def.ActionDid > 0
            && _localActionUntil.TryGetValue(def.ActionDid, out double actUntil)
            && actUntil > now)
        {
            remaining = Math.Max(remaining, actUntil - now);
        }

        if (meta is { ResolvedActionDid: > 0 }
            && meta.ResolvedActionDid != def.ActionDid
            && _localActionUntil.TryGetValue(meta.ResolvedActionDid, out double resUntil)
            && resUntil > now)
        {
            remaining = Math.Max(remaining, resUntil - now);
        }

        if (meta is { MetadataReadFailed: true })
        {
            unreadable = true;
            return;
        }

        // 2. Authoritative hydrated server cooldown timers (3-way: NotOnCharacter / Present / ReadFailed)
        bool allServerTimersHydrated = false;
        uint[] timerIds = MergeTimerPropIds(meta?.CooldownTimerPropIds, def.LearnedTimerPropIds);
        if (timerIds.Length > 0)
        {
            bool hasServerClock = _lastServerTimestamp > 0.0;
            double serverNow = 0.0;
            if (hasServerClock)
            {
                double elapsed = now > _lastServerSampleMono
                    ? Math.Min(now - _lastServerSampleMono, MaxServerProjectionSeconds)
                    : 0.0;
                serverNow = _lastServerTimestamp + elapsed;
            }

            bool hasAnyTimerId = false;
            bool allHydrated = true;
            for (int i = 0; i < timerIds.Length; i++)
            {
                uint tid = timerIds[i];
                if (tid == 0)
                    continue;
                hasAnyTimerId = true;

                if (_serverTimerObservations.TryGetValue(tid, out var obs))
                {
                    switch (obs.Kind)
                    {
                        case ServerTimerStateKind.ReadFailed:
                            allHydrated = false;
                            unreadable = true;
                            break;

                        case ServerTimerStateKind.Present:
                            if (!_hydratedServerTimers.Contains(tid))
                                allHydrated = false;
                            if (!hasServerClock)
                            {
                                if (obs.RawEndsAt > 0.0)
                                    unreadable = true;
                            }
                            else if (obs.RawEndsAt > serverNow + ServerCooldownEpsilonSeconds)
                            {
                                remaining = Math.Max(remaining, obs.RawEndsAt - serverNow);
                            }
                            break;

                        case ServerTimerStateKind.NotOnCharacter:
                            if (!_hydratedServerTimers.Contains(tid))
                                allHydrated = false;
                            break;
                    }
                }
                else
                {
                    allHydrated = false;
                    if (RequireHydratedTimers || _lastHydrationFailed)
                        unreadable = true;
                }
            }

            allServerTimersHydrated = hasAnyTimerId && allHydrated && hasServerClock && !unreadable;
        }

        // 3. Speculative local cooldowns (only if explicitly recorded via RecordSpeculativeCooldown)
        if (def.IsHotbar
            && _speculativeHotbarUntil.TryGetValue((def.Hotbar, def.Slot), out var specHb)
            && specHb.Until > now
            && !(allServerTimersHydrated && _lastServerSampleMono >= specHb.RecordedAt))
        {
            remaining = Math.Max(remaining, specHb.Until - now);
        }

        if (def.ActionDid > 0
            && _speculativeActionUntil.TryGetValue(def.ActionDid, out var specAct)
            && specAct.Until > now
            && !(allServerTimersHydrated && _lastServerSampleMono >= specAct.RecordedAt))
        {
            remaining = Math.Max(remaining, specAct.Until - now);
        }

        if (meta is { ResolvedActionDid: > 0 }
            && meta.ResolvedActionDid != def.ActionDid
            && _speculativeActionUntil.TryGetValue(meta.ResolvedActionDid, out var specRes)
            && specRes.Until > now
            && !(allServerTimersHydrated && _lastServerSampleMono >= specRes.RecordedAt))
        {
            remaining = Math.Max(remaining, specRes.Until - now);
        }
    }

    private int? ComputeObservedCharges(BuffDefinition def, ResolvedBuffActionMeta? meta)
    {
        if (meta?.ChargePropId is uint explicitProp && explicitProp != 0)
        {
            return _chargeValues.TryGetValue(explicitProp, out int explicitCount)
                ? explicitCount
                : null;
        }

        if (def.IsHotbar && _hotbarItemCharges.TryGetValue((def.Hotbar, def.Slot), out int itemCharges))
            return itemCharges;

        return null;
    }
}
