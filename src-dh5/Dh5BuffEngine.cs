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
    internal const uint EffectNamePropertyId = 0x1000048Du;
    internal const uint EffectIsHarmfulPropertyId = 0x10000A49u;
    internal const uint DeathLifeStatePropertyId = 0x10000E0Cu;
    internal const uint DeathSoulStoneIdPropertyId = 0x10001868u;
    internal const uint EffectIsGuildBuffPropertyId = 0x1000B046u;

    internal const uint SpellMasterPropertyId = 0x100011CBu;
    internal const uint UsageActionDidPropertyId = 0x10001AE9u;
    internal const uint EnhancementCellFeatPropertyId = 0x10005CFDu;
    internal const uint EnhancementCellFeatArrayPropertyId = 0x10005CFBu;
    internal const uint FeatPropertyId = 0x10001801u;

    internal const uint ActionNameStringInfoPropertyId = 0x10001A56u;
    internal const uint ActionTargetTypePropertyId = 0x10001A4Cu;
    internal const uint ActionIsTogglePropertyId = 0x10001AE5u;
    internal const uint ActionIsActivePropertyId = 0x10001AE6u;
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
    private const double HotbarMapRefreshIntervalSeconds = 2.0;
    private const double EffectLearningWindowSeconds = 3.0;
    private const double ErrorLogCooldownSeconds = 30.0;
    private const int MaxMetadataCacheEntries = 2048;
    private const int MaxEffectDialogCacheEntries = 512;
    private const int MaxErrorCooldownEntries = 64;
    private const int MaxPendingLearnEntries = 16;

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
        bool? SupportsExtend = null);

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

    private sealed record EffectDurationHint(double RemainingSeconds, double OriginalDuration, bool IsPaused, double UpdatedAtMono);

    private sealed record PendingLearnCast(string BuffId, double DispatchedAt, ActiveBuffObservation[] BaselineEffects);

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
        Dictionary<uint, double>? SelfCooldownExpiries,
        Dictionary<uint, int?>? SelfChargeObservations,
        ActiveBuffObservation[]? ActiveEffects,
        double ServerSpellGcdExpiry = 0.0,
        double ServerActionGcdExpiry = 0.0,
        int? SpellCastStage = null,
        int? ActionEffectStage = null,
        bool SelfEntityHasExtend = false,
        bool? BuildHasExtendRefreshed = null);

    private readonly IDdoGameDataProvider _data;
    private readonly IDdoEventProvider _events;
    private readonly SettingsStore _store;
    private readonly BuffQueueEngine _queue = new();
    private readonly BuffCooldownTracker _cooldowns = new();
    private readonly HotkeyMatcher _hotkeys = new();
    private readonly ConcurrentDictionary<uint, ResolvedActionMetadata> _actionMetaCache = new();
    private readonly ConcurrentDictionary<int, EffectDialogInfo> _effectDialogByEffectId = new();
    private readonly ConcurrentDictionary<int, EffectDialogInfo> _effectDialogByDid = new();
    private readonly ConcurrentDictionary<int, EffectDurationHint> _effectDurationHints = new();
    private readonly ConcurrentDictionary<string, long> _errorLogTimestamps = new(StringComparer.Ordinal);
    private readonly Dictionary<int, ActiveBuffObservation> _liveEffectsById = new();
    private readonly List<PendingLearnCast> _pendingLearnCasts = new();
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
    private ulong? _character;
    private bool _inTown;
    private bool _isDead;
    private int? _selfSpellPoints;
    private bool _selfEntityHasExtend;
    private bool _buildHasExtend;
    private int _buildExtendDirty = 1;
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
    private double _lastHotbarMapRefreshAt = double.NegativeInfinity;
    private long _clockOffsetBits;
    private int _settingsRevision;
    private int _sessionEpoch;
    private int _tickRunning;
    private int _buildScanRunning;
    private int _activeScanRunning;
    private volatile bool _hotkeyCaptureActive;
    private volatile bool _disposed;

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
    internal string BuildScanStatus => Volatile.Read(ref _buildScanStatus);
    internal string ActiveScanStatus => Volatile.Read(ref _activeScanStatus);
    internal string LastActionMessage => Volatile.Read(ref _lastActionMessage);
    internal bool CharacterHasExtend => _characterHasExtend;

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
                    ExtendMode = mergedExtend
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

    private bool IsUserMovingOrAttacking()
    {
        try
        {
            return _data.RunningForward
                || _data.WalkingForward
                || _data.RunningBackward
                || _data.WalkingBackward
                || _data.TurnLeft
                || _data.TurnRight
                || _data.StrafeLeft
                || _data.StrafeRight
                || _data.IsHeldAttack();
        }
        catch
        {
            return false;
        }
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
        baselineEffects = SnapshotLiveEffectsLocked();
    }

    // Do-Not-Drop-Clicks rule: during CastSequence, invoking Buff X does NOT mark PendingCast or advance yet;
    // it holds Buff X and retries every CastRetryIntervalSeconds (0.5s) until DH confirms acceptance.
    private (bool Dispatched, string Message) ExecuteSequenceAttempt(
        BuffDefinition def,
        ResolvedBuffActionMeta? meta,
        ulong selfId,
        ActiveBuffObservation[] baselineEffects)
    {
        // Hard-stop check strictly right before every InvokeHotbar/InvokeAction call!
        if (ReadSettingsSnapshot().StopCastAllOnUserAction && IsUserMovingOrAttacking())
        {
            CancelCastAll("Cast sequence stopped (user action)");
            return (false, "Cast sequence stopped (user action)");
        }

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
                baselineEffects = SnapshotLiveEffectsLocked();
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

        BuffDefinition? targetDef = null;
        ResolvedBuffActionMeta? targetMeta = null;
        ulong selfId = 0;
        double graceSeconds = Settings.DefaultPendingCastGraceSeconds;
        ActiveBuffObservation[] baselineEffects = Array.Empty<ActiveBuffObservation>();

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

            targetMeta = BuildResolvedBuffMeta(targetDef);
            selfId = _character ?? SafeGetCurrentCharacterId() ?? 0ul;
            graceSeconds = _settings.PendingCastGraceSeconds;
            baselineEffects = SnapshotLiveEffectsLocked();
        }

        return ExecuteSingleSelfCast(targetDef, targetMeta, selfId, graceSeconds, baselineEffects);
    }

    private (bool Casted, string Message) ExecuteSingleSelfCast(
        BuffDefinition def,
        ResolvedBuffActionMeta? meta,
        ulong selfId,
        double graceSeconds,
        ActiveBuffObservation[] baselineEffects)
    {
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
            RecordPendingLearnCastLocked(def.Id, now, baselineEffects);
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

        double now = CurrentNow;
        Settings settingsSnapshot;
        ulong? prevCharId;
        lock (_gate)
        {
            if (_disposed)
                return;
            settingsSnapshot = _settings;
            prevCharId = _character;
        }

        if (now - _lastHotbarMapRefreshAt >= HotbarMapRefreshIntervalSeconds)
        {
            RefreshHotbarDidMap();
        }

        // Batched 2-wave async scan strictly OUTSIDE lock(_gate)!
        WorldSnapshot world = await CollectWorldSnapshotAsync(settingsSnapshot, prevCharId).ConfigureAwait(false);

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
            RefreshHotbarDidMap();
        }

        bool playExpireChime = false;
        BuffDefinition? seqDef = null;
        ResolvedBuffActionMeta? seqMeta = null;
        ulong seqSelfId = 0;
        ActiveBuffObservation[] seqBaseline = Array.Empty<ActiveBuffObservation>();
        string? seqCompletionMsg = null;
        bool userMovingOrAttacking = IsUserMovingOrAttacking();

        lock (_gate)
        {
            if (_disposed)
                return;

            if (shouldFallbackToShared)
            {
                _activeProfileCharacterId = null;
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
                _pendingLearnCasts.Clear();
                SyncTickCadenceLocked();
            }
            else if (shouldLoadCharProfile && loadedCharSettings is not null && targetCharKey is not null)
            {
                _activeProfileCharacterId = world.CharacterId;
                ApplyLoadedCharacterProfileLocked(targetCharKey, loadedCharSettings);
                if (characterChanged)
                {
                    _selfEntityHasExtend = false;
                    _buildHasExtend = false;
                    _progressBarActive = false;
                    _progressBarDeadline = double.NegativeInfinity;
                    ClearExpectedDispatchLocked();
                    _queue.Reset();
                    _cooldowns.Reset();
                    _liveEffectsById.Clear();
                    _pendingLearnCasts.Clear();
                    SyncTickCadenceLocked();
                }
            }
            else if (characterChanged)
            {
                _selfEntityHasExtend = false;
                _buildHasExtend = false;
            }

            _character = hasValidCharId ? world.CharacterId : null;
            _inTown = world.InTown;
            _isDead = world.IsDead;
            _selfSpellPoints = world.SelfSpellPoints;
            _selfEntityHasExtend = hasValidCharId && world.SelfEntityHasExtend;
            if (!hasValidCharId)
                _buildHasExtend = false;
            else if (world.BuildHasExtendRefreshed.HasValue)
                _buildHasExtend = world.BuildHasExtendRefreshed.Value;
            UpdateCharacterHasExtendLocked();

            double applyNow = CurrentNow;
            if (world.ActiveEffects is not null)
            {
                _liveEffectsById.Clear();
                for (int i = 0; i < world.ActiveEffects.Length; i++)
                {
                    var eff = world.ActiveEffects[i];
                    _liveEffectsById[eff.EffectId] = eff;
                }

                TryAutoLearnFromSnapshotLocked(world.ActiveEffects, applyNow);
            }

            _cooldowns.UpdateServerSnapshot(
                world.ServerTimestamp,
                world.SelfCooldownExpiries,
                world.SelfChargeObservations,
                world.SelfHydrationSucceeded,
                applyNow);

            _cooldowns.UpdateGlobalCastState(
                world.ServerSpellGcdExpiry,
                world.ServerActionGcdExpiry,
                world.ServerTimestamp,
                world.SpellCastStage,
                world.ActionEffectStage,
                IsProgressBarActiveLocked(applyNow),
                applyNow);

            if (userMovingOrAttacking && HardStopOnUserActionLocked(applyNow))
            {
                seqCompletionMsg = "Cast sequence stopped (user action)";
            }
            else
            {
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

    private async Task<WorldSnapshot> CollectWorldSnapshotAsync(Settings settingsSnapshot, ulong? expectedCharId)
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
        Dictionary<uint, double>? cooldownExpiries = null;
        Dictionary<uint, int?>? chargeObservations = null;
        double serverSpellGcdExpiry = 0.0;
        double serverActionGcdExpiry = 0.0;
        int? spellCastStage = null;
        int? actionEffectStage = null;

        // Collect all distinct timer & charge prop IDs from configured buffs
        var timerPropIds = new HashSet<uint>();
        var chargePropIds = new HashSet<uint>();
        if (settingsSnapshot.Buffs is { Length: > 0 } buffs)
        {
            for (int i = 0; i < buffs.Length; i++)
            {
                var def = buffs[i];
                if (def is null || !def.Enabled)
                    continue;
                ResolvedActionMetadata? meta = ResolveMetadataForBuff(def);
                if (meta is null)
                    continue;

                for (int t = 0; t < meta.CooldownTimerPropIds.Length; t++)
                {
                    if (meta.CooldownTimerPropIds[t] != 0)
                        timerPropIds.Add(meta.CooldownTimerPropIds[t]);
                }

                if (meta.ChargePropId is > 0)
                    chargePropIds.Add(meta.ChargePropId.Value);
            }
        }

        bool needBuildExtend = charId is > 0 and < ulong.MaxValue
            && (Volatile.Read(ref _buildExtendDirty) != 0 || expectedCharId != charId);

        // Wave 2: single me.UpdateProperties(selfHydrationIds) concurrently with GetCurrentCharacterNameAsync and build Extend scan when needed!
        if (me is not null && !SafeIsDeleted(me))
        {
            var hydrationList = new List<uint>(7 + timerPropIds.Count + chargePropIds.Count)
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

            // Re-check !me.IsDeleted strictly AFTER awaiting Wave 2!
            if (!SafeIsDeleted(me))
            {
                hydrationSucceeded = updateTask.Result;
                if (string.IsNullOrWhiteSpace(selfName))
                    selfName = SafeGetEntityName(me);

                selfSp = SafeGetSpellPoints(me);
                isDead = EvaluateSelfDead(me);
                selfEntityHasExtend = (TryReadEntityInt32Property(me, FeatMetamagicExtendPropId) ?? 0) > 0;
                serverSpellGcdExpiry = TryReadEntityDoubleProperty(me, BuffCooldownTracker.SpellGlobalCooldownTimerPropId) ?? 0.0;
                serverActionGcdExpiry = TryReadEntityDoubleProperty(me, BuffCooldownTracker.ActionGlobalCooldownTimerPropId) ?? 0.0;
                spellCastStage = TryReadEntityInt32Property(me, BuffCooldownTracker.SpellCastStagePropId);
                actionEffectStage = TryReadEntityInt32Property(me, BuffCooldownTracker.ActionCurrentEffectStagePropId);

                if (timerPropIds.Count > 0)
                {
                    cooldownExpiries = new Dictionary<uint, double>(timerPropIds.Count);
                    foreach (uint tid in timerPropIds)
                    {
                        double? expiry = TryReadEntityDoubleProperty(me, tid);
                        if (expiry.HasValue && double.IsFinite(expiry.Value) && expiry.Value > 0.0)
                            cooldownExpiries[tid] = expiry.Value;
                        else if (hydrationSucceeded)
                            cooldownExpiries[tid] = 0.0;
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
            }

            if (buildExtendTask is not null)
            {
                buildHasExtendRefreshed = EvaluateBuildHasExtend(buildExtendTask.Result, SafeIsDeleted(me) ? null : me);
                Volatile.Write(ref _buildExtendDirty, 0);
            }
        }
        else if (charId is > 0 and < ulong.MaxValue)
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

        double serverTimestamp = SafeGetServerTimestamp();
        ActiveBuffObservation[]? activeEffects = ReadActiveEffectsFromSdk(serverTimestamp, CurrentNow);

        return new WorldSnapshot(
            charId,
            serverName,
            selfName,
            inTown,
            isDead,
            selfSp,
            serverTimestamp,
            hydrationSucceeded,
            cooldownExpiries,
            chargeObservations,
            activeEffects,
            serverSpellGcdExpiry,
            serverActionGcdExpiry,
            spellCastStage,
            actionEffectStage,
            selfEntityHasExtend,
            buildHasExtendRefreshed);
    }

    private void UpdateCharacterHasExtendLocked()
    {
        _characterHasExtend = _character is > 0 and < ulong.MaxValue
            && (_selfEntityHasExtend || _buildHasExtend || Volatile.Read(ref _hotbarHasExtend) != 0);
    }

    private void EvaluateLocked(double now)
    {
        UpdateCharacterHasExtendLocked();
        var activeEffects = SnapshotLiveEffectsLocked();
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
        ResolvedActionMetadata? meta = ResolveMetadataForBuff(def);
        if (meta is null)
            return null;

        return new ResolvedBuffActionMeta(
            meta.ResolvedActionDid,
            meta.CooldownTimerPropIds,
            meta.ChargePropId,
            meta.SpCost,
            meta.BaseCooldownSeconds,
            meta.SupportsExtend);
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
            return new ResolvedActionMetadata(0, 0, "", Array.Empty<uint>(), null, 0.0, 0, false, false, false, null);
        }

        if (_actionMetaCache.TryGetValue(did, out var cached))
            return cached;

        if (_actionMetaCache.Count >= MaxMetadataCacheEntries)
            _actionMetaCache.Clear();

        string resolvedName = "";
        uint resolvedActionDid = 0;
        var timerIds = new List<uint>(3);
        uint? chargePropId = null;
        double baseCooldownSeconds = 0.0;
        int spCost = 0;
        bool isActive = false;
        bool isToggle = false;
        bool isHarmful = false;
        int? targetType = null;
        bool sawExtendSupported = false;
        bool hop0PropsLoaded = false;
        bool hadError = false;

        try
        {
            uint currentDid = did;
            Span<uint> visited = stackalloc uint[5];
            int visitedCount = 0;
            bool followedUsageAction = false;
            bool followedSpellMaster = false;

            for (int hop = 0; hop < 4 && currentDid != 0; hop++)
            {
                bool alreadySeen = false;
                for (int v = 0; v < visitedCount; v++)
                {
                    if (visited[v] == currentDid)
                    {
                        alreadySeen = true;
                        break;
                    }
                }
                if (alreadySeen)
                    break;
                visited[visitedCount++] = currentDid;

                IPropertyCollection? props = _data.GetWeenieProperties(currentDid);
                if (props is null)
                    break;
                if (hop == 0)
                    hop0PropsLoaded = true;

                if (string.IsNullOrEmpty(resolvedName) && TryExtractWeenieName(props, currentDid) is { Length: > 0 } extractedName)
                    resolvedName = extractedName;

                int hopSpCost = TryReadPositiveIntWeenieProp(props, SpellSpCostOverridePropertyId)
                    ?? TryReadPositiveIntWeenieProp(props, ActionSpCostPropertyId)
                    ?? 0;
                if (spCost == 0 && hopSpCost > 0)
                    spCost = hopSpCost;

                bool hopActive = TryReadBoolWeenieProp(props, ActionIsActivePropertyId) == true;
                bool hopToggle = TryReadBoolWeenieProp(props, ActionIsTogglePropertyId) == true;
                bool hopHarmful = TryReadBoolWeenieProp(props, ActionIsHarmfulPropertyId) == true
                    || TryReadBoolWeenieProp(props, EffectIsHarmfulPropertyId) == true;
                if (hopActive) isActive = true;
                if (hopToggle) isToggle = true;
                if (hopHarmful) isHarmful = true;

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

                bool hopHasTimers = false;
                uint? t1 = ReadPropertyIdRef(props, ActionCooldownTimer1PropertyId);
                uint? t2 = ReadPropertyIdRef(props, ActionCooldownTimer2PropertyId);
                uint? t3 = ReadPropertyIdRef(props, ActionCooldownTimer3PropertyId);
                if (t1 is > 0 && !timerIds.Contains(t1.Value)) { timerIds.Add(t1.Value); hopHasTimers = true; }
                if (t2 is > 0 && !timerIds.Contains(t2.Value)) { timerIds.Add(t2.Value); hopHasTimers = true; }
                if (t3 is > 0 && !timerIds.Contains(t3.Value)) { timerIds.Add(t3.Value); hopHasTimers = true; }

                uint? reqProp = ReadPropertyIdRef(props, FeatActivationCounterNamePropertyId)
                    ?? ReadPropertyIdRef(props, ActionRequiredNonZeroPropId);
                if (!chargePropId.HasValue && reqProp is > 0)
                    chargePropId = reqProp.Value;

                // Never overwrite outer castable selector ActionDid after stepping into Spell_Master (0x100011CB).
                if (!followedSpellMaster && (followedUsageAction || hopActive || hopHasTimers || hopCd > 0.0 || hopSpCost > 0 || reqProp is > 0))
                    resolvedActionDid = currentDid;

                uint nextUsageDid = ReadPropertyIdRef(props, UsageActionDidPropertyId) ?? 0u;
                if (nextUsageDid != 0 && nextUsageDid != currentDid)
                {
                    currentDid = nextUsageDid;
                    followedUsageAction = true;
                    continue;
                }

                uint nextSpellMaster = ReadPropertyIdRef(props, SpellMasterPropertyId) ?? 0u;
                if (nextSpellMaster != 0 && nextSpellMaster != currentDid)
                {
                    if (resolvedActionDid == 0)
                        resolvedActionDid = currentDid;
                    followedSpellMaster = true;
                    currentDid = nextSpellMaster;
                    continue;
                }

                uint nextDid = ReadPropertyIdRef(props, EnhancementCellFeatPropertyId)
                    ?? ReadFirstFeatDidFromArray(props, EnhancementCellFeatArrayPropertyId)
                    ?? ReadPropertyIdRef(props, FeatPropertyId)
                    ?? 0u;
                if (nextDid == 0 || nextDid == currentDid)
                    break;
                currentDid = nextDid;
            }
        }
        catch (Exception ex)
        {
            hadError = true;
            LogErrorRateLimited("weenie-meta", ex);
        }

        bool? supportsExtend = sawExtendSupported
            ? true
            : (hop0PropsLoaded && !hadError ? false : null);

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
            supportsExtend);

        // Guard against negative-cache poisoning when .dat or PropertyMaster is not yet ready.
        if (hop0PropsLoaded && !hadError && (!string.IsNullOrEmpty(resolvedName) || _data.PropertyMaster is not null))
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
        RefreshHotbarDidMap();
        double serverTs = SafeGetServerTimestamp();
        double now = CurrentNow;

        ActiveBuffObservation[]? live = ReadActiveEffectsFromSdk(serverTs, now);
        if (live is null || live.Length == 0)
        {
            lock (_gate)
            {
                live = SnapshotLiveEffectsLocked();
            }
        }

        if (live.Length == 0)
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

                    uint refDid = (slot.ItemIid == 0 && slot.ShortcutType != WeaponSetShortcutType)
                        ? slot.ReferenceDid
                        : 0u;
                    if (refDid == 0 && slot.ItemIid == 0)
                        continue;

                    if (refDid > 0)
                    {
                        didMap[(bar1, slot1)] = refDid;
                        slotMetaMap[(bar1, slot1)] = new HotbarSlotMeta(
                            slot.Bar,
                            slot.Slot,
                            slot.ShortcutType,
                            refDid,
                            slot.ItemIid,
                            slot.MetamagicsOn,
                            slot.MetamagicsOff);
                        if (!hotbarHasExtend && IsExtendGrantingFeatDid(refDid))
                            hotbarHasExtend = true;
                    }

                    ResolvedActionMetadata? meta = refDid > 0 ? ResolveActionMetadata(refDid) : null;
                    string name = !string.IsNullOrWhiteSpace(meta?.Name)
                        ? meta.Name
                        : (slot.ItemIid != 0
                            ? string.Create(CultureInfo.InvariantCulture, $"Hotbar Item (B{bar1}S{slot1})")
                            : string.Create(CultureInfo.InvariantCulture, $"Hotbar Action 0x{refDid:X}"));
                    string sourceLabel = string.Create(CultureInfo.InvariantCulture, $"Bar {bar1} Slot {slot1}");
                    results.Add(BuildAbility(
                        BuildAbilityCategory.Hotbar,
                        name,
                        sourceLabel,
                        bar1,
                        slot1,
                        refDid,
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
                    _lastHotbarMapRefreshAt = CurrentNow;
                }
            }
        }
        catch (Exception ex)
        {
            LogErrorRateLimited("scan-hotbar-map", ex);
        }

        // 2. Spellbooks (PreparedSpells + KnownSpells; keep outer spell DID for InvokeAction)
        try
        {
            var spellbooks = _data.GetSpellbooks();
            if (spellbooks is not null)
            {
                var preparedSet = new HashSet<uint>();
                var spellDids = new List<uint>();
                var seenSpells = new HashSet<uint>();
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

        // 4. Character Build Active Usable Feats (GetCharacterBuildDataAsync + selfEntity.InstanceProperties)
        try
        {
            ulong? charId = SafeGetCurrentCharacterId();
            if (charId is > 0 and < ulong.MaxValue)
            {
                Task<ICharacter?> buildDataTask = SafeGetCharacterBuildDataAsync(charId.Value);
                Task<IEntity?> selfEntityTask = SafeGetEntityAsync(charId.Value);
                await Task.WhenAll(buildDataTask, selfEntityTask).ConfigureAwait(false);

                var featDids = new HashSet<uint>();
                if (buildDataTask.Result?.Properties is { } charProps)
                    CollectFeatDidsFromProperties(charProps, featDids, depth: 0);
                if (selfEntityTask.Result is { } selfEnt && !SafeIsDeleted(selfEnt) && selfEnt.InstanceProperties is { } instProps)
                    CollectFeatDidsFromProperties(instProps, featDids, depth: 0);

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

        try { _events.OnEffectDialog?.AddHandler(OnEffectDialogAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-effect-dialog", ex); }

        try { _events.OnHotbarUsage?.AddHandler(OnHotbarUsageAsync); }
        catch (Exception ex) { LogErrorRateLimited("sub-hotbar-usage", ex); }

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

    private Task OnEffectExpressAsync(IEffectExpress args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        try
        {
            double now = CurrentNow;
            double serverTs = SafeGetServerTimestamp();
            int effectId = args.EffectId ?? args.EffectDid;
            int effectDid = args.EffectDid;

            var obs = BuildObservationFromExpress(effectId, effectDid, args, serverTs);

            lock (_gate)
            {
                if (_disposed)
                    return Task.CompletedTask;

                _liveEffectsById[effectId] = obs;
                TryAutoLearnFromEffectLocked(obs, now);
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
                    _liveEffectsById[args.EffectId] = existing with
                    {
                        RemainingSeconds = rem,
                        DurationSeconds = orig > 0.0 ? orig : existing.DurationSeconds,
                        IsPermanent = false,
                        IsPaused = args.IsPaused
                    };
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
                double serverTs = SafeGetServerTimestamp();
                var obs = BuildObservationFromDialog(args, spellDid, sourceDid, serverTs);

                lock (_gate)
                {
                    if (_disposed)
                        return Task.CompletedTask;

                    if (_liveEffectsById.TryGetValue(args.EffectId, out var existing))
                    {
                        _liveEffectsById[args.EffectId] = existing with
                        {
                            SpellDid = spellDid > 0 ? spellDid : existing.SpellDid,
                            SourceDid = sourceDid > 0 ? sourceDid : existing.SourceDid,
                            IsGuildBuff = existing.IsGuildBuff || obs.IsGuildBuff,
                            IsHarmful = existing.IsHarmful || obs.IsHarmful
                        };
                        TryAutoLearnFromEffectLocked(_liveEffectsById[args.EffectId], now);
                    }
                    else
                    {
                        TryAutoLearnFromEffectLocked(obs, now);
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

    private Task OnHotbarUsageAsync(IHotbarSlot slot)
    {
        if (_disposed || slot is null)
            return Task.CompletedTask;

        try
        {
            if (slot.Bar >= 20 || slot.Slot >= 10)
                return Task.CompletedTask;

            int bar1 = (int)slot.Bar + 1;
            int slot1 = (int)slot.Slot + 1;
            bool hardStoppedByUnsolicitedHotbar = false;

            lock (_gate)
            {
                if (_disposed)
                    return Task.CompletedTask;

                double now = CurrentNow;

                bool matchesExpectedDispatch = now <= _expectedDispatchUntil
                    && !string.IsNullOrWhiteSpace(_expectedDispatchBuffId)
                    && ((_expectedDispatchHotbar > 0 && bar1 == _expectedDispatchHotbar && slot1 == _expectedDispatchSlot)
                        || (_expectedDispatchActionDid > 0 && slot.ReferenceDid == _expectedDispatchActionDid));

                if (matchesExpectedDispatch)
                {
                    string expectedId = _expectedDispatchBuffId!;

                    if (_queue.IsCastSequenceActive && _cooldowns.IsServerCastAndGcdClear(now))
                    {
                        int idx = FindBuffIndexLocked(expectedId);
                        BuffDefinition? expectedDef = idx >= 0 ? _settings.Buffs[idx].Normalize() : null;
                        var expectedMeta = expectedDef is not null ? BuildResolvedBuffMeta(expectedDef) : null;
                        if (_queue.ConfirmSequenceAttemptClicked(expectedId, now, _settings, _cooldowns, expectedDef, expectedMeta))
                        {
                            EvaluateLocked(now);
                            SyncTickCadenceLocked();
                        }
                    }

                    return Task.CompletedTask;
                }

                // Unsolicited OnHotbarUsage for any OTHER slot while CastSequence is active -> USER ACTION -> HARD STOP!
                if (_queue.IsCastSequenceActive && _settings.StopCastAllOnUserAction)
                {
                    hardStoppedByUnsolicitedHotbar = HardStopOnUserActionLocked(now);
                }

                ActiveBuffObservation[]? baseline = null;
                bool matchedAny = false;

                for (int i = 0; i < _settings.Buffs.Length; i++)
                {
                    var def = _settings.Buffs[i];
                    if (def is null || !def.Enabled)
                        continue;

                    bool matchBySlot = def.IsHotbar && def.Hotbar == bar1 && def.Slot == slot1;
                    bool matchByDid = !matchBySlot && def.ActionDid > 0 && slot.ReferenceDid == def.ActionDid;
                    if (!matchBySlot && !matchByDid)
                        continue;

                    if (_cooldowns.GetPendingCastRemaining(def.Id, now) > 0.0)
                        continue;

                    baseline ??= SnapshotLiveEffectsLocked();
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
                    RecordPendingLearnCastLocked(def.Id, now, baseline);
                    matchedAny = true;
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

        return Task.CompletedTask;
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
        _effectDialogByEffectId.Clear();
        _effectDialogByDid.Clear();
        _effectDurationHints.Clear();

        lock (_gate)
        {
            if (_disposed)
                return Task.CompletedTask;

            _character = null;
            _activeProfileCharacterId = null;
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
            _pendingLearnCasts.Clear();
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
                case "help":
                default:
                    PrintChat("[Buff Bot] Commands (/bb or /buffbot): status | cast | castall [core|opt|prep] | single [on|off] | stop | extend <buff|index> <on|off|std> | retry <sec> | delay <sec> | gcd <sec> | core | opt | prep [off|cast] | snooze [clear] | town [on|off] | hud [on|off|pill|strip|radial|autohide [on|off]|reset] | theme <eberron|cannith|feywild> | help");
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
        if (!_settings.AutoLearnEffectDids || _pendingLearnCasts.Count == 0 || obs.EffectDid <= 0)
            return;

        PrunePendingLearnCastsLocked(now);
        for (int i = _pendingLearnCasts.Count - 1; i >= 0; i--)
        {
            var pending = _pendingLearnCasts[i];
            int buffIdx = FindBuffIndexLocked(pending.BuffId);
            if (buffIdx < 0)
                continue;

            var def = _settings.Buffs[buffIdx];
            if (BuffEffectMatcher.IsCandidateLearnedEffect(def, obs))
            {
                ApplyLearnedEffectDidLocked(buffIdx, obs.EffectDid);
                _pendingLearnCasts.RemoveAt(i);
                return;
            }
        }
    }

    private void TryAutoLearnFromSnapshotLocked(ActiveBuffObservation[] currentEffects, double now)
    {
        if (!_settings.AutoLearnEffectDids || _pendingLearnCasts.Count == 0 || currentEffects.Length == 0)
            return;

        PrunePendingLearnCastsLocked(now);
        for (int i = _pendingLearnCasts.Count - 1; i >= 0; i--)
        {
            var pending = _pendingLearnCasts[i];
            int buffIdx = FindBuffIndexLocked(pending.BuffId);
            if (buffIdx < 0)
                continue;

            var def = _settings.Buffs[buffIdx];
            int? learned = BuffEffectMatcher.SelectLearnedEffectDid(
                def,
                pending.BaselineEffects,
                currentEffects,
                pending.DispatchedAt,
                now,
                EffectLearningWindowSeconds);

            if (learned is > 0)
            {
                ApplyLearnedEffectDidLocked(buffIdx, learned.Value);
                _pendingLearnCasts.RemoveAt(i);
            }
        }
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

    // -------------------------------------------------------------------------
    // Effect Reading & Metadata Helpers
    // -------------------------------------------------------------------------

    private ActiveBuffObservation[]? ReadActiveEffectsFromSdk(double serverTimestamp, double monoNow)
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

            IPropertyCollection? weenieProps = effectDid > 0 ? SafeGetWeenieProperties(unchecked((uint)effectDid)) : null;
            string name = ResolveEffectName(effectDid, eff.Properties, weenieProps);
            bool isGuildBuff = DetectIsGuildBuff(eff.Properties, weenieProps);
            bool isHarmful = DetectIsHarmful(eff.Properties, weenieProps);

            double? durationSeconds = eff.Duration is float d && float.IsFinite(d) && d > 0f ? d : null;
            double? remainingSeconds = null;
            bool isPaused = eff.IsPaused;
            bool isPermanent = false;

            if (eff.Expiration is DateTime exp)
            {
                if (exp == DateTime.MaxValue)
                {
                    isPermanent = true;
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

            if (!remainingSeconds.HasValue && !isPermanent
                && eff.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && appTs > 0.0
                && durationSeconds is double durSec && durSec > 0.0
                && serverTimestamp > 0.0)
            {
                remainingSeconds = Math.Max(0.0, (appTs + durSec) - serverTimestamp);
            }

            if (!remainingSeconds.HasValue && !isPermanent)
            {
                if (durationSeconds is double durOnly && durOnly > 0.0)
                {
                    if (eff.Created.Year > 2000)
                    {
                        DateTime createdUtc = eff.Created.Kind == DateTimeKind.Local
                            ? eff.Created.ToUniversalTime()
                            : DateTime.SpecifyKind(eff.Created, DateTimeKind.Utc);
                        double elapsed = Math.Max(0.0, (utcNow - createdUtc).TotalSeconds);
                        remainingSeconds = Math.Max(0.0, durOnly - elapsed);
                    }
                    else
                    {
                        remainingSeconds = durOnly;
                    }
                }
                else
                {
                    isPermanent = true;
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

    private ActiveBuffObservation BuildObservationFromExpress(int effectId, int effectDid, IEffectExpress args, double serverTimestamp)
    {
        IPropertyCollection? weenieProps = effectDid > 0 ? SafeGetWeenieProperties(unchecked((uint)effectDid)) : null;
        string name = ResolveEffectName(effectDid, args.Properties, weenieProps);
        bool isGuildBuff = DetectIsGuildBuff(args.Properties, weenieProps);
        bool isHarmful = DetectIsHarmful(args.Properties, weenieProps);

        double? durationSeconds = args.Duration is float d && float.IsFinite(d) && d > 0f ? d : null;
        double? remainingSeconds = null;
        bool isPermanent = false;

        if (args.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && appTs > 0.0
            && durationSeconds is double dur && dur > 0.0 && serverTimestamp > 0.0)
        {
            remainingSeconds = Math.Max(0.0, (appTs + dur) - serverTimestamp);
        }
        else if (durationSeconds is double durOnly && durOnly > 0.0)
        {
            remainingSeconds = durOnly;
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
            IsPaused: false,
            isHarmful,
            isGuildBuff,
            Math.Max(0, args.AblativeReduction ?? 0),
            spellDid,
            sourceDid);
    }

    private ActiveBuffObservation BuildObservationFromDialog(IEffectDialog args, uint spellDid, uint sourceDid, double serverTimestamp)
    {
        IPropertyCollection? weenieProps = args.EffectDid > 0 ? SafeGetWeenieProperties(unchecked((uint)args.EffectDid)) : null;
        string name = ResolveEffectName(args.EffectDid, args.Properties, weenieProps);
        bool isGuildBuff = DetectIsGuildBuff(args.Properties, weenieProps);
        bool isHarmful = DetectIsHarmful(args.Properties, weenieProps);

        double? durationSeconds = args.Duration is float d && float.IsFinite(d) && d > 0f ? d : null;
        double? remainingSeconds = null;
        bool isPermanent = !durationSeconds.HasValue;

        if (args.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && appTs > 0.0
            && durationSeconds is double dur && dur > 0.0 && serverTimestamp > 0.0)
        {
            remainingSeconds = Math.Max(0.0, (appTs + dur) - serverTimestamp);
        }
        else if (durationSeconds.HasValue)
        {
            remainingSeconds = durationSeconds.Value;
        }

        return new ActiveBuffObservation(
            args.EffectId,
            args.EffectDid,
            name,
            remainingSeconds,
            durationSeconds,
            isPermanent,
            IsPaused: false,
            isHarmful,
            isGuildBuff,
            AblativeReduction: 0,
            spellDid,
            sourceDid);
    }

    private string ResolveEffectName(int effectDid, List<IProperty>? effectProps, IPropertyCollection? weenieProps)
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
                    string? text = ExtractNameFromProperty(p, unchecked((uint)Math.Max(0, effectDid)), weenieProps);
                    if (!string.IsNullOrEmpty(text))
                        return text;
                }
            }
        }

        if (weenieProps is not null)
        {
            string? wName = TryExtractWeenieName(weenieProps, unchecked((uint)Math.Max(0, effectDid)));
            if (!string.IsNullOrEmpty(wName))
                return wName;
        }

        if (effectProps is not null)
        {
            for (int i = 0; i < effectProps.Count; i++)
            {
                var p = effectProps[i];
                if (p?.PropertyName is not null && p.PropertyName.Contains("Name", StringComparison.OrdinalIgnoreCase))
                {
                    string? text = ExtractNameFromProperty(p, unchecked((uint)Math.Max(0, effectDid)), weenieProps);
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

    private static bool DetectIsGuildBuff(List<IProperty>? effectProps, IPropertyCollection? weenieProps)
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

        if (weenieProps is not null && TryReadBoolWeenieProp(weenieProps, EffectIsGuildBuffPropertyId) == true)
            return true;

        return false;
    }

    private static bool DetectIsHarmful(List<IProperty>? effectProps, IPropertyCollection? weenieProps)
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

        if (weenieProps is not null
            && (TryReadBoolWeenieProp(weenieProps, EffectIsHarmfulPropertyId) == true
                || TryReadBoolWeenieProp(weenieProps, ActionIsHarmfulPropertyId) == true))
        {
            return true;
        }

        return false;
    }

    private ActiveBuffObservation[] SnapshotLiveEffectsLocked()
    {
        if (_liveEffectsById.Count == 0)
            return Array.Empty<ActiveBuffObservation>();

        var arr = new ActiveBuffObservation[_liveEffectsById.Count];
        int idx = 0;
        foreach (var val in _liveEffectsById.Values)
            arr[idx++] = val;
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
                _lastHotbarMapRefreshAt = CurrentNow;
                return;
            }

            var map = new Dictionary<(int Bar1, int Slot1), uint>(64);
            var slotMetaMap = new Dictionary<(int Bar1, int Slot1), HotbarSlotMeta>(64);
            bool hotbarHasExtend = false;
            foreach (var slot in slots)
            {
                if (slot is null || slot.Bar >= 20 || slot.Slot >= 10)
                    continue;
                if (slot.ItemIid == 0 && slot.ShortcutType != WeaponSetShortcutType && slot.ReferenceDid > 0)
                {
                    var key = ((int)slot.Bar + 1, (int)slot.Slot + 1);
                    map[key] = slot.ReferenceDid;
                    slotMetaMap[key] = new HotbarSlotMeta(
                        slot.Bar,
                        slot.Slot,
                        slot.ShortcutType,
                        slot.ReferenceDid,
                        slot.ItemIid,
                        slot.MetamagicsOn,
                        slot.MetamagicsOff);
                    if (!hotbarHasExtend && IsExtendGrantingFeatDid(slot.ReferenceDid))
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
            _lastHotbarMapRefreshAt = CurrentNow;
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

    private static uint? ReadPropertyIdRef(IPropertyCollection props, uint propId)
    {
        try
        {
            // Exact DDO PropertyType = 19 rule: GetPropertyIdProperty(id)?.UInt32Value ?? GetUInt32PropertyValue(id)
            uint? val = props.GetPropertyIdProperty(propId)?.UInt32Value
                ?? props.GetUInt32PropertyValue(propId);
            if (val is > 0)
                return val;

            IProperty? raw = props.GetProperty(propId);
            if (raw is IUInt32Property u32 && u32.UInt32Value is > 0)
                return u32.UInt32Value;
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

        uint[] namePropIds = [EffectNamePropertyId, ActionNameStringInfoPropertyId, WeenieNamePropertyId];
        for (int i = 0; i < namePropIds.Length; i++)
        {
            uint pid = namePropIds[i];
            if (props.GetStringInfoProperty(pid) is { } sip)
            {
                string? text = ExtractStringInfoText(sip, weenieId, props);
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

    private static double? TryReadEntityDoubleProperty(IEntity me, uint propId)
    {
        try
        {
            IProperty? prop = me.GetProperty(propId) ?? me.InstanceProperties?.GetProperty(propId);
            if (prop is IDoubleProperty dp && dp.DoubleValue.HasValue && double.IsFinite(dp.DoubleValue.Value))
                return dp.DoubleValue.Value;
            if (prop is IFloatProperty fp && fp.FloatValue.HasValue && float.IsFinite(fp.FloatValue.Value))
                return fp.FloatValue.Value;
            if (prop?.Value is double dv && double.IsFinite(dv))
                return dv;
            if (prop?.Value is float fv && float.IsFinite(fv))
                return fv;

            double? instD = me.InstanceProperties?.GetDoublePropertyValue(propId);
            if (instD.HasValue && double.IsFinite(instD.Value))
                return instD.Value;
            return null;
        }
        catch
        {
            return null;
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
        Volatile.Write(ref _scannedBuildAbilities, Array.Empty<BuildAbilityEntry>());
        Volatile.Write(ref _activeBuffCandidates, Array.Empty<ActiveBuffCandidate>());
        Volatile.Write(ref _buildScanStatus, DefaultBuildScanStatus);
        Volatile.Write(ref _activeScanStatus, DefaultActiveScanStatus);
        Volatile.Write(ref _hotbarDidMap, FrozenDictionary<(int Bar1, int Slot1), uint>.Empty);
        Volatile.Write(ref _hotbarSlotMetaMap, FrozenDictionary<(int Bar1, int Slot1), HotbarSlotMeta>.Empty);
        Volatile.Write(ref _hotbarHasExtend, 0);
        Volatile.Write(ref _buildExtendDirty, 1);
        _lastHotbarMapRefreshAt = double.NegativeInfinity;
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

        try { _tickTimer.Dispose(); } catch { }
        try { _saveTimer.Dispose(); } catch { }

        FlushPendingSave();
    }
}
