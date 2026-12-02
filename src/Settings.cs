using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace VoK.BuffBot;

public sealed class Settings
{
    public const int MaxBuffCount = 64;
    public const double DefaultHudX = 0.82;
    public const double DefaultHudY = 0.16;
    public const int DefaultHudOpacity = 210;
    public const int DefaultFontSizePixels = 14;
    public const double DefaultEarlyRefreshSeconds = 12.0;
    public const double DefaultLongBuffEarlyRefreshSeconds = 25.0;
    public const double DefaultPendingCastGraceSeconds = 2.2;
    public const double DefaultPreFightWindowSeconds = 30.0;
    public const double DefaultSnoozeSeconds = 60.0;
    public const double DefaultGlobalCooldownFloorSeconds = 0.0;
    public const double DefaultCastAnimationDelaySeconds = 0.0;
    public const double DefaultCastRetryIntervalSeconds = 0.5;
    public const int DefaultMaxRetriesPerBuff = 10;
    public const int CurrentCooldownTimingSchemaVersion = 2;

    public static readonly HotkeyBinding DefaultCastNextUnifiedHotkey = new(0x42, true, true, false); // Ctrl+Shift+B

    public bool PluginEnabled { get; set; } = true;
    public bool HudEnabled { get; set; } = true;
    public HudDisplayStyle HudStyle { get; set; } = HudDisplayStyle.CompactPill;
    public bool AutoHideWhenAllActive { get; set; } = false;
    public double HudX { get; set; } = DefaultHudX;
    public double HudY { get; set; } = DefaultHudY;
    public int HudOpacity { get; set; } = DefaultHudOpacity;
    public int FontSizePixels { get; set; } = DefaultFontSizePixels;
    public bool ExcludeFromCapture { get; set; } = true;
    public UiTheme Theme { get; set; } = UiTheme.EberronGold;
    public bool SuppressInTown { get; set; } = true;
    public bool SuppressWhileDead { get; set; } = true;
    public bool HideGuildShipBuffsInPicker { get; set; } = true;
    public double EarlyRefreshSeconds { get; set; } = DefaultEarlyRefreshSeconds;
    public double LongBuffEarlyRefreshSeconds { get; set; } = DefaultLongBuffEarlyRefreshSeconds;
    public double PendingCastGraceSeconds { get; set; } = DefaultPendingCastGraceSeconds;
    public double PreFightWindowSeconds { get; set; } = DefaultPreFightWindowSeconds;
    public double SnoozeSeconds { get; set; } = DefaultSnoozeSeconds;
    public bool ShowOptionalOnHud { get; set; } = true;
    public bool UnifiedHotkeyIncludesOptional { get; set; } = true;
    public bool UnifiedHotkeyIncludesPreFightWhenArmed { get; set; } = true;
    public bool SoundOnEssentialExpire { get; set; } = false;
    public bool AutoLearnEffectDids { get; set; } = true;

    public HotkeyBinding CastNextUnifiedHotkey { get; set; } = DefaultCastNextUnifiedHotkey;
    public HotkeyBinding CastNextEssentialHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding CastNextOptionalHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding CastNextPreFightHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding SnoozeCurrentHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding TogglePluginHotkey { get; set; } = HotkeyBinding.Empty;

    public double GlobalCooldownFloorSeconds { get; set; } = DefaultGlobalCooldownFloorSeconds;
    public double CastAnimationDelaySeconds { get; set; } = DefaultCastAnimationDelaySeconds;
    public int CooldownTimingSchemaVersion { get; set; } = CurrentCooldownTimingSchemaVersion;
    public double CastRetryIntervalSeconds { get; set; } = DefaultCastRetryIntervalSeconds;
    public int MaxRetriesPerBuff { get; set; } = DefaultMaxRetriesPerBuff;
    public bool RespectGlobalCooldownOnSingleCast { get; set; } = true;
    public bool StopCastAllOnUserAction { get; set; } = true;
    public bool SingleButtonCastAll { get; set; } = true;
    public HotkeyBinding CastAllHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding CastAllEssentialHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding CastAllOptionalHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding CastAllPreFightHotkey { get; set; } = HotkeyBinding.Empty;
    public HotkeyBinding CancelCastAllHotkey { get; set; } = HotkeyBinding.Empty;

    public BuffDefinition[] Buffs { get; set; } = Array.Empty<BuffDefinition>();

    public Settings Copy()
    {
        var copy = new Settings
        {
            PluginEnabled = PluginEnabled,
            HudEnabled = HudEnabled,
            HudStyle = HudStyle,
            AutoHideWhenAllActive = AutoHideWhenAllActive,
            HudX = HudX,
            HudY = HudY,
            HudOpacity = HudOpacity,
            FontSizePixels = FontSizePixels,
            ExcludeFromCapture = ExcludeFromCapture,
            Theme = Theme,
            SuppressInTown = SuppressInTown,
            SuppressWhileDead = SuppressWhileDead,
            HideGuildShipBuffsInPicker = HideGuildShipBuffsInPicker,
            EarlyRefreshSeconds = EarlyRefreshSeconds,
            LongBuffEarlyRefreshSeconds = LongBuffEarlyRefreshSeconds,
            PendingCastGraceSeconds = PendingCastGraceSeconds,
            PreFightWindowSeconds = PreFightWindowSeconds,
            SnoozeSeconds = SnoozeSeconds,
            ShowOptionalOnHud = ShowOptionalOnHud,
            UnifiedHotkeyIncludesOptional = UnifiedHotkeyIncludesOptional,
            UnifiedHotkeyIncludesPreFightWhenArmed = UnifiedHotkeyIncludesPreFightWhenArmed,
            SoundOnEssentialExpire = SoundOnEssentialExpire,
            AutoLearnEffectDids = AutoLearnEffectDids,
            CastNextUnifiedHotkey = NormalizeHotkey(CastNextUnifiedHotkey),
            CastNextEssentialHotkey = NormalizeHotkey(CastNextEssentialHotkey),
            CastNextOptionalHotkey = NormalizeHotkey(CastNextOptionalHotkey),
            CastNextPreFightHotkey = NormalizeHotkey(CastNextPreFightHotkey),
            SnoozeCurrentHotkey = NormalizeHotkey(SnoozeCurrentHotkey),
            TogglePluginHotkey = NormalizeHotkey(TogglePluginHotkey),
            GlobalCooldownFloorSeconds = GlobalCooldownFloorSeconds,
            CastAnimationDelaySeconds = CastAnimationDelaySeconds,
            CooldownTimingSchemaVersion = CooldownTimingSchemaVersion,
            CastRetryIntervalSeconds = CastRetryIntervalSeconds,
            MaxRetriesPerBuff = MaxRetriesPerBuff,
            RespectGlobalCooldownOnSingleCast = RespectGlobalCooldownOnSingleCast,
            StopCastAllOnUserAction = StopCastAllOnUserAction,
            SingleButtonCastAll = SingleButtonCastAll,
            CastAllHotkey = NormalizeHotkey(CastAllHotkey),
            CastAllEssentialHotkey = NormalizeHotkey(CastAllEssentialHotkey),
            CastAllOptionalHotkey = NormalizeHotkey(CastAllOptionalHotkey),
            CastAllPreFightHotkey = NormalizeHotkey(CastAllPreFightHotkey),
            CancelCastAllHotkey = NormalizeHotkey(CancelCastAllHotkey),
            Buffs = CloneBuffs(Buffs)
        };
        copy.Validate();
        return copy;
    }

    public void Validate()
    {
        if (!Enum.IsDefined(HudStyle)) HudStyle = HudDisplayStyle.CompactPill;
        if (!Enum.IsDefined(Theme)) Theme = UiTheme.EberronGold;

        HudX = double.IsFinite(HudX) ? Math.Clamp(HudX, 0.0, 1.0) : DefaultHudX;
        HudY = double.IsFinite(HudY) ? Math.Clamp(HudY, 0.0, 1.0) : DefaultHudY;
        HudOpacity = Math.Clamp(HudOpacity, HudPresentation.MinOpacity, HudPresentation.MaxOpacity);
        FontSizePixels = Math.Clamp(FontSizePixels, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels);

        EarlyRefreshSeconds = double.IsFinite(EarlyRefreshSeconds)
            ? Math.Clamp(Math.Round(EarlyRefreshSeconds, 2), 0.0, 300.0)
            : DefaultEarlyRefreshSeconds;
        LongBuffEarlyRefreshSeconds = double.IsFinite(LongBuffEarlyRefreshSeconds)
            ? Math.Clamp(Math.Round(LongBuffEarlyRefreshSeconds, 2), 0.0, 600.0)
            : DefaultLongBuffEarlyRefreshSeconds;
        PendingCastGraceSeconds = double.IsFinite(PendingCastGraceSeconds)
            ? Math.Clamp(Math.Round(PendingCastGraceSeconds, 2), 0.3, 10.0)
            : DefaultPendingCastGraceSeconds;
        PreFightWindowSeconds = double.IsFinite(PreFightWindowSeconds)
            ? Math.Clamp(Math.Round(PreFightWindowSeconds, 2), 5.0, 180.0)
            : DefaultPreFightWindowSeconds;
        SnoozeSeconds = double.IsFinite(SnoozeSeconds)
            ? Math.Clamp(Math.Round(SnoozeSeconds, 2), 5.0, 600.0)
            : DefaultSnoozeSeconds;
        GlobalCooldownFloorSeconds = double.IsFinite(GlobalCooldownFloorSeconds)
            ? Math.Clamp(Math.Round(GlobalCooldownFloorSeconds, 2), 0.0, 3.0)
            : DefaultGlobalCooldownFloorSeconds;
        CastAnimationDelaySeconds = double.IsFinite(CastAnimationDelaySeconds)
            ? Math.Clamp(Math.Round(CastAnimationDelaySeconds, 2), 0.0, 4.0)
            : DefaultCastAnimationDelaySeconds;
        CastRetryIntervalSeconds = double.IsFinite(CastRetryIntervalSeconds)
            ? Math.Clamp(Math.Round(CastRetryIntervalSeconds, 2), 0.25, 2.0)
            : DefaultCastRetryIntervalSeconds;
        MaxRetriesPerBuff = Math.Clamp(MaxRetriesPerBuff, 2, 30);

        CastNextUnifiedHotkey = NormalizeHotkey(CastNextUnifiedHotkey);
        CastNextEssentialHotkey = NormalizeHotkey(CastNextEssentialHotkey);
        CastNextOptionalHotkey = NormalizeHotkey(CastNextOptionalHotkey);
        CastNextPreFightHotkey = NormalizeHotkey(CastNextPreFightHotkey);
        SnoozeCurrentHotkey = NormalizeHotkey(SnoozeCurrentHotkey);
        TogglePluginHotkey = NormalizeHotkey(TogglePluginHotkey);
        CastAllHotkey = NormalizeHotkey(CastAllHotkey);
        CastAllEssentialHotkey = NormalizeHotkey(CastAllEssentialHotkey);
        CastAllOptionalHotkey = NormalizeHotkey(CastAllOptionalHotkey);
        CastAllPreFightHotkey = NormalizeHotkey(CastAllPreFightHotkey);
        CancelCastAllHotkey = NormalizeHotkey(CancelCastAllHotkey);

        Buffs = NormalizeBuffs(Buffs);
    }

    private static BuffDefinition[] CloneBuffs(BuffDefinition[]? source)
    {
        if (source is null || source.Length == 0)
            return Array.Empty<BuffDefinition>();

        var result = new BuffDefinition[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            result[i] = source[i] is null
                ? new BuffDefinition("buff", "Unnamed Buff").Normalize()
                : source[i].DeepCopy();
        }
        return result;
    }

    private static BuffDefinition[] NormalizeBuffs(BuffDefinition[]? source)
    {
        if (source is null || source.Length == 0)
            return Array.Empty<BuffDefinition>();

        var list = new List<BuffDefinition>(Math.Min(source.Length, MaxBuffCount));
        var usedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < source.Length && list.Count < MaxBuffCount; i++)
        {
            var raw = source[i];
            if (raw is null)
                continue;

            var norm = raw.Normalize();
            string uniqueId = norm.Id;
            int suffix = 2;
            while (!usedIds.Add(uniqueId))
            {
                uniqueId = string.Create(CultureInfo.InvariantCulture, $"{norm.Id}-{suffix++}");
            }

            list.Add(uniqueId == norm.Id ? norm : norm with { Id = uniqueId });
        }

        return list.Count > 0 ? list.ToArray() : Array.Empty<BuffDefinition>();
    }

    private static HotkeyBinding NormalizeHotkey(HotkeyBinding? binding) =>
        binding is null || binding.VirtualKey <= 0 || binding.VirtualKey > 0xFE || HotkeyMatcher.IsModifierKey(binding.VirtualKey)
            ? HotkeyBinding.Empty
            : binding with { };
}

public sealed class SettingsStore
{
    private const int MaxKeySegmentLength = 64;
    private static long _tempSequence;
    private readonly Action<string>? _onWarning;

    private static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public string DirectoryPath { get; }
    public string ConfigPath => Path.Combine(DirectoryPath, "buff-bot.json");
    public string CharactersDirectory => Path.Combine(DirectoryPath, "characters");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public SettingsStore(string directory)
        : this(directory, null)
    {
    }

    public SettingsStore(string directory, Action<string>? onWarning)
    {
        DirectoryPath = directory;
        _onWarning = onWarning;
        Directory.CreateDirectory(directory);
    }

    public static string? BuildCharacterKey(string? serverName, string? characterName)
    {
        string trimmedName = (characterName ?? "").Trim();
        if (string.IsNullOrEmpty(trimmedName) || IsPlaceholderCharacterName(trimmedName))
            return null;

        string charPart = SanitizeFilenameSegment(trimmedName);
        if (string.IsNullOrEmpty(charPart))
            return null;

        string serverPart = SanitizeFilenameSegment(serverName);
        if (string.IsNullOrEmpty(serverPart))
            serverPart = "default";

        string combined = $"{serverPart}_{charPart}";
        return GuardReservedFilename(combined);
    }

    public string GetCharacterConfigPath(string characterKey)
    {
        string safeKey = SanitizeFilenameSegment(characterKey, MaxKeySegmentLength * 2 + 1);
        if (string.IsNullOrEmpty(safeKey))
            throw new ArgumentException("Character key must contain at least one safe filename character.", nameof(characterKey));

        safeKey = GuardReservedFilename(safeKey);
        return Path.Combine(CharactersDirectory, safeKey + ".json");
    }

    public Settings Load()
    {
        if (!File.Exists(ConfigPath))
        {
            var defaults = new Settings();
            Save(defaults);
            return defaults;
        }

        return LoadExistingOrRecover(ConfigPath);
    }

    public Settings? TryLoadExisting() =>
        File.Exists(ConfigPath) ? LoadExistingOrRecover(ConfigPath) : null;

    public void Save(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SaveToPath(ConfigPath, settings);
    }

    public Settings LoadForCharacter(string characterKey)
    {
        string charPath = GetCharacterConfigPath(characterKey);
        Settings shared = Load();
        if (File.Exists(charPath))
        {
            Settings loaded = LoadExistingOrRecover(charPath);
            loaded.Theme = shared.Theme;
            loaded.Validate();
            return loaded;
        }

        Settings seeded = shared.Copy();
        seeded.Validate();
        SaveToPath(charPath, seeded);
        return seeded;
    }

    public void SaveForCharacter(string characterKey, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string charPath = GetCharacterConfigPath(characterKey);
        SaveToPath(charPath, settings);

        if (File.Exists(ConfigPath))
        {
            Settings shared = LoadExistingOrRecover(ConfigPath);
            if (shared.Theme != settings.Theme)
            {
                shared.Theme = settings.Theme;
                SaveToPath(ConfigPath, shared);
            }
        }
        else
        {
            var shared = new Settings { Theme = settings.Theme };
            SaveToPath(ConfigPath, shared);
        }
    }

    private Settings LoadExistingOrRecover(string targetPath)
    {
        try
        {
            string raw = File.ReadAllText(targetPath, Encoding.UTF8);
            using var doc = JsonDocument.Parse(raw);
            bool hasSchemaVersion = false;
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Name.Equals(nameof(Settings.CooldownTimingSchemaVersion), StringComparison.OrdinalIgnoreCase))
                    {
                        hasSchemaVersion = true;
                        break;
                    }
                }
            }

            var settings = doc.Deserialize<Settings>(Json);
            if (settings is not null)
            {
                if (!hasSchemaVersion)
                    settings.CooldownTimingSchemaVersion = 0;

                if (settings.CooldownTimingSchemaVersion < Settings.CurrentCooldownTimingSchemaVersion)
                {
                    if (Math.Abs(settings.GlobalCooldownFloorSeconds - 1.0) < 0.001)
                        settings.GlobalCooldownFloorSeconds = Settings.DefaultGlobalCooldownFloorSeconds;
                    if (Math.Abs(settings.CastAnimationDelaySeconds - 1.25) < 0.001)
                        settings.CastAnimationDelaySeconds = Settings.DefaultCastAnimationDelaySeconds;
                    settings.CooldownTimingSchemaVersion = Settings.CurrentCooldownTimingSchemaVersion;
                }

                settings.Validate();
                return settings;
            }
        }
        catch (JsonException)
        {
            // Corrupt JSON: quarantine to .corrupt and return defaults.
        }

        string backupPath = BackupCorruptFile(targetPath);
        _onWarning?.Invoke(
            $"Corrupt settings file '{Path.GetFileName(targetPath)}' backed up to '{Path.GetFileName(backupPath)}'; loaded defaults.");
        var fresh = new Settings();
        fresh.Validate();
        return fresh;
    }

    private static void SaveToPath(string targetPath, Settings settings)
    {
        settings.Validate();
        string? parent = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(parent))
            Directory.CreateDirectory(parent);

        string temporary = string.Create(
            CultureInfo.InvariantCulture,
            $"{targetPath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Json), Encoding.UTF8);
            File.Move(temporary, targetPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
            catch
            {
                // Best-effort cleanup of temp file.
            }
            throw;
        }
    }

    private static string BackupCorruptFile(string targetPath)
    {
        string backupPath = targetPath + ".corrupt";
        if (File.Exists(backupPath))
        {
            backupPath = string.Create(
                CultureInfo.InvariantCulture,
                $"{targetPath}.{Environment.ProcessId}.corrupt");
            while (File.Exists(backupPath))
            {
                long seq = Interlocked.Increment(ref _tempSequence);
                backupPath = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{targetPath}.{Environment.ProcessId}.{seq}.corrupt");
            }
        }

        try
        {
            File.Move(targetPath, backupPath, overwrite: false);
        }
        catch (IOException) when (File.Exists(targetPath))
        {
            long seq = Interlocked.Increment(ref _tempSequence);
            backupPath = string.Create(
                CultureInfo.InvariantCulture,
                $"{targetPath}.{Environment.ProcessId}.{seq}.corrupt");
            File.Move(targetPath, backupPath, overwrite: false);
        }

        return backupPath;
    }

    private static bool IsPlaceholderCharacterName(string trimmedName) =>
        string.Equals(trimmedName, "Self", StringComparison.OrdinalIgnoreCase)
        || trimmedName.StartsWith("Player 0x", StringComparison.OrdinalIgnoreCase)
        || trimmedName.StartsWith("Member ", StringComparison.OrdinalIgnoreCase);

    private static string GuardReservedFilename(string segment)
    {
        if (WindowsReservedNames.Contains(segment))
            return "char_" + segment;

        return segment;
    }

    private static string SanitizeFilenameSegment(string? raw, int maxLength = MaxKeySegmentLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        var sb = new StringBuilder(Math.Min(raw.Length, maxLength));
        bool lastUnderscore = false;
        foreach (char c in raw.Trim())
        {
            bool safe = (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '-';

            if (safe)
            {
                sb.Append(c);
                lastUnderscore = false;
            }
            else if (!lastUnderscore && sb.Length > 0)
            {
                sb.Append('_');
                lastUnderscore = true;
            }

            if (sb.Length >= maxLength)
                break;
        }

        int end = sb.Length;
        while (end > 0 && sb[end - 1] == '_')
            end--;

        int start = 0;
        while (start < end && (sb[start] == '_' || sb[start] == '-'))
            start++;

        string result = start < end ? sb.ToString(start, end - start) : "";
        return string.IsNullOrEmpty(result) ? "" : GuardReservedFilename(result);
    }
}

public static class SettingsInput
{
    public static bool TryFontSize(string? text, out int value) =>
        TryIntRange(text, HudPresentation.MinFontSizePixels, HudPresentation.MaxFontSizePixels, out value);

    public static bool TryOpacity(string? text, out int value) =>
        TryIntRange(text, HudPresentation.MinOpacity, HudPresentation.MaxOpacity, out value);

    public static bool TryIntRange(string? text, int min, int max, out int value) =>
        int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
        && value >= min && value <= max;

    public static bool TryDoubleRange(string? text, double min, double max, out double value) =>
        double.TryParse((text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && double.IsFinite(value) && value >= min && value <= max;
}
