using System;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VoK.Sdk;
using VoK.Sdk.Ddo;
using VoK.Sdk.Events;
using VoK.Sdk.Properties;

namespace VoK.BuffBot;

internal sealed class Dh5BuffEngine : IDisposable
{
    // Exact DDO .dat PropertyIDs
    internal const uint WeenieNamePropertyId = 0x0000011Cu;
    internal const uint NameQualifiedPropertyId = 0x100018AAu;
    internal const uint EffectNamePropertyId = 0x1000048Du;
    internal const uint EffectDurationPropertyId = 0x10000907u;
    internal const uint EffectIsInstantaneousPropertyId = 0x10000A46u;
    internal const uint EffectIsHarmfulPropertyId = 0x10000A49u;
    internal const uint DeathLifeStatePropertyId = 0x10000E0Cu;
    internal const uint DeathSoulStoneIdPropertyId = 0x10001868u;
    internal const uint EffectIsGuildBuffPropertyId = 0x1000B046u;

    internal const uint SpellPropertyId = 0x100011AFu;
    internal const uint SpellArrayPropertyId = 0x100011ADu;
    internal const uint SpellMasterPropertyId = 0x100011CBu;
    internal const uint SpellSelectorPropertyId = 0x10002CB1u;
    internal const uint SpellChoiceArrayPropertyId = 0x10002CB2u;
    internal const uint UsageActionDidPropertyId = 0x10001AE9u;
    internal const uint InventoryQuantityPropertyId = 0x10000026u;
    internal const uint ItemChargesPropertyId = 0x100018E4u;
    internal const uint ItemMaxChargesPropertyId = 0x100018ECu;
    internal const uint EffectOnSpellEffectsPropertyId = 0x10000A8Du;
    internal const uint EffectOnExecutionEffectsPropertyId = 0x10001D75u;
    internal const uint EffectOnUseEffectsPropertyId = 0x10000A1Cu;
    internal const uint EffectEntryPropertyId = 0x10000909u;
    internal const uint EffectDidPropertyId = 0x10000919u;
    internal const uint EnhancementCellFeatPropertyId = 0x10005CFDu;
    internal const uint EnhancementCellFeatArrayPropertyId = 0x10005CFBu;
    internal const uint FeatPropertyId = 0x10001801u;
    internal const uint FeatBaseFeatPropertyId = 0x10001809u;
    internal const uint FeatGrantedSpellPropertyId = 0x1000354Du;
    internal const uint FeatGrantedSpellsArrayPropertyId = 0x100087D6u;

    internal const uint ActionNameStringInfoPropertyId = 0x10001A56u;
    internal const uint ActionTargetTypePropertyId = 0x10001A4Cu;
    internal const uint ActionIsTogglePropertyId = 0x10001AE5u;
    internal const uint ActionIsActivePropertyId = 0x10001AE6u;
    internal const uint ActionTogglePropertyNamePropId = 0x10001D47u;
    internal const uint ActionIsHarmfulPropertyId = 0x1000275Cu;
    internal const uint ActionSpCostPropertyId = 0x10003BE4u;
    internal const uint SpellSpCostOverridePropertyId = 0x10002078u;

    internal const uint ActionCooldownTimer1PropertyId = 0x10001DCAu;
    internal const uint ActionCooldownTimer2PropertyId = 0x10001DC6u;
    internal const uint ActionCooldownTimer3PropertyId = 0x10001DC7u;
    internal const uint ActionCooldownDuration1PropertyId = 0x10001DCBu;
    internal const uint ActionCooldownDuration2PropertyId = 0x10001DCCu;
    internal const uint ActionCooldownDuration3PropertyId = 0x10001DCDu;

    internal const uint FeatActivationCounterNamePropertyId = 0x10002253u;
    internal const uint ActionRequiredNonZeroPropId = 0x100041BDu;

    internal const uint GrantedFeatArrayPropertyId = 0x10001510u;
    internal const uint AdvancementFeatArrayPropertyId = 0x10002125u;
    internal const uint GrantedFeatPropertyId = 0x10001516u;
    internal const uint AdvancementFeatPropertyId = 0x100012EBu;
    internal const uint AdvancementGrsFeatTrainedPropertyId = 0x100025BEu;
    internal const uint FeatList1PropertyId = 0x100015EFu;
    internal const uint FeatList2PropertyId = 0x100015F0u;
    internal const uint AdvancementSpellPropertyId = 0x100012E8u;
    internal const uint AdvancementGrsSpellTrainedPropertyId = 0x100025BDu;
    internal const uint StartingSpellPreparedEntryPropertyId = 0x10001891u;
    internal const uint AdvancementSpellArrayPropertyId = 0x10001529u;

    internal const uint FeatMetamagicExtendPropId = 0x1000203Du;
    internal const uint FeatMetamagicExtendActivePropId = 0x10002048u;
    internal const uint SpellMetamagicFlagsPropId = 0x1000204Cu;
    internal const uint FeatMetamagicFlagsPropId = 0x1000204Du;
    internal const uint ExtendSpellFeatDid = 0x70002EDEu;
    internal const uint ImprovedExtendSpellFeatDid = 0x7000D0F3u;

    private const uint WeaponSetShortcutType = 18u;
    private const uint StandardChatChannel = 0x04u;
    private const uint MbIconAsterisk = 0x00000040u;

    private const int LifeStateDead = 2;
    private const int LifeStateIncapacitated = 3;
    private const int LifeStateAlive = 4;

    // 0x10001A4C Action_TargetType bitmask flags (PropertyType=14 IBitFieldProperty over TargetType)
    private const int TargetTypeFriendMask = 0x1;
    private const int TargetTypeSelfMask = 0x2;
    private const int TargetTypeFoeMask = 0x4;
    private const int TargetTypeUndeadFriendMask = 0x200000;
    private const int TargetTypeUndeadFoeMask = 0x400000;

    private const int TickIntervalMs = 200;
    private const int FastSequenceTickMs = 100;
    private const int SaveDebounceMs = 250;
    private const double ExpectedDispatchWindowSeconds = 0.50;
    private const double StartSequenceInputGuardSeconds = 0.25;
    private const double DispatchInputGuardSeconds = 0.20;
    private const int VkEscape = 0x1B;
    private const double EffectLearningWindowSeconds = 3.0;
    private const double ErrorLogCooldownSeconds = 30.0;
    private const int MaxMetadataCacheEntries = 2048;
    private const int MaxEffectWeenieCacheEntries = 1024;
    private const int MaxEffectDialogCacheEntries = 512;
    private const int MaxItemEntityMetaCacheEntries = 256;
    private const int MaxKnownTimerExpiryEntries = 512;
    private const int MaxErrorCooldownEntries = 64;
    private const int MaxPendingLearnEntries = 16;
    private const int MaxRecordedManualCasts = 16;
    private const double RecordCorrelationWindowSeconds = 4.5;
    private const double RecordInactivityTimeoutSeconds = 300.0;
    private const double MinLearnedWindupSeconds = 0.30;
    private const double MaxLearnedWindupSeconds = 4.0;

    private const string DefaultBuildScanStatus = "Click 'Scan Build, Trees, Feats & Hotbars' to browse your character's abilities.";
    private const string DefaultActiveScanStatus = "Click 'Refresh Active Buffs' to capture buffs currently running on your character.";

    internal enum BuildAbilityCategory
    {
        Hotbar = 0,
        Spell = 1,
        Enhancement = 2,
        Feat = 3
    }

    internal sealed record ResolvedActionMetadata(
        uint SourceDid,
        uint ResolvedActionDid,
        string Name,
        uint[] CooldownTimerPropIds,
        uint? ChargePropId,
        double BaseCooldownSeconds,
        int SpCost,
        bool IsActive,
        bool IsToggle,
        bool IsHarmful,
        int? TargetType,
        bool? SupportsExtend = null,
        bool MetadataReadFailed = false,
        int[]? GrantedEffectDids = null,
        uint? TogglePropertyId = null);

    internal sealed record BuildAbilityEntry(
        BuildAbilityCategory Category,
        string Name,
        string SourceLabel,
        int Hotbar,
        int Slot,
        uint ActionDid,
        double BaseCooldownSeconds,
        int SpCost,
        bool IsHarmful,
        bool IsToggle,
        int? TargetType,
        string SearchText);

    internal sealed record ActiveBuffCandidate(
        int EffectId,
        int EffectDid,
        string Name,
        double? RemainingSeconds,
        double? DurationSeconds,
        bool IsPermanent,
        bool IsGuildBuff,
        bool IsHarmful,
        uint SpellDid,
        int MatchedHotbar,
        int MatchedSlot,
        uint MatchedActionDid,
        string MatchedSourceLabel);

    private sealed record PendingSave(Settings Settings, string? CharacterKey);

    private sealed record EffectDialogInfo(uint SpellDid, uint SourceDid);

    private sealed record CachedEffectStaticInfo(
        string Name,
        bool IsHarmful,
        bool IsGuildBuff,
        double? WeenieDurationSeconds,
        bool IsInstantaneous = false);

    private sealed record LiveEffectState(
        ActiveBuffObservation Observation,
        double? SampledRemainingSeconds,
        double SampledAtMono);

    private sealed record EffectDurationHint(double RemainingSeconds, double OriginalDuration, bool IsPaused, double UpdatedAtMono);

    private sealed record PendingLearnCast(string BuffId, double DispatchedAt, ActiveBuffObservation[] BaselineEffects);

    private sealed record CachedHotbarItemMeta(uint ResolvedDid, string DisplayName, uint? WeenieId);

    private sealed class WatchedCastContext
    {
        public double CastMono;
        public double CastServerTs;
        public int Bar1;
        public int Slot1;
        public ulong ItemIid;
        public uint ReferenceDid;
        public uint ResolvedDid;
        public string? BuffId;
        public int Epoch;
        public Dictionary<uint, double> BaselineTimerExpiries = new();
        public List<uint> DiscoveredTimerPropIds = new();
        public bool EffectLanded;
        public volatile bool CompletedAllProbes;
        public RecordedManualCast? RecordedCast;
    }

    private sealed class RecordedManualCast
    {
        public double CastMono;
        public int Bar1;
        public int Slot1;
        public ulong ItemIid;
        public uint ReferenceDid;
        public uint ResolvedDid;
        public string ResolvedName = "";
        public Dictionary<int, double> BaselineEffectRemByDid = new();
        public List<uint> DiscoveredTimerPropIds = new();
        public string? MatchedBuffId;
        public double LastMatchedEffectMono = double.NegativeInfinity;
        public HashSet<int> MatchedEffectDids = new();
    }

    private readonly record struct HotbarSlotMeta(
        uint Bar0,
        uint Slot0,
        uint ShortcutType,
        uint ReferenceDid,
        ulong ItemIid,
        ushort MetamagicsOn,
        ushort MetamagicsOff);

    private sealed record WorldSnapshot(
        ulong? CharacterId,
        string? ServerName,
        string? SelfName,
        bool InTown,
        bool IsDead,
        int? SelfSpellPoints,
        double ServerTimestamp,
        bool SelfHydrationSucceeded,
        Dictionary<uint, ServerTimerObservation>? SelfCooldownObservations,
        Dictionary<uint, int?>? SelfChargeObservations,
        ActiveBuffObservation[]? ActiveEffects,
        bool EffectsSeededOk = false,
        double ServerSpellGcdExpiry = 0.0,
        double ServerActionGcdExpiry = 0.0,
        int? SpellCastStage = null,
        int? ActionEffectStage = null,
        bool SelfEntityHasExtend = false,
        bool? BuildHasExtendRefreshed = null,
        Dictionary<uint, bool>? SelfToggleStates = null,
        Dictionary<(int Bar1, int Slot1), int?>? HotbarItemCharges = null);

    private readonly IDdoGameDataProvider _data;
    private readonly IDdoEventProvider _events;
    private readonly SettingsStore _store;
    private readonly BuffQueueEngine _queue = new();
    private readonly BuffCooldownTracker _cooldowns = new() { RequireHydratedTimers = true };
    private readonly HotkeyMatcher _hotkeys = new();
    private readonly ConcurrentDictionary<uint, ResolvedActionMetadata> _actionMetaCache = new();
    private readonly ConcurrentDictionary<int, CachedEffectStaticInfo> _effectStaticCache = new();
    private readonly ConcurrentDictionary<int, EffectDialogInfo> _effectDialogByEffectId = new();
    private readonly ConcurrentDictionary<int, EffectDialogInfo> _effectDialogByDid = new();
    private readonly ConcurrentDictionary<int, EffectDurationHint> _effectDurationHints = new();
    private readonly ConcurrentDictionary<ulong, CachedHotbarItemMeta> _itemEntityMetaCache = new();
    private readonly ConcurrentDictionary<uint, double> _knownTimerExpiries = new();
    private readonly ConcurrentDictionary<string, long> _errorLogTimestamps = new(StringComparer.Ordinal);
    private readonly Dictionary<int, LiveEffectState> _liveEffectsById = new();
    private readonly Dictionary<uint, bool> _selfToggleStates = new();
    private readonly List<PendingLearnCast> _pendingLearnCasts = new();
    private readonly List<RecordedManualCast> _recordedManualCasts = new();
    private readonly HashSet<string> _recordedBuffIdsThisSession = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly object _diskLock = new();
    private readonly object _logLock = new();
    private readonly Timer _tickTimer;
    private readonly Timer _saveTimer;

    private Settings _settings;
    private Settings _publishedSettings;
    private BuffHudSnapshot _hudSnapshot;
    private FrozenDictionary<(int Bar1, int Slot1), uint> _hotbarDidMap = FrozenDictionary<(int Bar1, int Slot1), uint>.Empty;
    private FrozenDictionary<(int Bar1, int Slot1), HotbarSlotMeta> _hotbarSlotMetaMap = FrozenDictionary<(int Bar1, int Slot1), HotbarSlotMeta>.Empty;
    private BuildAbilityEntry[] _scannedBuildAbilities = Array.Empty<BuildAbilityEntry>();
    private ActiveBuffCandidate[] _activeBuffCandidates = Array.Empty<ActiveBuffCandidate>();
    private string _buildScanStatus = DefaultBuildScanStatus;
    private string _activeScanStatus = DefaultActiveScanStatus;
    private string? _activeCharacterKey;
    private ulong? _activeProfileCharacterId;
    private const int MaxStartupEffectSeedAttempts = 3;
    private const double StartupEffectSeedRetryIntervalSeconds = 1.0;

    private ulong? _character;
    private ulong? _effectsSeededForCharId;
    private int _effectsSeedAttempts;
    private double _lastEffectsSeedAttemptMono = double.NegativeInfinity;
    private bool _effectsSeedFinalized;
    private bool _inTown;
    private bool _isDead;
    private int? _selfSpellPoints;
    private bool _selfEntityHasExtend;
    private bool _buildHasExtend;
    private int _buildExtendDirty = 1;
    private int _hotbarMapDirty = 1;
    private int _hotbarHasExtend;
    private volatile bool _characterHasExtend;
    private bool _progressBarActive;
    private double _progressBarDeadline = double.NegativeInfinity;
    private bool _fastTimerActive;
    private double _ignoreUserInputUntil = double.NegativeInfinity;
    private int _expectedDispatchHotbar;
    private int _expectedDispatchSlot;
    private uint _expectedDispatchActionDid;
    private string? _expectedDispatchBuffId;
    private double _expectedDispatchUntil = double.NegativeInfinity;
    private PendingSave? _pendingSave;
    private string _lastActionMessage = "Ready";
    private double _lastEssentialExpireSoundAt = double.NegativeInfinity;
    private long _clockOffsetBits;
    private int _settingsRevision;
    private int _sessionEpoch;
    private int _tickRunning;
    private int _buildScanRunning;
    private int _activeScanRunning;
    private volatile bool _isRecordingBuffRoutine;
    private int _recordedBuffCountThisSession;
    private double _recordLastActivityMono = double.NegativeInfinity;
    private long _watchedCastProbeGen;
    private CancellationTokenSource? _watchedCastProbeCts;
    private WatchedCastContext? _activeWatchedCast;
    private Task _lastWatchedCastProbeTask = Task.CompletedTask;
    private volatile bool _hotkeyCaptureActive;
    private volatile bool _disposed;

    internal int PostCastProbeDelay1Ms { get; set; } = 250;
    internal int PostCastProbeDelay2Ms { get; set; } = 1350;

    internal static double MonotonicNow => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    internal double ClockOffsetSeconds
    {
        get => BitConverter.Int64BitsToDouble(Volatile.Read(ref _clockOffsetBits));
        set => Volatile.Write(ref _clockOffsetBits, BitConverter.DoubleToInt64Bits(double.IsFinite(value) ? value : 0.0));
    }

    internal double CurrentNow => MonotonicNow + ClockOffsetSeconds;

    internal string Folder => _store.DirectoryPath;
    internal int SettingsRevision => Volatile.Read(ref _settingsRevision);
    internal int SessionEpoch => Volatile.Read(ref _sessionEpoch);
    internal int ActionMetaCacheCount => _actionMetaCache.Count;
    internal string? ActiveCharacterKey => Volatile.Read(ref _activeCharacterKey);
    internal bool IsBuildScanRunning => Volatile.Read(ref _buildScanRunning) != 0;
    internal bool IsActiveScanRunning => Volatile.Read(ref _activeScanRunning) != 0;
    internal bool IsRecordingBuffRoutine => _isRecordingBuffRoutine;
    internal int RecordedBuffCountThisSession => Volatile.Read(ref _recordedBuffCountThisSession);
    internal string BuildScanStatus => Volatile.Read(ref _buildScanStatus);
    internal string ActiveScanStatus => Volatile.Read(ref _activeScanStatus);
    internal string LastActionMessage => Volatile.Read(ref _lastActionMessage);
    internal bool CharacterHasExtend => _characterHasExtend;
    internal Task WaitForWatchedCastProbeAsync() => Volatile.Read(ref _lastWatchedCastProbeTask);

    internal bool? GetBuffSupportsExtend(string buffId)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return null;

        Settings s = ReadSettingsSnapshot();
        BuffDefinition? def = null;
        for (int i = 0; i < s.Buffs.Length; i++)
        {
            if (string.Equals(s.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
            {
                def = s.Buffs[i];
                break;
            }
        }
        if (def is null)
            return null;

        uint lookupDid = def.ActionDid;
        if (lookupDid == 0 && def.IsHotbar)
        {
            var map = Volatile.Read(ref _hotbarDidMap);
            map.TryGetValue((def.Hotbar, def.Slot), out lookupDid);
        }

        if (lookupDid == 0)
            return null;

        return _actionMetaCache.TryGetValue(lookupDid, out var cached)
            ? cached.SupportsExtend
            : null;
    }

    internal bool HotkeyCaptureActive
    {
        get => _hotkeyCaptureActive;
        set => _hotkeyCaptureActive = value;
    }

    public Dh5BuffEngine(IDdoGameDataProvider data, IDdoEventProvider events, string folder)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _store = new SettingsStore(folder, Log);

        Settings initial;
        lock (_diskLock)
        {
            initial = _store.Load();
        }
        initial.Validate();
        _settings = initial;
        _publishedSettings = initial;
        _hudSnapshot = _queue.Evaluate(
            initial.Buffs,
            Array.Empty<ActiveBuffObservation>(),
            initial,
            _cooldowns,
            inTown: false,
            isDead: false,
            monotonicNow: CurrentNow);

        SubscribeEvents();

        _saveTimer = new Timer(_ => FlushPendingSave(), null, Timeout.Infinite, Timeout.Infinite);
        _tickTimer = new Timer(_ => _ = RunScheduledTickAsync(), null, TickIntervalMs, TickIntervalMs);
    }

    internal Settings ReadSettingsSnapshot() => Volatile.Read(ref _publishedSettings);
    internal Settings GetSettings() => ReadSettingsSnapshot().Copy();
    internal BuffHudSnapshot GetHudSnapshot() => Volatile.Read(ref _hudSnapshot);
    internal BuildAbilityEntry[] GetScannedBuildAbilities() => Volatile.Read(ref _scannedBuildAbilities);
    internal ActiveBuffCandidate[] GetActiveBuffCandidates() => Volatile.Read(ref _activeBuffCandidates);

    internal void SaveSettings(Settings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        lock (_gate)
        {
            if (_disposed)
                return;

            var copy = updated.Copy();
            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }
    }

    internal void SaveHudPosition(double normalizedX, double normalizedY)
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            var copy = _settings.Copy();
            copy.HudX = double.IsFinite(normalizedX) ? Math.Clamp(normalizedX, 0.0, 1.0) : Settings.DefaultHudX;
            copy.HudY = double.IsFinite(normalizedY) ? Math.Clamp(normalizedY, 0.0, 1.0) : Settings.DefaultHudY;
            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }
    }

    internal void ResetHudPosition()
    {
        SaveHudPosition(Settings.DefaultHudX, Settings.DefaultHudY);
        SetLastActionMessage("Micro-HUD position reset to default.");
    }

    internal void AddOrUpdateBuff(BuffDefinition buff)
    {
        ArgumentNullException.ThrowIfNull(buff);
        var norm = buff.Normalize();

        if (norm.IsHotbar && norm.ExtendMode == BuffExtendMode.Standard && CharacterHasExtend)
        {
            BuffExtendMode liveExtend = ResolveInitialExtendModeForHotbar(norm.Hotbar, norm.Slot);
            if (liveExtend != BuffExtendMode.Standard)
                norm = norm with { ExtendMode = liveExtend };
        }

        lock (_gate)
        {
            if (_disposed)
                return;

            var copy = _settings.Copy();
            var list = new List<BuffDefinition>(copy.Buffs);
            int existingIdx = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, norm.Id, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(
                        BuffEffectMatcher.NormalizeBuffName(list[i].DisplayName),
                        BuffEffectMatcher.NormalizeBuffName(norm.DisplayName),
                        StringComparison.Ordinal))
                {
                    existingIdx = i;
                    break;
                }
            }

            if (existingIdx >= 0)
            {
                var existing = list[existingIdx];
                var mergedDids = MergeEffectDids(existing.EffectDids, norm.EffectDids);
                var mergedLearnedTimers = BuffCooldownTracker.MergeTimerPropIds(existing.LearnedTimerPropIds, norm.LearnedTimerPropIds);
                double mergedWindup = norm.LearnedCastWindupSeconds > 0.0
                    ? norm.LearnedCastWindupSeconds
                    : existing.LearnedCastWindupSeconds;
                BuffExtendMode mergedExtend = norm.ExtendMode != BuffExtendMode.Standard
                    ? norm.ExtendMode
                    : existing.ExtendMode;
                list[existingIdx] = norm with
                {
                    Id = existing.Id,
                    EffectDids = mergedDids,
                    Hotbar = norm.IsHotbar ? norm.Hotbar : existing.Hotbar,
                    Slot = norm.IsHotbar ? norm.Slot : existing.Slot,
                    ActionDid = norm.ActionDid > 0 ? norm.ActionDid : existing.ActionDid,
                    ExtendMode = mergedExtend,
                    LearnedTimerPropIds = mergedLearnedTimers,
                    LearnedCastWindupSeconds = mergedWindup
                };
            }
            else
            {
                if (list.Count >= Settings.MaxBuffCount)
                {
                    SetLastActionMessage($"Maximum of {Settings.MaxBuffCount} watched buffs reached.");
                    return;
                }
                list.Add(norm);
            }

            copy.Buffs = list.ToArray();
            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }

        SetLastActionMessage($"Added '{norm.DisplayName}' to {norm.Category.DisplayName()}.");
    }

    internal void RemoveBuff(string buffId)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return;

        lock (_gate)
        {
            if (_disposed)
                return;

            var copy = _settings.Copy();
            var list = new List<BuffDefinition>(copy.Buffs.Length);
            for (int i = 0; i < copy.Buffs.Length; i++)
            {
                if (!string.Equals(copy.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                    list.Add(copy.Buffs[i]);
            }

            if (list.Count == copy.Buffs.Length)
                return;

            copy.Buffs = list.ToArray();
            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }
    }

    internal void MoveBuff(string buffId, int direction)
    {
        if (string.IsNullOrWhiteSpace(buffId) || direction == 0)
            return;

        lock (_gate)
        {
            if (_disposed)
                return;

            var copy = _settings.Copy();
            var list = new List<BuffDefinition>(copy.Buffs);
            int idx = list.FindIndex(b => string.Equals(b.Id, buffId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
                return;

            var cat = list[idx].Category;
            int step = direction < 0 ? -1 : 1;
            int swapIdx = -1;
            for (int j = idx + step; j >= 0 && j < list.Count; j += step)
            {
                if (list[j].Category == cat)
                {
                    swapIdx = j;
                    break;
                }
            }

            if (swapIdx < 0)
                return;

            (list[idx], list[swapIdx]) = (list[swapIdx], list[idx]);
            copy.Buffs = list.ToArray();
            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }
    }

    internal void SetBuffCategory(string buffId, BuffCategory category)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return;

        lock (_gate)
        {
            if (_disposed)
                return;

            var copy = _settings.Copy();
            bool changed = false;
            for (int i = 0; i < copy.Buffs.Length; i++)
            {
                if (string.Equals(copy.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                {
                    if (copy.Buffs[i].Category != category)
                    {
                        copy.Buffs[i] = copy.Buffs[i] with { Category = category };
                        changed = true;
                    }
                    break;
                }
            }

            if (!changed)
                return;

            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }
    }

    internal void SetBuffEnabled(string buffId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return;

        lock (_gate)
        {
            if (_disposed)
                return;

            var copy = _settings.Copy();
            bool changed = false;
            for (int i = 0; i < copy.Buffs.Length; i++)
            {
                if (string.Equals(copy.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                {
                    if (copy.Buffs[i].Enabled != enabled)
                    {
                        copy.Buffs[i] = copy.Buffs[i] with { Enabled = enabled };
                        changed = true;
                    }
                    break;
                }
            }

            if (!changed)
                return;

            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }
    }

    internal void SetBuffCastAnimationOverride(string buffId, double seconds)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return;

        double clamped = double.IsFinite(seconds) ? Math.Clamp(Math.Round(seconds, 2), 0.0, 6.0) : 0.0;
        lock (_gate)
        {
            if (_disposed)
                return;

            var copy = _settings.Copy();
            bool changed = false;
            for (int i = 0; i < copy.Buffs.Length; i++)
            {
                if (string.Equals(copy.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                {
                    if (Math.Abs(copy.Buffs[i].CastAnimationOverrideSeconds - clamped) > 0.001)
                    {
                        copy.Buffs[i] = copy.Buffs[i] with { CastAnimationOverrideSeconds = clamped };
                        changed = true;
                    }
                    break;
                }
            }

            if (!changed)
                return;

            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }
    }

    internal (bool Accepted, string Message) SetBuffExtendMode(string buffId, BuffExtendMode mode)
    {
        if (_disposed)
            return (false, "Plugin disposed.");
        if (string.IsNullOrWhiteSpace(buffId))
            return (false, "No buff specified.");

        BuffExtendMode normalizedMode = Enum.IsDefined(mode) ? mode : BuffExtendMode.Standard;
        BuffDefinition? targetDef = null;
        BuffExtendMode previousMode = BuffExtendMode.Standard;
        bool hasExtend = CharacterHasExtend;

        lock (_gate)
        {
            if (_disposed)
                return (false, "Plugin disposed.");

            hasExtend = _characterHasExtend;
            int idx = FindBuffIndexLocked(buffId);
            if (idx >= 0)
            {
                targetDef = _settings.Buffs[idx].Normalize();
                previousMode = targetDef.ExtendMode;
            }
        }

        if (targetDef is null)
            return (false, $"Buff '{buffId}' not found.");

        if (normalizedMode != BuffExtendMode.Standard && !hasExtend)
        {
            const string refuseNoFeat = "Cannot set Extend: this character does not have the Extend Spell feat.";
            SetLastActionMessage(refuseNoFeat);
            return (false, refuseNoFeat);
        }

        ResolvedBuffActionMeta? meta = BuildResolvedBuffMeta(targetDef);
        if (normalizedMode == BuffExtendMode.AlwaysOn && meta?.SupportsExtend == false)
        {
            string refuseUnsupported = $"Cannot set Extend: '{targetDef.DisplayName}' does not accept Extend Spell.";
            SetLastActionMessage(refuseUnsupported);
            return (false, refuseUnsupported);
        }

        lock (_gate)
        {
            if (_disposed)
                return (false, "Plugin disposed.");

            var copy = _settings.Copy();
            int idx = -1;
            for (int i = 0; i < copy.Buffs.Length; i++)
            {
                if (string.Equals(copy.Buffs[i].Id, targetDef.Id, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            if (idx < 0)
                return (false, $"Buff '{buffId}' not found.");

            copy.Buffs[idx] = (copy.Buffs[idx] with { ExtendMode = normalizedMode }).Normalize();
            targetDef = copy.Buffs[idx];
            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }

        // Immediately sync DDO's hotbar slot metamagic override when CharacterHasExtend && IsHotbar.
        // When transitioning from AlwaysOn/AlwaysOff -> Standard, explicitly clear bit 0x0001 while preserving other metamagics.
        if (targetDef.IsHotbar && CharacterHasExtend && (normalizedMode != BuffExtendMode.Standard || previousMode != BuffExtendMode.Standard))
        {
            SyncHotbarExtendSlot(targetDef.Hotbar, targetDef.Slot, normalizedMode);
        }

        string okMsg = $"Set Extend for '{targetDef.DisplayName}' to {normalizedMode.DisplayName()}.";
        SetLastActionMessage(okMsg);
        return (true, okMsg);
    }

    private BuffExtendMode ResolveInitialExtendModeForHotbar(int hotbar1, int slot1)
    {
        if (!CharacterHasExtend || hotbar1 is < 1 or > 20 || slot1 is < 1 or > 10)
            return BuffExtendMode.Standard;

        var slotMap = Volatile.Read(ref _hotbarSlotMetaMap);
        if (slotMap.TryGetValue((hotbar1, slot1), out var cached)
            && IsValidMetamagicHotbarSlot(cached.ItemIid, cached.ShortcutType, cached.ReferenceDid))
        {
            return MetamagicHelper.ReadExtendModeFromHotbar(cached.MetamagicsOn, cached.MetamagicsOff);
        }

        try
        {
            IHotbarSlot? live = FindLiveHotbarSlot(hotbar1, slot1);
            if (live is not null && IsValidMetamagicHotbarSlot(live.ItemIid, live.ShortcutType, live.ReferenceDid))
                return MetamagicHelper.ReadExtendModeFromHotbar(live.MetamagicsOn, live.MetamagicsOff);
        }
        catch
        {
        }

        return BuffExtendMode.Standard;
    }

    private void EnsureHotbarExtendForCast(BuffDefinition def, ResolvedBuffActionMeta? meta)
    {
        // Strict hard gate: NEVER call SetHotbarShortcut when CharacterHasExtend is false,
        // when buff is not bound to a hotbar slot, when mode is Standard (preserve manual hotbar),
        // or when AlwaysOn is requested on an ability known not to accept Extend.
        if (!CharacterHasExtend || !def.IsHotbar || def.ExtendMode == BuffExtendMode.Standard)
            return;

        if (def.ExtendMode == BuffExtendMode.AlwaysOn && meta?.SupportsExtend == false)
            return;

        SyncHotbarExtendSlot(def.Hotbar, def.Slot, def.ExtendMode);
    }

    private void SyncHotbarExtendSlot(int hotbar1, int slot1, BuffExtendMode mode)
    {
        if (!CharacterHasExtend || hotbar1 is < 1 or > 20 || slot1 is < 1 or > 10)
            return;

        try
        {
            IHotbarSlot? slot = FindLiveHotbarSlot(hotbar1, slot1);
            if (slot is null || !IsValidMetamagicHotbarSlot(slot.ItemIid, slot.ShortcutType, slot.ReferenceDid))
                return;

            if (MetamagicHelper.HotbarMatchesExtendMode(slot.MetamagicsOn, slot.MetamagicsOff, mode))
                return;

            var (newOn, newOff) = MetamagicHelper.ComputeHotbarMetamagicsForExtend(slot.MetamagicsOn, slot.MetamagicsOff, mode);
            if (newOn == slot.MetamagicsOn && newOff == slot.MetamagicsOff)
                return;

            // Guard _ignoreUserInputUntil before & after SetHotbarShortcut so it never self-cancels CastSequence.
            lock (_gate)
            {
                if (_disposed)
                    return;
                _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, CurrentNow + DispatchInputGuardSeconds);
            }

            _ = _data.SetHotbarShortcut(slot.Bar, slot.Slot, slot.ShortcutType, slot.ReferenceDid, newOn, newOff);
            Volatile.Write(ref _hotbarMapDirty, 1);

            lock (_gate)
            {
                if (!_disposed)
                    _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, CurrentNow + DispatchInputGuardSeconds);
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("hotbar-extend-sync", ex);
        }
    }

    private IHotbarSlot? FindLiveHotbarSlot(int hotbar1, int slot1)
    {
        IHotbarSlot[]? slots = _data.GetHotbarMap();
        if (slots is null || slots.Length == 0)
            return null;

        uint bar0 = (uint)(hotbar1 - 1);
        uint slot0 = (uint)(slot1 - 1);
        for (int i = 0; i < slots.Length; i++)
        {
            var s = slots[i];
            if (s is not null && s.Bar == bar0 && s.Slot == slot0)
                return s;
        }
        return null;
    }

    private static bool IsValidMetamagicHotbarSlot(ulong itemIid, uint shortcutType, uint referenceDid) =>
        itemIid == 0 && shortcutType != 0 && shortcutType != WeaponSetShortcutType && referenceDid != 0;

    internal (bool Active, string Message) StartOrToggleCastAll(
        BuffCategory? categoryFilter = null,
        bool respectUnifiedScopeSettings = false)
    {
        bool active;
        string message;
        BuffDefinition? seqDef = null;
        ResolvedBuffActionMeta? seqMeta = null;
        ulong seqSelfId = 0;
        ActiveBuffObservation[] seqBaseline = Array.Empty<ActiveBuffObservation>();
        string? completionMsg = null;

        lock (_gate)
        {
            if (_disposed)
                return (false, "Plugin disposed.");

            double now = CurrentNow;
            (active, message) = _queue.StartOrToggleCastSequence(categoryFilter, now, _settings, respectUnifiedScopeSettings);
            if (active)
            {
                // Self-cancel guard: ignore OnUserInputState / keypress ripple from starting CastAll.
                _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, now + StartSequenceInputGuardSeconds);
            }
            else
            {
                ClearExpectedDispatchLocked();
            }

            EvaluateLocked(now);
            SyncTickCadenceLocked();

            if (active)
            {
                StepCastSequenceLocked(
                    now,
                    out seqDef,
                    out seqMeta,
                    out seqSelfId,
                    out seqBaseline,
                    out completionMsg);
                if (completionMsg is not null)
                {
                    EvaluateLocked(now);
                    SyncTickCadenceLocked();
                    active = _queue.IsCastSequenceActive;
                }
            }
        }

        if (seqDef is not null)
        {
            var (dispatched, dispMsg) = ExecuteSequenceAttempt(seqDef, seqMeta, seqSelfId, seqBaseline);
            return (_queue.IsCastSequenceActive, dispatched ? $"{message} {dispMsg}" : dispMsg);
        }

        string finalMsg = completionMsg ?? message;
        SetLastActionMessage(finalMsg);
        return (active, finalMsg);
    }

    internal bool CancelCastAll(string reason = "Cancelled")
    {
        bool cancelled;
        lock (_gate)
        {
            if (_disposed)
                return false;

            cancelled = _queue.CancelCastSequence(reason);
            ClearExpectedDispatchLocked();
            if (cancelled)
            {
                EvaluateLocked(CurrentNow);
                SyncTickCadenceLocked();
            }
        }

        if (cancelled)
            SetLastActionMessage(string.IsNullOrWhiteSpace(reason) || reason == "Cancelled" ? "Cast sequence stopped." : reason);
        return cancelled;
    }

    private void SyncTickCadenceLocked()
    {
        bool wantFast = _queue.IsCastSequenceActive;
        if (wantFast == _fastTimerActive || _disposed)
            return;

        _fastTimerActive = wantFast;
        int interval = wantFast ? FastSequenceTickMs : TickIntervalMs;
        try
        {
            _tickTimer.Change(interval, interval);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ClearExpectedDispatchLocked()
    {
        _expectedDispatchHotbar = 0;
        _expectedDispatchSlot = 0;
        _expectedDispatchActionDid = 0;
        _expectedDispatchBuffId = null;
        _expectedDispatchUntil = double.NegativeInfinity;
    }

    private bool HardStopOnUserActionLocked(double now)
    {
        if (!_queue.IsCastSequenceActive || !_settings.StopCastAllOnUserAction)
            return false;

        _queue.CancelCastSequence("Cast sequence stopped (user action)");
        ClearExpectedDispatchLocked();
        EvaluateLocked(now);
        SyncTickCadenceLocked();
        return true;
    }

    private void StepCastSequenceLocked(
        double now,
        out BuffDefinition? targetDef,
        out ResolvedBuffActionMeta? targetMeta,
        out ulong selfId,
        out ActiveBuffObservation[] baselineEffects,
        out string? completionMessage)
    {
        targetDef = null;
        targetMeta = null;
        selfId = 0;
        baselineEffects = Array.Empty<ActiveBuffObservation>();

        if (!_queue.TryStepCastSequence(_settings, now, out QueuedBuffItem? nextItem, out completionMessage) || nextItem is null)
            return;

        targetDef = nextItem.Status.Definition;
        targetMeta = BuildResolvedBuffMeta(targetDef);
        selfId = _character ?? SafeGetCurrentCharacterId() ?? 0ul;
        baselineEffects = SnapshotLiveEffectsLocked(now);
    }

    // Do-Not-Drop-Clicks rule: during CastSequence, invoking Buff X does NOT mark PendingCast or advance yet;
    // it holds Buff X and retries every CastRetryIntervalSeconds (0.5s) until DH confirms acceptance.
    private (bool Dispatched, string Message) ExecuteSequenceAttempt(
        BuffDefinition def,
        ResolvedBuffActionMeta? meta,
        ulong selfId,
        ActiveBuffObservation[] baselineEffects)
    {
        uint resolvedDid = def.ActionDid > 0 ? def.ActionDid : (meta?.ResolvedActionDid ?? 0u);
        lock (_gate)
        {
            if (_disposed || !_queue.IsCastSequenceActive)
                return (false, "Cast sequence inactive.");

            double now = CurrentNow;
            if (!_cooldowns.EvaluateGlobalCastGate(now).CanCastNow)
                return (false, "Cast gate active.");

            bool stillReady = false;
            var queue = _hudSnapshot.Queue;
            for (int i = 0; i < queue.Length; i++)
            {
                var q = queue[i];
                if (string.Equals(q.Status.Definition.Id, def.Id, StringComparison.OrdinalIgnoreCase))
                {
                    stillReady = q.IsActionableNow && q.Status.Readiness == CastReadinessKind.Ready;
                    break;
                }
            }
            if (!stillReady)
                return (false, $"{def.DisplayName} is no longer ready.");

            double retryInterval = double.IsFinite(_settings.CastRetryIntervalSeconds)
                ? Math.Clamp(_settings.CastRetryIntervalSeconds, 0.25, 2.0)
                : Settings.DefaultCastRetryIntervalSeconds;
            if (string.Equals(_queue.ActiveSequenceBuffId, def.Id, StringComparison.OrdinalIgnoreCase)
                && double.IsFinite(_queue.ActiveSequenceLastAttemptAt)
                && (now - _queue.ActiveSequenceLastAttemptAt) < retryInterval)
            {
                return (false, $"Retry for {def.DisplayName} already in flight.");
            }

            _expectedDispatchHotbar = def.IsHotbar ? def.Hotbar : 0;
            _expectedDispatchSlot = def.IsHotbar ? def.Slot : 0;
            _expectedDispatchActionDid = resolvedDid;
            _expectedDispatchBuffId = def.Id;
            _expectedDispatchUntil = now + ExpectedDispatchWindowSeconds;
            _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, now + DispatchInputGuardSeconds);

            _queue.RecordSequenceAttemptDispatched(def.Id, now, _cooldowns);
            RecordPendingLearnCastLocked(def.Id, now, baselineEffects);
            EvaluateLocked(now);
            SyncTickCadenceLocked();
        }

        bool invoked = false;
        try
        {
            if (def.IsHotbar)
            {
                EnsureHotbarExtendForCast(def, meta);
                uint bar0 = (uint)(def.Hotbar - 1);
                uint slot0 = (uint)(def.Slot - 1);
                ulong? targetArg = selfId is > 0 and < ulong.MaxValue ? selfId : null;
                invoked = _data.InvokeHotbar(bar0, slot0, targetArg);
                if (!invoked && targetArg.HasValue)
                {
                    invoked = _data.InvokeHotbar(bar0, slot0, null);
                }
            }
            else if (def.IsDirectAction)
            {
                _data.InvokeAction(def.ActionDid, selfId);
                invoked = true;
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("cast-seq-attempt", ex);
            invoked = false;
        }

        lock (_gate)
        {
            if (!_disposed)
            {
                double now = CurrentNow;
                _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, now + DispatchInputGuardSeconds);
                if (invoked && !_isDead && (_settings.AutoLearnEffectDids || _isRecordingBuffRoutine))
                {
                    ulong slotItemIid = 0;
                    if (def.IsHotbar && Volatile.Read(ref _hotbarSlotMetaMap).TryGetValue((def.Hotbar, def.Slot), out var slotMeta))
                        slotItemIid = slotMeta.ItemIid;
                    ScheduleWatchedCastProbeLocked(
                        now,
                        def.IsHotbar ? def.Hotbar : 0,
                        def.IsHotbar ? def.Slot : 0,
                        slotItemIid,
                        def.ActionDid,
                        resolvedDid,
                        def.Id,
                        recordedCast: null);
                }
                EvaluateLocked(now);
                SyncTickCadenceLocked();
            }
        }

        string msg = invoked
            ? $"Attempting {def.DisplayName} ({def.FormatCastSource()})..."
            : $"Retry queued for {def.DisplayName} ({def.FormatCastSource()}).";
        SetLastActionMessage(msg);
        return (invoked, msg);
    }

    internal void ArmPreFight()
    {
        double window;
        lock (_gate)
        {
            if (_disposed)
                return;

            window = _settings.PreFightWindowSeconds;
            _queue.ArmPreFight(CurrentNow, window);
            EvaluateLocked(CurrentNow);
        }

        SetLastActionMessage(string.Create(CultureInfo.InvariantCulture, $"Pre-fight armed for {window:0.0}s."));
    }

    internal void CancelPreFight()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _queue.CancelPreFight();
            EvaluateLocked(CurrentNow);
        }

        SetLastActionMessage("Pre-fight window cancelled.");
    }

    internal void TogglePreFight()
    {
        bool armed;
        double window;
        lock (_gate)
        {
            if (_disposed)
                return;

            double now = CurrentNow;
            if (_queue.IsPreFightArmed(now))
            {
                _queue.CancelPreFight();
                armed = false;
                window = 0.0;
            }
            else
            {
                window = _settings.PreFightWindowSeconds;
                _queue.ArmPreFight(now, window);
                armed = true;
            }
            EvaluateLocked(now);
        }

        SetLastActionMessage(armed
            ? string.Create(CultureInfo.InvariantCulture, $"Pre-fight armed for {window:0.0}s.")
            : "Pre-fight window cancelled.");
    }

    internal bool SnoozePrimaryBuff()
    {
        string? name = null;
        double duration = 0.0;
        lock (_gate)
        {
            if (_disposed)
                return false;

            double now = CurrentNow;
            var primary = _hudSnapshot.PrimaryItem;
            if (primary is null)
                return false;

            duration = _settings.SnoozeSeconds;
            name = primary.Status.Definition.DisplayName;
            _cooldowns.Snooze(primary.Status.Definition.Id, now, duration);
            EvaluateLocked(now);
        }

        SetLastActionMessage(string.Create(CultureInfo.InvariantCulture, $"Snoozed '{name}' for {duration:0.0}s."));
        return true;
    }

    internal bool SnoozeBuffById(string buffId)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return false;

        string? name = null;
        double duration;
        lock (_gate)
        {
            if (_disposed)
                return false;

            for (int i = 0; i < _settings.Buffs.Length; i++)
            {
                if (string.Equals(_settings.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                {
                    name = _settings.Buffs[i].DisplayName;
                    break;
                }
            }

            double now = CurrentNow;
            duration = _settings.SnoozeSeconds;
            _cooldowns.Snooze(buffId, now, duration);
            EvaluateLocked(now);
        }

        SetLastActionMessage(string.Create(CultureInfo.InvariantCulture, $"Snoozed '{name ?? buffId}' for {duration:0.0}s."));
        return true;
    }

    internal void ClearAllSnoozes()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _cooldowns.ClearAllSnoozes();
            EvaluateLocked(CurrentNow);
        }

        SetLastActionMessage("Cleared all snoozes.");
    }

    internal bool TogglePluginEnabled()
    {
        bool enabled;
        lock (_gate)
        {
            if (_disposed)
                return false;

            var copy = _settings.Copy();
            copy.PluginEnabled = !copy.PluginEnabled;
            enabled = copy.PluginEnabled;
            CommitSettingsLocked(copy);
            EvaluateLocked(CurrentNow);
        }

        SetLastActionMessage(enabled ? "Buff Bot enabled." : "Buff Bot paused.");
        return enabled;
    }

    // Casts at most 1 ready self-buff (used when SingleButtonCastAll is off, /bb cast, or Cast Next UI button).
    internal (bool Casted, string Message) CastNextBuff(BuffCategory? categoryFilter = null, bool autoArmPreFight = false)
    {
        BuffDefinition? targetDef = null;
        ResolvedBuffActionMeta? targetMeta = null;
        ulong selfId = 0;
        double graceSeconds = Settings.DefaultPendingCastGraceSeconds;
        ActiveBuffObservation[] baselineEffects = Array.Empty<ActiveBuffObservation>();
        string failureReason = "Nothing ready to cast.";

        lock (_gate)
        {
            if (_disposed)
                return (false, "Plugin disposed.");

            double now = CurrentNow;
            if (categoryFilter == BuffCategory.PreFight && autoArmPreFight && !_queue.IsPreFightArmed(now))
            {
                _queue.ArmPreFight(now, _settings.PreFightWindowSeconds);
            }

            EvaluateLocked(now);

            var selection = _queue.SelectNextCastable(_hudSnapshot, categoryFilter, _settings, now);
            if (selection.Item is null)
            {
                failureReason = selection.Reason;
            }
            else
            {
                targetDef = selection.Item.Status.Definition;
                targetMeta = BuildResolvedBuffMeta(targetDef);
                selfId = _character ?? SafeGetCurrentCharacterId() ?? 0ul;
                graceSeconds = _settings.PendingCastGraceSeconds;
                baselineEffects = SnapshotLiveEffectsLocked(now);
            }
        }

        if (targetDef is null)
        {
            SetLastActionMessage(failureReason);
            return (false, failureReason);
        }

        return ExecuteSingleSelfCast(targetDef, targetMeta, selfId, graceSeconds, baselineEffects);
    }

    internal (bool Casted, string Message) CastBuffById(string buffId)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return (false, "No buff specified.");

        bool needsHotbarRefresh = false;
        lock (_gate)
        {
            if (_disposed)
                return (false, "Plugin disposed.");

            for (int i = 0; i < _settings.Buffs.Length; i++)
            {
                if (string.Equals(_settings.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                {
                    needsHotbarRefresh = _settings.Buffs[i].IsHotbar && Volatile.Read(ref _hotbarDidMap).Count == 0;
                    break;
                }
            }
        }

        if (needsHotbarRefresh)
        {
            RefreshHotbarDidMap();
        }

        BuffDefinition? targetDef = null;
        ResolvedBuffActionMeta? targetMeta = null;
        ulong selfId = 0;
        double graceSeconds = Settings.DefaultPendingCastGraceSeconds;
        ActiveBuffObservation[] baselineEffects = Array.Empty<ActiveBuffObservation>();
        string? refusalMessage = null;

        lock (_gate)
        {
            if (_disposed)
                return (false, "Plugin disposed.");

            for (int i = 0; i < _settings.Buffs.Length; i++)
            {
                if (string.Equals(_settings.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                {
                    targetDef = _settings.Buffs[i].Normalize();
                    break;
                }
            }

            if (targetDef is null)
                return (false, $"Buff '{buffId}' not found.");

            if (!targetDef.IsCastConfigured)
                return (false, $"'{targetDef.DisplayName}' has no cast source bound.");

            double now = CurrentNow;
            targetMeta = BuildResolvedBuffMeta(targetDef);

            if (_settings.RespectGlobalCooldownOnSingleCast || _cooldowns.IsActivelyCasting(now))
            {
                var gate = _cooldowns.EvaluateGlobalCastGate(now);
                if (!gate.CanCastNow)
                {
                    refusalMessage = $"Waiting on {gate.Reason}";
                }
            }

            if (refusalMessage is null)
            {
                var readiness = _cooldowns.EvaluateReadiness(
                    targetDef,
                    targetMeta,
                    _selfSpellPoints,
                    now,
                    out double cdRem,
                    out _,
                    out _,
                    out double pendingRem);

                refusalMessage = readiness switch
                {
                    CastReadinessKind.OnCooldown => string.Create(CultureInfo.InvariantCulture, $"'{targetDef.DisplayName}' is on cooldown ({cdRem:0.0}s)."),
                    CastReadinessKind.CooldownUnreadable => $"'{targetDef.DisplayName}' cooldown is unreadable (waiting for server data).",
                    CastReadinessKind.NoCharges => $"'{targetDef.DisplayName}' has no charges remaining.",
                    CastReadinessKind.LowSpellPoints => $"'{targetDef.DisplayName}' requires more Spell Points.",
                    CastReadinessKind.PendingCast => string.Create(CultureInfo.InvariantCulture, $"'{targetDef.DisplayName}' is already casting ({pendingRem:0.0}s)."),
                    CastReadinessKind.Unconfigured => $"'{targetDef.DisplayName}' has no cast source bound.",
                    _ => null
                };
            }

            if (refusalMessage is null)
            {
                selfId = _character ?? SafeGetCurrentCharacterId() ?? 0ul;
                graceSeconds = _settings.PendingCastGraceSeconds;
                baselineEffects = SnapshotLiveEffectsLocked(now);
            }
        }

        if (refusalMessage is not null)
        {
            SetLastActionMessage(refusalMessage);
            return (false, refusalMessage);
        }

        return ExecuteSingleSelfCast(targetDef!, targetMeta, selfId, graceSeconds, baselineEffects);
    }

    private (bool Casted, string Message) ExecuteSingleSelfCast(
        BuffDefinition def,
        ResolvedBuffActionMeta? meta,
        ulong selfId,
        double graceSeconds,
        ActiveBuffObservation[] baselineEffects)
    {
        uint resolvedDid = def.ActionDid > 0 ? def.ActionDid : (meta?.ResolvedActionDid ?? 0u);
        lock (_gate)
        {
            if (!_disposed)
            {
                double prepNow = CurrentNow;
                _expectedDispatchHotbar = def.IsHotbar ? def.Hotbar : 0;
                _expectedDispatchSlot = def.IsHotbar ? def.Slot : 0;
                _expectedDispatchActionDid = resolvedDid;
                _expectedDispatchBuffId = def.Id;
                _expectedDispatchUntil = prepNow + ExpectedDispatchWindowSeconds;
            }
        }

        bool invoked = false;
        try
        {
            if (def.IsHotbar)
            {
                EnsureHotbarExtendForCast(def, meta);
                uint bar0 = (uint)(def.Hotbar - 1);
                uint slot0 = (uint)(def.Slot - 1);
                ulong? targetArg = selfId is > 0 and < ulong.MaxValue ? selfId : null;
                invoked = _data.InvokeHotbar(bar0, slot0, targetArg);
                if (!invoked && targetArg.HasValue)
                {
                    // Immediately retry with null target for self-only/item shortcuts.
                    invoked = _data.InvokeHotbar(bar0, slot0, null);
                }
            }
            else if (def.IsDirectAction)
            {
                _data.InvokeAction(def.ActionDid, selfId);
                invoked = true;
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("cast-buff", ex);
            invoked = false;
        }

        if (!invoked)
        {
            string failMsg = $"Failed to invoke '{def.DisplayName}' ({def.FormatCastSource()}).";
            SetLastActionMessage(failMsg);
            return (false, failMsg);
        }

        lock (_gate)
        {
            if (_disposed)
                return (true, $"Cast {def.DisplayName}.");

            double now = CurrentNow;
            double effectiveGrace = Math.Max(graceSeconds, BuffQueueEngine.ResolveEffectivePendingCastGrace(def, _settings));
            _queue.RecordCastDispatched(
                def.Id,
                now,
                effectiveGrace,
                _cooldowns,
                def,
                meta,
                _settings.CastAnimationDelaySeconds,
                _settings.GlobalCooldownFloorSeconds);

            double effectiveWindup = BuffQueueEngine.ResolveEffectiveCastWindup(def, _settings);
            bool allowServerGcdRelease = !BuffQueueEngine.HasExplicitOrLearnedCastWindup(def, _settings);
            uint[] bridgeTimers = BuffCooldownTracker.MergeTimerPropIds(meta?.CooldownTimerPropIds, def.LearnedTimerPropIds);
            _cooldowns.RecordCastWindupBridge(
                def.Id,
                now,
                effectiveWindup,
                bridgeTimers,
                allowServerGcdRelease: allowServerGcdRelease,
                castStartMono: now);

            RecordPendingLearnCastLocked(def.Id, now, baselineEffects);
            if (!_isDead && (_settings.AutoLearnEffectDids || _isRecordingBuffRoutine))
            {
                ulong slotItemIid = 0;
                if (def.IsHotbar && Volatile.Read(ref _hotbarSlotMetaMap).TryGetValue((def.Hotbar, def.Slot), out var slotMeta))
                    slotItemIid = slotMeta.ItemIid;
                ScheduleWatchedCastProbeLocked(
                    now,
                    def.IsHotbar ? def.Hotbar : 0,
                    def.IsHotbar ? def.Slot : 0,
                    slotItemIid,
                    def.ActionDid,
                    resolvedDid,
                    def.Id,
                    recordedCast: null);
            }
            EvaluateLocked(now);
        }

        string okMsg = $"Cast {def.DisplayName} ({def.FormatCastSource()}).";
        SetLastActionMessage(okMsg);
        return (true, okMsg);
    }

    internal void EvaluateNow()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            EvaluateLocked(CurrentNow);
        }
    }

    private async Task RunScheduledTickAsync()
    {
        if (_disposed)
            return;
        if (Interlocked.CompareExchange(ref _tickRunning, 1, 0) != 0)
            return;

        try
        {
            await TickCoreAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("tick-loop", ex);
        }
        finally
        {
            Volatile.Write(ref _tickRunning, 0);
        }
    }

    // Deterministic entry point for Dh5Smoke tests and on-demand refreshes.
    internal async Task TickOnceAsync()
    {
        if (_disposed)
            return;

        while (Interlocked.CompareExchange(ref _tickRunning, 1, 0) != 0)
        {
            if (_disposed)
                return;
            await Task.Delay(5).ConfigureAwait(false);
        }

        try
        {
            await TickCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _tickRunning, 0);
        }
    }

    private async Task TickCoreAsync()
    {
        if (_disposed)
            return;

        Settings settingsSnapshot;
        ulong? prevCharId;
        ulong? seededForCharId;
        bool allowEmptyStartupSeedRetry;
        lock (_gate)
        {
            if (_disposed)
                return;
            settingsSnapshot = _settings;
            prevCharId = _character;
            seededForCharId = _effectsSeededForCharId;
            double nowCheck = CurrentNow;
            allowEmptyStartupSeedRetry = !_effectsSeedFinalized
                && _liveEffectsById.Count == 0
                && _effectsSeedAttempts < MaxStartupEffectSeedAttempts
                && (!double.IsFinite(_lastEffectsSeedAttemptMono)
                    || (nowCheck - _lastEffectsSeedAttemptMono) >= StartupEffectSeedRetryIntervalSeconds);
        }

        bool hasConfiguredHotbarBuff = false;
        for (int i = 0; i < settingsSnapshot.Buffs.Length; i++)
        {
            if (settingsSnapshot.Buffs[i] is { IsHotbar: true })
            {
                hasConfiguredHotbarBuff = true;
                break;
            }
        }

        if (Interlocked.Exchange(ref _hotbarMapDirty, 0) != 0
            || (hasConfiguredHotbarBuff && Volatile.Read(ref _hotbarDidMap).Count == 0))
        {
            RefreshHotbarDidMap();
        }

        // Batched 2-wave async scan strictly OUTSIDE lock(_gate)!
        WorldSnapshot world = await CollectWorldSnapshotAsync(
            settingsSnapshot,
            prevCharId,
            seededForCharId,
            allowEmptyStartupSeedRetry).ConfigureAwait(false);

        bool hasValidCharId = world.CharacterId is > 0 and < ulong.MaxValue;
        string? targetCharKey = hasValidCharId
            ? SettingsStore.BuildCharacterKey(world.ServerName, world.SelfName)
            : null;
        string? activeCharKey = Volatile.Read(ref _activeCharacterKey);
        ulong? activeProfileCharId = _activeProfileCharacterId;

        bool characterChanged = hasValidCharId
            && prevCharId.HasValue
            && prevCharId.Value != world.CharacterId;

        bool shouldFallbackToShared =
            (activeCharKey is not null || activeProfileCharId.HasValue)
            && (!hasValidCharId || (characterChanged && targetCharKey is null));

        bool shouldLoadCharProfile =
            hasValidCharId
            && targetCharKey is not null
            && (!string.Equals(targetCharKey, activeCharKey, StringComparison.Ordinal)
                || (activeProfileCharId.HasValue && activeProfileCharId.Value != world.CharacterId));

        Settings? loadedSharedSettings = null;
        Settings? loadedCharSettings = null;

        if (shouldFallbackToShared)
        {
            FlushPendingSave();
            loadedSharedSettings = LoadSharedSettingsOffThread();
            ResetCharacterSessionAbilityState();
        }
        else if (shouldLoadCharProfile && targetCharKey is not null)
        {
            FlushPendingSave();
            if (characterChanged)
                ResetCharacterSessionAbilityState();
            loadedCharSettings = LoadCharacterSettingsOffThread(targetCharKey);
        }
        else if (characterChanged)
        {
            ResetCharacterSessionAbilityState();
        }

        if (characterChanged && hasValidCharId)
        {
            Volatile.Write(ref _hotbarMapDirty, 0);
            RefreshHotbarDidMap();
        }

        bool playExpireChime = false;
        BuffDefinition? seqDef = null;
        ResolvedBuffActionMeta? seqMeta = null;
        ulong seqSelfId = 0;
        ActiveBuffObservation[] seqBaseline = Array.Empty<ActiveBuffObservation>();
        string? seqCompletionMsg = null;

        lock (_gate)
        {
            if (_disposed)
                return;

            if (shouldFallbackToShared)
            {
                _activeProfileCharacterId = null;
                ResetEffectsSeedStateLocked();
                _selfEntityHasExtend = false;
                _buildHasExtend = false;
                Volatile.Write(ref _buildExtendDirty, 1);
                if (loadedSharedSettings is not null)
                    ApplySharedSettingsLocked(loadedSharedSettings);
                else
                    Volatile.Write(ref _activeCharacterKey, null);
                _progressBarActive = false;
                _progressBarDeadline = double.NegativeInfinity;
                ClearExpectedDispatchLocked();
                _queue.Reset();
                _cooldowns.Reset();
                _liveEffectsById.Clear();
                _selfToggleStates.Clear();
                _pendingLearnCasts.Clear();
                StopRecordBuffRoutineLocked();
                _activeWatchedCast = null;
                SyncTickCadenceLocked();
            }
            else if (shouldLoadCharProfile && loadedCharSettings is not null && targetCharKey is not null)
            {
                _activeProfileCharacterId = world.CharacterId;
                ApplyLoadedCharacterProfileLocked(targetCharKey, loadedCharSettings);
                if (characterChanged)
                {
                    ResetEffectsSeedStateLocked();
                    _selfEntityHasExtend = false;
                    _buildHasExtend = false;
                    _progressBarActive = false;
                    _progressBarDeadline = double.NegativeInfinity;
                    ClearExpectedDispatchLocked();
                    _queue.Reset();
                    _cooldowns.Reset();
                    _liveEffectsById.Clear();
                    _selfToggleStates.Clear();
                    _pendingLearnCasts.Clear();
                    StopRecordBuffRoutineLocked();
                    _activeWatchedCast = null;
                    SyncTickCadenceLocked();
                }
            }
            else if (characterChanged)
            {
                ResetEffectsSeedStateLocked();
                _selfEntityHasExtend = false;
                _buildHasExtend = false;
                _liveEffectsById.Clear();
                _selfToggleStates.Clear();
                _pendingLearnCasts.Clear();
                StopRecordBuffRoutineLocked();
                _activeWatchedCast = null;
            }

            _character = hasValidCharId ? world.CharacterId : null;
            _inTown = world.InTown;
            _isDead = world.IsDead;
            _selfSpellPoints = world.SelfSpellPoints;
            _selfEntityHasExtend = hasValidCharId && world.SelfEntityHasExtend;
            if (!hasValidCharId)
            {
                _buildHasExtend = false;
                _selfToggleStates.Clear();
            }
            else
            {
                if (world.BuildHasExtendRefreshed.HasValue)
                    _buildHasExtend = world.BuildHasExtendRefreshed.Value;
                if (world.SelfToggleStates is not null)
                {
                    _selfToggleStates.Clear();
                    foreach (var kv in world.SelfToggleStates)
                        _selfToggleStates[kv.Key] = kv.Value;
                }
            }
            UpdateCharacterHasExtendLocked();

            double applyNow = CurrentNow;
            if (hasValidCharId && world.EffectsSeededOk && world.ActiveEffects is not null)
            {
                bool sameChar = _effectsSeededForCharId == world.CharacterId;
                _effectsSeededForCharId = world.CharacterId;
                _effectsSeedAttempts = sameChar ? Math.Min(MaxStartupEffectSeedAttempts, _effectsSeedAttempts + 1) : 1;
                _lastEffectsSeedAttemptMono = applyNow;

                for (int i = 0; i < world.ActiveEffects.Length; i++)
                {
                    var eff = world.ActiveEffects[i];
                    // Merge 1-shot seed without clobbering newer event entries already received!
                    if (!_liveEffectsById.ContainsKey(eff.EffectId))
                    {
                        _liveEffectsById[eff.EffectId] = new LiveEffectState(eff, eff.RemainingSeconds, applyNow);
                    }
                }

                if (world.ActiveEffects.Length > 0 || _liveEffectsById.Count > 0 || _effectsSeedAttempts >= MaxStartupEffectSeedAttempts)
                {
                    _effectsSeedFinalized = true;
                }

                TryAutoLearnFromSnapshotLocked(SnapshotLiveEffectsLocked(applyNow), applyNow);
            }
            else
            {
                PrunePendingLearnCastsLocked(applyNow);
            }

            _cooldowns.UpdateServerTimerObservations(
                world.ServerTimestamp,
                world.SelfCooldownObservations,
                world.SelfChargeObservations,
                world.SelfHydrationSucceeded,
                applyNow);

            _cooldowns.UpdateHotbarItemCharges(world.HotbarItemCharges, replaceExisting: true);

            _cooldowns.UpdateGlobalCastState(
                world.ServerSpellGcdExpiry,
                world.ServerActionGcdExpiry,
                world.ServerTimestamp,
                world.SpellCastStage,
                world.ActionEffectStage,
                IsProgressBarActiveLocked(applyNow),
                applyNow,
                hydrationSucceeded: world.SelfHydrationSucceeded);

            if (world.SelfHydrationSucceeded)
            {
                RecordKnownTimersFromWorld(world);
            }

            if (_isRecordingBuffRoutine
                && double.IsFinite(_recordLastActivityMono)
                && (applyNow - _recordLastActivityMono) >= RecordInactivityTimeoutSeconds)
            {
                int count = Volatile.Read(ref _recordedBuffCountThisSession);
                StopRecordBuffRoutineLocked();
                seqCompletionMsg ??= string.Create(CultureInfo.InvariantCulture, $"Stopped recording buffs after 5m inactivity ({count} recorded).");
            }

            double prevExpiredAt = _hudSnapshot.EssentialNewlyExpiredAt;
            EvaluateLocked(applyNow);

            StepCastSequenceLocked(
                applyNow,
                out seqDef,
                out seqMeta,
                out seqSelfId,
                out seqBaseline,
                out seqCompletionMsg);
            if (seqCompletionMsg is not null)
            {
                EvaluateLocked(applyNow);
            }
            SyncTickCadenceLocked();

            if (_settings.SoundOnEssentialExpire
                && !_hudSnapshot.SuppressActive
                && _hudSnapshot.EssentialMissingCount > 0
                && double.IsFinite(_hudSnapshot.EssentialNewlyExpiredAt)
                && _hudSnapshot.EssentialNewlyExpiredAt > prevExpiredAt
                && applyNow - _lastEssentialExpireSoundAt >= 2.0)
            {
                _lastEssentialExpireSoundAt = applyNow;
                playExpireChime = true;
            }
        }

        if (seqCompletionMsg is not null)
        {
            SetLastActionMessage(seqCompletionMsg);
        }

        if (seqDef is not null)
        {
            _ = ExecuteSequenceAttempt(seqDef, seqMeta, seqSelfId, seqBaseline);
        }

        if (playExpireChime)
        {
            PlayEssentialExpireBeep();
        }
    }

    private void ResetEffectsSeedStateLocked()
    {
        _effectsSeededForCharId = null;
        _effectsSeedAttempts = 0;
        _lastEffectsSeedAttemptMono = double.NegativeInfinity;
        _effectsSeedFinalized = false;
    }

    private async Task<WorldSnapshot> CollectWorldSnapshotAsync(
        Settings settingsSnapshot,
        ulong? expectedCharId,
        ulong? seededForCharId,
        bool allowEmptyStartupSeedRetry)
    {
        // Wave 1: launch InTownAsync + GetCurrentCharacterAsync concurrently BEFORE awaiting!
        Task<bool> inTownTask = SafeInTownAsync();
        Task<IEntity?> charTask = SafeGetCurrentCharacterAsync();
        await Task.WhenAll(inTownTask, charTask).ConfigureAwait(false);

        bool inTown = inTownTask.Result;
        IEntity? me = charTask.Result;
        ulong? charId = me is not null && !SafeIsDeleted(me) && me.InstanceId is > 0 and < ulong.MaxValue
            ? me.InstanceId
            : SafeGetCurrentCharacterId();
        string? serverName = SafeGetServerName();
        string? selfName = me is not null && !SafeIsDeleted(me) ? SafeGetEntityName(me) : null;

        bool isDead = false;
        int? selfSp = null;
        bool hydrationSucceeded = false;
        bool selfEntityHasExtend = false;
        bool? buildHasExtendRefreshed = null;
        Dictionary<uint, ServerTimerObservation>? cooldownObservations = null;
        Dictionary<uint, int?>? chargeObservations = null;
        Dictionary<uint, bool>? toggleStates = null;
        Dictionary<(int Bar1, int Slot1), int?>? hotbarItemCharges = null;
        double serverSpellGcdExpiry = 0.0;
        double serverActionGcdExpiry = 0.0;
        int? spellCastStage = null;
        int? actionEffectStage = null;

        // Resolve & hydrate configured hotbar item entities (ShortcutType == 2: ItemIid > 0, ReferenceDid == 0)
        // BEFORE Wave 2 so their resolved 0x10001AE9 -> 0x100011CB timers enter me.UpdateProperties immediately!
        if (settingsSnapshot.Buffs is { Length: > 0 } itemCheckBuffs && charId is > 0 and < ulong.MaxValue)
        {
            var slotMetaSnapshot = Volatile.Read(ref _hotbarSlotMetaMap);
            var itemSlotsToFetch = new List<((int Bar1, int Slot1) Key, HotbarSlotMeta SlotMeta)>();
            var uniqueItemIids = new Dictionary<ulong, Task<IEntity?>>();

            for (int i = 0; i < itemCheckBuffs.Length; i++)
            {
                var def = itemCheckBuffs[i];
                if (def is null || !def.IsHotbar)
                    continue;
                var key = (def.Hotbar, def.Slot);
                if (!slotMetaSnapshot.TryGetValue(key, out var slotMeta) || slotMeta.ItemIid == 0 || slotMeta.ItemIid == charId.Value)
                    continue;

                itemSlotsToFetch.Add((key, slotMeta));
                if (!uniqueItemIids.ContainsKey(slotMeta.ItemIid))
                    uniqueItemIids[slotMeta.ItemIid] = SafeGetEntityAsync(slotMeta.ItemIid);
            }

            if (uniqueItemIids.Count > 0)
            {
                await Task.WhenAll(uniqueItemIids.Values).ConfigureAwait(false);

                Dictionary<(int Bar1, int Slot1), uint>? resolvedDidUpdates = null;
                var chargeTasks = new Dictionary<ulong, Task<int?>>();

                foreach (var (key, slotMeta) in itemSlotsToFetch)
                {
                    IEntity? itemEnt = uniqueItemIids[slotMeta.ItemIid].Result;
                    if (itemEnt is null)
                        continue;

                    ulong entId = 0;
                    try { entId = itemEnt.InstanceId; } catch { }
                    if (entId == charId.Value)
                        continue;

                    if (!SafeIsDeleted(itemEnt))
                    {
                        CachedHotbarItemMeta? extracted = ExtractHotbarItemMeta(itemEnt, slotMeta.ReferenceDid);
                        if (extracted is not null)
                        {
                            CacheHotbarItemMeta(slotMeta.ItemIid, extracted);
                            if (extracted.ResolvedDid > 0)
                            {
                                resolvedDidUpdates ??= new Dictionary<(int Bar1, int Slot1), uint>();
                                resolvedDidUpdates[key] = extracted.ResolvedDid;
                            }
                        }
                    }

                    if (!chargeTasks.ContainsKey(slotMeta.ItemIid))
                        chargeTasks[slotMeta.ItemIid] = HydrateAndReadHotbarItemChargesAsync(itemEnt);
                }

                if (chargeTasks.Count > 0)
                {
                    await Task.WhenAll(chargeTasks.Values).ConfigureAwait(false);
                    hotbarItemCharges = new Dictionary<(int Bar1, int Slot1), int?>(itemSlotsToFetch.Count);
                    foreach (var (key, slotMeta) in itemSlotsToFetch)
                    {
                        if (chargeTasks.TryGetValue(slotMeta.ItemIid, out var ct))
                            hotbarItemCharges[key] = ct.Result;
                    }
                }

                if (resolvedDidUpdates is { Count: > 0 })
                {
                    MergeHotbarDidMapUpdates(resolvedDidUpdates);
                }
            }
        }

        // Collect all distinct timer, charge, and toggle prop IDs from ALL cast-configured buffs (enabled OR disabled,
        // so manual single-row [Cast] also has fresh hydrated timers and active toggle protection!).
        var timerPropIds = new HashSet<uint>();
        var chargePropIds = new HashSet<uint>();
        var togglePropIds = new HashSet<uint>();
        if (settingsSnapshot.Buffs is { Length: > 0 } buffs)
        {
            for (int i = 0; i < buffs.Length; i++)
            {
                var def = buffs[i];
                if (def is null || !def.IsCastConfigured)
                    continue;

                if (def.LearnedTimerPropIds is { Length: > 0 } learnedTimers)
                {
                    for (int t = 0; t < learnedTimers.Length; t++)
                    {
                        if (learnedTimers[t] != 0)
                            timerPropIds.Add(learnedTimers[t]);
                    }
                }

                ResolvedActionMetadata? meta = ResolveMetadataForBuff(def);
                if (meta is null || meta.MetadataReadFailed)
                    continue;

                for (int t = 0; t < meta.CooldownTimerPropIds.Length; t++)
                {
                    if (meta.CooldownTimerPropIds[t] != 0)
                        timerPropIds.Add(meta.CooldownTimerPropIds[t]);
                }

                if (meta.ChargePropId is > 0)
                    chargePropIds.Add(meta.ChargePropId.Value);

                if (meta.TogglePropertyId is > 0)
                    togglePropIds.Add(meta.TogglePropertyId.Value);
            }
        }

        bool needBuildExtend = charId is > 0 and < ulong.MaxValue
            && (Volatile.Read(ref _buildExtendDirty) != 0 || expectedCharId != charId);

        double serverTimestamp = 0.0;

        // Wave 2: single me.UpdateProperties(selfHydrationIds) concurrently with GetCurrentCharacterNameAsync and build Extend scan when needed!
        if (me is not null && !SafeIsDeleted(me))
        {
            var hydrationList = new List<uint>(7 + timerPropIds.Count + chargePropIds.Count + togglePropIds.Count)
            {
                DeathLifeStatePropertyId,
                DeathSoulStoneIdPropertyId,
                BuffCooldownTracker.SpellGlobalCooldownTimerPropId,
                BuffCooldownTracker.ActionGlobalCooldownTimerPropId,
                BuffCooldownTracker.SpellCastStagePropId,
                BuffCooldownTracker.ActionCurrentEffectStagePropId,
                FeatMetamagicExtendPropId
            };
            foreach (uint tid in timerPropIds)
            {
                if (!hydrationList.Contains(tid))
                    hydrationList.Add(tid);
            }
            foreach (uint cid in chargePropIds)
            {
                if (!hydrationList.Contains(cid))
                    hydrationList.Add(cid);
            }
            foreach (uint tpid in togglePropIds)
            {
                if (!hydrationList.Contains(tpid))
                    hydrationList.Add(tpid);
            }

            Task<bool> updateTask = SafeUpdatePropertiesAsync(me, hydrationList);
            Task<string?>? nameTask = string.IsNullOrWhiteSpace(selfName)
                ? SafeGetCurrentCharacterNameAsync()
                : null;
            Task<ICharacter?>? buildExtendTask = needBuildExtend
                ? SafeGetCharacterBuildDataAsync(charId!.Value)
                : null;

            var wave2Tasks = new List<Task>(3) { updateTask };
            if (nameTask is not null) wave2Tasks.Add(nameTask);
            if (buildExtendTask is not null) wave2Tasks.Add(buildExtendTask);
            await Task.WhenAll(wave2Tasks).ConfigureAwait(false);

            if (nameTask is not null && !string.IsNullOrWhiteSpace(nameTask.Result))
                selfName = nameTask.Result;

            serverTimestamp = SafeGetServerTimestamp();

            // Re-check !me.IsDeleted strictly AFTER awaiting Wave 2!
            if (!SafeIsDeleted(me))
            {
                hydrationSucceeded = updateTask.Result;
                if (string.IsNullOrWhiteSpace(selfName))
                    selfName = SafeGetEntityName(me);

                selfSp = SafeGetSpellPoints(me);
                isDead = EvaluateSelfDead(me);
                selfEntityHasExtend = (TryReadEntityInt32Property(me, FeatMetamagicExtendPropId) ?? 0) > 0;
                serverSpellGcdExpiry = TryReadEntityNumericProperty(me, BuffCooldownTracker.SpellGlobalCooldownTimerPropId) ?? 0.0;
                serverActionGcdExpiry = TryReadEntityNumericProperty(me, BuffCooldownTracker.ActionGlobalCooldownTimerPropId) ?? 0.0;
                spellCastStage = TryReadEntityInt32Property(me, BuffCooldownTracker.SpellCastStagePropId);
                actionEffectStage = TryReadEntityInt32Property(me, BuffCooldownTracker.ActionCurrentEffectStagePropId);

                if (timerPropIds.Count > 0)
                {
                    cooldownObservations = new Dictionary<uint, ServerTimerObservation>(timerPropIds.Count);
                    if (!hydrationSucceeded)
                    {
                        foreach (uint tid in timerPropIds)
                            cooldownObservations[tid] = ServerTimerObservation.ReadFailed("UpdateProperties hydration failed");
                    }
                    else if (serverTimestamp <= 0.0)
                    {
                        foreach (uint tid in timerPropIds)
                            cooldownObservations[tid] = ServerTimerObservation.ReadFailed("Server clock unavailable");
                    }
                    else
                    {
                        foreach (uint tid in timerPropIds)
                            cooldownObservations[tid] = ReadEntityServerTimerObservation(me, tid);
                    }
                }

                if (chargePropIds.Count > 0)
                {
                    chargeObservations = new Dictionary<uint, int?>(chargePropIds.Count);
                    foreach (uint cid in chargePropIds)
                    {
                        chargeObservations[cid] = TryReadEntityInt32Property(me, cid);
                    }
                }

                if (togglePropIds.Count > 0)
                {
                    toggleStates = new Dictionary<uint, bool>(togglePropIds.Count);
                    foreach (uint tpid in togglePropIds)
                    {
                        toggleStates[tpid] = (TryReadEntityInt32Property(me, tpid) ?? 0) != 0;
                    }
                }
            }
            else if (timerPropIds.Count > 0)
            {
                cooldownObservations = new Dictionary<uint, ServerTimerObservation>(timerPropIds.Count);
                foreach (uint tid in timerPropIds)
                    cooldownObservations[tid] = ServerTimerObservation.ReadFailed("Character entity deleted during hydration");
            }

            if (buildExtendTask is not null)
            {
                buildHasExtendRefreshed = EvaluateBuildHasExtend(buildExtendTask.Result, SafeIsDeleted(me) ? null : me);
                Volatile.Write(ref _buildExtendDirty, 0);
            }
        }
        else
        {
            serverTimestamp = SafeGetServerTimestamp();
            if (timerPropIds.Count > 0)
            {
                cooldownObservations = new Dictionary<uint, ServerTimerObservation>(timerPropIds.Count);
                foreach (uint tid in timerPropIds)
                    cooldownObservations[tid] = ServerTimerObservation.ReadFailed("Character entity unavailable");
            }

            if (charId is > 0 and < ulong.MaxValue)
            {
                Task<string?>? nameTask = string.IsNullOrWhiteSpace(selfName)
                    ? SafeGetCurrentCharacterNameAsync()
                    : null;
                Task<ICharacter?>? buildExtendTask = needBuildExtend
                    ? SafeGetCharacterBuildDataAsync(charId.Value)
                    : null;

                var wave2Tasks = new List<Task>(2);
                if (nameTask is not null) wave2Tasks.Add(nameTask);
                if (buildExtendTask is not null) wave2Tasks.Add(buildExtendTask);
                if (wave2Tasks.Count > 0)
                    await Task.WhenAll(wave2Tasks).ConfigureAwait(false);

                if (nameTask is not null && !string.IsNullOrWhiteSpace(nameTask.Result))
                    selfName = nameTask.Result;
                if (buildExtendTask is not null)
                {
                    buildHasExtendRefreshed = EvaluateBuildHasExtend(buildExtendTask.Result, null);
                    Volatile.Write(ref _buildExtendDirty, 0);
                }
            }
        }

        // Startup GetActiveEffects() seed: runs once per character login/attach, with up to 3 startup checks
        // spaced >= 1.0s ONLY while _liveEffectsById is still empty; 0 calls ever run once seeded or finalized!
        ActiveBuffObservation[]? activeEffects = null;
        bool effectsSeededOk = false;
        if (charId is > 0 and < ulong.MaxValue && (seededForCharId != charId || allowEmptyStartupSeedRetry))
        {
            activeEffects = ReadActiveEffectsFromSdk(CurrentNow);
            effectsSeededOk = activeEffects is not null;
        }

        return new WorldSnapshot(
            charId,
            serverName,
            selfName,
            inTown,
            isDead,
            selfSp,
            serverTimestamp,
            hydrationSucceeded,
            cooldownObservations,
            chargeObservations,
            activeEffects,
            effectsSeededOk,
            serverSpellGcdExpiry,
            serverActionGcdExpiry,
            spellCastStage,
            actionEffectStage,
            selfEntityHasExtend,
            buildHasExtendRefreshed,
            toggleStates,
            hotbarItemCharges);
    }

    private void UpdateCharacterHasExtendLocked()
    {
        _characterHasExtend = _character is > 0 and < ulong.MaxValue
            && (_selfEntityHasExtend || _buildHasExtend || Volatile.Read(ref _hotbarHasExtend) != 0);
    }

    private void EvaluateLocked(double now)
    {
        UpdateCharacterHasExtendLocked();
        var activeEffects = SnapshotLiveEffectsLocked(now);
        Dictionary<string, ResolvedBuffActionMeta>? metaByBuffId = null;

        if (_settings.Buffs is { Length: > 0 } buffs)
        {
            metaByBuffId = new Dictionary<string, ResolvedBuffActionMeta>(buffs.Length, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < buffs.Length; i++)
            {
                var def = buffs[i];
                if (def is null || !def.Enabled)
                    continue;

                var resolved = BuildResolvedBuffMeta(def);
                if (resolved is not null)
                    metaByBuffId[def.Id] = resolved;
            }
        }

        var snapshot = _queue.Evaluate(
            _settings.Buffs,
            activeEffects,
            _settings,
            _cooldowns,
            _inTown,
            _isDead,
            now,
            metaByBuffId,
            _selfSpellPoints,
            _characterHasExtend);

        Volatile.Write(ref _hudSnapshot, snapshot);
    }

    private ResolvedBuffActionMeta? BuildResolvedBuffMeta(BuffDefinition def)
    {
        if (!def.IsCastConfigured)
            return null;

        uint lookupDid = def.ActionDid;
        if (lookupDid == 0 && def.IsHotbar)
        {
            var map = Volatile.Read(ref _hotbarDidMap);
            map.TryGetValue((def.Hotbar, def.Slot), out lookupDid);
            if (lookupDid == 0)
            {
                var slotMap = Volatile.Read(ref _hotbarSlotMetaMap);
                if (slotMap.ContainsKey((def.Hotbar, def.Slot)) && def.LearnedTimerPropIds is { Length: > 0 } learnedOnly)
                {
                    return new ResolvedBuffActionMeta(
                        0u,
                        CooldownTimerPropIds: learnedOnly,
                        MetadataReadFailed: false);
                }

                // Empty/unmapped hotbar slot — never treat as Ready!
                return new ResolvedBuffActionMeta(0u, MetadataReadFailed: true);
            }
        }

        ResolvedActionMetadata meta = ResolveActionMetadata(lookupDid);
        uint[] combinedTimers = BuffCooldownTracker.MergeTimerPropIds(meta.CooldownTimerPropIds, def.LearnedTimerPropIds);
        bool isToggleActive = meta.TogglePropertyId is > 0 and uint togglePropId
            && _selfToggleStates.TryGetValue(togglePropId, out bool toggleOn)
            && toggleOn;
        return new ResolvedBuffActionMeta(
            meta.ResolvedActionDid,
            combinedTimers,
            meta.ChargePropId,
            meta.SpCost,
            meta.BaseCooldownSeconds,
            meta.SupportsExtend,
            meta.MetadataReadFailed,
            meta.GrantedEffectDids,
            isToggleActive);
    }

    private ResolvedActionMetadata? ResolveMetadataForBuff(BuffDefinition def)
    {
        uint lookupDid = def.ActionDid;
        if (lookupDid == 0 && def.IsHotbar)
        {
            var map = Volatile.Read(ref _hotbarDidMap);
            map.TryGetValue((def.Hotbar, def.Slot), out lookupDid);
        }

        return lookupDid > 0 ? ResolveActionMetadata(lookupDid) : null;
    }

    internal ResolvedActionMetadata ResolveActionMetadata(uint did)
    {
        if (did == 0)
        {
            return new ResolvedActionMetadata(0, 0, "", Array.Empty<uint>(), null, 0.0, 0, false, false, false, null, null, MetadataReadFailed: true);
        }

        if (_actionMetaCache.TryGetValue(did, out var cached))
            return cached;

        if (_actionMetaCache.Count >= MaxMetadataCacheEntries)
            _actionMetaCache.Clear();

        string resolvedName = "";
        uint resolvedActionDid = 0;
        bool hasActiveOuterAction = false;
        uint? chargePropId = null;
        uint? togglePropId = null;
        double baseCooldownSeconds = 0.0;
        int spCost = 0;
        bool isActive = false;
        bool isToggle = false;
        bool isHarmful = false;
        int? targetType = null;
        bool sawExtendSupported = false;
        bool hop0PropsLoaded = false;
        bool hadError = false;
        var grantedEffectDids = new List<int>(4);
        var grantedEffectSet = new HashSet<int>();
        var spellArraySubSpells = new List<uint>(4);
        var spellArraySubSpellSet = new HashSet<uint>();

        // Timer precedence groups per DH5 Cooldown Spec Section 1:
        // 1. Item action (0x10001AE9) / Recipe Spell (0x100011AF)
        // 2. Item action / Recipe Spell's Spell_Master (0x100011CB)
        // 3. Base's Spell_Master (0x100011CB)
        // 4. Base weenie itself
        // 5. Enhancement / feat chain (incl. Feat_BaseFeat 0x10001809)
        // 6. GrantedSpell fallback (0x1000354D / 0x100087D6 -> Spell_Master)
        IPropertyCollection? baseProps = null;
        IPropertyCollection? usageActionProps = null;
        IPropertyCollection? usageSpellMasterProps = null;
        IPropertyCollection? baseSpellMasterProps = null;
        List<IPropertyCollection>? featChainProps = null;
        List<IPropertyCollection>? grantedSpellProps = null;
        List<IPropertyCollection>? selectorFallbackProps = null;

        try
        {
            baseProps = _data.GetWeenieProperties(did);
            if (baseProps is not null)
            {
                hop0PropsLoaded = true;
                var visited = new HashSet<uint> { did };

                void InspectWeenie(
                    uint curDid,
                    IPropertyCollection props,
                    bool fromUsage,
                    bool fromSpellMaster,
                    bool fromGrantedOrBaseFallback = false,
                    bool collectSubSpells = true)
                {
                    if (string.IsNullOrEmpty(resolvedName) && TryExtractWeenieName(props, curDid) is { Length: > 0 } extractedName)
                        resolvedName = extractedName;

                    int hopSpCost = TryReadPositiveIntWeenieProp(props, SpellSpCostOverridePropertyId)
                        ?? TryReadPositiveIntWeenieProp(props, ActionSpCostPropertyId)
                        ?? 0;
                    if (spCost == 0 && hopSpCost > 0)
                        spCost = hopSpCost;

                    bool? hopActiveRaw = TryReadBoolWeenieProp(props, ActionIsActivePropertyId);
                    bool hopActive = hopActiveRaw == true;
                    bool hopToggle = TryReadBoolWeenieProp(props, ActionIsTogglePropertyId) == true;
                    // Guard EffectIsHarmfulPropertyId (0x10000A49): only read on Effect records lacking ActionIsActivePropertyId!
                    bool isEffectRecord = !hopActive && !hopActiveRaw.HasValue;
                    bool hopHarmful = TryReadBoolWeenieProp(props, ActionIsHarmfulPropertyId) == true
                        || (isEffectRecord && TryReadBoolWeenieProp(props, EffectIsHarmfulPropertyId) == true);
                    if (hopActive) isActive = true;
                    if (hopToggle) isToggle = true;
                    if (hopHarmful) isHarmful = true;

                    // Extract 0x10001D47 (Action_Action_m_eTogglePropertyName) for non-metamagic toggles (Mantles/Stances/Imbues/Shrouds)
                    if (!togglePropId.HasValue
                        && hopToggle
                        && (TryReadBitFieldOrIntWeenieProp(props, FeatMetamagicFlagsPropId) ?? 0) == 0
                        && (ReadPropertyIdRef(props, FeatMetamagicFlagsPropId) ?? 0u) == 0u
                        && ReadPropertyIdRef(props, ActionTogglePropertyNamePropId) is > 0 and uint tpId)
                    {
                        togglePropId = tpId;
                    }

                    if (!targetType.HasValue)
                    {
                        int? tt = TryReadBitFieldOrIntWeenieProp(props, ActionTargetTypePropertyId);
                        if (tt.HasValue && tt.Value != 0)
                            targetType = tt.Value;
                    }

                    if (!sawExtendSupported
                        && TryReadBitFieldFlag(props, SpellMetamagicFlagsPropId, MetamagicHelper.MetamagicExtendMask) == true)
                    {
                        sawExtendSupported = true;
                    }

                    double hopCd = 0.0;
                    hopCd = Math.Max(hopCd, TryReadCooldownDurationWeenieProp(props, ActionCooldownDuration1PropertyId));
                    hopCd = Math.Max(hopCd, TryReadCooldownDurationWeenieProp(props, ActionCooldownDuration2PropertyId));
                    hopCd = Math.Max(hopCd, TryReadCooldownDurationWeenieProp(props, ActionCooldownDuration3PropertyId));
                    if (hopCd > baseCooldownSeconds)
                        baseCooldownSeconds = hopCd;

                    bool hopHasTimers = (ReadPropertyIdRef(props, ActionCooldownTimer1PropertyId) is > 0)
                        || (ReadPropertyIdRef(props, ActionCooldownTimer2PropertyId) is > 0)
                        || (ReadPropertyIdRef(props, ActionCooldownTimer3PropertyId) is > 0);

                    uint? reqProp = ReadPropertyIdRef(props, FeatActivationCounterNamePropertyId)
                        ?? ReadPropertyIdRef(props, ActionRequiredNonZeroPropId);
                    if (!chargePropId.HasValue && reqProp is > 0)
                        chargePropId = reqProp.Value;

                    // Extract granted Effect DIDs from 0x10000A8D, 0x10001D75, and 0x10000A1C
                    CollectGrantedEffectDids(props, grantedEffectDids, grantedEffectSet);

                    // Collect child spells from 0x100011AD (Spell_Array -> 0x100011AF, depth 1, up to 12 sub-spells)
                    if (collectSubSpells && spellArraySubSpells.Count < 12)
                        CollectSpellArrayDids(props, spellArraySubSpells, spellArraySubSpellSet, maxSubSpells: 12);

                    // CRITICAL ResolvedActionDid rule:
                    // - Never overwrite outer castable selector ActionDid after stepping into Spell_Master (0x100011CB).
                    // - If an outer/feat weenie ALREADY has IsActive == true (e.g. Death Ward SLA 0x70030993), KEEP it as
                    //   resolvedActionDid when stepping into Feat_BaseFeat (0x10001809) or GrantedSpell (0x1000354D/0x100087D6)!
                    // - Only promote Feat_BaseFeat / GrantedSpell when the outer wrapper had IsActive == false.
                    if (!fromSpellMaster)
                    {
                        bool canPromote = !fromGrantedOrBaseFallback || !hasActiveOuterAction;
                        if (canPromote && (fromUsage || hopActive || hopHasTimers || hopCd > 0.0 || hopSpCost > 0 || reqProp is > 0))
                        {
                            resolvedActionDid = curDid;
                            if (hopActive)
                                hasActiveOuterAction = true;
                        }
                    }
                }

                void InspectGrantedSpellsFromWeenie(IPropertyCollection ownerProps)
                {
                    uint grantedDid = ReadPropertyIdRef(ownerProps, FeatGrantedSpellPropertyId) ?? 0u;
                    if (grantedDid != 0 && visited.Add(grantedDid))
                    {
                        IPropertyCollection? gsProps = _data.GetWeenieProperties(grantedDid);
                        if (gsProps is not null)
                        {
                            grantedSpellProps ??= new List<IPropertyCollection>(2);
                            grantedSpellProps.Add(gsProps);
                            InspectWeenie(grantedDid, gsProps, fromUsage: false, fromSpellMaster: false, fromGrantedOrBaseFallback: true);

                            uint gsSmDid = ReadPropertyIdRef(gsProps, SpellMasterPropertyId) ?? 0u;
                            if (gsSmDid != 0 && visited.Add(gsSmDid))
                            {
                                IPropertyCollection? gsSmProps = _data.GetWeenieProperties(gsSmDid);
                                if (gsSmProps is not null)
                                {
                                    grantedSpellProps.Add(gsSmProps);
                                    InspectWeenie(gsSmDid, gsSmProps, fromUsage: false, fromSpellMaster: true, fromGrantedOrBaseFallback: true);
                                }
                            }
                        }
                    }

                    var grantedArrDids = CollectDidsFromArrayProp(ownerProps, FeatGrantedSpellsArrayPropertyId, maxItems: 8);
                    for (int g = 0; g < grantedArrDids.Count; g++)
                    {
                        uint gDid = grantedArrDids[g];
                        if (gDid == 0 || !visited.Add(gDid))
                            continue;

                        IPropertyCollection? gaProps = _data.GetWeenieProperties(gDid);
                        if (gaProps is null)
                            continue;

                        grantedSpellProps ??= new List<IPropertyCollection>(2);
                        grantedSpellProps.Add(gaProps);
                        InspectWeenie(gDid, gaProps, fromUsage: false, fromSpellMaster: false, fromGrantedOrBaseFallback: true);

                        uint gaSmDid = ReadPropertyIdRef(gaProps, SpellMasterPropertyId) ?? 0u;
                        if (gaSmDid != 0 && visited.Add(gaSmDid))
                        {
                            IPropertyCollection? gaSmProps = _data.GetWeenieProperties(gaSmDid);
                            if (gaSmProps is not null)
                            {
                                grantedSpellProps.Add(gaSmProps);
                                InspectWeenie(gaSmDid, gaSmProps, fromUsage: false, fromSpellMaster: true, fromGrantedOrBaseFallback: true);
                            }
                        }
                    }
                }

                // 1. Inspect Base weenie
                InspectWeenie(did, baseProps, fromUsage: false, fromSpellMaster: false);

                // 2. Follow Usage_Usable_m_didAction (0x10001AE9) and/or Spell (0x100011AF) for items/clickies/scrolls/potions/recipes
                uint usageDid = ReadPropertyIdRef(baseProps, UsageActionDidPropertyId) ?? 0u;
                if (usageDid != 0 && visited.Add(usageDid))
                {
                    usageActionProps = _data.GetWeenieProperties(usageDid);
                    if (usageActionProps is not null)
                    {
                        InspectWeenie(usageDid, usageActionProps, fromUsage: true, fromSpellMaster: false);

                        uint usageSmDid = ReadPropertyIdRef(usageActionProps, SpellMasterPropertyId) ?? 0u;
                        if (usageSmDid != 0 && visited.Add(usageSmDid))
                        {
                            usageSpellMasterProps = _data.GetWeenieProperties(usageSmDid);
                            if (usageSpellMasterProps is not null)
                                InspectWeenie(usageSmDid, usageSpellMasterProps, fromUsage: false, fromSpellMaster: true);
                        }
                    }
                }

                uint linkedSpellDid = ReadPropertyIdRef(baseProps, SpellPropertyId) ?? 0u;
                if (linkedSpellDid != 0 && visited.Add(linkedSpellDid))
                {
                    IPropertyCollection? spellProps = _data.GetWeenieProperties(linkedSpellDid);
                    if (spellProps is not null)
                    {
                        usageActionProps ??= spellProps;
                        InspectWeenie(linkedSpellDid, spellProps, fromUsage: true, fromSpellMaster: false);

                        uint spellSmDid = ReadPropertyIdRef(spellProps, SpellMasterPropertyId) ?? 0u;
                        if (spellSmDid != 0 && visited.Add(spellSmDid))
                        {
                            IPropertyCollection? spellSmProps = _data.GetWeenieProperties(spellSmDid);
                            if (spellSmProps is not null)
                            {
                                usageSpellMasterProps ??= spellSmProps;
                                InspectWeenie(spellSmDid, spellSmProps, fromUsage: false, fromSpellMaster: true);
                            }
                        }
                    }
                }

                // 3. Follow Spell_Master (0x100011CB) from Base
                uint baseSmDid = ReadPropertyIdRef(baseProps, SpellMasterPropertyId) ?? 0u;
                if (baseSmDid != 0 && visited.Add(baseSmDid))
                {
                    if (resolvedActionDid == 0)
                        resolvedActionDid = did;
                    baseSpellMasterProps = _data.GetWeenieProperties(baseSmDid);
                    if (baseSpellMasterProps is not null)
                        InspectWeenie(baseSmDid, baseSpellMasterProps, fromUsage: false, fromSpellMaster: true);
                }

                // 3b. Follow Feat_Feat__m_didGrantedSpell (0x1000354D) & Feat_GrantedSpells_Array (0x100087D6) from Base
                InspectGrantedSpellsFromWeenie(baseProps);

                // 4. Follow Enhancement/Feat chain (0x10005CFD / 0x10005CFB / 0x10001801 / 0x10001809 Feat_BaseFeat)
                IPropertyCollection? chainCursor = baseProps;
                for (int hop = 0; hop < 3 && chainCursor is not null; hop++)
                {
                    uint? primaryFeatDid = ReadPropertyIdRef(chainCursor, EnhancementCellFeatPropertyId)
                        ?? ReadFirstFeatDidFromArray(chainCursor, EnhancementCellFeatArrayPropertyId)
                        ?? ReadPropertyIdRef(chainCursor, FeatPropertyId);
                    bool viaBaseFeat = false;
                    uint nextFeatDid = primaryFeatDid ?? 0u;
                    if (nextFeatDid == 0)
                    {
                        nextFeatDid = ReadPropertyIdRef(chainCursor, FeatBaseFeatPropertyId) ?? 0u;
                        viaBaseFeat = nextFeatDid != 0;
                    }
                    if (nextFeatDid == 0 || !visited.Add(nextFeatDid))
                        break;

                    IPropertyCollection? featProps = _data.GetWeenieProperties(nextFeatDid);
                    if (featProps is null)
                        break;

                    featChainProps ??= new List<IPropertyCollection>(2);
                    featChainProps.Add(featProps);
                    InspectWeenie(nextFeatDid, featProps, fromUsage: false, fromSpellMaster: false, fromGrantedOrBaseFallback: viaBaseFeat);

                    // If a feat points to UsageAction, Spell, SpellMaster, or GrantedSpell(s), inspect those too.
                    uint featUsageDid = ReadPropertyIdRef(featProps, UsageActionDidPropertyId) ?? 0u;
                    if (featUsageDid != 0 && visited.Add(featUsageDid))
                    {
                        IPropertyCollection? fpUsage = _data.GetWeenieProperties(featUsageDid);
                        if (fpUsage is not null)
                        {
                            usageActionProps ??= fpUsage;
                            InspectWeenie(featUsageDid, fpUsage, fromUsage: true, fromSpellMaster: false);
                        }
                    }

                    uint featSpellDid = ReadPropertyIdRef(featProps, SpellPropertyId) ?? 0u;
                    if (featSpellDid != 0 && visited.Add(featSpellDid))
                    {
                        IPropertyCollection? fpSpell = _data.GetWeenieProperties(featSpellDid);
                        if (fpSpell is not null)
                        {
                            usageActionProps ??= fpSpell;
                            InspectWeenie(featSpellDid, fpSpell, fromUsage: true, fromSpellMaster: false);

                            uint fpSpellSm = ReadPropertyIdRef(fpSpell, SpellMasterPropertyId) ?? 0u;
                            if (fpSpellSm != 0 && visited.Add(fpSpellSm))
                            {
                                IPropertyCollection? fpSpellSmProps = _data.GetWeenieProperties(fpSpellSm);
                                if (fpSpellSmProps is not null)
                                {
                                    usageSpellMasterProps ??= fpSpellSmProps;
                                    InspectWeenie(fpSpellSm, fpSpellSmProps, fromUsage: false, fromSpellMaster: true);
                                }
                            }
                        }
                    }

                    uint featSmDid = ReadPropertyIdRef(featProps, SpellMasterPropertyId) ?? 0u;
                    if (featSmDid != 0 && visited.Add(featSmDid))
                    {
                        IPropertyCollection? fpSm = _data.GetWeenieProperties(featSmDid);
                        if (fpSm is not null)
                        {
                            baseSpellMasterProps ??= fpSm;
                            InspectWeenie(featSmDid, fpSm, fromUsage: false, fromSpellMaster: true);
                        }
                    }

                    InspectGrantedSpellsFromWeenie(featProps);

                    chainCursor = featProps;
                }

                // 4b. Follow 0x10002CB1 (Spell_Selector, if non-zero) -> its 0x100011CB (Spell_Master) as fallback timer/duration group
                IPropertyCollection? selectorProps = null;
                uint baseSelectorDid = ReadPropertyIdRef(baseProps, SpellSelectorPropertyId) ?? 0u;
                if (baseSelectorDid != 0 && visited.Add(baseSelectorDid))
                {
                    selectorProps = _data.GetWeenieProperties(baseSelectorDid);
                    if (selectorProps is not null)
                    {
                        selectorFallbackProps ??= new List<IPropertyCollection>(4);
                        selectorFallbackProps.Add(selectorProps);
                        if (grantedEffectDids.Count < BuffDefinition.MaxEffectDids)
                            CollectGrantedEffectDids(selectorProps, grantedEffectDids, grantedEffectSet);

                        uint selSmDid = ReadPropertyIdRef(selectorProps, SpellMasterPropertyId) ?? 0u;
                        if (selSmDid != 0 && visited.Add(selSmDid))
                        {
                            IPropertyCollection? selSmProps = _data.GetWeenieProperties(selSmDid);
                            if (selSmProps is not null)
                            {
                                selectorFallbackProps.Add(selSmProps);
                                if (grantedEffectDids.Count < BuffDefinition.MaxEffectDids)
                                    CollectGrantedEffectDids(selSmProps, grantedEffectDids, grantedEffectSet);
                            }
                        }
                    }
                }

                // 5. Inspect depth-1 sub-spells discovered in 0x100011AD (Spell_Array, up to 12) for granted Effect DIDs & fallback timers/durations
                List<IPropertyCollection>? subSpellPropsList = null;
                for (int s = 0; s < spellArraySubSpells.Count; s++)
                {
                    uint subDid = spellArraySubSpells[s];
                    if (subDid == 0 || !visited.Add(subDid))
                        continue;

                    IPropertyCollection? subProps = _data.GetWeenieProperties(subDid);
                    if (subProps is null)
                        continue;

                    subSpellPropsList ??= new List<IPropertyCollection>(4);
                    subSpellPropsList.Add(subProps);
                    selectorFallbackProps ??= new List<IPropertyCollection>(4);
                    selectorFallbackProps.Add(subProps);
                    if (grantedEffectDids.Count < BuffDefinition.MaxEffectDids)
                        CollectGrantedEffectDids(subProps, grantedEffectDids, grantedEffectSet);

                    uint subSmDid = ReadPropertyIdRef(subProps, SpellMasterPropertyId) ?? 0u;
                    if (subSmDid != 0 && visited.Add(subSmDid))
                    {
                        IPropertyCollection? subSmProps = _data.GetWeenieProperties(subSmDid);
                        if (subSmProps is not null)
                        {
                            selectorFallbackProps.Add(subSmProps);
                            if (grantedEffectDids.Count < BuffDefinition.MaxEffectDids)
                                CollectGrantedEffectDids(subSmProps, grantedEffectDids, grantedEffectSet);
                        }
                    }

                    uint subSelDid = ReadPropertyIdRef(subProps, SpellSelectorPropertyId) ?? 0u;
                    if (subSelDid != 0 && visited.Add(subSelDid))
                    {
                        IPropertyCollection? subSelProps = _data.GetWeenieProperties(subSelDid);
                        if (subSelProps is not null)
                        {
                            selectorFallbackProps.Add(subSelProps);
                            uint subSelSmDid = ReadPropertyIdRef(subSelProps, SpellMasterPropertyId) ?? 0u;
                            if (subSelSmDid != 0 && visited.Add(subSelSmDid))
                            {
                                IPropertyCollection? subSelSmProps = _data.GetWeenieProperties(subSelSmDid);
                                if (subSelSmProps is not null)
                                    selectorFallbackProps.Add(subSelSmProps);
                            }
                        }
                    }
                }

                // 6. Multi-selector spells (e.g. Resist Energy 0x70005E2B -> 0x100011AD / 0x10002CB2 Spell_Choice_Array):
                //    harvest up to 8 choice spells + each choice's Spell_Master (0x100011CB) as fallback timer/duration groups,
                //    and harvest choice Effect DIDs when no direct GrantedEffectDids were found.
                {
                    bool harvestChoiceEffects = grantedEffectDids.Count == 0;
                    int harvestedChoices = 0;

                    void HarvestSpellChoices(IPropertyCollection owner)
                    {
                        if (harvestedChoices >= 8)
                            return;

                        var choiceDids = CollectDidsFromArrayProp(owner, SpellChoiceArrayPropertyId, maxItems: 8 - harvestedChoices);
                        for (int c = 0; c < choiceDids.Count && harvestedChoices < 8; c++)
                        {
                            uint cDid = choiceDids[c];
                            if (cDid == 0 || !visited.Add(cDid))
                                continue;

                            IPropertyCollection? cProps = _data.GetWeenieProperties(cDid);
                            if (cProps is null)
                                continue;

                            harvestedChoices++;
                            selectorFallbackProps ??= new List<IPropertyCollection>(8);
                            selectorFallbackProps.Add(cProps);
                            if (harvestChoiceEffects && grantedEffectDids.Count < BuffDefinition.MaxEffectDids)
                                CollectGrantedEffectDids(cProps, grantedEffectDids, grantedEffectSet);

                            uint cSmDid = ReadPropertyIdRef(cProps, SpellMasterPropertyId) ?? 0u;
                            if (cSmDid != 0 && visited.Add(cSmDid))
                            {
                                IPropertyCollection? cSmProps = _data.GetWeenieProperties(cSmDid);
                                if (cSmProps is not null)
                                {
                                    selectorFallbackProps.Add(cSmProps);
                                    if (harvestChoiceEffects && grantedEffectDids.Count < BuffDefinition.MaxEffectDids)
                                        CollectGrantedEffectDids(cSmProps, grantedEffectDids, grantedEffectSet);
                                }
                            }
                        }
                    }

                    HarvestSpellChoices(baseProps);
                    if (selectorProps is not null)
                        HarvestSpellChoices(selectorProps);
                    if (subSpellPropsList is not null)
                    {
                        for (int i = 0; i < subSpellPropsList.Count && harvestedChoices < 8; i++)
                            HarvestSpellChoices(subSpellPropsList[i]);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            hadError = true;
            LogErrorRateLimited("weenie-meta", ex);
        }

        // Resolve Timer1 (0x10001DCA), Timer2 (0x10001DC6), Timer3 (0x10001DC7) independently
        // in strict precedence: Item (0x10001AE9) / Spell (0x100011AF) -> Item/Spell's Spell_Master -> Base Spell_Master -> Base -> Feat chain -> GrantedSpell -> Selector/SubSpell/Choice fallback.
        uint ResolveTimerSlot(uint timerSlotPropId)
        {
            if (usageActionProps is not null && ReadPropertyIdRef(usageActionProps, timerSlotPropId) is > 0 and uint u1)
                return u1;
            if (usageSpellMasterProps is not null && ReadPropertyIdRef(usageSpellMasterProps, timerSlotPropId) is > 0 and uint u2)
                return u2;
            if (baseSpellMasterProps is not null && ReadPropertyIdRef(baseSpellMasterProps, timerSlotPropId) is > 0 and uint u3)
                return u3;
            if (baseProps is not null && ReadPropertyIdRef(baseProps, timerSlotPropId) is > 0 and uint u4)
                return u4;
            if (featChainProps is not null)
            {
                for (int i = 0; i < featChainProps.Count; i++)
                {
                    if (ReadPropertyIdRef(featChainProps[i], timerSlotPropId) is > 0 and uint uf)
                        return uf;
                }
            }
            if (grantedSpellProps is not null)
            {
                for (int i = 0; i < grantedSpellProps.Count; i++)
                {
                    if (ReadPropertyIdRef(grantedSpellProps[i], timerSlotPropId) is > 0 and uint ug)
                        return ug;
                }
            }
            if (selectorFallbackProps is not null)
            {
                for (int i = 0; i < selectorFallbackProps.Count; i++)
                {
                    if (ReadPropertyIdRef(selectorFallbackProps[i], timerSlotPropId) is > 0 and uint us)
                        return us;
                }
            }
            return 0u;
        }

        if (baseCooldownSeconds <= 0.0 && selectorFallbackProps is not null)
        {
            for (int i = 0; i < selectorFallbackProps.Count; i++)
            {
                var fp = selectorFallbackProps[i];
                double cd = Math.Max(
                    TryReadCooldownDurationWeenieProp(fp, ActionCooldownDuration1PropertyId),
                    Math.Max(
                        TryReadCooldownDurationWeenieProp(fp, ActionCooldownDuration2PropertyId),
                        TryReadCooldownDurationWeenieProp(fp, ActionCooldownDuration3PropertyId)));
                if (cd > baseCooldownSeconds)
                    baseCooldownSeconds = cd;
            }
        }

        var timerIds = new List<uint>(3);
        uint t1 = ResolveTimerSlot(ActionCooldownTimer1PropertyId);
        uint t2 = ResolveTimerSlot(ActionCooldownTimer2PropertyId);
        uint t3 = ResolveTimerSlot(ActionCooldownTimer3PropertyId);
        if (t1 > 0) timerIds.Add(t1);
        if (t2 > 0 && !timerIds.Contains(t2)) timerIds.Add(t2);
        if (t3 > 0 && !timerIds.Contains(t3)) timerIds.Add(t3);

        bool metadataReadFailed = !hop0PropsLoaded || hadError;
        bool? supportsExtend = sawExtendSupported
            ? true
            : (!metadataReadFailed ? false : null);

        var meta = new ResolvedActionMetadata(
            did,
            resolvedActionDid != 0 ? resolvedActionDid : did,
            resolvedName,
            timerIds.Count == 0 ? Array.Empty<uint>() : timerIds.ToArray(),
            chargePropId,
            baseCooldownSeconds,
            spCost,
            isActive,
            isToggle,
            isHarmful,
            targetType,
            supportsExtend,
            metadataReadFailed,
            grantedEffectDids.Count == 0 ? null : grantedEffectDids.ToArray(),
            togglePropId);

        // Guard against negative-cache poisoning when .dat or PropertyMaster is not yet ready.
        if (!metadataReadFailed && (!string.IsNullOrEmpty(resolvedName) || _data.PropertyMaster is not null))
            _actionMetaCache[did] = meta;

        return meta;
    }

    // -------------------------------------------------------------------------
    // Async Off-Render-Thread Scanners (Active Buffs & 4-Source Build Abilities)
    // -------------------------------------------------------------------------

    internal void TriggerActiveBuffScan()
    {
        if (_disposed)
            return;
        if (Interlocked.CompareExchange(ref _activeScanRunning, 1, 0) != 0)
            return;

        int startEpoch = Volatile.Read(ref _sessionEpoch);
        Volatile.Write(ref _activeScanStatus, "Scanning active buffs...");
        _ = Task.Run(() =>
        {
            try
            {
                ActiveBuffCandidate[] scanned = ScanActiveBuffsSnapshot();
                if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
                {
                    Volatile.Write(ref _activeBuffCandidates, scanned);
                    Volatile.Write(
                        ref _activeScanStatus,
                        scanned.Length == 0
                            ? "No active effects detected (log in to a character first)."
                            : string.Create(CultureInfo.InvariantCulture, $"Found {scanned.Length} active buff(s)."));
                }
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("active-buff-scan", ex);
                if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
                    Volatile.Write(ref _activeScanStatus, "Active buff scan failed (see buff-bot.log).");
            }
            finally
            {
                Volatile.Write(ref _activeScanRunning, 0);
            }
        });
    }

    internal ActiveBuffCandidate[] ScanActiveBuffsSnapshot()
    {
        if (Interlocked.Exchange(ref _hotbarMapDirty, 0) != 0 || Volatile.Read(ref _hotbarDidMap).Count == 0)
            RefreshHotbarDidMap();

        double now = CurrentNow;
        ActiveBuffObservation[]? live = null;
        bool alreadySeeded;
        lock (_gate)
        {
            alreadySeeded = _effectsSeededForCharId.HasValue;
            if (alreadySeeded)
                live = SnapshotLiveEffectsLocked(now);
        }

        if (!alreadySeeded)
        {
            ActiveBuffObservation[]? seeded = ReadActiveEffectsFromSdk(now);
            if (seeded is not null)
            {
                lock (_gate)
                {
                    if (!_disposed)
                    {
                        if (_character is > 0 and < ulong.MaxValue)
                        {
                            _effectsSeededForCharId = _character;
                            _effectsSeedAttempts = Math.Min(MaxStartupEffectSeedAttempts, _effectsSeedAttempts + 1);
                            _lastEffectsSeedAttemptMono = now;
                        }
                        for (int i = 0; i < seeded.Length; i++)
                        {
                            var eff = seeded[i];
                            if (!_liveEffectsById.ContainsKey(eff.EffectId))
                                _liveEffectsById[eff.EffectId] = new LiveEffectState(eff, eff.RemainingSeconds, now);
                        }
                        if (seeded.Length > 0 || _liveEffectsById.Count > 0 || _effectsSeedAttempts >= MaxStartupEffectSeedAttempts)
                            _effectsSeedFinalized = true;
                        live = SnapshotLiveEffectsLocked(now);
                    }
                }
            }
            live ??= seeded;
        }

        if (live is null || live.Length == 0)
            return Array.Empty<ActiveBuffCandidate>();

        var hotbarMap = Volatile.Read(ref _hotbarDidMap);
        var buildAbilities = Volatile.Read(ref _scannedBuildAbilities);

        // Build lookup tables for normalized-name and DID matching.
        var hotbarByNorm = new Dictionary<string, (int Bar, int Slot, uint Did)>(StringComparer.Ordinal);
        var hotbarByDid = new Dictionary<uint, (int Bar, int Slot)>();
        foreach (var kv in hotbarMap)
        {
            if (kv.Value > 0)
            {
                hotbarByDid.TryAdd(kv.Value, kv.Key);
                var meta = ResolveActionMetadata(kv.Value);
                if (meta.ResolvedActionDid > 0)
                    hotbarByDid.TryAdd(meta.ResolvedActionDid, kv.Key);
                string norm = BuffEffectMatcher.NormalizeBuffName(meta.Name);
                if (norm.Length > 0)
                    hotbarByNorm.TryAdd(norm, (kv.Key.Bar1, kv.Key.Slot1, kv.Value));
            }
        }

        var buildByNorm = new Dictionary<string, BuildAbilityEntry>(StringComparer.Ordinal);
        var buildByDid = new Dictionary<uint, BuildAbilityEntry>();
        for (int i = 0; i < buildAbilities.Length; i++)
        {
            var entry = buildAbilities[i];
            if (entry.ActionDid > 0)
                buildByDid.TryAdd(entry.ActionDid, entry);
            string norm = BuffEffectMatcher.NormalizeBuffName(entry.Name);
            if (norm.Length > 0)
                buildByNorm.TryAdd(norm, entry);
        }

        var seenEffectDids = new HashSet<int>();
        var list = new List<ActiveBuffCandidate>(live.Length);

        for (int i = 0; i < live.Length; i++)
        {
            var obs = live[i];
            if (obs is null || obs.IsHarmful)
                continue;
            if (obs.EffectDid > 0 && !seenEffectDids.Add(obs.EffectDid))
                continue;

            int matchedBar = 0;
            int matchedSlot = 0;
            uint matchedActionDid = 0;
            string matchedSource = "Unbound (assign Hotbar/Skill)";

            string normName = BuffEffectMatcher.NormalizeBuffName(obs.Name);

            // 1. Prefer hotbar slot matched by SpellDid / SourceDid or normalized name
            if (obs.SpellDid > 0 && hotbarByDid.TryGetValue(obs.SpellDid, out var hbBySpell))
            {
                matchedBar = hbBySpell.Bar;
                matchedSlot = hbBySpell.Slot;
                matchedActionDid = obs.SpellDid;
                matchedSource = string.Create(CultureInfo.InvariantCulture, $"Bar {matchedBar} Slot {matchedSlot}");
            }
            else if (obs.SourceDid > 0 && hotbarByDid.TryGetValue(obs.SourceDid, out var hbBySrc))
            {
                matchedBar = hbBySrc.Bar;
                matchedSlot = hbBySrc.Slot;
                matchedActionDid = obs.SourceDid;
                matchedSource = string.Create(CultureInfo.InvariantCulture, $"Bar {matchedBar} Slot {matchedSlot}");
            }
            else if (normName.Length > 0 && hotbarByNorm.TryGetValue(normName, out var hbByName))
            {
                matchedBar = hbByName.Bar;
                matchedSlot = hbByName.Slot;
                matchedActionDid = hbByName.Did;
                matchedSource = string.Create(CultureInfo.InvariantCulture, $"Bar {matchedBar} Slot {matchedSlot}");
            }
            // 2. Fallback to scanned build abilities (Hotbar -> Spell -> Enhancement -> Feat)
            else if (obs.SpellDid > 0 && buildByDid.TryGetValue(obs.SpellDid, out var bBySpell))
            {
                matchedBar = bBySpell.Hotbar;
                matchedSlot = bBySpell.Slot;
                matchedActionDid = bBySpell.ActionDid;
                matchedSource = bBySpell.SourceLabel;
            }
            else if (normName.Length > 0 && buildByNorm.TryGetValue(normName, out var bByName))
            {
                matchedBar = bByName.Hotbar;
                matchedSlot = bByName.Slot;
                matchedActionDid = bByName.ActionDid;
                matchedSource = bByName.SourceLabel;
            }
            else if (obs.SpellDid > 0)
            {
                matchedActionDid = obs.SpellDid;
                matchedSource = string.Create(CultureInfo.InvariantCulture, $"Action 0x{obs.SpellDid:X8}");
            }

            list.Add(new ActiveBuffCandidate(
                obs.EffectId,
                obs.EffectDid,
                string.IsNullOrWhiteSpace(obs.Name)
                    ? string.Create(CultureInfo.InvariantCulture, $"Effect 0x{obs.EffectDid:X}")
                    : obs.Name,
                obs.RemainingSeconds,
                obs.DurationSeconds,
                obs.IsPermanent,
                obs.IsGuildBuff,
                obs.IsHarmful,
                obs.SpellDid,
                matchedBar,
                matchedSlot,
                matchedActionDid,
                matchedSource));
        }

        list.Sort((a, b) =>
        {
            if (a.IsGuildBuff != b.IsGuildBuff)
                return a.IsGuildBuff ? 1 : -1;
            return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
        });

        var result = list.ToArray();
        Volatile.Write(ref _activeBuffCandidates, result);
        return result;
    }

    internal void TriggerBuildAbilityScan()
    {
        if (_disposed)
            return;
        if (Interlocked.CompareExchange(ref _buildScanRunning, 1, 0) != 0)
            return;

        int startEpoch = Volatile.Read(ref _sessionEpoch);
        Volatile.Write(ref _buildScanStatus, "Scanning hotbars, spellbooks, enhancements, destinies & feats...");
        _ = Task.Run(async () =>
        {
            try
            {
                BuildAbilityEntry[] entries = await ScanBuildAbilitiesAsync().ConfigureAwait(false);
                if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
                {
                    Volatile.Write(ref _scannedBuildAbilities, entries);
                    Volatile.Write(
                        ref _buildScanStatus,
                        entries.Length == 0
                            ? "No castable abilities found (log in to a character first)."
                            : string.Create(CultureInfo.InvariantCulture,
                                $"Scanned {entries.Length} abilities (Hotbars, Spellbooks, Trees & Feats)."));
                }
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("build-ability-scan", ex);
                if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
                    Volatile.Write(ref _buildScanStatus, "Ability scan failed (see buff-bot.log).");
            }
            finally
            {
                Volatile.Write(ref _buildScanRunning, 0);
            }
        });
    }

    internal async Task<BuildAbilityEntry[]> ScanBuildAbilitiesAsync()
    {
        int startEpoch = Volatile.Read(ref _sessionEpoch);
        var results = new List<BuildAbilityEntry>(128);
        var seenHotbarSlots = new HashSet<(int Bar1, int Slot1)>();
        var seenDirectActionDids = new HashSet<uint>();

        // 1. Hotbar Map (excludes WeaponSet ShortcutType == 18 when ItemIid == 0)
        try
        {
            var hotbarSlots = _data.GetHotbarMap();
            if (hotbarSlots is not null)
            {
                var didMap = new Dictionary<(int Bar1, int Slot1), uint>(64);
                var slotMetaMap = new Dictionary<(int Bar1, int Slot1), HotbarSlotMeta>(64);
                var validSlots = new List<(int Bar1, int Slot1, IHotbarSlot Slot)>(64);
                var itemEntityTasks = new Dictionary<ulong, Task<IEntity?>>();
                ulong? currentCharId = SafeGetCurrentCharacterId();
                bool hotbarHasExtend = false;

                foreach (var slot in hotbarSlots)
                {
                    if (slot is null || slot.Bar >= 20 || slot.Slot >= 10)
                        continue;

                    int bar1 = (int)slot.Bar + 1;
                    int slot1 = (int)slot.Slot + 1;
                    if (!seenHotbarSlots.Add((bar1, slot1)))
                        continue;

                    bool isWeaponSet = slot.ShortcutType == WeaponSetShortcutType && slot.ItemIid == 0;
                    if (isWeaponSet)
                        continue;

                    uint refDid = slot.ReferenceDid;
                    if (refDid == 0 && slot.ItemIid == 0)
                        continue;

                    validSlots.Add((bar1, slot1, slot));
                    slotMetaMap[(bar1, slot1)] = new HotbarSlotMeta(
                        slot.Bar,
                        slot.Slot,
                        slot.ShortcutType,
                        refDid,
                        slot.ItemIid,
                        slot.MetamagicsOn,
                        slot.MetamagicsOff);

                    if (slot.ItemIid > 0 && slot.ItemIid != currentCharId && !itemEntityTasks.ContainsKey(slot.ItemIid))
                    {
                        itemEntityTasks[slot.ItemIid] = SafeGetEntityAsync(slot.ItemIid);
                    }
                }

                if (itemEntityTasks.Count > 0)
                {
                    await Task.WhenAll(itemEntityTasks.Values).ConfigureAwait(false);
                }

                foreach (var (bar1, slot1, slot) in validSlots)
                {
                    uint refDid = slot.ReferenceDid;
                    uint effectiveDid = refDid;
                    string itemDisplayName = "";

                    if (slot.ItemIid > 0 && itemEntityTasks.TryGetValue(slot.ItemIid, out var entTask))
                    {
                        IEntity? itemEnt = entTask.Result;
                        if (itemEnt is not null && !SafeIsDeleted(itemEnt))
                        {
                            ulong entId = 0;
                            try { entId = itemEnt.InstanceId; } catch { }
                            if (entId != currentCharId)
                            {
                                CachedHotbarItemMeta? extracted = ExtractHotbarItemMeta(itemEnt, refDid);
                                if (extracted is not null)
                                {
                                    CacheHotbarItemMeta(slot.ItemIid, extracted);
                                    if (extracted.ResolvedDid > 0)
                                        effectiveDid = extracted.ResolvedDid;
                                    itemDisplayName = extracted.DisplayName;
                                }
                            }
                        }
                    }

                    if (effectiveDid == 0 && slot.ItemIid > 0 && _itemEntityMetaCache.TryGetValue(slot.ItemIid, out var cachedItem))
                    {
                        effectiveDid = cachedItem.ResolvedDid;
                        if (string.IsNullOrWhiteSpace(itemDisplayName))
                            itemDisplayName = cachedItem.DisplayName;
                    }

                    if (effectiveDid > 0)
                    {
                        didMap[(bar1, slot1)] = effectiveDid;
                        if (!hotbarHasExtend && slot.ItemIid == 0 && IsExtendGrantingFeatDid(effectiveDid))
                            hotbarHasExtend = true;
                    }

                    ResolvedActionMetadata? meta = effectiveDid > 0 ? ResolveActionMetadata(effectiveDid) : null;
                    string name = !string.IsNullOrWhiteSpace(itemDisplayName)
                        ? itemDisplayName
                        : (!string.IsNullOrWhiteSpace(meta?.Name)
                            ? meta.Name
                            : (slot.ItemIid != 0
                                ? string.Create(CultureInfo.InvariantCulture, $"Hotbar Item (B{bar1}S{slot1})")
                                : string.Create(CultureInfo.InvariantCulture, $"Hotbar Action 0x{effectiveDid:X}")));
                    string sourceLabel = string.Create(CultureInfo.InvariantCulture, $"Bar {bar1} Slot {slot1}");
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Hotbar,
                        name,
                        sourceLabel,
                        bar1,
                        slot1,
                        effectiveDid,
                        meta?.BaseCooldownSeconds ?? 0.0,
                        meta?.SpCost ?? 0,
                        meta?.IsHarmful ?? false,
                        meta?.IsToggle ?? false,
                        meta?.TargetType));
                }

                if (Volatile.Read(ref _sessionEpoch) == startEpoch)
                {
                    Volatile.Write(
                        ref _hotbarDidMap,
                        didMap.Count == 0 ? FrozenDictionary<(int Bar1, int Slot1), uint>.Empty : didMap.ToFrozenDictionary());
                    Volatile.Write(
                        ref _hotbarSlotMetaMap,
                        slotMetaMap.Count == 0 ? FrozenDictionary<(int Bar1, int Slot1), HotbarSlotMeta>.Empty : slotMetaMap.ToFrozenDictionary());
                    Volatile.Write(ref _hotbarHasExtend, hotbarHasExtend ? 1 : 0);
                    Volatile.Write(ref _hotbarMapDirty, 0);
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-hotbar-map", ex);
        }

        // 2. Spellbooks (PreparedSpells + KnownSpells; keep outer spell DID for InvokeAction)
        var seenSpells = new HashSet<uint>();
        try
        {
            var spellbooks = _data.GetSpellbooks();
            if (spellbooks is not null)
            {
                var preparedSet = new HashSet<uint>();
                var spellDids = new List<uint>();
                foreach (var book in spellbooks)
                {
                    if (book is null)
                        continue;
                    if (book.PreparedSpells is not null)
                    {
                        foreach (uint did in book.PreparedSpells)
                        {
                            if (did != 0)
                            {
                                preparedSet.Add(did);
                                if (seenSpells.Add(did))
                                    spellDids.Add(did);
                            }
                        }
                    }
                    if (book.KnownSpells is not null)
                    {
                        foreach (uint did in book.KnownSpells)
                        {
                            if (did != 0 && seenSpells.Add(did))
                                spellDids.Add(did);
                        }
                    }
                }

                for (int i = 0; i < spellDids.Count; i++)
                {
                    uint did = spellDids[i];
                    if (!seenDirectActionDids.Add(did))
                        continue;

                    ResolvedActionMetadata meta = ResolveActionMetadata(did);
                    string name = !string.IsNullOrWhiteSpace(meta.Name)
                        ? meta.Name
                        : string.Create(CultureInfo.InvariantCulture, $"Spell 0x{did:X}");
                    string sourceLabel = preparedSet.Contains(did) ? "Prepared Spell" : "Known Spell";
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Spell,
                        name,
                        sourceLabel,
                        0,
                        0,
                        did,
                        meta.BaseCooldownSeconds,
                        meta.SpCost,
                        meta.IsHarmful,
                        meta.IsToggle,
                        meta.TargetType));
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-build-spellbooks", ex);
        }

        // 3. Enhancements, Epic Destinies, and Reaper Trees
        ScanEnhancementTreeGroup(SafeGetTrees(() => _data.Enhancements), "Enhancement", results, seenDirectActionDids);
        ScanEnhancementTreeGroup(SafeGetTrees(() => _data.DestinyTrees), "Epic Destiny", results, seenDirectActionDids);
        ScanEnhancementTreeGroup(SafeGetTrees(() => _data.ReaperTrees), "Reaper Tree", results, seenDirectActionDids);

        // 4. Character Build Active Usable Feats & ICharacter.Properties Spellbook Fallback (GetCharacterBuildDataAsync + selfEntity.InstanceProperties)
        try
        {
            ulong? charId = SafeGetCurrentCharacterId();
            if (charId is > 0 and < ulong.MaxValue)
            {
                Task<ICharacter?> buildDataTask = SafeGetCharacterBuildDataAsync(charId.Value);
                Task<IEntity?> selfEntityTask = SafeGetEntityAsync(charId.Value);
                await Task.WhenAll(buildDataTask, selfEntityTask).ConfigureAwait(false);

                var featDids = new HashSet<uint>();
                var buildSpellDids = new HashSet<uint>();
                if (buildDataTask.Result?.Properties is { } charProps)
                {
                    CollectFeatDidsFromProperties(charProps, featDids, depth: 0);
                    CollectBuildSpellDidsFromProperties(charProps, buildSpellDids, depth: 0);
                }
                if (selfEntityTask.Result is { } selfEnt && !SafeIsDeleted(selfEnt) && selfEnt.InstanceProperties is { } instProps)
                {
                    CollectFeatDidsFromProperties(instProps, featDids, depth: 0);
                    CollectBuildSpellDidsFromProperties(instProps, buildSpellDids, depth: 0);
                }

                // Fallback for mid-session DH attach when GetSpellbooks() is empty: add trained/prepared spells from ICharacter.Properties!
                foreach (uint spellDid in buildSpellDids)
                {
                    if (!seenSpells.Add(spellDid) || !seenDirectActionDids.Add(spellDid))
                        continue;

                    ResolvedActionMetadata meta = ResolveActionMetadata(spellDid);
                    string name = !string.IsNullOrWhiteSpace(meta.Name)
                        ? meta.Name
                        : string.Create(CultureInfo.InvariantCulture, $"Spell 0x{spellDid:X}");
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Spell,
                        name,
                        "Known Spell",
                        0,
                        0,
                        spellDid,
                        meta.BaseCooldownSeconds,
                        meta.SpCost,
                        meta.IsHarmful,
                        meta.IsToggle,
                        meta.TargetType));
                }

                bool buildHasExtend = EvaluateBuildHasExtend(
                    buildDataTask.Result,
                    selfEntityTask.Result is { } se && !SafeIsDeleted(se) ? se : null);
                if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
                {
                    lock (_gate)
                    {
                        if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
                        {
                            _buildHasExtend = buildHasExtend;
                            Volatile.Write(ref _buildExtendDirty, 0);
                            EvaluateLocked(CurrentNow);
                        }
                    }
                }

                foreach (uint featDid in featDids)
                {
                    ResolvedActionMetadata meta = ResolveActionMetadata(featDid);
                    bool isUsableActive = meta.IsActive
                        || meta.ResolvedActionDid != featDid
                        || meta.BaseCooldownSeconds > 0.0
                        || meta.CooldownTimerPropIds.Length > 0
                        || meta.SpCost > 0
                        || meta.ChargePropId.HasValue;
                    if (!isUsableActive || meta.ResolvedActionDid == 0)
                        continue;
                    if (!seenDirectActionDids.Add(meta.ResolvedActionDid))
                        continue;

                    string name = !string.IsNullOrWhiteSpace(meta.Name)
                        ? meta.Name
                        : string.Create(CultureInfo.InvariantCulture, $"Feat 0x{meta.ResolvedActionDid:X}");
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Feat,
                        name,
                        "Active Feat",
                        0,
                        0,
                        meta.ResolvedActionDid,
                        meta.BaseCooldownSeconds,
                        meta.SpCost,
                        meta.IsHarmful,
                        meta.IsToggle,
                        meta.TargetType));
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-build-feats", ex);
        }

        results.Sort((a, b) =>
        {
            int catCmp = a.Category.CompareTo(b.Category);
            if (catCmp != 0) return catCmp;
            int nameCmp = StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name);
            if (nameCmp != 0) return nameCmp;
            int hbCmp = a.Hotbar.CompareTo(b.Hotbar);
            if (hbCmp != 0) return hbCmp;
            int slCmp = a.Slot.CompareTo(b.Slot);
            return slCmp != 0 ? slCmp : a.ActionDid.CompareTo(b.ActionDid);
        });

        var arr = results.ToArray();
        if (!_disposed && Volatile.Read(ref _sessionEpoch) == startEpoch)
            Volatile.Write(ref _scannedBuildAbilities, arr);

        return arr;
    }

    internal static BuildAbilityEntry[] FilterBuildAbilities(
        BuildAbilityEntry[]? entries,
        string? query,
        int categoryFilter,
        bool beneficialSelfOnly)
    {
        if (entries is null || entries.Length == 0)
            return Array.Empty<BuildAbilityEntry>();

        string trimmed = (query ?? "").Trim();
        string[] tokens = trimmed.Length == 0
            ? Array.Empty<string>()
            : trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var matched = new List<BuildAbilityEntry>(entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            var e = entries[i];
            if (categoryFilter > 0 && ((int)e.Category + 1) != categoryFilter)
                continue;

            if (beneficialSelfOnly
                && (e.IsHarmful
                    || (e.TargetType is int tt
                        && (tt & (TargetTypeFoeMask | TargetTypeUndeadFoeMask)) != 0
                        && (tt & (TargetTypeSelfMask | TargetTypeFriendMask | TargetTypeUndeadFriendMask)) == 0)))
                continue;

            if (tokens.Length > 0)
            {
                bool allMatch = true;
                for (int t = 0; t < tokens.Length; t++)
                {
                    if (!e.SearchText.Contains(tokens[t], StringComparison.OrdinalIgnoreCase))
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (!allMatch)
                    continue;
            }

            matched.Add(e);
        }

        return matched.ToArray();
    }

    private static BuildAbilityEntry BuildAbility(
        BuildAbilityCategory category,
        string name,
        string sourceLabel,
        int hotbar,
        int slot,
        uint actionDid,
        double baseCooldownSeconds,
        int spCost,
        bool isHarmful,
        bool isToggle,
        int? targetType)
    {
        string search = string.Create(
            CultureInfo.InvariantCulture,
            $"{name} {sourceLabel} {category} {(actionDid > 0 ? $"0x{actionDid:X}" : "")}");
        return new BuildAbilityEntry(
            category,
            name,
            sourceLabel,
            hotbar,
            slot,
            actionDid,
            baseCooldownSeconds,
            spCost,
            isHarmful,
            isToggle,
            targetType,
            search);
    }

    // -------------------------------------------------------------------------
    // Event Subscriptions & Handlers
    // -------------------------------------------------------------------------

    private void SubscribeEvents()
    {
        try { _events.OnEffectExpress?.AddHandler(OnEffectExpressAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-effect-express", ex); }

        try { _events.OnEffectSuppress?.AddHandler(OnEffectSuppressAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-effect-suppress", ex); }

        try { _events.OnEffectUpdateDuration?.AddHandler(OnEffectUpdateDurationAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-effect-duration", ex); }

        try { _events.OnEffectAblativeUse?.AddHandler(OnEffectAblativeUseAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-effect-ablative", ex); }

        try { _events.OnEffectDialog?.AddHandler(OnEffectDialogAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-effect-dialog", ex); }

        try { _events.OnHotbarUsage?.AddHandler(OnHotbarUsageAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-hotbar-usage", ex); }

        try { _events.OnHotbarChange?.AddHandler(OnHotbarChangeAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-hotbar-change", ex); }

        try { _events.KeyDown?.AddHandler(OnKeyDownAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-keydown", ex); }

        try { _events.KeyUp?.AddHandler(OnKeyUpAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-keyup", ex); }

        try { _events.OnLogin?.AddHandler(_ => OnSessionResetAsync()); }
        catch (Exception ex) { LogErrorRateLimited("sub-login", ex); }

        try { _events.OnLogout?.AddHandler(() => OnSessionResetAsync()); }
        catch (Exception ex) { LogErrorRateLimited("sub-logout", ex); }

        try { _events.OnChatCommand?.AddHandler("bb", OnChatCommandAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-chat-bb", ex); }

        try { _events.OnChatCommand?.AddHandler("buffbot", OnChatCommandAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-chat-buffbot", ex); }

        try { _events.OnProgressStart?.AddHandler(OnProgressStartAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-progress-start", ex); }

        try { _events.OnProgressStop?.AddHandler(OnProgressStopAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-progress-stop", ex); }

        try { _events.OnRunScript?.AddHandler(OnRunScriptAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-run-script", ex); }

        try { _events.OnUserInputState?.AddHandler(OnUserInputStateAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-user-input-state", ex); }

        try { _events.OnUserInput?.AddHandler(OnUserInputAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-user-input", ex); }

        try { _events.OnLevelup?.AddHandler(_ => OnBuildChangedAsync()); }
        catch (Exception ex) { LogErrorRateLimited("sub-levelup", ex); }

        try { _events.OnAllEnhancementsUpdated?.AddHandler(() => OnBuildChangedAsync()); }
        catch (Exception ex) { LogErrorRateLimited("sub-all-enhancements", ex); }

        try { _events.OnEnhancementTreeUpdated?.AddHandler(_ => OnBuildChangedAsync()); }
        catch (Exception ex) { LogErrorRateLimited("sub-enhancement-tree", ex); }
    }

    private Task OnBuildChangedAsync()
    {
        if (_disposed)
            return Task.CompletedTask;

        Volatile.Write(ref _buildExtendDirty, 1);
        _ = RunScheduledTickAsync();
        return Task.CompletedTask;
    }

    private bool IsProgressBarActiveLocked(double now)
    {
        if (_progressBarActive && (!double.IsFinite(_progressBarDeadline) || now >= _progressBarDeadline))
        {
            _progressBarActive = false;
            _progressBarDeadline = double.NegativeInfinity;
        }
        return _progressBarActive;
    }

    private Dictionary<string, ResolvedBuffActionMeta>? BuildAllResolvedMetaLocked()
    {
        if (_settings.Buffs is not { Length: > 0 } buffs)
            return null;
        var map = new Dictionary<string, ResolvedBuffActionMeta>(buffs.Length, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < buffs.Length; i++)
        {
            var def = buffs[i];
            if (def is null || !def.Enabled) continue;
            var meta = BuildResolvedBuffMeta(def);
            if (meta is not null)
                map[def.Id] = meta;
        }
        return map;
    }

    private Task OnProgressStartAsync(string? _)
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;

            double now = CurrentNow;
            _progressBarActive = true;
            _progressBarDeadline = now + BuffCooldownTracker.ProgressBarSafetyCapSeconds;
            _cooldowns.SetProgressBarActive(true, now);

            if (_queue.IsCastSequenceActive
                && _queue.ActiveSequenceBuffId is not null
                && now >= _queue.ActiveSequenceLastAttemptAt)
            {
                _queue.ConfirmActiveSequenceAttempt(now, _settings, _cooldowns, _settings.Buffs, BuildAllResolvedMetaLocked());
            }

            EvaluateLocked(now);
            SyncTickCadenceLocked();
        }

        return Task.CompletedTask;
    }

    private Task OnProgressStopAsync(string? _)
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;

            double now = CurrentNow;
            _progressBarActive = false;
            _progressBarDeadline = double.NegativeInfinity;
            _cooldowns.SetProgressBarActive(false, now);
            EvaluateLocked(now);
        }

        return Task.CompletedTask;
    }

    private Task OnRunScriptAsync(ScriptEventArgs args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        try
        {
            ulong selfId = _character ?? SafeGetCurrentCharacterId() ?? 0ul;
            if (selfId == 0 || args.ScriptSourceIid != selfId)
                return Task.CompletedTask;

            lock (_gate)
            {
                if (_disposed)
                    return Task.CompletedTask;

                double now = CurrentNow;
                if (_queue.IsCastSequenceActive
                    && _queue.ActiveSequenceBuffId is not null
                    && now >= _queue.ActiveSequenceLastAttemptAt)
                {
                    if (_queue.ConfirmActiveSequenceAttempt(now, _settings, _cooldowns, _settings.Buffs, BuildAllResolvedMetaLocked()))
                    {
                        EvaluateLocked(now);
                        SyncTickCadenceLocked();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("evt-run-script", ex);
        }

        return Task.CompletedTask;
    }

    private Task OnUserInputStateAsync(uint inputAction, InputState state, ulong timestamp)
    {
        if (_disposed)
            return Task.CompletedTask;

        // STRICTLY InputState.Pressed ONLY — NEVER InputState.Released!
        if (state != InputState.Pressed)
            return Task.CompletedTask;

        bool stopped = false;
        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;

            double now = CurrentNow;
            if (now <= _ignoreUserInputUntil)
                return Task.CompletedTask;

            stopped = HardStopOnUserActionLocked(now);
        }

        if (stopped)
            SetLastActionMessage("Cast sequence stopped (user action)");

        return Task.CompletedTask;
    }

    private Task OnUserInputAsync(uint inputAction, ulong timestamp)
    {
        if (_disposed)
            return Task.CompletedTask;

        bool stopped = false;
        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;

            double now = CurrentNow;
            if (now <= _ignoreUserInputUntil)
                return Task.CompletedTask;

            stopped = HardStopOnUserActionLocked(now);
        }

        if (stopped)
            SetLastActionMessage("Cast sequence stopped (user action)");

        return Task.CompletedTask;
    }

    private Task OnHotbarChangeAsync(HotbarChangeArgs args)
    {
        if (_disposed)
            return Task.CompletedTask;

        Volatile.Write(ref _hotbarMapDirty, 1);
        return Task.CompletedTask;
    }

    private Task OnEffectExpressAsync(IEffectExpress args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        try
        {
            double now = CurrentNow;
            int effectId = args.EffectId ?? args.EffectDid;
            int effectDid = args.EffectDid;

            bool isInstantaneous = DetectIsInstantaneous( args.Properties, effectDid );
            var obs = BuildObservationFromExpress(effectId, effectDid, args, now);

            lock (_gate)
            {
                if (_disposed)
                    return Task.CompletedTask;

                if (isInstantaneous)
                {
                    _liveEffectsById.Remove(effectId);
                }
                else
                {
                    _liveEffectsById[effectId] = new LiveEffectState(obs, obs.RemainingSeconds, now);
                }
                if (_character is > 0 and < ulong.MaxValue)
                    _effectsSeedFinalized = true;
                if (!isInstantaneous)
                {
                    TryAutoLearnFromEffectLocked(obs, now);
                    if (_isRecordingBuffRoutine)
                        TryRecordBuffFromEffectLocked(obs, now, fromDialog: false);
                }
                EvaluateLocked(now);
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("evt-effect-express", ex);
        }

        return Task.CompletedTask;
    }

    private Task OnEffectSuppressAsync(int effectId)
    {
        if (_disposed)
            return Task.CompletedTask;

        try
        {
            _effectDurationHints.TryRemove(effectId, out _);
            _effectDialogByEffectId.TryRemove(effectId, out _);

            lock (_gate)
            {
                if (_disposed)
                    return Task.CompletedTask;

                if (_liveEffectsById.Remove(effectId))
                    EvaluateLocked(CurrentNow);
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("evt-effect-suppress", ex);
        }

        return Task.CompletedTask;
    }

    private Task OnEffectUpdateDurationAsync(IEffectUpdateDuration args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        try
        {
            double now = CurrentNow;
            double rem = Math.Max(0.0, args.RemainingSeconds);
            double orig = float.IsFinite(args.OriginalDuration) && args.OriginalDuration > 0f
                ? args.OriginalDuration
                : rem;

            if (_effectDurationHints.Count >= MaxEffectDialogCacheEntries)
                _effectDurationHints.Clear();
            _effectDurationHints[args.EffectId] = new EffectDurationHint(rem, orig, args.IsPaused, now);

            lock (_gate)
            {
                if (_disposed)
                    return Task.CompletedTask;

                if (_liveEffectsById.TryGetValue(args.EffectId, out var existing))
                {
                    var updatedObs = existing.Observation with
                    {
                        RemainingSeconds = rem,
                        DurationSeconds = orig > 0.0 ? orig : existing.Observation.DurationSeconds,
                        IsPermanent = false,
                        IsPaused = args.IsPaused
                    };
                    _liveEffectsById[args.EffectId] = new LiveEffectState(updatedObs, rem, now);
                    EvaluateLocked(now);
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("evt-effect-duration", ex);
        }

        return Task.CompletedTask;
    }

    private Task OnEffectAblativeUseAsync(IEffectAblativeUse args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        try
        {
            lock (_gate)
            {
                if (_disposed)
                    return Task.CompletedTask;

                if (_liveEffectsById.TryGetValue(args.EffectId, out var existing))
                {
                    int nextAblative = Math.Max(0, existing.Observation.AblativeReduction - Math.Max(0, args.DamageAmount));
                    _liveEffectsById[args.EffectId] = existing with
                    {
                        Observation = existing.Observation with { AblativeReduction = nextAblative }
                    };
                    EvaluateLocked(CurrentNow);
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("evt-effect-ablative", ex);
        }

        return Task.CompletedTask;
    }

    private Task OnEffectDialogAsync(IEffectDialog args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        try
        {
            uint spellDid = args.EffectSpellDid > 0 ? unchecked((uint)args.EffectSpellDid) : 0u;
            uint sourceDid = args.EffectSource > 0 ? unchecked((uint)(args.EffectSource & 0xFFFFFFFFL)) : 0u;

            if (_effectDialogByEffectId.Count >= MaxEffectDialogCacheEntries)
                _effectDialogByEffectId.Clear();
            if (_effectDialogByDid.Count >= MaxEffectDialogCacheEntries)
                _effectDialogByDid.Clear();

            var info = new EffectDialogInfo(spellDid, sourceDid);
            if (args.EffectId != 0)
                _effectDialogByEffectId[args.EffectId] = info;
            if (args.EffectDid > 0)
                _effectDialogByDid[args.EffectDid] = info;

            if (args.EffectDid > 0)
            {
                double now = CurrentNow;
                bool isInstantaneous = DetectIsInstantaneous(args.Properties, args.EffectDid);
                var obs = BuildObservationFromDialog(args, spellDid, sourceDid, now);

                lock (_gate)
                {
                    if (_disposed)
                        return Task.CompletedTask;

                    if (_liveEffectsById.TryGetValue(args.EffectId, out var existing))
                    {
                        var enriched = existing.Observation with
                        {
                            SpellDid = spellDid > 0 ? spellDid : existing.Observation.SpellDid,
                            SourceDid = sourceDid > 0 ? sourceDid : existing.Observation.SourceDid,
                            IsGuildBuff = existing.Observation.IsGuildBuff || obs.IsGuildBuff,
                            IsHarmful = existing.Observation.IsHarmful || obs.IsHarmful
                        };
                        _liveEffectsById[args.EffectId] = existing with { Observation = enriched };
                        TryAutoLearnFromEffectLocked(enriched, now);
                        if (_isRecordingBuffRoutine && !isInstantaneous)
                            TryRecordBuffFromEffectLocked(enriched, now, fromDialog: true);
                    }
                    else
                    {
                        TryAutoLearnFromEffectLocked(obs, now);
                        if (_isRecordingBuffRoutine && !isInstantaneous)
                            TryRecordBuffFromEffectLocked(obs, now, fromDialog: true);
                    }

                    EvaluateLocked(now);
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("evt-effect-dialog", ex);
        }

        return Task.CompletedTask;
    }

    private async Task OnHotbarUsageAsync(IHotbarSlot slot)
    {
        if (_disposed || slot is null)
            return;

        try
        {
            if (slot.Bar >= 20 || slot.Slot >= 10)
                return;

            int bar1 = (int)slot.Bar + 1;
            int slot1 = (int)slot.Slot + 1;
            bool isWeaponSet = slot.ShortcutType == WeaponSetShortcutType && slot.ItemIid == 0;

            WatchedCastContext? handoffPrevCast = null;
            lock (_gate)
            {
                if (_disposed)
                    return;

                double preNow = CurrentNow;
                bool isExpectedPluginDispatch = preNow <= _expectedDispatchUntil
                    && !string.IsNullOrWhiteSpace(_expectedDispatchBuffId)
                    && ((_expectedDispatchHotbar > 0 && bar1 == _expectedDispatchHotbar && slot1 == _expectedDispatchSlot)
                        || (_expectedDispatchActionDid > 0 && slot.ReferenceDid == _expectedDispatchActionDid));

                if (isExpectedPluginDispatch)
                {
                    // In DH 5, OnHotbarUsage fires on client UI shortcut click (~1-5ms) even when DDO rejects the cast as busy/on-cooldown.
                    // Use _expectedDispatch* strictly to suppress false user-action hard-stops for our own InvokeHotbar calls;
                    // CastSequence confirmation comes exclusively from genuine server/engine acceptance.
                    return;
                }

                // If a previous cast's post-cast timer probe is still mid-flight when the user manually casts a new hotbar slot,
                // flush a handoff probe for the previous cast FIRST so its newly elevated cooldown timers are attributed to Cast #1
                // and entered into Cast #2's pre-cast baseline (preventing Cast #2 from stealing Cast #1's cooldown timers!).
                if (!isWeaponSet
                    && !_isDead
                    && (_settings.AutoLearnEffectDids || _isRecordingBuffRoutine)
                    && _activeWatchedCast is { CompletedAllProbes: false } prevWatch
                    && prevWatch.Epoch == Volatile.Read(ref _sessionEpoch))
                {
                    handoffPrevCast = prevWatch;
                    CancelActiveWatchedCastProbeCtsLocked();
                }
            }

            if (handoffPrevCast is not null)
            {
                await ProbeWatchedCastTimersOnceAsync(handoffPrevCast, isSecondProbe: true).ConfigureAwait(false);
            }

            bool hardStoppedByUnsolicitedHotbar = false;

            lock (_gate)
            {
                if (_disposed)
                    return;

                double now = CurrentNow;

                bool matchesExpectedDispatch = now <= _expectedDispatchUntil
                    && !string.IsNullOrWhiteSpace(_expectedDispatchBuffId)
                    && ((_expectedDispatchHotbar > 0 && bar1 == _expectedDispatchHotbar && slot1 == _expectedDispatchSlot)
                        || (_expectedDispatchActionDid > 0 && slot.ReferenceDid == _expectedDispatchActionDid));

                if (matchesExpectedDispatch)
                    return;

                // Unsolicited OnHotbarUsage for any OTHER slot while CastSequence is active -> USER ACTION -> HARD STOP!
                if (_queue.IsCastSequenceActive && _settings.StopCastAllOnUserAction)
                {
                    hardStoppedByUnsolicitedHotbar = HardStopOnUserActionLocked(now);
                }

                uint resolvedDid = ResolveHotbarUsageDid(bar1, slot1, slot.ReferenceDid, slot.ItemIid);

                ActiveBuffObservation[]? baseline = null;
                bool matchedAny = false;
                string? matchedBuffId = null;

                for (int i = 0; i < _settings.Buffs.Length; i++)
                {
                    var def = _settings.Buffs[i];
                    if (def is null || !def.Enabled)
                        continue;

                    bool matchBySlot = def.IsHotbar && def.Hotbar == bar1 && def.Slot == slot1;
                    bool matchByDid = !matchBySlot && def.ActionDid > 0
                        && ((slot.ReferenceDid > 0 && slot.ReferenceDid == def.ActionDid)
                            || (resolvedDid > 0 && resolvedDid == def.ActionDid));
                    if (!matchBySlot && !matchByDid)
                        continue;

                    matchedBuffId ??= def.Id;
                    if (_cooldowns.GetPendingCastRemaining(def.Id, now) > 0.0)
                        continue;

                    baseline ??= SnapshotLiveEffectsLocked(now);
                    var meta = BuildResolvedBuffMeta(def);
                    double effectiveGrace = BuffQueueEngine.ResolveEffectivePendingCastGrace(def, _settings);
                    _queue.RecordCastDispatched(
                        def.Id,
                        now,
                        effectiveGrace,
                        _cooldowns,
                        def,
                        meta,
                        _settings.CastAnimationDelaySeconds,
                        _settings.GlobalCooldownFloorSeconds);
                    if (!_isDead)
                        RecordPendingLearnCastLocked(def.Id, now, baseline);
                    matchedAny = true;
                }

                RecordedManualCast? recordedCast = null;
                if (_isRecordingBuffRoutine && !_isDead && !isWeaponSet && (slot.ReferenceDid > 0 || slot.ItemIid > 0 || resolvedDid > 0))
                {
                    recordedCast = RecordManualHotbarCastLocked(slot, bar1, slot1, resolvedDid, now);
                    if (recordedCast is not null && slot.ItemIid > 0 && resolvedDid == 0)
                        ScheduleResolveRecordedItemEntity(slot.ItemIid, bar1, slot1, recordedCast);
                }

                if (!isWeaponSet
                    && !_isDead
                    && (_settings.AutoLearnEffectDids || _isRecordingBuffRoutine)
                    && (matchedBuffId is not null || recordedCast is not null))
                {
                    ScheduleWatchedCastProbeLocked(
                        now,
                        bar1,
                        slot1,
                        slot.ItemIid,
                        slot.ReferenceDid,
                        resolvedDid,
                        matchedBuffId,
                        recordedCast);
                }

                if (matchedAny)
                    EvaluateLocked(now);
            }

            if (hardStoppedByUnsolicitedHotbar)
                SetLastActionMessage("Cast sequence stopped (user action)");
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("evt-hotbar-usage", ex);
        }
    }

    private Task OnKeyDownAsync(HotKeyEventArgs args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        // Reject Win+Key combos and KeyUp notifications.
        if (args.Win || args.KeyUp || !args.KeyDown)
            return Task.CompletedTask;

        int vk = args.Key;
        if (vk <= 0 || vk > 0xFE || HotkeyMatcher.IsModifierKey(vk))
            return Task.CompletedTask;

        int matchedAction = 0; // 1=unified, 2=core, 3=opt, 4=prep, 5=snooze, 6=toggle, 7=cancelAll, 8=castAll, 9=castAllCore, 10=castAllOpt, 11=castAllPrep, 12=userHardStop, 13=singleBtnUnifiedAll
        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;

            // Record key-down BEFORE checking _hotkeyCaptureActive so keys pressed while recording
            // stay marked down until KeyUp, preventing post-capture OS key-repeat false casts.
            bool risingEdge = _hotkeys.UpdateSdkKeyState(vk, isDown: true);
            if (_hotkeyCaptureActive || !risingEdge)
                return Task.CompletedTask;

            double now = CurrentNow;
            bool ctrl = args.Control;
            bool shift = args.Shift;
            bool alt = args.Alt;

            if (_hotkeys.ShouldTrigger(_settings.TogglePluginHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 6;
            else if (_queue.IsCastSequenceActive && vk == VkEscape && !ctrl && !shift && !alt)
                matchedAction = 7;
            else if (_hotkeys.ShouldTrigger(_settings.CancelCastAllHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 7;
            else if (_hotkeys.ShouldTrigger(_settings.CastAllHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 8;
            else if (_hotkeys.ShouldTrigger(_settings.CastAllEssentialHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 9;
            else if (_hotkeys.ShouldTrigger(_settings.CastAllOptionalHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 10;
            else if (_hotkeys.ShouldTrigger(_settings.CastAllPreFightHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 11;
            else if (_settings.SingleButtonCastAll && _hotkeys.ShouldTrigger(_settings.CastNextUnifiedHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 13;
            else if (_settings.SingleButtonCastAll && _hotkeys.ShouldTrigger(_settings.CastNextEssentialHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 9;
            else if (_settings.SingleButtonCastAll && _hotkeys.ShouldTrigger(_settings.CastNextOptionalHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 10;
            else if (_settings.SingleButtonCastAll && _hotkeys.ShouldTrigger(_settings.CastNextPreFightHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 11;
            else if (_queue.IsCastSequenceActive && _settings.StopCastAllOnUserAction)
            {
                if (HardStopOnUserActionLocked(now))
                    matchedAction = 12;
            }
            else if (_hotkeys.ShouldTrigger(_settings.CastNextUnifiedHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 1;
            else if (_hotkeys.ShouldTrigger(_settings.CastNextEssentialHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 2;
            else if (_hotkeys.ShouldTrigger(_settings.CastNextOptionalHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 3;
            else if (_hotkeys.ShouldTrigger(_settings.CastNextPreFightHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 4;
            else if (_hotkeys.ShouldTrigger(_settings.SnoozeCurrentHotkey, vk, ctrl, shift, alt, now))
                matchedAction = 5;
        }

        // Dispatch strictly outside lock(_gate) so SDK InvokeHotbar/InvokeAction never blocks under lock.
        switch (matchedAction)
        {
            case 1:
                _ = CastNextBuff(categoryFilter: null);
                break;
            case 2:
                _ = CastNextBuff(BuffCategory.Essential);
                break;
            case 3:
                _ = CastNextBuff(BuffCategory.Optional);
                break;
            case 4:
                _ = CastNextBuff(BuffCategory.PreFight, autoArmPreFight: true);
                break;
            case 5:
                _ = SnoozePrimaryBuff();
                break;
            case 6:
                _ = TogglePluginEnabled();
                break;
            case 7:
                _ = CancelCastAll("Cast sequence stopped (user action)");
                break;
            case 8:
                _ = StartOrToggleCastAll(categoryFilter: null);
                break;
            case 9:
                _ = StartOrToggleCastAll(BuffCategory.Essential);
                break;
            case 10:
                _ = StartOrToggleCastAll(BuffCategory.Optional);
                break;
            case 11:
                _ = StartOrToggleCastAll(BuffCategory.PreFight);
                break;
            case 12:
                SetLastActionMessage("Cast sequence stopped (user action)");
                break;
            case 13:
                _ = StartOrToggleCastAll(categoryFilter: null, respectUnifiedScopeSettings: true);
                break;
        }

        return Task.CompletedTask;
    }

    private Task OnKeyUpAsync(HotKeyEventArgs args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        int vk = args.Key;
        if (vk <= 0 || vk > 0xFE)
            return Task.CompletedTask;

        lock (_gate)
        {
            if (!_disposed)
                _hotkeys.ReleaseSdkKey(vk);
        }

        return Task.CompletedTask;
    }

    private Task OnSessionResetAsync()
    {
        if (_disposed)
            return Task.CompletedTask;

        ResetCharacterSessionAbilityState();
        _actionMetaCache.Clear();
        _effectStaticCache.Clear();
        _effectDialogByEffectId.Clear();
        _effectDialogByDid.Clear();
        _effectDurationHints.Clear();

        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;

            _character = null;
            _activeProfileCharacterId = null;
            ResetEffectsSeedStateLocked();
            _inTown = false;
            _isDead = false;
            _selfSpellPoints = null;
            _selfEntityHasExtend = false;
            _buildHasExtend = false;
            Volatile.Write(ref _buildExtendDirty, 1);
            Volatile.Write(ref _hotbarHasExtend, 0);
            _characterHasExtend = false;
            _progressBarActive = false;
            _progressBarDeadline = double.NegativeInfinity;
            ClearExpectedDispatchLocked();
            _ignoreUserInputUntil = double.NegativeInfinity;
            _queue.Reset();
            SyncTickCadenceLocked();
            _cooldowns.Reset();
            _hotkeys.Reset();
            _liveEffectsById.Clear();
            _selfToggleStates.Clear();
            _pendingLearnCasts.Clear();
            StopRecordBuffRoutineLocked();
            _activeWatchedCast = null;
        }

        return Task.Run(() =>
        {
            FlushPendingSave();
            Settings? shared = LoadSharedSettingsOffThread();
            lock (_gate)
            {
                if (_disposed)
                    return;

                if (!_character.HasValue)
                {
                    if (shared is not null)
                        ApplySharedSettingsLocked(shared);
                    else
                        Volatile.Write(ref _activeCharacterKey, null);
                    EvaluateLocked(CurrentNow);
                }
            }
        });
    }

    private Task OnChatCommandAsync(IChatCommand cmd)
    {
        if (_disposed || cmd is null)
            return Task.CompletedTask;

        try
        {
            string rest = (cmd.Rest ?? "").Trim();
            string[] parts = rest.Length == 0
                ? Array.Empty<string>()
                : rest.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            string sub = parts.Length > 0 ? parts[0].ToLowerInvariant() : "status";
            switch (sub)
            {
                case "status":
                {
                    var snap = GetHudSnapshot();
                    var s = ReadSettingsSnapshot();
                    PrintChat(string.Create(
                        CultureInfo.InvariantCulture,
                        $"[Buff Bot] {snap.StatusLine} | HUD: {(s.HudEnabled ? s.HudStyle.ToString() : "Off")} | Town Suppress: {(s.SuppressInTown ? "On" : "Off")} | Theme: {UiThemePalette.For(s.Theme).DisplayName}"));
                    break;
                }
                case "cast":
                {
                    var (_, msg) = CastNextBuff(categoryFilter: null);
                    PrintChat($"[Buff Bot] {msg}");
                    break;
                }
                case "castall":
                {
                    string scopeArg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
                    BuffCategory? filter = scopeArg switch
                    {
                        "core" or "essential" => BuffCategory.Essential,
                        "opt" or "optional" or "sec" or "secondary" => BuffCategory.Optional,
                        "prep" or "prefight" => BuffCategory.PreFight,
                        _ => null
                    };
                    var (_, msg) = StartOrToggleCastAll(filter);
                    PrintChat($"[Buff Bot] {msg}");
                    break;
                }
                case "stop":
                case "cancel":
                {
                    bool stopped = CancelCastAll("Stopped by command");
                    PrintChat(stopped ? "[Buff Bot] Cast sequence stopped." : "[Buff Bot] No cast sequence active.");
                    break;
                }
                case "single":
                case "singlebutton":
                {
                    string singleArg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
                    bool nextSingle;
                    lock (_gate)
                    {
                        var copy = _settings.Copy();
                        copy.SingleButtonCastAll = singleArg == "on"
                            ? true
                            : singleArg == "off"
                                ? false
                                : !copy.SingleButtonCastAll;
                        nextSingle = copy.SingleButtonCastAll;
                        CommitSettingsLocked(copy);
                        EvaluateLocked(CurrentNow);
                    }
                    PrintChat(nextSingle
                        ? "[Buff Bot] Single-button Cast All: ON (one press casts full queue sequentially)."
                        : "[Buff Bot] Single-button Cast All: OFF (one press casts 1 buff; use /bb castall for sequence).");
                    break;
                }
                case "delay":
                {
                    if (parts.Length < 2 || !SettingsInput.TryDoubleRange(parts[1], 0.0, 4.0, out double delaySec))
                    {
                        PrintChat("[Buff Bot] Usage: /bb delay <0.0-4.0>");
                    }
                    else
                    {
                        double rounded = Math.Round(delaySec, 2);
                        lock (_gate)
                        {
                            var copy = _settings.Copy();
                            copy.CastAnimationDelaySeconds = rounded;
                            CommitSettingsLocked(copy);
                            EvaluateLocked(CurrentNow);
                        }
                        PrintChat(string.Create(CultureInfo.InvariantCulture, $"[Buff Bot] Cast animation delay set to {rounded:0.00}s."));
                    }
                    break;
                }
                case "retry":
                {
                    if (parts.Length < 2 || !SettingsInput.TryDoubleRange(parts[1], 0.25, 2.0, out double retrySec))
                    {
                        PrintChat("[Buff Bot] Usage: /bb retry <0.25-2.0>");
                    }
                    else
                    {
                        double rounded = Math.Round(retrySec, 2);
                        lock (_gate)
                        {
                            var copy = _settings.Copy();
                            copy.CastRetryIntervalSeconds = rounded;
                            CommitSettingsLocked(copy);
                            EvaluateLocked(CurrentNow);
                        }
                        PrintChat(string.Create(CultureInfo.InvariantCulture, $"[Buff Bot] Cast retry interval set to {rounded:0.00}s."));
                    }
                    break;
                }
                case "gcd":
                {
                    if (parts.Length < 2 || !SettingsInput.TryDoubleRange(parts[1], 0.0, 3.0, out double gcdSec))
                    {
                        PrintChat("[Buff Bot] Usage: /bb gcd <0.0-3.0>");
                    }
                    else
                    {
                        double rounded = Math.Round(gcdSec, 2);
                        lock (_gate)
                        {
                            var copy = _settings.Copy();
                            copy.GlobalCooldownFloorSeconds = rounded;
                            CommitSettingsLocked(copy);
                            EvaluateLocked(CurrentNow);
                        }
                        PrintChat(string.Create(CultureInfo.InvariantCulture, $"[Buff Bot] Global cooldown floor set to {rounded:0.00}s."));
                    }
                    break;
                }
                case "extend":
                {
                    if (parts.Length < 3 || !BuffExtendModeExtensions.TryParse(parts[^1], out var parsedMode))
                    {
                        PrintChat("[Buff Bot] Usage: /bb extend <buff|index> <on|off|std>");
                    }
                    else
                    {
                        string targetToken = string.Join(' ', parts[1..^1]).Trim();
                        string? matchedId = ResolveBuffIdByToken(targetToken);
                        if (matchedId is null)
                        {
                            PrintChat($"[Buff Bot] Buff '{targetToken}' not found.");
                        }
                        else
                        {
                            var (_, msg) = SetBuffExtendMode(matchedId, parsedMode);
                            PrintChat($"[Buff Bot] {msg}");
                        }
                    }
                    break;
                }
                case "core":
                {
                    var (_, msg) = CastNextBuff(BuffCategory.Essential);
                    PrintChat($"[Buff Bot] {msg}");
                    break;
                }
                case "opt":
                case "optional":
                {
                    var (_, msg) = CastNextBuff(BuffCategory.Optional);
                    PrintChat($"[Buff Bot] {msg}");
                    break;
                }
                case "prep":
                case "prefight":
                {
                    if (parts.Length > 1 && parts[1].Equals("off", StringComparison.OrdinalIgnoreCase))
                    {
                        CancelPreFight();
                        PrintChat("[Buff Bot] Pre-fight window cancelled.");
                    }
                    else if (parts.Length > 1 && parts[1].Equals("cast", StringComparison.OrdinalIgnoreCase))
                    {
                        var (_, msg) = CastNextBuff(BuffCategory.PreFight, autoArmPreFight: true);
                        PrintChat($"[Buff Bot] {msg}");
                    }
                    else
                    {
                        ArmPreFight();
                        PrintChat($"[Buff Bot] {LastActionMessage}");
                    }
                    break;
                }
                case "snooze":
                {
                    if (parts.Length > 1 && parts[1].Equals("clear", StringComparison.OrdinalIgnoreCase))
                    {
                        ClearAllSnoozes();
                        PrintChat("[Buff Bot] Cleared all snoozes.");
                    }
                    else if (SnoozePrimaryBuff())
                    {
                        PrintChat($"[Buff Bot] {LastActionMessage}");
                    }
                    else
                    {
                        PrintChat("[Buff Bot] No queued buff to snooze.");
                    }
                    break;
                }
                case "town":
                {
                    string townArg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
                    bool suppress;
                    lock (_gate)
                    {
                        var copy = _settings.Copy();
                        copy.SuppressInTown = townArg == "on"
                            ? true
                            : townArg == "off"
                                ? false
                                : !copy.SuppressInTown;
                        suppress = copy.SuppressInTown;
                        CommitSettingsLocked(copy);
                        EvaluateLocked(CurrentNow);
                    }
                    PrintChat($"[Buff Bot] Suppress in town: {(suppress ? "ON" : "OFF")}.");
                    break;
                }
                case "hud":
                {
                    string arg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
                    string arg2 = parts.Length > 2 ? parts[2].ToLowerInvariant() : "";
                    string resultText;
                    lock (_gate)
                    {
                        var copy = _settings.Copy();
                        if (arg is "pill" or "compact")
                        {
                            copy.HudEnabled = true;
                            copy.HudStyle = HudDisplayStyle.CompactPill;
                            resultText = "HUD set to CompactPill.";
                        }
                        else if (arg is "strip" or "chips" or "chipstrip")
                        {
                            copy.HudEnabled = true;
                            copy.HudStyle = HudDisplayStyle.ChipStrip;
                            resultText = "HUD set to ChipStrip.";
                        }
                        else if (arg is "radial" or "ring" or "radialring")
                        {
                            copy.HudEnabled = true;
                            copy.HudStyle = HudDisplayStyle.RadialRing;
                            resultText = "HUD set to RadialRing.";
                        }
                        else if (arg is "autohide" or "auto-hide")
                        {
                            copy.AutoHideWhenAllActive = arg2 == "on"
                                ? true
                                : arg2 == "off"
                                    ? false
                                    : !copy.AutoHideWhenAllActive;
                            resultText = $"HUD auto-hide when all active: {(copy.AutoHideWhenAllActive ? "ON" : "OFF")}.";
                        }
                        else if (arg == "reset")
                        {
                            copy.HudX = Settings.DefaultHudX;
                            copy.HudY = Settings.DefaultHudY;
                            resultText = "HUD position reset.";
                        }
                        else if (arg == "on")
                        {
                            copy.HudEnabled = true;
                            resultText = "HUD enabled.";
                        }
                        else if (arg == "off")
                        {
                            copy.HudEnabled = false;
                            resultText = "HUD hidden.";
                        }
                        else
                        {
                            copy.HudEnabled = !copy.HudEnabled;
                            resultText = $"HUD {(copy.HudEnabled ? "enabled" : "hidden")}.";
                        }
                        CommitSettingsLocked(copy);
                        EvaluateLocked(CurrentNow);
                    }
                    PrintChat($"[Buff Bot] {resultText}");
                    break;
                }
                case "theme":
                {
                    if (parts.Length < 2 || !UiThemePalette.TryParse(parts[1], out var theme))
                    {
                        PrintChat("[Buff Bot] Usage: /bb theme <eberron|cannith|feywild>");
                    }
                    else
                    {
                        lock (_gate)
                        {
                            var copy = _settings.Copy();
                            copy.Theme = theme;
                            CommitSettingsLocked(copy);
                            EvaluateLocked(CurrentNow);
                        }
                        PrintChat($"[Buff Bot] Theme switched to {UiThemePalette.For(theme).DisplayName}.");
                    }
                    break;
                }
                case "record":
                case "learn":
                {
                    string recArg = parts.Length > 1 ? parts[1].ToLowerInvariant() : "";
                    var (_, recMsg) = recArg switch
                    {
                        "on" or "start" => SetRecordBuffRoutine(true),
                        "off" or "stop" => SetRecordBuffRoutine(false),
                        _ => ToggleRecordBuffRoutine()
                    };
                    PrintChat($"[Buff Bot] {recMsg}");
                    break;
                }
                case "help":
                default:
                    PrintChat("[Buff Bot] Commands (/bb or /buffbot): status | cast | castall [core|opt|prep] | single [on|off] | stop | record [on|off] | extend <buff|index> <on|off|std> | retry <sec> | delay <sec> | gcd <sec> | core | opt | prep [off|cast] | snooze [clear] | town [on|off] | hud [on|off|pill|strip|radial|autohide [on|off]|reset] | theme <eberron|cannith|feywild> | help");
                    break;
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("chat-cmd", ex);
        }

        return Task.CompletedTask;
    }

    // -------------------------------------------------------------------------
    // Auto-Learning Effect DIDs
    // -------------------------------------------------------------------------

    private void RecordPendingLearnCastLocked(string buffId, double now, ActiveBuffObservation[] baseline)
    {
        if (!_settings.AutoLearnEffectDids)
            return;

        PrunePendingLearnCastsLocked(now);
        _pendingLearnCasts.RemoveAll(p => string.Equals(p.BuffId, buffId, StringComparison.OrdinalIgnoreCase));
        if (_pendingLearnCasts.Count >= MaxPendingLearnEntries)
            _pendingLearnCasts.RemoveAt(0);
        _pendingLearnCasts.Add(new PendingLearnCast(buffId, now, baseline));
    }

    private void PrunePendingLearnCastsLocked(double now)
    {
        for (int i = _pendingLearnCasts.Count - 1; i >= 0; i--)
        {
            double elapsed = now - _pendingLearnCasts[i].DispatchedAt;
            if (elapsed < 0.0 || elapsed > EffectLearningWindowSeconds)
                _pendingLearnCasts.RemoveAt(i);
        }
    }

    private void TryAutoLearnFromEffectLocked(ActiveBuffObservation obs, double now)
    {
        if (!_settings.AutoLearnEffectDids || _isDead || _pendingLearnCasts.Count == 0 || obs.EffectDid <= 0)
            return;

        PrunePendingLearnCastsLocked(now);
        for (int i = _pendingLearnCasts.Count - 1; i >= 0; i--)
        {
            var pending = _pendingLearnCasts[i];
            int buffIdx = FindBuffIndexLocked(pending.BuffId);
            if (buffIdx < 0)
                continue;

            var def = _settings.Buffs[buffIdx];
            var meta = BuildResolvedBuffMeta(def);
            double elapsed = now - pending.DispatchedAt;
            double? observedWindup = elapsed >= MinLearnedWindupSeconds && elapsed <= MaxLearnedWindupSeconds
                ? elapsed
                : null;

            if (BuffEffectMatcher.IsCandidateLearnedEffect(def, obs, meta))
            {
                ApplyLearnedEffectDidLocked(buffIdx, obs.EffectDid);
                if (observedWindup.HasValue)
                    ApplyLearnedCastWindupLocked(buffIdx, observedWindup.Value);
                MarkWatchedCastEffectLandedLocked(pending.BuffId);
                _pendingLearnCasts.RemoveAt(i);
                return;
            }

            // Even when EffectDid is already known, learn/smooth real cast windup when a tracked buff lands cleanly after cast.
            if (!obs.IsHarmful && !obs.IsGuildBuff
                && BuffEffectMatcher.TryMatchActiveEffect(def, [obs], out _, meta))
            {
                if (observedWindup.HasValue)
                    ApplyLearnedCastWindupLocked(buffIdx, observedWindup.Value);
                MarkWatchedCastEffectLandedLocked(pending.BuffId);
                _pendingLearnCasts.RemoveAt(i);
                return;
            }
        }
    }

    private void TryAutoLearnFromSnapshotLocked(ActiveBuffObservation[] currentEffects, double now)
    {
        if (!_settings.AutoLearnEffectDids || _isDead || _pendingLearnCasts.Count == 0 || currentEffects.Length == 0)
            return;

        PrunePendingLearnCastsLocked(now);
        for (int i = _pendingLearnCasts.Count - 1; i >= 0; i--)
        {
            var pending = _pendingLearnCasts[i];
            int buffIdx = FindBuffIndexLocked(pending.BuffId);
            if (buffIdx < 0)
                continue;

            var def = _settings.Buffs[buffIdx];
            var meta = BuildResolvedBuffMeta(def);
            double elapsed = now - pending.DispatchedAt;
            double? observedWindup = elapsed >= MinLearnedWindupSeconds && elapsed <= MaxLearnedWindupSeconds
                ? elapsed
                : null;

            int? learned = BuffEffectMatcher.SelectLearnedEffectDid(
                def,
                pending.BaselineEffects,
                currentEffects,
                pending.DispatchedAt,
                now,
                EffectLearningWindowSeconds,
                meta);

            if (learned is > 0)
            {
                ApplyLearnedEffectDidLocked(buffIdx, learned.Value);
                if (observedWindup.HasValue)
                    ApplyLearnedCastWindupLocked(buffIdx, observedWindup.Value);
                MarkWatchedCastEffectLandedLocked(pending.BuffId);
                _pendingLearnCasts.RemoveAt(i);
            }
        }
    }

    private void MarkWatchedCastEffectLandedLocked(string buffId)
    {
        var active = _activeWatchedCast;
        if (active is not null && string.Equals(active.BuffId, buffId, StringComparison.OrdinalIgnoreCase))
            active.EffectLanded = true;
    }

    private int FindBuffIndexLocked(string buffId)
    {
        for (int i = 0; i < _settings.Buffs.Length; i++)
        {
            if (string.Equals(_settings.Buffs[i].Id, buffId, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private void ApplyLearnedEffectDidLocked(int buffIdx, int effectDid)
    {
        var copy = _settings.Copy();
        if (buffIdx < 0 || buffIdx >= copy.Buffs.Length)
            return;

        var original = copy.Buffs[buffIdx];
        var updated = original.WithLearnedEffectDid(effectDid);
        if (ReferenceEquals(original, updated) || (original.EffectDids?.Length ?? 0) == (updated.EffectDids?.Length ?? 0))
            return;

        copy.Buffs[buffIdx] = updated;
        CommitSettingsLocked(copy);
        Log(string.Create(CultureInfo.InvariantCulture, $"Auto-learned EffectDid 0x{effectDid:X8} for '{updated.DisplayName}'."));
    }

    private void ApplyLearnedCastWindupLocked(int buffIdx, double observedSeconds)
    {
        var copy = _settings.Copy();
        if (buffIdx < 0 || buffIdx >= copy.Buffs.Length)
            return;

        var original = copy.Buffs[buffIdx];
        double smoothed = SmoothLearnedWindup(original.LearnedCastWindupSeconds, observedSeconds);
        var updated = original.WithLearnedCastWindup(smoothed);
        if (ReferenceEquals(original, updated) || Math.Abs(original.LearnedCastWindupSeconds - updated.LearnedCastWindupSeconds) < 0.005)
            return;

        copy.Buffs[buffIdx] = updated;
        CommitSettingsLocked(copy);
    }

    private void ApplyLearnedTimerPropIdsLocked(int buffIdx, IReadOnlyList<uint> timerPropIds, double? observedWindupSeconds)
    {
        var copy = _settings.Copy();
        if (buffIdx < 0 || buffIdx >= copy.Buffs.Length)
            return;

        var original = copy.Buffs[buffIdx];
        var updated = original.WithLearnedTimerPropIds(timerPropIds);
        bool timersChanged = (original.LearnedTimerPropIds?.Length ?? 0) != (updated.LearnedTimerPropIds?.Length ?? 0);

        bool windupChanged = false;
        if (observedWindupSeconds is double obsW && obsW >= MinLearnedWindupSeconds && obsW <= MaxLearnedWindupSeconds)
        {
            double smoothed = SmoothLearnedWindup(updated.LearnedCastWindupSeconds, obsW);
            var withWindup = updated.WithLearnedCastWindup(smoothed);
            if (Math.Abs(updated.LearnedCastWindupSeconds - withWindup.LearnedCastWindupSeconds) >= 0.005)
            {
                updated = withWindup;
                windupChanged = true;
            }
        }

        if (!timersChanged && !windupChanged)
            return;

        copy.Buffs[buffIdx] = updated;
        CommitSettingsLocked(copy);
        if (timersChanged)
            Log(string.Create(CultureInfo.InvariantCulture, $"Auto-learned {updated.LearnedTimerPropIds?.Length ?? 0} cooldown timer(s) for '{updated.DisplayName}'."));
    }

    private static double SmoothLearnedWindup(double existingWindup, double observedSeconds)
    {
        double clamped = Math.Clamp(Math.Round(observedSeconds, 2), MinLearnedWindupSeconds, MaxLearnedWindupSeconds);
        if (existingWindup <= 0.0)
            return clamped;
        return Math.Clamp(Math.Round(existingWindup * 0.65 + clamped * 0.35, 2), MinLearnedWindupSeconds, MaxLearnedWindupSeconds);
    }

    // -------------------------------------------------------------------------
    // Hybrid Passive Cast-Watcher & Active "Record My Buffs" Mode
    // -------------------------------------------------------------------------

    internal (bool Recording, string Message) ToggleRecordBuffRoutine() =>
        SetRecordBuffRoutine(!_isRecordingBuffRoutine);

    internal (bool Recording, string Message) SetRecordBuffRoutine(bool enabled)
    {
        string message;
        bool triggerBaselineCapture = false;
        int startEpoch;
        long startProbeGen;

        lock (_gate)
        {
            if (_disposed)
                return (false, "Plugin disposed.");

            startEpoch = Volatile.Read(ref _sessionEpoch);
            startProbeGen = Volatile.Read(ref _watchedCastProbeGen);
            double now = CurrentNow;

            if (enabled)
            {
                if (_queue.IsCastSequenceActive)
                {
                    _queue.CancelCastSequence("Recording buff routine");
                    _cooldowns.ClearCastWindupBridge();
                    ClearExpectedDispatchLocked();
                    SyncTickCadenceLocked();
                }

                if (!_isRecordingBuffRoutine)
                {
                    _isRecordingBuffRoutine = true;
                    _recordedManualCasts.Clear();
                    _recordedBuffIdsThisSession.Clear();
                    Volatile.Write(ref _recordedBuffCountThisSession, 0);
                    _recordLastActivityMono = now;
                    triggerBaselineCapture = true;
                }
                else
                {
                    _recordLastActivityMono = now;
                }

                EvaluateLocked(now);
                message = "Recording buffs ON — cast your buffs normally on your hotbars to learn them.";
            }
            else
            {
                int count = Volatile.Read(ref _recordedBuffCountThisSession);
                bool wasRecording = _isRecordingBuffRoutine;
                StopRecordBuffRoutineLocked();
                EvaluateLocked(now);
                message = wasRecording
                    ? string.Create(CultureInfo.InvariantCulture, $"Recording buffs OFF ({count} buff(s) recorded this session).")
                    : "Recording buffs is already OFF.";
            }
        }

        if (triggerBaselineCapture)
        {
            _ = CaptureInitialTimerBaselineOffLockAsync(startEpoch, startProbeGen);
        }

        SetLastActionMessage(message);
        return (_isRecordingBuffRoutine, message);
    }

    private void StopRecordBuffRoutineLocked()
    {
        _isRecordingBuffRoutine = false;
        _recordLastActivityMono = double.NegativeInfinity;
        _recordedManualCasts.Clear();
        _recordedBuffIdsThisSession.Clear();
        Volatile.Write(ref _recordedBuffCountThisSession, 0);
    }

    private async Task CaptureInitialTimerBaselineOffLockAsync(int startEpoch, long startProbeGen)
    {
        try
        {
            if (_disposed
                || Volatile.Read(ref _sessionEpoch) != startEpoch
                || Volatile.Read(ref _watchedCastProbeGen) != startProbeGen)
            {
                return;
            }

            IEntity? me = await SafeGetCurrentCharacterAsync().ConfigureAwait(false);
            if (me is null
                || SafeIsDeleted(me)
                || _disposed
                || Volatile.Read(ref _sessionEpoch) != startEpoch
                || Volatile.Read(ref _watchedCastProbeGen) != startProbeGen)
            {
                return;
            }

            try { await me.UpdateAsync().ConfigureAwait(false); }
            catch { return; }

            if (SafeIsDeleted(me)
                || _disposed
                || Volatile.Read(ref _sessionEpoch) != startEpoch
                || Volatile.Read(ref _watchedCastProbeGen) != startProbeGen)
            {
                return;
            }

            double serverTs = SafeGetServerTimestamp();
            if (serverTs <= 0.0)
                return;

            var props = me.InstanceProperties?.Properties;
            if (props is null)
                return;

            IPropertyMaster? propertyMaster = null;
            try { propertyMaster = _data.PropertyMaster; }
            catch { }

            foreach (var prop in props)
            {
                if (Volatile.Read(ref _watchedCastProbeGen) != startProbeGen)
                    return;
                if (!IsCooldownTimerProperty(prop, propertyMaster))
                    continue;
                if (TryExtractFiniteNumericProperty(prop, out double endsAt)
                    && endsAt > serverTs + BuffCooldownTracker.ServerCooldownEpsilonSeconds
                    && endsAt <= serverTs + 3600.0)
                {
                    CacheKnownTimerExpiry(prop.PropertyId, endsAt);
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("record-baseline-timers", ex);
        }
    }

    private void RecordKnownTimersFromWorld(WorldSnapshot world)
    {
        if (world.ServerTimestamp <= 0.0)
            return;

        if (world.ServerSpellGcdExpiry > world.ServerTimestamp)
            CacheKnownTimerExpiry(BuffCooldownTracker.SpellGlobalCooldownTimerPropId, world.ServerSpellGcdExpiry);
        if (world.ServerActionGcdExpiry > world.ServerTimestamp)
            CacheKnownTimerExpiry(BuffCooldownTracker.ActionGlobalCooldownTimerPropId, world.ServerActionGcdExpiry);

        if (world.SelfCooldownObservations is not null)
        {
            foreach (var kv in world.SelfCooldownObservations)
            {
                if (kv.Key != 0 && kv.Value.Kind == ServerTimerStateKind.Present && kv.Value.RawEndsAt > 0.0)
                    CacheKnownTimerExpiry(kv.Key, kv.Value.RawEndsAt);
            }
        }
    }

    private void CacheKnownTimerExpiry(uint propId, double endsAt)
    {
        if (propId == 0 || !double.IsFinite(endsAt) || endsAt <= 0.0)
            return;
        if (_knownTimerExpiries.Count >= MaxKnownTimerExpiryEntries)
            _knownTimerExpiries.Clear();
        _knownTimerExpiries[propId] = endsAt;
    }

    private void CancelActiveWatchedCastProbeCtsLocked()
    {
        Interlocked.Increment(ref _watchedCastProbeGen);
        var prevCts = _watchedCastProbeCts;
        _watchedCastProbeCts = null;
        if (prevCts is not null)
        {
            // Cancel only on supersede; Dispose() executes exclusively inside RunWatchedCastProbeLoopAsync's finally!
            try { prevCts.Cancel(); } catch { }
        }
    }

    private void ScheduleWatchedCastProbeLocked(
        double castMono,
        int bar1,
        int slot1,
        ulong itemIid,
        uint refDid,
        uint resolvedDid,
        string? buffId,
        RecordedManualCast? recordedCast)
    {
        CancelActiveWatchedCastProbeCtsLocked();

        var baseline = _cooldowns.SnapshotServerTimerExpiries();
        foreach (var kv in _knownTimerExpiries)
        {
            if (kv.Key != 0 && double.IsFinite(kv.Value) && kv.Value > 0.0)
            {
                if (!baseline.TryGetValue(kv.Key, out double existing) || kv.Value > existing)
                    baseline[kv.Key] = kv.Value;
            }
        }

        int epoch = Volatile.Read(ref _sessionEpoch);
        var ctx = new WatchedCastContext
        {
            CastMono = castMono,
            CastServerTs = SafeGetServerTimestamp(),
            Bar1 = bar1,
            Slot1 = slot1,
            ItemIid = itemIid,
            ReferenceDid = refDid,
            ResolvedDid = resolvedDid,
            BuffId = buffId,
            Epoch = epoch,
            BaselineTimerExpiries = baseline,
            RecordedCast = recordedCast
        };

        _activeWatchedCast = ctx;
        long gen = Volatile.Read(ref _watchedCastProbeGen);
        var cts = new CancellationTokenSource();
        _watchedCastProbeCts = cts;
        Task prevTask = Volatile.Read(ref _lastWatchedCastProbeTask);
        Task probeTask = RunWatchedCastProbeLoopAsync(prevTask, ctx, gen, cts);
        Volatile.Write(ref _lastWatchedCastProbeTask, probeTask);
    }

    internal async Task ProbeWatchedCastTimersNowAsync()
    {
        WatchedCastContext? ctx;
        lock (_gate)
        {
            ctx = _activeWatchedCast;
        }
        if (ctx is not null)
        {
            await ProbeWatchedCastTimersOnceAsync(ctx, isSecondProbe: false).ConfigureAwait(false);
        }
    }

    private async Task RunWatchedCastProbeLoopAsync(Task prevTask, WatchedCastContext ctx, long gen, CancellationTokenSource cts)
    {
        CancellationToken token = cts.Token;
        try
        {
            try { await prevTask.ConfigureAwait(false); }
            catch { }

            int delay1 = Math.Clamp(PostCastProbeDelay1Ms, 0, 5000);
            int delay2 = Math.Clamp(PostCastProbeDelay2Ms, delay1, 5000);

            if (delay1 > 0)
            {
                try { await Task.Delay(delay1, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }

            if (token.IsCancellationRequested || _disposed || Volatile.Read(ref _watchedCastProbeGen) != gen || Volatile.Read(ref _sessionEpoch) != ctx.Epoch)
                return;

            await ProbeWatchedCastTimersOnceAsync(ctx, isSecondProbe: false).ConfigureAwait(false);

            int waitMore = Math.Max(0, delay2 - delay1);
            if (waitMore > 0)
            {
                try { await Task.Delay(waitMore, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }

            if (token.IsCancellationRequested || _disposed || Volatile.Read(ref _watchedCastProbeGen) != gen || Volatile.Read(ref _sessionEpoch) != ctx.Epoch)
                return;

            await ProbeWatchedCastTimersOnceAsync(ctx, isSecondProbe: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("watched-cast-probe", ex);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_watchedCastProbeCts, cts))
                    _watchedCastProbeCts = null;
            }
            try { cts.Dispose(); } catch { }
        }
    }

    private async Task ProbeWatchedCastTimersOnceAsync(WatchedCastContext ctx, bool isSecondProbe)
    {
        if (isSecondProbe)
            ctx.CompletedAllProbes = true;

        if (_disposed || Volatile.Read(ref _sessionEpoch) != ctx.Epoch)
            return;

        IEntity? me = await SafeGetCurrentCharacterAsync().ConfigureAwait(false);
        if (me is null || SafeIsDeleted(me) || _disposed || Volatile.Read(ref _sessionEpoch) != ctx.Epoch)
            return;

        try
        {
            await me.UpdateAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("watched-cast-update", ex);
            return;
        }

        if (SafeIsDeleted(me) || _disposed || Volatile.Read(ref _sessionEpoch) != ctx.Epoch)
            return;

        double serverTs = SafeGetServerTimestamp();
        if (serverTs <= 0.0)
            return;

        var props = me.InstanceProperties?.Properties;
        if (props is null || props.Count == 0)
            return;

        IPropertyMaster? propertyMaster = null;
        try { propertyMaster = _data.PropertyMaster; }
        catch { }

        var discoveredObs = new Dictionary<uint, ServerTimerObservation>();
        var discoveredCandidates = new List<(uint PropId, double EndsAt)>();

        foreach (var prop in props)
        {
            if (!IsCooldownTimerProperty(prop, propertyMaster))
                continue;

            if (!TryExtractFiniteNumericProperty(prop, out double endsAt))
                continue;

            if (endsAt <= serverTs + BuffCooldownTracker.ServerCooldownEpsilonSeconds
                || endsAt > serverTs + 3600.0)
            {
                continue;
            }

            ctx.BaselineTimerExpiries.TryGetValue(prop.PropertyId, out double baselineExpiry);
            if (endsAt <= baselineExpiry + BuffCooldownTracker.ServerCooldownEpsilonSeconds)
                continue;

            discoveredObs[prop.PropertyId] = ServerTimerObservation.Present(endsAt);
            discoveredCandidates.Add((prop.PropertyId, endsAt));
            ctx.BaselineTimerExpiries[prop.PropertyId] = endsAt;
            CacheKnownTimerExpiry(prop.PropertyId, endsAt);
        }

        if (discoveredCandidates.Count == 0)
            return;

        discoveredCandidates.Sort((a, b) => b.EndsAt.CompareTo(a.EndsAt));
        var discoveredTimerIds = new List<uint>(discoveredCandidates.Count);
        for (int i = 0; i < discoveredCandidates.Count; i++)
            discoveredTimerIds.Add(discoveredCandidates[i].PropId);

        lock (_gate)
        {
            if (_disposed || _isDead || Volatile.Read(ref _sessionEpoch) != ctx.Epoch)
                return;

            double probeNow = CurrentNow;
            _cooldowns.UpdateServerTimerObservations(
                serverTs,
                discoveredObs,
                chargeObservations: null,
                hydrationSucceeded: true,
                probeNow);

            for (int i = 0; i < discoveredTimerIds.Count; i++)
            {
                uint tid = discoveredTimerIds[i];
                if (!ctx.DiscoveredTimerPropIds.Contains(tid))
                    ctx.DiscoveredTimerPropIds.Add(tid);
                if (ctx.RecordedCast is not null && !ctx.RecordedCast.DiscoveredTimerPropIds.Contains(tid))
                    ctx.RecordedCast.DiscoveredTimerPropIds.Add(tid);
            }

            string? targetBuffId = ctx.BuffId ?? ctx.RecordedCast?.MatchedBuffId;
            int buffIdx = !string.IsNullOrWhiteSpace(targetBuffId) ? FindBuffIndexLocked(targetBuffId) : -1;
            if (buffIdx < 0 && ctx.Bar1 > 0 && ctx.Slot1 > 0)
            {
                for (int i = 0; i < _settings.Buffs.Length; i++)
                {
                    var b = _settings.Buffs[i];
                    if (b is not null && b.IsHotbar && b.Hotbar == ctx.Bar1 && b.Slot == ctx.Slot1)
                    {
                        buffIdx = i;
                        break;
                    }
                }
            }
            if (buffIdx < 0 && ctx.ResolvedDid > 0)
            {
                for (int i = 0; i < _settings.Buffs.Length; i++)
                {
                    var b = _settings.Buffs[i];
                    if (b is not null && b.ActionDid == ctx.ResolvedDid)
                    {
                        buffIdx = i;
                        break;
                    }
                }
            }

            if (buffIdx >= 0)
            {
                // Learn unknown cooldown timers strictly; LearnedCastWindupSeconds is learned exclusively from actual effect arrival!
                ApplyLearnedTimerPropIdsLocked(buffIdx, discoveredTimerIds, observedWindupSeconds: null);
            }

            EvaluateLocked(probeNow);
        }
    }

    internal static bool IsCooldownTimerProperty(IProperty? prop, IPropertyMaster? propertyMaster)
    {
        if (prop is null || prop.PropertyId == 0)
            return false;

        if (prop.PropertyId is DeathLifeStatePropertyId or DeathSoulStoneIdPropertyId)
            return false;

        IPropertyDefinition? def = null;
        try { def = propertyMaster?.GetPropertyDefinition(prop.PropertyId); }
        catch { }

        if (def is not null)
        {
            if ((int)def.PropertyType == 13)
                return true;
            if (def.Name?.Contains("CooldownTimer", StringComparison.OrdinalIgnoreCase) == true
                || def.SafeName?.Contains("CooldownTimer", StringComparison.OrdinalIgnoreCase) == true)
            {
                return true;
            }
            return false;
        }

        return prop.PropertyName?.Contains("CooldownTimer", StringComparison.OrdinalIgnoreCase) == true;
    }

    private RecordedManualCast? RecordManualHotbarCastLocked(
        IHotbarSlot slot,
        int bar1,
        int slot1,
        uint resolvedDid,
        double now)
    {
        PruneRecordedManualCastsLocked(now);
        _recordLastActivityMono = now;

        string resolvedName = "";
        if (slot.ItemIid > 0 && _itemEntityMetaCache.TryGetValue(slot.ItemIid, out var cachedItem) && !string.IsNullOrWhiteSpace(cachedItem.DisplayName))
        {
            resolvedName = cachedItem.DisplayName;
        }
        if (resolvedDid > 0)
        {
            var meta = ResolveActionMetadata(resolvedDid);
            if (meta.IsHarmful)
                return null;
            if (string.IsNullOrWhiteSpace(resolvedName) && !string.IsNullOrWhiteSpace(meta.Name))
                resolvedName = meta.Name;
        }

        var baselineByDid = new Dictionary<int, double>(_liveEffectsById.Count);
        var liveSnap = SnapshotLiveEffectsLocked(now);
        for (int i = 0; i < liveSnap.Length; i++)
        {
            var eff = liveSnap[i];
            if (eff.EffectDid <= 0)
                continue;
            double rem = eff.IsPermanent
                ? double.PositiveInfinity
                : (eff.RemainingSeconds is double r && double.IsFinite(r) ? r : 0.0);
            if (!baselineByDid.TryGetValue(eff.EffectDid, out double existing) || rem > existing)
                baselineByDid[eff.EffectDid] = rem;
        }

        var entry = new RecordedManualCast
        {
            CastMono = now,
            Bar1 = bar1,
            Slot1 = slot1,
            ItemIid = slot.ItemIid,
            ReferenceDid = slot.ReferenceDid,
            ResolvedDid = resolvedDid,
            ResolvedName = resolvedName,
            BaselineEffectRemByDid = baselineByDid
        };

        if (_recordedManualCasts.Count >= MaxRecordedManualCasts)
            _recordedManualCasts.RemoveAt(0);
        _recordedManualCasts.Add(entry);
        return entry;
    }

    private void PruneRecordedManualCastsLocked(double now)
    {
        for (int i = _recordedManualCasts.Count - 1; i >= 0; i--)
        {
            double age = now - _recordedManualCasts[i].CastMono;
            if (age < 0.0 || age > RecordCorrelationWindowSeconds)
                _recordedManualCasts.RemoveAt(i);
        }
    }

    private void ScheduleResolveRecordedItemEntity(ulong itemIid, int bar1, int slot1, RecordedManualCast recordedCast)
    {
        int startEpoch = Volatile.Read(ref _sessionEpoch);
        _ = Task.Run(async () =>
        {
            try
            {
                IEntity? itemEnt = await SafeGetEntityAsync(itemIid).ConfigureAwait(false);
                if (itemEnt is null || SafeIsDeleted(itemEnt) || _disposed || Volatile.Read(ref _sessionEpoch) != startEpoch)
                    return;

                ulong? charId = SafeGetCurrentCharacterId();
                ulong entId = 0;
                try { entId = itemEnt.InstanceId; } catch { }
                if (charId.HasValue && entId == charId.Value)
                    return;

                CachedHotbarItemMeta? extracted = ExtractHotbarItemMeta(itemEnt, recordedCast.ReferenceDid);
                if (extracted is null)
                    return;

                CacheHotbarItemMeta(itemIid, extracted);
                if (extracted.ResolvedDid > 0)
                {
                    MergeHotbarDidMapUpdates(new Dictionary<(int Bar1, int Slot1), uint> { [(bar1, slot1)] = extracted.ResolvedDid });
                }

                lock (_gate)
                {
                    if (_disposed || Volatile.Read(ref _sessionEpoch) != startEpoch)
                        return;

                    if (extracted.ResolvedDid > 0)
                        recordedCast.ResolvedDid = extracted.ResolvedDid;
                    if (!string.IsNullOrWhiteSpace(extracted.DisplayName))
                        recordedCast.ResolvedName = extracted.DisplayName;

                    if (!string.IsNullOrWhiteSpace(recordedCast.MatchedBuffId))
                    {
                        int idx = FindBuffIndexLocked(recordedCast.MatchedBuffId);
                        if (idx >= 0)
                        {
                            var copy = _settings.Copy();
                            var existing = copy.Buffs[idx];
                            uint nextActionDid = existing.ActionDid > 0 ? existing.ActionDid : extracted.ResolvedDid;
                            string nextName = existing.DisplayName.StartsWith("Effect 0x", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(extracted.DisplayName)
                                ? extracted.DisplayName
                                : existing.DisplayName;
                            if (nextActionDid != existing.ActionDid || !string.Equals(nextName, existing.DisplayName, StringComparison.Ordinal))
                            {
                                copy.Buffs[idx] = existing with { ActionDid = nextActionDid, DisplayName = nextName };
                                CommitSettingsLocked(copy);
                                EvaluateLocked(CurrentNow);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("record-item-resolve", ex);
            }
        });
    }

    private void TryRecordBuffFromEffectLocked(ActiveBuffObservation obs, double now, bool fromDialog)
    {
        if (!_isRecordingBuffRoutine || _isDead || obs.EffectDid <= 0 || obs.IsHarmful || obs.IsGuildBuff)
            return;

        PruneRecordedManualCastsLocked(now);
        if (_recordedManualCasts.Count == 0)
            return;

        // Correlate with recent manual hotbar casts within 4.5s:
        // 0. Exact EffectDid enrichment on OnEffectDialog for an already-recorded cast
        // 1. Exact SpellDid/SourceDid match
        // 2. Static GrantedEffectDids match
        // 3. Normalized/word-boundary buff-family name match
        // 4. Same-burst multi-effect affinity (<= 0.15s after primary effect on same cast)
        // 5. FIFO fresh unmatched user cast (<= 2.25s) so sequential buffs 1.0s-1.5s apart never swap EffectDids
        // 6. Fallback older unmatched user cast within 4.5s
        RecordedManualCast? matchedCast = null;
        int bestPriority = int.MaxValue;
        string obsNorm = BuffEffectMatcher.NormalizeBuffName(obs.Name);

        for (int i = 0; i < _recordedManualCasts.Count; i++)
        {
            var cast = _recordedManualCasts[i];
            if (fromDialog && cast.MatchedEffectDids.Contains(obs.EffectDid))
            {
                matchedCast = cast;
                bestPriority = 0;
                continue;
            }

            ResolvedActionMetadata? meta = cast.ResolvedDid > 0 ? ResolveActionMetadata(cast.ResolvedDid) : null;
            int priority = int.MaxValue;

            if ((obs.SpellDid > 0 && (obs.SpellDid == cast.ResolvedDid || obs.SpellDid == cast.ReferenceDid || obs.SpellDid == (meta?.ResolvedActionDid ?? 0u)))
                || (obs.SourceDid > 0 && (obs.SourceDid == cast.ResolvedDid || obs.SourceDid == cast.ReferenceDid || obs.SourceDid == (meta?.ResolvedActionDid ?? 0u))))
            {
                priority = 1;
            }
            else if (meta?.GrantedEffectDids is { Length: > 0 } granted && Array.IndexOf(granted, obs.EffectDid) >= 0)
            {
                priority = 2;
            }
            else if (obsNorm.Length > 0)
            {
                string castName = !string.IsNullOrWhiteSpace(cast.ResolvedName) ? cast.ResolvedName : (meta?.Name ?? "");
                string castNorm = BuffEffectMatcher.NormalizeBuffName(castName);
                if (castNorm.Length > 0
                    && (string.Equals(castNorm, obsNorm, StringComparison.Ordinal)
                        || BuffEffectMatcher.TryMatchActiveEffect(new BuffDefinition("probe", castName), [obs], out _)))
                {
                    priority = 3;
                }
            }

            if (priority == int.MaxValue)
            {
                double castAge = now - cast.CastMono;
                if (cast.MatchedBuffId is not null
                    && double.IsFinite(cast.LastMatchedEffectMono)
                    && (now - cast.LastMatchedEffectMono) <= 0.15)
                {
                    priority = 4;
                }
                else if (cast.MatchedBuffId is null)
                {
                    priority = castAge <= 2.25 ? 5 : 6;
                }
            }

            // For Priority 5 (fresh unmatched sequential casts), strictly prefer FIFO (<) so Cast #1 at t=0
            // landing at t=1.35s after Cast #2 was clicked at t=1.20s correlates to Cast #1, never Cast #2!
            bool better = priority == 5
                ? priority < bestPriority
                : (priority < int.MaxValue && priority <= bestPriority);
            if (better)
            {
                bestPriority = priority;
                matchedCast = cast;
            }
        }

        if (matchedCast is null)
            return;

        if (matchedCast.MatchedEffectDids.Contains(obs.EffectDid))
        {
            // Already recorded this effect for this cast (e.g., OnEffectDialog arriving right after OnEffectExpress).
            if (fromDialog && !string.IsNullOrWhiteSpace(matchedCast.MatchedBuffId) && obs.SpellDid > 0)
            {
                int idx = FindBuffIndexLocked(matchedCast.MatchedBuffId);
                if (idx >= 0 && _settings.Buffs[idx].ActionDid == 0)
                {
                    var copy = _settings.Copy();
                    copy.Buffs[idx] = copy.Buffs[idx] with { ActionDid = obs.SpellDid };
                    CommitSettingsLocked(copy);
                }
            }
            return;
        }

        // Require effect to be newly landed or refreshed (> 0.75s remaining increase, or newly permanent).
        if (matchedCast.BaselineEffectRemByDid.TryGetValue(obs.EffectDid, out double oldRem))
        {
            if (double.IsPositiveInfinity(oldRem))
                return;
            bool refreshed = obs.IsPermanent || (obs.RemainingSeconds is double curRem && curRem > oldRem + 0.75);
            if (!refreshed)
                return;
        }

        _recordLastActivityMono = now;

        ResolvedActionMetadata? castMeta = matchedCast.ResolvedDid > 0 ? ResolveActionMetadata(matchedCast.ResolvedDid) : null;
        string displayName = !string.IsNullOrWhiteSpace(matchedCast.ResolvedName)
            ? matchedCast.ResolvedName
            : (!string.IsNullOrWhiteSpace(castMeta?.Name)
                ? castMeta.Name
                : (!string.IsNullOrWhiteSpace(obs.Name)
                    ? obs.Name
                    : string.Create(CultureInfo.InvariantCulture, $"Effect 0x{obs.EffectDid:X}")));

        uint actionDid = matchedCast.ResolvedDid > 0
            ? matchedCast.ResolvedDid
            : (obs.SpellDid > 0 ? obs.SpellDid : matchedCast.ReferenceDid);

        BuffCategory category = !obs.IsPermanent && obs.DurationSeconds is > 0.0 and <= 60.0
            ? BuffCategory.PreFight
            : BuffCategory.Essential;

        double elapsed = now - matchedCast.CastMono;
        double? observedWindup = elapsed >= MinLearnedWindupSeconds && elapsed <= MaxLearnedWindupSeconds
            ? elapsed
            : null;

        var settingsCopy = _settings.Copy();
        var list = new List<BuffDefinition>(settingsCopy.Buffs);
        string targetNorm = BuffEffectMatcher.NormalizeBuffName(displayName);
        int existingIdx = -1;

        for (int i = 0; i < list.Count; i++)
        {
            var existing = list[i];
            if (existing.EffectDids is { Length: > 0 } eDids && Array.IndexOf(eDids, obs.EffectDid) >= 0)
            {
                existingIdx = i;
                break;
            }
            if (matchedCast.Bar1 > 0 && matchedCast.Slot1 > 0
                && existing.IsHotbar && existing.Hotbar == matchedCast.Bar1 && existing.Slot == matchedCast.Slot1)
            {
                existingIdx = i;
                break;
            }
            if (actionDid > 0 && existing.ActionDid == actionDid)
            {
                existingIdx = i;
                break;
            }
            if (targetNorm.Length > 0
                && string.Equals(BuffEffectMatcher.NormalizeBuffName(existing.DisplayName), targetNorm, StringComparison.Ordinal))
            {
                existingIdx = i;
                break;
            }
        }

        string finalBuffId;
        string finalDisplayName;
        BuffCategory finalCategory;

        if (existingIdx >= 0)
        {
            var existing = list[existingIdx];
            var updated = existing
                .WithLearnedEffectDid(obs.EffectDid)
                .WithLearnedTimerPropIds(matchedCast.DiscoveredTimerPropIds);

            if (observedWindup.HasValue)
                updated = updated.WithLearnedCastWindup(SmoothLearnedWindup(updated.LearnedCastWindupSeconds, observedWindup.Value));

            updated = updated with
            {
                Hotbar = updated.IsHotbar ? updated.Hotbar : matchedCast.Bar1,
                Slot = updated.IsHotbar ? updated.Slot : matchedCast.Slot1,
                ActionDid = updated.ActionDid > 0 ? updated.ActionDid : actionDid
            };

            list[existingIdx] = updated.Normalize();
            finalBuffId = list[existingIdx].Id;
            finalDisplayName = list[existingIdx].DisplayName;
            finalCategory = list[existingIdx].Category;
        }
        else
        {
            if (list.Count >= Settings.MaxBuffCount)
                return;

            var created = new BuffDefinition(
                Id: displayName,
                DisplayName: displayName,
                Category: category,
                Hotbar: matchedCast.Bar1,
                Slot: matchedCast.Slot1,
                ActionDid: actionDid,
                EffectDids: [obs.EffectDid],
                LearnedTimerPropIds: matchedCast.DiscoveredTimerPropIds.Count > 0 ? matchedCast.DiscoveredTimerPropIds.ToArray() : null,
                LearnedCastWindupSeconds: observedWindup.HasValue ? Math.Round(observedWindup.Value, 2) : 0.0).Normalize();

            list.Add(created);
            settingsCopy.Buffs = list.ToArray();
            settingsCopy.Validate();
            var addedDef = settingsCopy.Buffs[^1];
            finalBuffId = addedDef.Id;
            finalDisplayName = addedDef.DisplayName;
            finalCategory = addedDef.Category;
        }

        settingsCopy.Buffs = list.ToArray();
        CommitSettingsLocked(settingsCopy);

        matchedCast.MatchedBuffId = finalBuffId;
        matchedCast.LastMatchedEffectMono = now;
        matchedCast.MatchedEffectDids.Add(obs.EffectDid);
        MarkWatchedCastEffectLandedLocked(finalBuffId);

        if (_activeWatchedCast is { RecordedCast: var rc } activeWatch && ReferenceEquals(rc, matchedCast))
        {
            activeWatch.BuffId ??= finalBuffId;
            activeWatch.EffectLanded = true;
        }

        _recordedBuffIdsThisSession.Add(finalBuffId);
        Volatile.Write(ref _recordedBuffCountThisSession, _recordedBuffIdsThisSession.Count);
        SetLastActionMessage(string.Create(CultureInfo.InvariantCulture, $"Recorded '{finalDisplayName}' ({finalCategory.ShortTag()})."));
    }

    // -------------------------------------------------------------------------
    // Hotbar Item Entity Resolution & Charge Hydration Helpers
    // -------------------------------------------------------------------------

    private uint ResolveHotbarUsageDid(int bar1, int slot1, uint refDid, ulong itemIid)
    {
        if (refDid > 0)
            return refDid;
        if (itemIid > 0 && _itemEntityMetaCache.TryGetValue(itemIid, out var cachedItem) && cachedItem.ResolvedDid > 0)
            return cachedItem.ResolvedDid;
        if (Volatile.Read(ref _hotbarDidMap).TryGetValue((bar1, slot1), out uint mappedDid) && mappedDid > 0)
            return mappedDid;
        return 0u;
    }

    private void CacheHotbarItemMeta(ulong itemIid, CachedHotbarItemMeta meta)
    {
        if (itemIid == 0)
            return;
        if (_itemEntityMetaCache.Count >= MaxItemEntityMetaCacheEntries)
            _itemEntityMetaCache.Clear();
        _itemEntityMetaCache[itemIid] = meta;
    }

    private void MergeHotbarDidMapUpdates(IReadOnlyDictionary<(int Bar1, int Slot1), uint> updates)
    {
        if (updates.Count == 0)
            return;

        var current = Volatile.Read(ref _hotbarDidMap);
        bool changed = false;
        foreach (var kv in updates)
        {
            if (kv.Value > 0 && (!current.TryGetValue(kv.Key, out uint existing) || existing != kv.Value))
            {
                changed = true;
                break;
            }
        }
        if (!changed)
            return;

        var merged = new Dictionary<(int Bar1, int Slot1), uint>(current.Count + updates.Count);
        foreach (var kv in current)
            merged[kv.Key] = kv.Value;
        foreach (var kv in updates)
        {
            if (kv.Value > 0)
                merged[kv.Key] = kv.Value;
        }
        Volatile.Write(ref _hotbarDidMap, merged.ToFrozenDictionary());
    }

    private CachedHotbarItemMeta? ExtractHotbarItemMeta(IEntity itemEnt, uint fallbackRefDid)
    {
        uint? usageDid = null;
        string name = "";
        uint? weenieId = null;
        try { weenieId = itemEnt.WeenieId; } catch { }

        IPropertyCollection? weenieProps = null;
        try { weenieProps = itemEnt.WeeniePropertyCollection; } catch { }
        if (weenieProps is null && weenieId is > 0)
            weenieProps = SafeGetWeenieProperties(weenieId.Value);

        if (weenieProps is not null)
        {
            usageDid = ReadPropertyIdRef(weenieProps, UsageActionDidPropertyId);
            uint nameOwnerDid = weenieId ?? fallbackRefDid;
            name = TryExtractWeenieName(weenieProps, nameOwnerDid) ?? "";
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(itemEnt.WeenieName))
                    name = itemEnt.WeenieName.Trim();
            }
            catch { }
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            string? entName = SafeGetEntityName(itemEnt);
            if (!string.IsNullOrWhiteSpace(entName))
                name = entName.Trim();
        }

        uint resolvedDid = usageDid is > 0 ? usageDid.Value : 0u;
        if (resolvedDid == 0 && weenieId is > 0)
            resolvedDid = weenieId.Value;
        if (resolvedDid == 0)
            resolvedDid = fallbackRefDid;

        if (resolvedDid == 0 && string.IsNullOrWhiteSpace(name))
            return null;

        return new CachedHotbarItemMeta(resolvedDid, name, weenieId);
    }

    private async Task<int?> HydrateAndReadHotbarItemChargesAsync(IEntity itemEnt)
    {
        if (SafeIsDeleted(itemEnt))
            return 0;

        bool hydrated = await SafeUpdatePropertiesAsync(
            itemEnt,
            [InventoryQuantityPropertyId, ItemChargesPropertyId, ItemMaxChargesPropertyId]).ConfigureAwait(false);

        if (SafeIsDeleted(itemEnt))
            return 0;

        if (!hydrated)
            return null;

        int? maxCharges = TryReadEntityInt32Property(itemEnt, ItemMaxChargesPropertyId);
        int? charges = TryReadEntityInt32Property(itemEnt, ItemChargesPropertyId);
        int? qty = TryReadEntityInt32Property(itemEnt, InventoryQuantityPropertyId);

        // Distinguish charged items/clickies from stackable consumables and eternal clickies:
        // - Positive Charges (> 0) or expended rechargeable item (Charges == 0 with MaxCharges > 0 or no stack quantity) -> use Charges.
        // - Stackable consumables where Charges == 0 && MaxCharges == 0 (or Charges absent) -> use Inventory_Quantity.
        // - Eternal/equippable clickies where both Charges and Inventory_Quantity are absent (even if MaxCharges > 0) -> null (Ready, never false NoCharges!).
        if (charges.HasValue && (charges.Value > 0 || maxCharges is > 0 || !qty.HasValue))
            return Math.Max(0, charges.Value);

        if (qty.HasValue)
            return Math.Max(0, qty.Value);

        return null;
    }

    // -------------------------------------------------------------------------
    // Effect Reading & Metadata Helpers (Bounded Static Effect Weenie Cache)
    // -------------------------------------------------------------------------

    private CachedEffectStaticInfo? GetOrComputeEffectStaticInfo(int effectDid)
    {
        if (effectDid <= 0)
            return null;

        if (_effectStaticCache.TryGetValue(effectDid, out var cached))
            return cached;

        uint uDid = unchecked((uint)effectDid);
        IPropertyCollection? weenieProps = SafeGetWeenieProperties(uDid);
        if (weenieProps is null)
            return null; // Do NOT poison-cache when .dat / PropertyMaster is not yet ready!

        string name = TryExtractWeenieName(weenieProps, uDid) ?? "";
        bool isGuildBuff = TryReadBoolWeenieProp(weenieProps, EffectIsGuildBuffPropertyId) == true;
        bool isHarmful = TryReadBoolWeenieProp(weenieProps, EffectIsHarmfulPropertyId) == true
            || TryReadBoolWeenieProp(weenieProps, ActionIsHarmfulPropertyId) == true;
        bool isInstantaneous = TryReadBoolWeenieProp(weenieProps, EffectIsInstantaneousPropertyId) == true;
        double? weenieDuration = TryReadPositiveDurationWeenieProp(weenieProps, EffectDurationPropertyId);

        var info = new CachedEffectStaticInfo(name, isHarmful, isGuildBuff, weenieDuration, isInstantaneous);

        // Guard against negative-cache poisoning when PropertyMaster is unavailable and name couldn't resolve.
        if (!string.IsNullOrEmpty(name) || _data.PropertyMaster is not null)
        {
            if (_effectStaticCache.Count >= MaxEffectWeenieCacheEntries)
                _effectStaticCache.Clear();
            _effectStaticCache[effectDid] = info;
        }

        return info;
    }

    private static double? TryReadPositiveDurationWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            float? f = props.GetFloatPropertyValue(propId);
            if (f.HasValue && float.IsFinite(f.Value) && f.Value > 0f)
                return f.Value;
            double? d = props.GetDoublePropertyValue(propId);
            if (d.HasValue && double.IsFinite(d.Value) && d.Value > 0.0)
                return d.Value;
            int? i32 = props.GetInt32PropertyValue(propId);
            if (i32.HasValue && i32.Value > 0)
                return i32.Value;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private ActiveBuffObservation[]? ReadActiveEffectsFromSdk(double monoNow)
    {
        IReadOnlyDictionary<int, IActiveEffect>? raw;
        try
        {
            raw = _data.GetActiveEffects();
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("get-active-effects", ex);
            return null;
        }

        if (raw is null)
            return null;

        if (raw.Count == 0)
            return Array.Empty<ActiveBuffObservation>();

        var list = new List<ActiveBuffObservation>(raw.Count);
        DateTime utcNow = DateTime.UtcNow;

        foreach (var kv in raw)
        {
            var eff = kv.Value;
            if (eff is null)
                continue;

            int effectId = eff.EffectId != 0 ? eff.EffectId : kv.Key;
            int effectDid = eff.EffectDid;

            CachedEffectStaticInfo? staticInfo = GetOrComputeEffectStaticInfo(effectDid);
            if (DetectIsInstantaneous(eff.Properties, staticInfo))
                continue;
            string name = ResolveEffectName(effectDid, eff.Properties, staticInfo);
            bool isGuildBuff = DetectIsGuildBuff(eff.Properties, staticInfo);
            bool isHarmful = DetectIsHarmful(eff.Properties, staticInfo);

            double? durationSeconds = null;
            double? remainingSeconds = null;
            bool isPaused = eff.IsPaused;
            bool isPermanent = false;

            if (eff.Duration is float rawDur && (!float.IsFinite(rawDur) || rawDur < 0f))
            {
                // DDO uses negative Duration (e.g. -1f) for permanent/toggle effects.
                isPermanent = true;
            }
            else
            {
                durationSeconds = eff.Duration is float posDur && float.IsFinite(posDur) && posDur > 0f
                    ? (double)posDur
                    : staticInfo?.WeenieDurationSeconds;

                if (eff.Expiration is DateTime exp)
                {
                    if (exp == DateTime.MaxValue)
                    {
                        isPermanent = true;
                        durationSeconds = null;
                        remainingSeconds = null;
                    }
                    else if (exp.Year > 2000)
                    {
                        DateTime expUtc = exp.Kind == DateTimeKind.Local ? exp.ToUniversalTime() : DateTime.SpecifyKind(exp, DateTimeKind.Utc);
                        remainingSeconds = Math.Max(0.0, (expUtc - utcNow).TotalSeconds);
                    }
                }

                if (!remainingSeconds.HasValue && !isPermanent && _effectDurationHints.TryGetValue(effectId, out var hint))
                {
                    isPaused = isPaused || hint.IsPaused;
                    double elapsed = isPaused ? 0.0 : Math.Max(0.0, monoNow - hint.UpdatedAtMono);
                    remainingSeconds = Math.Max(0.0, hint.RemainingSeconds - elapsed);
                    if (!durationSeconds.HasValue && hint.OriginalDuration > 0.0)
                        durationSeconds = hint.OriginalDuration;
                }

                if (!remainingSeconds.HasValue && !isPermanent)
                {
                    if (durationSeconds is double durOnly && durOnly > 0.0)
                    {
                        // DH 5 semantics: ApplicationTimestamp (0x1000091A) is a relative offset (<= 0 elapsed on zone-in),
                        // NEVER world server uptime! Never subtract GetServerTimestamp().
                        double negElapsedOffset = eff.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && appTs < 0.0
                            ? appTs
                            : 0.0;
                        double sinceCreated = 0.0;
                        if (eff.Created.Year > 2000)
                        {
                            DateTime createdUtc = eff.Created.Kind == DateTimeKind.Local
                                ? eff.Created.ToUniversalTime()
                                : DateTime.SpecifyKind(eff.Created, DateTimeKind.Utc);
                            double age = (utcNow - createdUtc).TotalSeconds;
                            if (double.IsFinite(age) && age > 0.0)
                                sinceCreated = age;
                        }
                        remainingSeconds = Math.Max(0.0, durOnly + negElapsedOffset - sinceCreated);
                    }
                    else
                    {
                        isPermanent = true;
                        durationSeconds = null;
                        remainingSeconds = null;
                    }
                }
            }

            uint spellDid = 0;
            uint sourceDid = 0;
            if (_effectDialogByEffectId.TryGetValue(effectId, out var dlg)
                || (effectDid > 0 && _effectDialogByDid.TryGetValue(effectDid, out dlg)))
            {
                spellDid = dlg.SpellDid;
                sourceDid = dlg.SourceDid;
            }

            list.Add(new ActiveBuffObservation(
                effectId,
                effectDid,
                name,
                remainingSeconds,
                durationSeconds,
                isPermanent,
                isPaused,
                isHarmful,
                isGuildBuff,
                Math.Max(0, eff.AblativeReduction),
                spellDid,
                sourceDid));
        }

        return list.ToArray();
    }

    private ActiveBuffObservation BuildObservationFromExpress(int effectId, int effectDid, IEffectExpress args, double monoNow)
    {
        CachedEffectStaticInfo? staticInfo = GetOrComputeEffectStaticInfo(effectDid);
        string name = ResolveEffectName(effectDid, args.Properties, staticInfo);
        bool isGuildBuff = DetectIsGuildBuff(args.Properties, staticInfo);
        bool isHarmful = DetectIsHarmful(args.Properties, staticInfo);
        bool isInstantaneous = DetectIsInstantaneous(args.Properties, staticInfo);

        double? durationSeconds = null;
        double? remainingSeconds = null;
        bool isPermanent = false;
        bool isPaused = false;

        if (isInstantaneous)
        {
            durationSeconds = 0.0;
            remainingSeconds = 0.0;
        }
        else if (args.Duration is float rawDur && (!float.IsFinite(rawDur) || rawDur < 0f))
        {
            isPermanent = true;
        }
        else if ((args.Duration is float posDur && float.IsFinite(posDur) && posDur > 0f)
            || (staticInfo?.WeenieDurationSeconds is double wDur && wDur > 0.0))
        {
            double dur = (args.Duration is float pd && float.IsFinite(pd) && pd > 0f)
                ? (double)pd
                : staticInfo!.WeenieDurationSeconds!.Value;
            durationSeconds = dur;

            // DH 5 semantics: only apply negative elapsed offsets (e.g. -45.0s on zone-in);
            // NEVER subtract GetServerTimestamp()!
            double negElapsedOffset = args.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && appTs < 0.0
                ? appTs
                : 0.0;

            double sinceCreatedSeconds = 0.0;
            if (args.CreatedDateTime.Year > 2000)
            {
                DateTime createdUtc = args.CreatedDateTime.Kind == DateTimeKind.Local
                    ? args.CreatedDateTime.ToUniversalTime()
                    : DateTime.SpecifyKind(args.CreatedDateTime, DateTimeKind.Utc);
                double age = (DateTime.UtcNow - createdUtc).TotalSeconds;
                if (double.IsFinite(age))
                    sinceCreatedSeconds = Math.Clamp(age, 0.0, 5.0);
            }

            remainingSeconds = Math.Max(0.0, dur + negElapsedOffset - sinceCreatedSeconds);

            if (_effectDurationHints.TryGetValue(effectId, out var hint))
            {
                double hintAge = monoNow - hint.UpdatedAtMono;
                if (double.IsFinite(hintAge) && hintAge >= 0.0 && hintAge < 1.0)
                {
                    isPaused = hint.IsPaused;
                    remainingSeconds = Math.Max(0.0, hint.RemainingSeconds - (isPaused ? 0.0 : hintAge));
                    if (hint.OriginalDuration > 0.0)
                        durationSeconds = hint.OriginalDuration;
                }
            }
        }
        else
        {
            isPermanent = true;
        }

        uint spellDid = 0;
        uint sourceDid = 0;
        if (_effectDialogByEffectId.TryGetValue(effectId, out var dlg)
            || (effectDid > 0 && _effectDialogByDid.TryGetValue(effectDid, out dlg)))
        {
            spellDid = dlg.SpellDid;
            sourceDid = dlg.SourceDid;
        }

        return new ActiveBuffObservation(
            effectId,
            effectDid,
            name,
            remainingSeconds,
            durationSeconds,
            isPermanent,
            isPaused,
            isHarmful,
            isGuildBuff,
            Math.Max(0, args.AblativeReduction ?? 0),
            spellDid,
            sourceDid);
    }

    private ActiveBuffObservation BuildObservationFromDialog(IEffectDialog args, uint spellDid, uint sourceDid, double monoNow)
    {
        CachedEffectStaticInfo? staticInfo = GetOrComputeEffectStaticInfo(args.EffectDid);
        string name = ResolveEffectName(args.EffectDid, args.Properties, staticInfo);
        bool isGuildBuff = DetectIsGuildBuff(args.Properties, staticInfo);
        bool isHarmful = DetectIsHarmful(args.Properties, staticInfo);
        bool isInstantaneous = DetectIsInstantaneous(args.Properties, staticInfo);

        double? durationSeconds = null;
        double? remainingSeconds = null;
        bool isPermanent = false;
        bool isPaused = false;

        if (isInstantaneous)
        {
            durationSeconds = 0.0;
            remainingSeconds = 0.0;
        }
        else if (args.Duration is float rawDur && (!float.IsFinite(rawDur) || rawDur < 0f))
        {
            isPermanent = true;
        }
        else if ((args.Duration is float posDur && float.IsFinite(posDur) && posDur > 0f)
            || (staticInfo?.WeenieDurationSeconds is double wDur && wDur > 0.0))
        {
            double dur = (args.Duration is float pd && float.IsFinite(pd) && pd > 0f)
                ? (double)pd
                : staticInfo!.WeenieDurationSeconds!.Value;
            durationSeconds = dur;

            double negElapsedOffset = args.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && appTs < 0.0
                ? appTs
                : 0.0;
            remainingSeconds = Math.Max(0.0, dur + negElapsedOffset);

            if (_effectDurationHints.TryGetValue(args.EffectId, out var hint))
            {
                double hintAge = monoNow - hint.UpdatedAtMono;
                if (double.IsFinite(hintAge) && hintAge >= 0.0 && hintAge < 1.0)
                {
                    isPaused = hint.IsPaused;
                    remainingSeconds = Math.Max(0.0, hint.RemainingSeconds - (isPaused ? 0.0 : hintAge));
                    if (hint.OriginalDuration > 0.0)
                        durationSeconds = hint.OriginalDuration;
                }
            }
        }
        else
        {
            isPermanent = true;
        }

        return new ActiveBuffObservation(
            args.EffectId,
            args.EffectDid,
            name,
            remainingSeconds,
            durationSeconds,
            isPermanent,
            isPaused,
            isHarmful,
            isGuildBuff,
            AblativeReduction: 0,
            spellDid,
            sourceDid);
    }

    private string ResolveEffectName(int effectDid, List<IProperty>? effectProps, CachedEffectStaticInfo? staticInfo)
    {
        if (effectProps is not null)
        {
            for (int i = 0; i < effectProps.Count; i++)
            {
                var p = effectProps[i];
                if (p is null) continue;
                if (p.PropertyId is EffectNamePropertyId or ActionNameStringInfoPropertyId or WeenieNamePropertyId
                    || string.Equals(p.PropertyName, "Name", StringComparison.OrdinalIgnoreCase))
                {
                    string? text = ExtractNameFromProperty(p, unchecked((uint)Math.Max(0, effectDid)), null);
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }
            }
        }

        if (!string.IsNullOrEmpty(staticInfo?.Name))
            return staticInfo.Name;

        if (effectProps is not null)
        {
            for (int i = 0; i < effectProps.Count; i++)
            {
                var p = effectProps[i];
                if (p?.PropertyName is not null && p.PropertyName.Contains("Name", StringComparison.OrdinalIgnoreCase))
                {
                    string? text = ExtractNameFromProperty(p, unchecked((uint)Math.Max(0, effectDid)), null);
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }
            }
        }

        return effectDid > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Effect 0x{effectDid:X}")
            : "Unknown Effect";
    }

    private string? ExtractNameFromProperty(IProperty prop, uint weenieId, IPropertyCollection? props)
    {
        return prop switch
        {
            IStringInfoProperty sip => ExtractStringInfoText(sip, weenieId, props),
            IStringProperty sp when !string.IsNullOrWhiteSpace(sp.StringValue) => sp.StringValue.Trim(),
            _ when prop.Value is string s && !string.IsNullOrWhiteSpace(s) => s.Trim(),
            _ => null
        };
    }

    private static bool DetectIsGuildBuff(List<IProperty>? effectProps, CachedEffectStaticInfo? staticInfo)
    {
        if (effectProps is not null)
        {
            for (int i = 0; i < effectProps.Count; i++)
            {
                var p = effectProps[i];
                if (p is not null && p.PropertyId == EffectIsGuildBuffPropertyId)
                {
                    bool? b = ReadBoolFromProperty(p);
                    if (b == true)
                        return true;
                }
            }
        }

        return staticInfo?.IsGuildBuff == true;
    }

    private static bool DetectIsHarmful(List<IProperty>? effectProps, CachedEffectStaticInfo? staticInfo)
    {
        if (effectProps is not null)
        {
            for (int i = 0; i < effectProps.Count; i++)
            {
                var p = effectProps[i];
                if (p is not null && p.PropertyId is EffectIsHarmfulPropertyId or ActionIsHarmfulPropertyId)
                {
                    bool? b = ReadBoolFromProperty(p);
                    if (b == true)
                        return true;
                }
            }
        }

        return staticInfo?.IsHarmful == true;
    }

    private bool DetectIsInstantaneous(List<IProperty>? effectProps, int effectDid) =>
        DetectIsInstantaneous(effectProps, GetOrComputeEffectStaticInfo(effectDid));

    private static bool DetectIsInstantaneous(List<IProperty>? effectProps, CachedEffectStaticInfo? staticInfo)
    {
        if (effectProps is not null)
        {
            for (int i = 0; i < effectProps.Count; i++)
            {
                var p = effectProps[i];
                if (p is not null && p.PropertyId == EffectIsInstantaneousPropertyId && ReadBoolFromProperty(p) == true)
                    return true;
            }
        }

        return staticInfo?.IsInstantaneous == true;
    }

    private ActiveBuffObservation[] SnapshotLiveEffectsLocked(double now)
    {
        if (_liveEffectsById.Count == 0)
            return Array.Empty<ActiveBuffObservation>();

        var arr = new ActiveBuffObservation[_liveEffectsById.Count];
        int idx = 0;
        foreach (var state in _liveEffectsById.Values)
        {
            var obs = state.Observation;
            if (!obs.IsPermanent && state.SampledRemainingSeconds.HasValue)
            {
                double projected = obs.IsPaused
                    ? state.SampledRemainingSeconds.Value
                    : Math.Max(0.0, state.SampledRemainingSeconds.Value - Math.Max(0.0, now - state.SampledAtMono));
                obs = obs with { RemainingSeconds = projected };
            }
            arr[idx++] = obs;
        }
        return arr;
    }

    // -------------------------------------------------------------------------
    // Hotbar Map, Trees, Feats, and Property Extraction
    // -------------------------------------------------------------------------

    private void RefreshHotbarDidMap()
    {
        int startEpoch = Volatile.Read(ref _sessionEpoch);
        try
        {
            var slots = _data.GetHotbarMap();
            if (Volatile.Read(ref _sessionEpoch) != startEpoch)
                return;

            if (slots is null)
            {
                Volatile.Write(ref _hotbarDidMap, FrozenDictionary<(int Bar1, int Slot1), uint>.Empty);
                Volatile.Write(ref _hotbarSlotMetaMap, FrozenDictionary<(int Bar1, int Slot1), HotbarSlotMeta>.Empty);
                Volatile.Write(ref _hotbarHasExtend, 0);
                Volatile.Write(ref _hotbarMapDirty, 0);
                return;
            }

            var map = new Dictionary<(int Bar1, int Slot1), uint>(64);
            var slotMetaMap = new Dictionary<(int Bar1, int Slot1), HotbarSlotMeta>(64);
            bool hotbarHasExtend = false;
            foreach (var slot in slots)
            {
                if (slot is null || slot.Bar >= 20 || slot.Slot >= 10)
                    continue;
                bool isWeaponSet = slot.ShortcutType == WeaponSetShortcutType && slot.ItemIid == 0;
                if (!isWeaponSet && (slot.ReferenceDid > 0 || slot.ItemIid > 0))
                {
                    var key = ((int)slot.Bar + 1, (int)slot.Slot + 1);
                    uint effectiveDid = slot.ReferenceDid;
                    if (effectiveDid == 0 && slot.ItemIid > 0 && _itemEntityMetaCache.TryGetValue(slot.ItemIid, out var cachedItem))
                        effectiveDid = cachedItem.ResolvedDid;

                    if (effectiveDid > 0)
                        map[key] = effectiveDid;

                    slotMetaMap[key] = new HotbarSlotMeta(
                        slot.Bar,
                        slot.Slot,
                        slot.ShortcutType,
                        slot.ReferenceDid,
                        slot.ItemIid,
                        slot.MetamagicsOn,
                        slot.MetamagicsOff);
                    if (!hotbarHasExtend && slot.ItemIid == 0 && effectiveDid > 0 && IsExtendGrantingFeatDid(effectiveDid))
                        hotbarHasExtend = true;
                }
            }

            Volatile.Write(
                ref _hotbarDidMap,
                map.Count == 0 ? FrozenDictionary<(int Bar1, int Slot1), uint>.Empty : map.ToFrozenDictionary());
            Volatile.Write(
                ref _hotbarSlotMetaMap,
                slotMetaMap.Count == 0 ? FrozenDictionary<(int Bar1, int Slot1), HotbarSlotMeta>.Empty : slotMetaMap.ToFrozenDictionary());
            Volatile.Write(ref _hotbarHasExtend, hotbarHasExtend ? 1 : 0);
            Volatile.Write(ref _hotbarMapDirty, 0);
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("hotbar-map", ex);
        }
    }

    private string? ResolveBuffIdByToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        Settings s = ReadSettingsSnapshot();
        var buffs = s.Buffs;
        if (buffs.Length == 0)
            return null;

        string trimmed = token.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int oneBased)
            && oneBased >= 1 && oneBased <= buffs.Length)
        {
            return buffs[oneBased - 1].Id;
        }

        for (int i = 0; i < buffs.Length; i++)
        {
            if (string.Equals(buffs[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                return buffs[i].Id;
        }

        for (int i = 0; i < buffs.Length; i++)
        {
            if (string.Equals(buffs[i].DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
                return buffs[i].Id;
        }

        string normTarget = BuffEffectMatcher.NormalizeBuffName(trimmed);
        if (normTarget.Length > 0)
        {
            for (int i = 0; i < buffs.Length; i++)
            {
                if (string.Equals(BuffEffectMatcher.NormalizeBuffName(buffs[i].DisplayName), normTarget, StringComparison.Ordinal))
                    return buffs[i].Id;
            }
        }

        string? uniquePrefix = null;
        for (int i = 0; i < buffs.Length; i++)
        {
            if (buffs[i].DisplayName.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)
                || buffs[i].Id.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase))
            {
                if (uniquePrefix is not null)
                    return null;
                uniquePrefix = buffs[i].Id;
            }
        }

        return uniquePrefix;
    }

    private bool EvaluateBuildHasExtend(ICharacter? buildData, IEntity? selfEntity)
    {
        var featDids = new HashSet<uint>();
        try
        {
            if (buildData?.Properties is { } charProps)
            {
                if ((TryReadIntWeenieProp(charProps, FeatMetamagicExtendPropId) ?? 0) > 0)
                    return true;
                CollectFeatDidsFromProperties(charProps, featDids, depth: 0);
            }
        }
        catch
        {
        }

        try
        {
            if (selfEntity is not null && selfEntity.InstanceProperties is { } instProps)
                CollectFeatDidsFromProperties(instProps, featDids, depth: 0);
        }
        catch
        {
        }

        foreach (uint featDid in featDids)
        {
            if (IsExtendGrantingFeatDid(featDid))
                return true;
        }

        if (TreesGrantExtend(SafeGetTrees(() => _data.Enhancements))
            || TreesGrantExtend(SafeGetTrees(() => _data.DestinyTrees))
            || TreesGrantExtend(SafeGetTrees(() => _data.ReaperTrees)))
        {
            return true;
        }

        return false;
    }

    private bool TreesGrantExtend(IReadOnlyCollection<IEnhancementTree>? trees)
    {
        if (trees is null)
            return false;

        foreach (var tree in trees)
        {
            if (tree?.SelectedEnhancements is null)
                continue;
            foreach (uint enhDid in tree.SelectedEnhancements)
            {
                if (enhDid == 0)
                    continue;
                if (IsExtendGrantingFeatDid(enhDid))
                    return true;

                var candidateDids = new List<uint>(3);
                try
                {
                    IPropertyCollection? props = _data.GetWeenieProperties(enhDid);
                    if (props is not null)
                    {
                        uint? cellFeat = ReadPropertyIdRef(props, EnhancementCellFeatPropertyId)
                            ?? ReadPropertyIdRef(props, FeatPropertyId);
                        if (cellFeat is > 0)
                            candidateDids.Add(cellFeat.Value);
                    }
                }
                catch
                {
                }
                CollectExtraEnhancementFeatDids(enhDid, candidateDids);

                for (int i = 0; i < candidateDids.Count; i++)
                {
                    if (IsExtendGrantingFeatDid(candidateDids[i]))
                        return true;
                }
            }
        }

        return false;
    }

    private bool IsExtendGrantingFeatDid(uint did)
    {
        if (did is ExtendSpellFeatDid or ImprovedExtendSpellFeatDid)
            return true;
        if (did == 0)
            return false;

        try
        {
            IPropertyCollection? props = _data.GetWeenieProperties(did);
            if (props is null)
                return false;
            return TryReadBitFieldFlag(props, FeatMetamagicFlagsPropId, MetamagicHelper.MetamagicExtendMask) == true;
        }
        catch
        {
            return false;
        }
    }

    private static bool? TryReadBitFieldFlag(IPropertyCollection props, uint propId, uint bitMask)
    {
        try
        {
            IBitFieldProperty? bfp = props.GetBitFieldProperty(propId);
            if (bfp is null && props.GetProperty(propId) is IBitFieldProperty rawBfp)
                bfp = rawBfp;
            if (bfp is not null)
            {
                if (bfp.RawValue is long rawVal)
                    return (rawVal & bitMask) != 0;
                try
                {
                    if (bfp.HasEnumFlag(bitMask))
                        return true;
                }
                catch
                {
                }
                return false;
            }

            IProperty? raw = props.GetProperty(propId);
            if (raw is IInt32Property i32 && i32.Int32Value.HasValue)
                return (i32.Int32Value.Value & (int)bitMask) != 0;
            if (raw is IUInt32Property u32 && u32.UInt32Value.HasValue)
                return (u32.UInt32Value.Value & bitMask) != 0;
            if (raw?.Value is long lv) return (lv & bitMask) != 0;
            if (raw?.Value is ulong ulv) return (ulv & bitMask) != 0;
            if (raw?.Value is int iv) return (iv & (int)bitMask) != 0;
            if (raw?.Value is uint uv) return (uv & bitMask) != 0;

            int? iVal = props.GetInt32PropertyValue(propId);
            if (iVal.HasValue)
                return (iVal.Value & (int)bitMask) != 0;
            uint? uVal = props.GetUInt32PropertyValue(propId);
            if (uVal.HasValue)
                return (uVal.Value & bitMask) != 0;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private IReadOnlyCollection<IEnhancementTree>? SafeGetTrees(Func<IReadOnlyCollection<IEnhancementTree>?> getter)
    {
        try { return getter(); }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-trees", ex);
            return null;
        }
    }

    private void ScanEnhancementTreeGroup(
        IReadOnlyCollection<IEnhancementTree>? trees,
        string fallbackTreeLabel,
        List<BuildAbilityEntry> results,
        HashSet<uint> seenDirectActionDids)
    {
        if (trees is null)
            return;

        foreach (var tree in trees)
        {
            if (tree?.SelectedEnhancements is null)
                continue;

            string treeLabel = !string.IsNullOrWhiteSpace(tree.Name) ? tree.Name.Trim() : fallbackTreeLabel;
            foreach (uint enhDid in tree.SelectedEnhancements)
            {
                if (enhDid == 0)
                    continue;

                var candidateDids = new List<uint>(2) { enhDid };
                CollectExtraEnhancementFeatDids(enhDid, candidateDids);

                for (int i = 0; i < candidateDids.Count; i++)
                {
                    uint sourceDid = candidateDids[i];
                    ResolvedActionMetadata meta = ResolveActionMetadata(sourceDid);
                    bool isUsableActive = meta.IsActive
                        || meta.ResolvedActionDid != sourceDid
                        || meta.BaseCooldownSeconds > 0.0
                        || meta.CooldownTimerPropIds.Length > 0
                        || meta.SpCost > 0
                        || meta.ChargePropId.HasValue;
                    if (!isUsableActive || meta.ResolvedActionDid == 0)
                        continue;
                    if (!seenDirectActionDids.Add(meta.ResolvedActionDid))
                        continue;

                    string name = !string.IsNullOrWhiteSpace(meta.Name)
                        ? meta.Name
                        : string.Create(CultureInfo.InvariantCulture, $"{treeLabel} 0x{meta.ResolvedActionDid:X}");
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Enhancement,
                        name,
                        treeLabel,
                        0,
                        0,
                        meta.ResolvedActionDid,
                        meta.BaseCooldownSeconds,
                        meta.SpCost,
                        meta.IsHarmful,
                        meta.IsToggle,
                        meta.TargetType));
                }
            }
        }
    }

    private void CollectExtraEnhancementFeatDids(uint enhDid, List<uint> target)
    {
        try
        {
            IPropertyCollection? props = _data.GetWeenieProperties(enhDid);
            if (props is null) return;
            IArrayProperty? arr = props.GetArrayProperty(EnhancementCellFeatArrayPropertyId);
            if (arr?.Properties is null) return;

            foreach (var item in arr.Properties)
            {
                if (item is null) continue;
                uint? featDid = ExtractDidFromProperty(item);
                if (featDid is > 0 && !target.Contains(featDid.Value))
                    target.Add(featDid.Value);
            }
        }
        catch
        {
            // Best-effort secondary feat array extraction.
        }
    }

    private static void CollectFeatDidsFromProperties(IPropertyCollection props, HashSet<uint> target, int depth)
    {
        if (props?.Properties is null || depth > 4)
            return;

        foreach (var prop in props.Properties)
        {
            if (prop is null)
                continue;
            uint pid = prop.PropertyId;

            if (pid is GrantedFeatPropertyId or AdvancementFeatPropertyId or AdvancementGrsFeatTrainedPropertyId or FeatPropertyId)
            {
                uint? did = ExtractDidFromProperty(prop);
                if (did is > 0)
                    target.Add(did.Value);
            }
            else if (pid is GrantedFeatArrayPropertyId or AdvancementFeatArrayPropertyId or FeatList1PropertyId or FeatList2PropertyId)
            {
                if (prop is IArrayProperty arr)
                {
                    CollectAllDidsInFeatArray(arr, target, depth + 1);
                }
                else
                {
                    uint? did = ExtractDidFromProperty(prop);
                    if (did is > 0)
                        target.Add(did.Value);
                }
            }
            else if (prop is IArrayProperty nestedArr && depth < 3)
            {
                CollectFeatDidsFromProperties(nestedArr, target, depth + 1);
            }
        }
    }

    private static void CollectAllDidsInFeatArray(IArrayProperty arr, HashSet<uint> target, int depth)
    {
        if (arr.Properties is null || depth > 5)
            return;

        foreach (var item in arr.Properties)
        {
            if (item is null) continue;
            if (item is IArrayProperty nested)
            {
                CollectAllDidsInFeatArray(nested, target, depth + 1);
            }
            else
            {
                uint? did = ExtractDidFromProperty(item);
                if (did is > 0)
                    target.Add(did.Value);
            }
        }
    }

    private static void CollectGrantedEffectDids(
        IPropertyCollection props,
        List<int> target,
        HashSet<int> seen)
    {
        if (target.Count >= BuffDefinition.MaxEffectDids)
            return;

        ReadOnlySpan<uint> effectArrayPropIds =
        [
            EffectOnSpellEffectsPropertyId,
            EffectOnExecutionEffectsPropertyId,
            EffectOnUseEffectsPropertyId
        ];

        for (int p = 0; p < effectArrayPropIds.Length && target.Count < BuffDefinition.MaxEffectDids; p++)
        {
            uint arrPropId = effectArrayPropIds[p];
            try
            {
                IArrayProperty? arr = props.GetArrayProperty(arrPropId)
                    ?? props.GetProperty(arrPropId) as IArrayProperty;
                if (arr?.Properties is null)
                    continue;

                foreach (var entry in arr.Properties)
                {
                    if (entry is null || target.Count >= BuffDefinition.MaxEffectDids)
                        break;

                    ExtractEffectDidsFromOnSpellEntry(entry, target, seen, depth: 0);
                }
            }
            catch
            {
                // Ignore malformed effect arrays.
            }
        }
    }

    private static void ExtractEffectDidsFromOnSpellEntry(
        IProperty entry,
        List<int> target,
        HashSet<int> seen,
        int depth)
    {
        if (depth > 3 || target.Count >= BuffDefinition.MaxEffectDids)
            return;

        // Direct scalar DID element at top-level of Effect_OnExecutionEffects / Effect_OnUseEffects / Effect_OnSpellEffects,
        // or an explicit 0x10000919 (Effect) property at any depth.
        if (entry is not IArrayProperty && (depth == 0 || entry.PropertyId == EffectDidPropertyId))
        {
            uint? did = ExtractDidFromProperty(entry);
            if (did is > 0 and <= int.MaxValue)
            {
                int id = (int)did.Value;
                if (seen.Add(id))
                    target.Add(id);
            }
            return;
        }

        if (entry is IArrayProperty nested)
        {
            uint? direct = ReadPropertyIdRef(nested, EffectDidPropertyId);
            if (direct is > 0 and <= int.MaxValue)
            {
                int id = (int)direct.Value;
                if (seen.Add(id) && target.Count < BuffDefinition.MaxEffectDids)
                    target.Add(id);
            }

            if (nested.Properties is not null)
            {
                foreach (var child in nested.Properties)
                {
                    if (child is null || target.Count >= BuffDefinition.MaxEffectDids)
                        break;

                    if (child.PropertyId == EffectDidPropertyId || child.PropertyId == EffectEntryPropertyId || child is IArrayProperty)
                        ExtractEffectDidsFromOnSpellEntry(child, target, seen, depth + 1);
                }
            }
        }
    }

    private static List<uint> CollectDidsFromArrayProp(IPropertyCollection props, uint arrayPropId, int maxItems)
    {
        var result = new List<uint>(Math.Min(maxItems, 8));
        var seen = new HashSet<uint>();
        try
        {
            IArrayProperty? arr = props.GetArrayProperty(arrayPropId)
                ?? props.GetProperty(arrayPropId) as IArrayProperty;
            if (arr?.Properties is null)
                return result;

            foreach (var item in arr.Properties)
            {
                if (item is null || result.Count >= maxItems)
                    break;

                uint? did = ExtractDidFromProperty(item);
                if (did is > 0 && seen.Add(did.Value))
                    result.Add(did.Value);
            }
        }
        catch
        {
            // Ignore malformed array properties.
        }
        return result;
    }

    private static void CollectBuildSpellDidsFromProperties(IPropertyCollection props, HashSet<uint> target, int depth)
    {
        if (props?.Properties is null || depth > 4)
            return;

        foreach (var prop in props.Properties)
        {
            if (prop is null)
                continue;
            CollectBuildSpellDidsFromProperty(prop.PropertyId, prop, target, depth);
        }
    }

    private static void CollectBuildSpellDidsFromArray(IArrayProperty arr, HashSet<uint> target, int depth)
    {
        if (arr.Properties is null || depth > 4)
            return;

        foreach (var prop in arr.Properties)
        {
            if (prop is null)
                continue;
            CollectBuildSpellDidsFromProperty(prop.PropertyId, prop, target, depth);
        }
    }

    private static void CollectBuildSpellDidsFromProperty(uint pid, IProperty prop, HashSet<uint> target, int depth)
    {
        if (pid is AdvancementSpellPropertyId or AdvancementGrsSpellTrainedPropertyId or StartingSpellPreparedEntryPropertyId)
        {
            if (prop is IArrayProperty arr)
            {
                uint? inner = ReadPropertyIdRef(arr, SpellPropertyId)
                    ?? ReadPropertyIdRef(arr, AdvancementSpellPropertyId)
                    ?? ExtractDidFromProperty(arr);
                if (inner is > 0)
                    target.Add(inner.Value);
            }
            else if (ExtractDidFromProperty(prop) is > 0 and uint d)
            {
                target.Add(d);
            }
        }
        else if (pid == AdvancementSpellArrayPropertyId)
        {
            if (prop is IArrayProperty arr)
                CollectAllDidsInSpellArray(arr, target, depth + 1);
            else if (ExtractDidFromProperty(prop) is > 0 and uint d)
                target.Add(d);
        }
        else if (prop is IArrayProperty nested && depth < 3)
        {
            CollectBuildSpellDidsFromArray(nested, target, depth + 1);
        }
    }

    private static void CollectAllDidsInSpellArray(IArrayProperty arr, HashSet<uint> target, int depth)
    {
        if (arr.Properties is null || depth > 5)
            return;

        foreach (var item in arr.Properties)
        {
            if (item is null) continue;
            if (item is IArrayProperty nested)
            {
                uint? direct = ReadPropertyIdRef(nested, SpellPropertyId)
                    ?? ReadPropertyIdRef(nested, AdvancementSpellPropertyId)
                    ?? ReadPropertyIdRef(nested, AdvancementGrsSpellTrainedPropertyId);
                if (direct is > 0)
                    target.Add(direct.Value);
                else
                    CollectAllDidsInSpellArray(nested, target, depth + 1);
            }
            else if (ExtractDidFromProperty(item) is > 0 and uint did)
            {
                target.Add(did);
            }
        }
    }

    private static void CollectSpellArrayDids(
        IPropertyCollection props,
        List<uint> target,
        HashSet<uint> seen,
        int maxSubSpells)
    {
        if (target.Count >= maxSubSpells)
            return;

        try
        {
            IArrayProperty? spellArr = props.GetArrayProperty(SpellArrayPropertyId)
                ?? props.GetProperty(SpellArrayPropertyId) as IArrayProperty;
            if (spellArr?.Properties is null)
                return;

            foreach (var item in spellArr.Properties)
            {
                if (item is null || target.Count >= maxSubSpells)
                    break;

                uint? spellDid = null;
                if (item is IArrayProperty nested)
                {
                    spellDid = ReadPropertyIdRef(nested, SpellPropertyId);
                    if (spellDid is null or 0u && nested.Properties is not null)
                    {
                        foreach (var child in nested.Properties)
                        {
                            if (child is null) continue;
                            if (child.PropertyId == SpellPropertyId)
                            {
                                spellDid = ExtractDidFromProperty(child);
                                if (spellDid is > 0)
                                    break;
                            }
                        }
                    }
                }
                else
                {
                    spellDid = ExtractDidFromProperty(item);
                }

                if (spellDid is > 0 && seen.Add(spellDid.Value))
                    target.Add(spellDid.Value);
            }
        }
        catch
        {
            // Ignore malformed Spell_Array properties.
        }
    }

    private static uint? ReadPropertyIdRef(IPropertyCollection props, uint propId)
    {
        // DH5 Watch-Out: GetUInt32PropertyValue & GetInt32PropertyValue both return null for 0x10001DCA/6/7!
        // Also GetProperty<IUInt32Property>(id) throws InvalidCastException if property at id is not IUInt32Property.
        try
        {
            IProperty? raw = props.GetProperty(propId);
            if (raw is IUInt32Property rawU32 && rawU32.UInt32Value is > 0)
                return rawU32.UInt32Value;

            try
            {
                IUInt32Property? typedU32 = props.GetProperty<IUInt32Property>(propId);
                if (typedU32?.UInt32Value is > 0)
                    return typedU32.UInt32Value;
            }
            catch
            {
                // Non-IUInt32Property at propId throws InvalidCastException on generic GetProperty<T>; fall through safely.
            }

            uint? propIdVal = props.GetPropertyIdProperty(propId)?.UInt32Value;
            if (propIdVal is > 0)
                return propIdVal;

            uint? u32Val = props.GetUInt32PropertyValue(propId);
            if (u32Val is > 0)
                return u32Val;

            if (raw is IInt32Property i32 && i32.Int32Value is > 0)
                return unchecked((uint)i32.Int32Value.Value);

            return raw?.Value switch
            {
                uint u when u > 0 => u,
                int iv when iv > 0 => unchecked((uint)iv),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private static uint? ReadFirstFeatDidFromArray(IPropertyCollection props, uint arrayPropId)
    {
        try
        {
            IArrayProperty? arr = props.GetArrayProperty(arrayPropId);
            if (arr?.Properties is null)
                return null;

            foreach (var item in arr.Properties)
            {
                if (item is null) continue;
                uint? extracted = ExtractDidFromProperty(item);
                if (extracted is > 0)
                    return extracted;
            }
        }
        catch
        {
            // Ignore malformed array entries.
        }
        return null;
    }

    private static uint? ExtractDidFromProperty(IProperty prop)
    {
        if (prop is IUInt32Property u32 && u32.UInt32Value is > 0)
            return u32.UInt32Value;
        if (prop is IInt32Property i32 && i32.Int32Value is > 0)
            return unchecked((uint)i32.Int32Value.Value);
        if (prop is IArrayProperty nested)
        {
            uint? direct = ReadPropertyIdRef(nested, EnhancementCellFeatPropertyId)
                ?? ReadPropertyIdRef(nested, FeatPropertyId)
                ?? ReadPropertyIdRef(nested, UsageActionDidPropertyId);
            if (direct is > 0)
                return direct;
            if (nested.Properties is not null)
            {
                foreach (var child in nested.Properties)
                {
                    if (child is null) continue;
                    uint? childDid = ExtractDidFromProperty(child);
                    if (childDid is > 0)
                        return childDid;
                }
            }
        }

        return prop.Value switch
        {
            uint u when u > 0 => u,
            int iv when iv > 0 => unchecked((uint)iv),
            _ => null
        };
    }

    private static int? TryReadBitFieldOrIntWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            long? bitRaw = props.GetBitFieldProperty(propId)?.RawValue;
            if (bitRaw.HasValue && bitRaw.Value != 0)
                return unchecked((int)bitRaw.Value);

            IProperty? raw = props.GetProperty(propId);
            if (raw is IBitFieldProperty bfp && bfp.RawValue.HasValue && bfp.RawValue.Value != 0)
                return unchecked((int)bfp.RawValue.Value);
        }
        catch
        {
            // Fall through to int/uint property fallback.
        }

        return TryReadIntWeenieProp(props, propId);
    }

    private static int? TryReadIntWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            int? i32 = props.GetInt32PropertyValue(propId);
            if (i32.HasValue)
                return i32.Value;
            uint? u32 = props.GetUInt32PropertyValue(propId);
            if (u32.HasValue)
                return unchecked((int)u32.Value);

            IProperty? raw = props.GetProperty(propId);
            if (raw is IInt32Property ip && ip.Int32Value.HasValue)
                return ip.Int32Value.Value;
            if (raw is IUInt32Property up && up.UInt32Value.HasValue)
                return unchecked((int)up.UInt32Value.Value);
            return raw?.Value switch
            {
                int v => v,
                uint uv => unchecked((int)uv),
                Enum ev => Convert.ToInt32(ev, CultureInfo.InvariantCulture),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private static int? TryReadPositiveIntWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            int? i32 = props.GetInt32PropertyValue(propId);
            if (i32 is > 0 and <= 100_000)
                return i32;
            uint? u32 = props.GetUInt32PropertyValue(propId);
            if (u32 is > 0 and <= 100_000)
                return (int)u32.Value;
            float? f = props.GetFloatPropertyValue(propId);
            if (f is > 0f and <= 100_000f && float.IsFinite(f.Value))
                return (int)Math.Round(f.Value);
            double? d = props.GetDoublePropertyValue(propId);
            if (d is > 0.0 and <= 100_000.0 && double.IsFinite(d.Value))
                return (int)Math.Round(d.Value);

            IProperty? raw = props.GetProperty(propId);
            return raw?.Value switch
            {
                int v when v is > 0 and <= 100_000 => v,
                uint uv when uv is > 0 and <= 100_000 => (int)uv,
                float fv when float.IsFinite(fv) && fv is > 0f and <= 100_000f => (int)Math.Round(fv),
                double dv when double.IsFinite(dv) && dv is > 0.0 and <= 100_000.0 => (int)Math.Round(dv),
                _ => null
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool? TryReadBoolWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            IProperty? raw = props.GetProperty(propId);
            if (raw is not null)
            {
                bool? parsed = ReadBoolFromProperty(raw);
                if (parsed.HasValue)
                    return parsed.Value;
            }

            byte? bt = props.GetBytePropertyValue(propId);
            if (bt.HasValue) return bt.Value != 0;
            int? i32 = props.GetInt32PropertyValue(propId);
            if (i32.HasValue) return i32.Value != 0;
            uint? u32 = props.GetUInt32PropertyValue(propId);
            if (u32.HasValue) return u32.Value != 0;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static bool? ReadBoolFromProperty(IProperty raw)
    {
        if (raw.Value is bool bv) return bv;
        if (raw is IByteProperty bp) return bp.ByteValue != 0;
        if (raw is IInt32Property i32 && i32.Int32Value.HasValue) return i32.Int32Value.Value != 0;
        if (raw is IUInt32Property u32 && u32.UInt32Value.HasValue) return u32.UInt32Value.Value != 0;
        if (raw.Value is int iv) return iv != 0;
        if (raw.Value is uint uv) return uv != 0;
        if (raw.Value is byte btv) return btv != 0;
        return null;
    }

    private static double TryReadCooldownDurationWeenieProp(IPropertyCollection props, uint propId)
    {
        try
        {
            double? d = props.GetDoublePropertyValue(propId);
            if (d.HasValue && double.IsFinite(d.Value) && d.Value is > 0.0 and <= 3600.0)
                return d.Value;
            float? f = props.GetFloatPropertyValue(propId);
            if (f.HasValue && float.IsFinite(f.Value) && f.Value is > 0f and <= 3600f)
                return f.Value;
            int? i32 = props.GetInt32PropertyValue(propId);
            if (i32.HasValue && i32.Value is > 0 and <= 3600)
                return i32.Value;

            IProperty? raw = props.GetProperty(propId);
            return raw?.Value switch
            {
                double dv when double.IsFinite(dv) && dv is > 0.0 and <= 3600.0 => dv,
                float fv when float.IsFinite(fv) && fv is > 0f and <= 3600f => fv,
                int iv when iv is > 0 and <= 3600 => iv,
                uint uv when uv is > 0 and <= 3600 => uv,
                _ => 0.0
            };
        }
        catch
        {
            return 0.0;
        }
    }

    private string? TryExtractWeenieName(IPropertyCollection props, uint weenieId)
    {
        if (!string.IsNullOrWhiteSpace(props.Name))
            return props.Name.Trim();

        uint[] namePropIds = [EffectNamePropertyId, ActionNameStringInfoPropertyId, WeenieNamePropertyId, NameQualifiedPropertyId];
        for (int i = 0; i < namePropIds.Length; i++)
        {
            uint pid = namePropIds[i];
            if (props.GetStringInfoProperty(pid) is { } sip)
            {
                string? text = ExtractStringInfoText(sip, weenieId, props);
                if (!string.IsNullOrEmpty(text))
                    return text;
            }
            if (props.GetProperty(pid) is IStringInfoProperty rawSip)
            {
                string? text = ExtractStringInfoText(rawSip, weenieId, props);
                if (!string.IsNullOrEmpty(text))
                    return text;
            }
            if (props.GetStringProperty(pid) is { } sp && !string.IsNullOrWhiteSpace(sp.StringValue))
                return sp.StringValue.Trim();
        }

        if (props.Properties is null)
            return null;

        string? fallbackString = null;
        foreach (var prop in props.Properties)
        {
            if (prop is null) continue;
            string? text = prop switch
            {
                IStringInfoProperty sip => ExtractStringInfoText(sip, weenieId, props),
                IStringProperty sp when !string.IsNullOrWhiteSpace(sp.StringValue) => sp.StringValue.Trim(),
                _ => null
            };
            if (string.IsNullOrEmpty(text))
                continue;

            string? pName = prop.PropertyName;
            if (string.Equals(pName, "Name", StringComparison.OrdinalIgnoreCase))
                return text;
            if (fallbackString is null && pName is not null && pName.Contains("Name", StringComparison.OrdinalIgnoreCase))
                fallbackString = text;
        }

        return fallbackString;
    }

    private string? ExtractStringInfoText(IStringInfoProperty sip, uint weenieId, IPropertyCollection? props)
    {
        if (!string.IsNullOrWhiteSpace(sip.Text))
            return sip.Text.Trim();

        try
        {
            if (_data.PropertyMaster is { } pm)
            {
                string? rendered = sip.GetText(pm, weenieId, props);
                if (!string.IsNullOrWhiteSpace(rendered))
                    return rendered.Trim();
            }
        }
        catch
        {
            // Fall through if string table resolution is unavailable.
        }

        return null;
    }

    private static bool EvaluateSelfDead(IEntity me)
    {
        try
        {
            IProperty? lifeProp = me.GetProperty(DeathLifeStatePropertyId)
                ?? me.InstanceProperties?.GetProperty(DeathLifeStatePropertyId);
            int? lifeRaw = lifeProp switch
            {
                IInt32Property i32 => i32.Int32Value,
                IUInt32Property u32 => u32.UInt32Value.HasValue ? unchecked((int)u32.UInt32Value.Value) : null,
                _ when lifeProp?.Value is int iv => iv,
                _ when lifeProp?.Value is uint uv => unchecked((int)uv),
                _ when lifeProp?.Value is Enum ev => Convert.ToInt32(ev, CultureInfo.InvariantCulture),
                _ => null
            };

            if (lifeRaw == LifeStateDead || lifeRaw == LifeStateIncapacitated)
                return true;

            IProperty? soulProp = me.GetProperty(DeathSoulStoneIdPropertyId)
                ?? me.InstanceProperties?.GetProperty(DeathSoulStoneIdPropertyId);
            bool hasSoulStone = soulProp switch
            {
                IInt64Property i64 => i64.Int64Value is > 0,
                IUInt32Property u32 => u32.UInt32Value is > 0,
                IInt32Property i32 => i32.Int32Value is > 0,
                _ when soulProp?.Value is ulong ul => ul > 0 && ul != ulong.MaxValue,
                _ when soulProp?.Value is long l => l > 0,
                _ when soulProp?.Value is uint u => u > 0,
                _ when soulProp?.Value is int iv => iv > 0,
                _ => false
            };

            if (hasSoulStone)
                return true;

            if (lifeRaw == LifeStateAlive)
                return false;

            return me.HitPoints_Max is > 0 && me.HitPoints_Current is <= 0;
        }
        catch
        {
            return false;
        }
    }

    private static ServerTimerObservation ReadEntityServerTimerObservation(IEntity me, uint propId)
    {
        try
        {
            IProperty? prop = me.GetProperty(propId) ?? me.InstanceProperties?.GetProperty(propId);
            if (prop is null)
            {
                double? instD = me.InstanceProperties?.GetDoublePropertyValue(propId);
                if (instD.HasValue)
                    return double.IsFinite(instD.Value)
                        ? ServerTimerObservation.Present(instD.Value)
                        : ServerTimerObservation.ReadFailed("Non-finite double timer value");

                float? instF = me.InstanceProperties?.GetFloatPropertyValue(propId);
                if (instF.HasValue)
                    return float.IsFinite(instF.Value)
                        ? ServerTimerObservation.Present(instF.Value)
                        : ServerTimerObservation.ReadFailed("Non-finite float timer value");

                int? instI = me.InstanceProperties?.GetInt32PropertyValue(propId);
                if (instI.HasValue)
                    return ServerTimerObservation.Present(instI.Value);

                return ServerTimerObservation.NotOnCharacter;
            }

            if (TryExtractFiniteNumericProperty(prop, out double endsAt))
                return ServerTimerObservation.Present(endsAt);

            return ServerTimerObservation.ReadFailed($"Property value unreadable ({prop.GetType().Name})");
        }
        catch (Exception ex)
        {
            return ServerTimerObservation.ReadFailed($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static double? TryReadEntityNumericProperty(IEntity me, uint propId)
    {
        var obs = ReadEntityServerTimerObservation(me, propId);
        return obs.Kind == ServerTimerStateKind.Present ? obs.RawEndsAt : null;
    }

    private static bool TryExtractFiniteNumericProperty(IProperty prop, out double value)
    {
        value = 0.0;
        if (prop is IDoubleProperty dp && dp.DoubleValue.HasValue)
        {
            if (double.IsFinite(dp.DoubleValue.Value))
            {
                value = dp.DoubleValue.Value;
                return true;
            }
            return false;
        }
        if (prop is IFloatProperty fp && fp.FloatValue.HasValue)
        {
            if (float.IsFinite(fp.FloatValue.Value))
            {
                value = fp.FloatValue.Value;
                return true;
            }
            return false;
        }
        if (prop is IInt32Property i32 && i32.Int32Value.HasValue)
        {
            value = i32.Int32Value.Value;
            return true;
        }
        if (prop is IUInt32Property u32 && u32.UInt32Value.HasValue)
        {
            value = u32.UInt32Value.Value;
            return true;
        }
        if (prop is IInt64Property i64 && i64.Int64Value.HasValue)
        {
            value = i64.Int64Value.Value;
            return true;
        }

        switch (prop.Value)
        {
            case double dv when double.IsFinite(dv):
                value = dv;
                return true;
            case float fv when float.IsFinite(fv):
                value = fv;
                return true;
            case int iv:
                value = iv;
                return true;
            case uint uv:
                value = uv;
                return true;
            case long lv:
                value = lv;
                return true;
            case ulong ulv:
                value = ulv;
                return true;
            default:
                return false;
        }
    }

    private static int? TryReadEntityInt32Property(IEntity me, uint propId)
    {
        try
        {
            IProperty? prop = me.GetProperty(propId) ?? me.InstanceProperties?.GetProperty(propId);
            if (prop is IInt32Property i32 && i32.Int32Value.HasValue)
                return i32.Int32Value.Value;
            if (prop is IUInt32Property u32 && u32.UInt32Value.HasValue)
                return unchecked((int)u32.UInt32Value.Value);
            if (prop?.Value is int iv)
                return iv;
            if (prop?.Value is uint uv)
                return unchecked((int)uv);

            return me.InstanceProperties?.GetInt32PropertyValue(propId);
        }
        catch
        {
            return null;
        }
    }

    // -------------------------------------------------------------------------
    // Profile, Debounced Saves, Session Isolation & Safe SDK Wrappers
    // -------------------------------------------------------------------------

    private void ResetCharacterSessionAbilityState()
    {
        Interlocked.Increment(ref _sessionEpoch);
        lock (_gate)
        {
            CancelActiveWatchedCastProbeCtsLocked();
            _activeWatchedCast = null;
        }
        _itemEntityMetaCache.Clear();
        _knownTimerExpiries.Clear();
        _isRecordingBuffRoutine = false;
        Volatile.Write(ref _recordedBuffCountThisSession, 0);
        Volatile.Write(ref _scannedBuildAbilities, Array.Empty<BuildAbilityEntry>());
        Volatile.Write(ref _activeBuffCandidates, Array.Empty<ActiveBuffCandidate>());
        Volatile.Write(ref _buildScanStatus, DefaultBuildScanStatus);
        Volatile.Write(ref _activeScanStatus, DefaultActiveScanStatus);
        Volatile.Write(ref _hotbarDidMap, FrozenDictionary<(int Bar1, int Slot1), uint>.Empty);
        Volatile.Write(ref _hotbarSlotMetaMap, FrozenDictionary<(int Bar1, int Slot1), HotbarSlotMeta>.Empty);
        Volatile.Write(ref _hotbarHasExtend, 0);
        Volatile.Write(ref _buildExtendDirty, 1);
        Volatile.Write(ref _hotbarMapDirty, 1);
    }

    private void CommitSettingsLocked(Settings updated)
    {
        updated.Validate();
        _settings = updated;
        Volatile.Write(ref _publishedSettings, updated);
        Interlocked.Increment(ref _settingsRevision);
        SchedulePendingSaveLocked(updated, Volatile.Read(ref _activeCharacterKey));
    }

    private void ApplySharedSettingsLocked(Settings shared)
    {
        shared.Validate();
        Volatile.Write(ref _activeCharacterKey, null);
        _settings = shared;
        Volatile.Write(ref _publishedSettings, shared);
        Interlocked.Increment(ref _settingsRevision);
    }

    private void ApplyLoadedCharacterProfileLocked(string characterKey, Settings loaded)
    {
        loaded.Validate();
        Volatile.Write(ref _activeCharacterKey, characterKey);
        _settings = loaded;
        Volatile.Write(ref _publishedSettings, loaded);
        Interlocked.Increment(ref _settingsRevision);
        Log($"Loaded per-character profile '{characterKey}'.");
    }

    // Always invoked strictly inside lock(_gate).
    private void SchedulePendingSaveLocked(Settings snapshot, string? characterKey)
    {
        Volatile.Write(ref _pendingSave, new PendingSave(snapshot, characterKey));
        if (_disposed)
            return;

        try
        {
            _saveTimer.Change(SaveDebounceMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Shutdown race; Dispose() flushes synchronously.
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("save-timer", ex);
        }
    }

    internal void FlushPendingSave()
    {
        lock (_diskLock)
        {
            PendingSave? pending = Interlocked.Exchange(ref _pendingSave, null);
            if (pending is null)
                return;

            try
            {
                if (!string.IsNullOrEmpty(pending.CharacterKey))
                    _store.SaveForCharacter(pending.CharacterKey, pending.Settings);
                else
                    _store.Save(pending.Settings);
            }
            catch (Exception ex)
            {
                LogErrorRateLimited("settings-save", ex);
            }
        }
    }

    private Settings? LoadSharedSettingsOffThread()
    {
        lock (_diskLock)
        {
            try { return _store.Load(); }
            catch (Exception ex)
            {
                LogErrorRateLimited("settings-load-shared", ex);
                return null;
            }
        }
    }

    private Settings? LoadCharacterSettingsOffThread(string characterKey)
    {
        lock (_diskLock)
        {
            try { return _store.LoadForCharacter(characterKey); }
            catch (Exception ex)
            {
                LogErrorRateLimited("settings-load-char", ex);
                return null;
            }
        }
    }

    private async Task<bool> SafeInTownAsync()
    {
        try { return (await _data.InTownAsync().ConfigureAwait(false)) == true; }
        catch { return false; }
    }

    private async Task<IEntity?> SafeGetCurrentCharacterAsync()
    {
        try { return await _data.GetCurrentCharacterAsync().ConfigureAwait(false); }
        catch { return null; }
    }

    private async Task<string?> SafeGetCurrentCharacterNameAsync()
    {
        try { return await _data.GetCurrentCharacterNameAsync().ConfigureAwait(false); }
        catch { return null; }
    }

    private async Task<ICharacter?> SafeGetCharacterBuildDataAsync(ulong charId)
    {
        try { return await _data.GetCharacterBuildDataAsync(charId).ConfigureAwait(false); }
        catch { return null; }
    }

    private async Task<IEntity?> SafeGetEntityAsync(ulong entityId)
    {
        try { return await _data.GetEntityAsync(entityId).ConfigureAwait(false); }
        catch { return null; }
    }

    private async Task<bool> SafeUpdatePropertiesAsync(IEntity entity, IReadOnlyList<uint> propIds)
    {
        try
        {
            await entity.UpdateProperties(propIds).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("self-hydrate", ex);
            return false;
        }
    }

    private ulong? SafeGetCurrentCharacterId()
    {
        try { return _data.GetCurrentCharacterId(); }
        catch { return null; }
    }

    private string? SafeGetServerName()
    {
        try { return _data.GetServerName(); }
        catch { return null; }
    }

    private double SafeGetServerTimestamp()
    {
        try
        {
            double ts = _data.GetServerTimestamp();
            return double.IsFinite(ts) && ts > 0.0 ? ts : 0.0;
        }
        catch
        {
            return 0.0;
        }
    }

    private IPropertyCollection? SafeGetWeenieProperties(uint did)
    {
        try { return _data.GetWeenieProperties(did); }
        catch { return null; }
    }

    private static bool SafeIsDeleted(IEntity entity)
    {
        try { return entity.IsDeleted; }
        catch { return true; }
    }

    private static string? SafeGetEntityName(IEntity entity)
    {
        try { return entity.Name; }
        catch { return null; }
    }

    private static int? SafeGetSpellPoints(IEntity entity)
    {
        try { return entity.SpellPoints_Current; }
        catch { return null; }
    }

    private void PrintChat(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        try { _data.Print(text, StandardChatChannel); }
        catch (Exception ex) { LogErrorRateLimited("chat-print", ex); }
    }

    private void SetLastActionMessage(string message) => Volatile.Write(ref _lastActionMessage, message);

    private static int[] MergeEffectDids(int[]? a, int[]? b)
    {
        var list = new List<int>(BuffDefinition.MaxEffectDids);
        var seen = new HashSet<int>();
        if (a is not null)
        {
            for (int i = 0; i < a.Length && list.Count < BuffDefinition.MaxEffectDids; i++)
            {
                if (a[i] > 0 && seen.Add(a[i]))
                    list.Add(a[i]);
            }
        }
        if (b is not null)
        {
            for (int i = 0; i < b.Length && list.Count < BuffDefinition.MaxEffectDids; i++)
            {
                if (b[i] > 0 && seen.Add(b[i]))
                    list.Add(b[i]);
            }
        }
        return list.Count > 0 ? list.ToArray() : Array.Empty<int>();
    }

    private void LogErrorRateLimited(string category, Exception ex)
    {
        long nowTicks = Stopwatch.GetTimestamp();
        long minIntervalTicks = (long)(ErrorLogCooldownSeconds * Stopwatch.Frequency);
        if (_errorLogTimestamps.TryGetValue(category, out long prev) && (nowTicks - prev) < minIntervalTicks)
            return;
        if (_errorLogTimestamps.Count >= MaxErrorCooldownEntries)
            _errorLogTimestamps.Clear();
        _errorLogTimestamps[category] = nowTicks;
        Log($"[{category}] {ex.GetType().Name}: {ex.Message}");
    }

    private void Log(string message)
    {
        try
        {
            lock (_logLock)
            {
                string logPath = Path.Combine(_store.DirectoryPath, "buff-bot.log");
                string line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
                File.AppendAllText(logPath, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Never throw from logging.
        }
    }

    private static void PlayEssentialExpireBeep()
    {
        if (!OperatingSystem.IsWindows())
            return;
        try { _ = MessageBeep(MbIconAsterisk); }
        catch { }
    }

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint uType);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        lock (_gate)
        {
            CancelActiveWatchedCastProbeCtsLocked();
            _activeWatchedCast = null;
        }

        try { _tickTimer.Dispose(); } catch { }
        try { _saveTimer.Dispose(); } catch { }

        FlushPendingSave();
    }
}
