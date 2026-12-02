using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VoK.Sdk;
using VoK.Sdk.Common;
using VoK.Sdk.Ddo;
using VoK.Sdk.Ddo.Enums;
using VoK.Sdk.Events;
using VoK.Sdk.Properties;

namespace VoK.BuffBot;

public sealed record CastDispatchOutcome(
    bool Dispatched,
    string? BuffId,
    string? BuffName,
    string Message);

public sealed class Dh4BuffEngine : IDisposable
{
    private const uint PropName = 0x0000011Cu;
    private const uint PropEffectName = 0x1000048Du;
    private const uint PropEffectDuration = 0x10000907u;
    private const uint PropEffectCategory = 0x10000917u;
    private const uint PropEffectSource = 0x1000091Bu;
    private const uint PropEffectIsInstantaneous = 0x10000A46u;
    private const uint PropEffectIsHarmful = 0x10000A49u;
    private const uint PropEffectSpellDid = 0x10000DB3u;
    private const uint PropLifeState = 0x10000E0Cu;
    private const uint PropSoulStone = 0x10001868u;
    private const uint PropCooldownTimer1 = 0x10001DCAu;
    private const uint PropCooldownTimer2 = 0x10001DC6u;
    private const uint PropCooldownTimer3 = 0x10001DC7u;
    private const uint PropCooldownDuration1 = 0x10001DCBu;
    private const uint PropCooldownDuration2 = 0x10001DCCu;
    private const uint PropCooldownDuration3 = 0x10001DCDu;
    private const uint PropEffectIsGuildBuff = 0x1000B046u;

    private const uint PropSpell = 0x100011AFu;
    private const uint PropSpellArray = 0x100011ADu;
    private const uint PropSpellMaster = 0x100011CBu;
    private const uint PropSpellChoiceArray = 0x10002CB2u;
    private const uint PropUsageActionDid = 0x10001AE9u;
    private const uint PropEffectOnSpellEffects = 0x10000A8Du;
    private const uint PropEffectOnExecutionEffects = 0x10001D75u;
    private const uint PropEffectOnUseEffects = 0x10000A1Cu;
    private const uint PropEffectEntry = 0x10000909u;
    private const uint PropEffectDid = 0x10000919u;
    private const uint PropEnhancementCellFeat = 0x10005CFDu;
    private const uint PropEnhancementCellFeatArray = 0x10005CFBu;
    private const uint PropFeat = 0x10001801u;
    private const uint PropFeatBaseFeat = 0x10001809u;
    private const uint PropFeatGrantedSpell = 0x1000354Du;
    private const uint PropFeatGrantedSpellsArray = 0x100087D6u;
    private const uint PropActionIsToggle = 0x10001AE5u;
    private const uint PropActionIsActive = 0x10001AE6u;
    private const uint PropActionTogglePropertyName = 0x10001D47u;
    private const uint PropGrantedFeatArray = 0x10001510u;
    private const uint PropAdvancementFeatArray = 0x10002125u;
    private const uint PropGrantedFeat = 0x10001516u;
    private const uint PropAdvancementFeat = 0x100012EBu;
    private const uint PropAdvancementGrsFeatTrained = 0x100025BEu;
    private const uint PropFeatList1 = 0x100015EFu;
    private const uint PropFeatList2 = 0x100015F0u;
    private const uint PropFeatMetamagicExtend = 0x1000203Du;
    private const uint PropFeatMetamagicExtendActive = 0x10002048u;
    private const uint PropSpellMetamagicFlags = 0x1000204Cu;
    private const uint PropFeatMetamagicFlags = 0x1000204Du;
    private const uint ExtendSpellFeatDid = 0x70002EDEu;
    private const uint ImprovedExtendSpellFeatDid = 0x7000D0F3u;
    private const uint WeaponSetShortcutType = 18u;

    private const int PollIntervalMs = 200;
    private const int FastSequencePollMs = 100;
    private const int SaveDebounceMs = 250;
    private const double ExpectedDispatchWindowSeconds = 0.50;
    private const double StartSequenceInputGuardSeconds = 0.25;
    private const double DispatchInputGuardSeconds = 0.20;
    private const double SyntheticSendKeyGuardSeconds = 0.25;
    private const int VkEscape = 0x1B;
    private const int MaxWeenieCacheEntries = 1024;
    private const int MaxEffectDialogCacheEntries = 512;
    private const double EffectLearningWindowSeconds = 3.0;
    private const double LogRateLimitSeconds = 10.0;
    private const long MaxLogFileBytes = 512 * 1024;

    private readonly IDdoGameDataProvider _data;
    private readonly string _folder;
    private readonly SettingsStore _store;
    private readonly BuffQueueEngine _queueEngine = new();
    private readonly BuffCooldownTracker _cooldowns = new() { RequireHydratedTimers = true };
    private readonly HotkeyMatcher _hotkeyMatcher = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private readonly object _stateLock = new();
    private readonly object _diskLock = new();
    private readonly object _logLock = new();

    private const int MaxStartupEffectSeedAttempts = 3;
    private const double StartupEffectSeedRetryIntervalSeconds = 1.0;

    private readonly Dictionary<uint, CachedWeenieInfo> _weenieCache = new();
    private readonly Dictionary<int, LiveEffectState> _liveEffectsById = new();
    private readonly Dictionary<int, EffectDialogInfo> _effectDialogByEffectId = new();
    private readonly Dictionary<int, EffectDialogInfo> _effectDialogByDid = new();
    private readonly Dictionary<int, EffectDurationHint> _effectDurationHints = new();
    private readonly Dictionary<string, PendingLearnEntry> _pendingLearns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lastLogByKey = new(StringComparer.OrdinalIgnoreCase);

    private Settings _settings;
    private string? _characterKey;
    private ulong? _activeProfileCharacterId;
    private ulong? _lastCharacterId;
    private ulong? _effectsSeededForCharId;
    private int _effectsSeedAttempts;
    private double _lastEffectsSeedAttemptMono = double.NegativeInfinity;
    private bool _effectsSeedFinalized;
    private string _lastServerName = "";
    private string _lastCharacterName = "";
    private ActiveBuffObservation[] _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
    private Dictionary<string, ResolvedBuffActionMeta>? _lastActionMeta;
    private BuffHudSnapshot _lastSnapshot;
    private IHotbarSlot[] _cachedHotbar = Array.Empty<IHotbarSlot>();
    private double _lastHotbarRefreshMono = double.NegativeInfinity;
    private bool _progressBarActive;
    private double _progressBarDeadline = double.NegativeInfinity;
    private readonly bool _pollingEnabled;
    private bool _fastPollActive;
    private double _ignoreUserInputUntil = double.NegativeInfinity;
    private int _expectedDispatchHotbar;
    private int _expectedDispatchSlot;
    private uint _expectedDispatchActionDid;
    private string? _expectedDispatchBuffId;
    private double _expectedDispatchUntil = double.NegativeInfinity;
    private int _lastSyntheticSendKeyVk;
    private double _lastSyntheticSendKeyUntil = double.NegativeInfinity;
    private bool _characterHasExtend;
    private bool _buildHasExtend;
    private bool _buildExtendDirty = true;

    private readonly System.Threading.Timer _pollTimer;
    private readonly System.Threading.Timer _saveTimer;
    private int _pollInProgress;
    private volatile bool _savePending;
    private volatile bool _disposed;

    public event Action<BuffHudSnapshot, Settings>? SnapshotUpdated;
    public event Action<Settings>? SettingsChanged;
    public event Action<string>? StatusMessageRaised;

    public Dh4BuffEngine(IDdoGameDataProvider gameDataProvider, string folder, bool startPolling = true)
    {
        _data = gameDataProvider ?? throw new ArgumentNullException(nameof(gameDataProvider));
        _folder = string.IsNullOrWhiteSpace(folder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dungeon Helper", "plugins", "BuffBot")
            : folder;
        Directory.CreateDirectory(_folder);

        _store = new SettingsStore(_folder, msg => LogWarning("settings-store", msg));
        lock (_diskLock)
        {
            _settings = _store.Load();
        }

        _lastSnapshot = _queueEngine.Evaluate(
            _settings.Buffs,
            Array.Empty<ActiveBuffObservation>(),
            _settings,
            _cooldowns,
            inTown: false,
            isDead: false,
            monotonicNow: GetMonotonicNow());

        SubscribeSdkEvents();

        _pollingEnabled = startPolling;
        _saveTimer = new System.Threading.Timer(OnSaveTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
        _pollTimer = new System.Threading.Timer(
            OnPollTimerElapsed,
            null,
            startPolling ? 100 : Timeout.Infinite,
            startPolling ? PollIntervalMs : Timeout.Infinite);
    }

    public Settings GetSettingsSnapshot()
    {
        lock (_stateLock)
        {
            return _settings.Copy();
        }
    }

    public BuffHudSnapshot GetLastSnapshot()
    {
        lock (_stateLock)
        {
            return _lastSnapshot;
        }
    }

    public ActiveBuffObservation[] GetLastActiveEffects()
    {
        lock (_stateLock)
        {
            return _lastActiveEffects.Length == 0
                ? Array.Empty<ActiveBuffObservation>()
                : (ActiveBuffObservation[])_lastActiveEffects.Clone();
        }
    }

    public double ClockOffsetSeconds { get; set; }

    public double GetMonotonicNow() => _clock.Elapsed.TotalSeconds + ClockOffsetSeconds;

    public bool CharacterHasExtend
    {
        get
        {
            lock (_stateLock)
            {
                return _characterHasExtend;
            }
        }
    }

    public bool? GetBuffSupportsExtend(string buffId)
    {
        if (string.IsNullOrWhiteSpace(buffId))
            return null;

        lock (_stateLock)
        {
            if (_lastActionMeta is not null && _lastActionMeta.TryGetValue(buffId, out var meta))
                return meta.SupportsExtend;
        }

        return null;
    }

    public (bool Found, BuffExtendMode LiveMode, ushort MetamagicsOn, ushort MetamagicsOff) GetHotbarSlotExtendState(int hotbar1, int slot1)
    {
        if (hotbar1 is < 1 or > 20 || slot1 is < 1 or > 10)
            return (false, BuffExtendMode.Standard, 0, 0);

        IHotbarSlot[] hotbar;
        lock (_stateLock)
        {
            hotbar = _cachedHotbar;
        }

        if (TryFindHotbarSlot(hotbar, hotbar1, slot1, out var slot)
            && slot is not null
            && slot.ItemIid == 0
            && slot.ShortcutType != WeaponSetShortcutType
            && slot.ReferenceDid != 0)
        {
            return (true, MetamagicHelper.ReadExtendModeFromHotbar(slot.MetamagicsOn, slot.MetamagicsOff), slot.MetamagicsOn, slot.MetamagicsOff);
        }

        return (false, BuffExtendMode.Standard, 0, 0);
    }

    public BuffExtendMode ResolveInitialExtendModeForHotbar(int hotbar1, int slot1)
    {
        if (!CharacterHasExtend)
            return BuffExtendMode.Standard;

        var live = GetHotbarSlotExtendState(hotbar1, slot1);
        return live.Found ? live.LiveMode : BuffExtendMode.Standard;
    }

    public (bool Accepted, string Message) SetBuffExtendMode(string buffId, BuffExtendMode mode)
    {
        if (_disposed)
            return (false, "Plugin disposed.");
        if (string.IsNullOrWhiteSpace(buffId))
            return (false, "No buff specified.");

        BuffExtendMode normalizedMode = Enum.IsDefined(mode) ? mode : BuffExtendMode.Standard;
        BuffDefinition? targetDef = null;
        bool hasExtend;
        ResolvedBuffActionMeta? meta = null;

        lock (_stateLock)
        {
            hasExtend = _characterHasExtend;
            int idx = FindBuffIndexLocked(buffId);
            if (idx >= 0)
                targetDef = _settings.Buffs[idx].Normalize();
            if (targetDef is not null && _lastActionMeta is not null)
                _lastActionMeta.TryGetValue(targetDef.Id, out meta);
        }

        if (targetDef is null)
            return (false, $"Buff '{buffId}' not found.");

        if (normalizedMode != BuffExtendMode.Standard && !hasExtend)
        {
            const string refuseNoFeat = "Cannot set Extend: this character does not have the Extend Spell feat.";
            RaiseStatus(refuseNoFeat);
            return (false, refuseNoFeat);
        }

        if (meta is null)
        {
            var resolved = ResolveActionMetadata(GetMonotonicNow());
            resolved?.TryGetValue(targetDef.Id, out meta);
        }

        if (normalizedMode == BuffExtendMode.AlwaysOn && meta?.SupportsExtend == false)
        {
            string refuseUnsupported = $"Cannot set Extend: '{targetDef.DisplayName}' does not accept Extend Spell.";
            RaiseStatus(refuseUnsupported);
            return (false, refuseUnsupported);
        }

        UpdateSettings(s =>
        {
            for (int i = 0; i < s.Buffs.Length; i++)
            {
                if (string.Equals(s.Buffs[i].Id, targetDef.Id, StringComparison.OrdinalIgnoreCase))
                {
                    s.Buffs[i] = (s.Buffs[i] with { ExtendMode = normalizedMode }).Normalize();
                    break;
                }
            }
        });

        string okMsg = $"Set Extend for '{targetDef.DisplayName}' to {normalizedMode.DisplayName()}.";
        RaiseStatus(okMsg);
        return (true, okMsg);
    }

    public void UpdateSettings(Action<Settings> mutator, bool saveImmediately = false)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        Settings updatedCopy;
        lock (_stateLock)
        {
            if (_disposed)
                return;

            var working = _settings.Copy();
            mutator(working);
            working.Validate();
            _settings = working;
            updatedCopy = working.Copy();
            _savePending = true;
        }

        if (saveImmediately)
            FlushPendingSave();
        else
            ScheduleDebouncedSave();

        SettingsChanged?.Invoke(updatedCopy);
        PollOnce();
    }

    public void SaveHudPosition(double normalizedX, double normalizedY)
    {
        UpdateSettings(s =>
        {
            s.HudX = Math.Clamp(normalizedX, 0.0, 1.0);
            s.HudY = Math.Clamp(normalizedY, 0.0, 1.0);
        });
    }

    public BuffHudSnapshot PollOnce(double? monotonicNowOverride = null) =>
        PollOnceCore(monotonicNowOverride, allowSequenceStep: true);

    private BuffHudSnapshot PollOnceCore(double? monotonicNowOverride, bool allowSequenceStep) =>
        PollOnceCore(monotonicNowOverride, allowSequenceStep, out _);

    private BuffHudSnapshot PollOnceCore(double? monotonicNowOverride, bool allowSequenceStep, out string? sequenceStatusMessage)
    {
        sequenceStatusMessage = null;
        if (_disposed)
            return GetLastSnapshot();

        double now = monotonicNowOverride ?? GetMonotonicNow();
        try
        {
            CheckCharacterIdentity();

            bool inTown = SafeReadInTown();
            IEntity? character = SafeGetCurrentCharacter();
            bool isDead = EvaluateIsDead(character);
            int? currentSelfSp = character?.SpellPoints_Current;
            double serverTs = SafeGetServerTimestamp();
            double serverSpellGcd = character is not null
                ? (TryReadEntityNumericProperty(character, BuffCooldownTracker.SpellGlobalCooldownTimerPropId) ?? 0.0)
                : 0.0;
            double serverActionGcd = character is not null
                ? (TryReadEntityNumericProperty(character, BuffCooldownTracker.ActionGlobalCooldownTimerPropId) ?? 0.0)
                : 0.0;
            int? spellCastStage = character is not null
                ? TryReadEntityInt32Property(character, BuffCooldownTracker.SpellCastStagePropId)
                : null;
            int? actionEffectStage = character is not null
                ? TryReadEntityInt32Property(character, BuffCooldownTracker.ActionCurrentEffectStagePropId)
                : null;

            // Startup GetActiveEffects() seed: runs once per character login/attach, with up to 3 startup checks
            // spaced >= 1.0s ONLY while _liveEffectsById is still empty; 0 calls ever run once seeded or finalized!
            ulong? currentCharId;
            bool needSeedEffects;
            bool shouldCheckMovement;
            lock (_stateLock)
            {
                currentCharId = _lastCharacterId is > 0 and < ulong.MaxValue ? _lastCharacterId : null;
                bool allowStartupRetry = !_effectsSeedFinalized
                    && _liveEffectsById.Count == 0
                    && _effectsSeedAttempts < MaxStartupEffectSeedAttempts
                    && (!double.IsFinite(_lastEffectsSeedAttemptMono)
                        || (now - _lastEffectsSeedAttemptMono) >= StartupEffectSeedRetryIntervalSeconds);
                needSeedEffects = currentCharId.HasValue
                    && (_effectsSeededForCharId != currentCharId || allowStartupRetry);
                shouldCheckMovement = _queueEngine.IsCastSequenceActive && _settings.StopCastAllOnUserAction;
            }

            ActiveBuffObservation[]? seededEffects = needSeedEffects
                ? ReadActiveEffectsFromSdk(now)
                : null;

            IHotbarSlot[] hotbar = GetHotbarCached(now);
            bool characterHasExtend = DetectCharacterHasExtend(character, hotbar);
            var actionMeta = ResolveActionMetadata(now, hotbar, character);
            var timerObservations = ReadServerCooldownObservations(character, actionMeta, serverTs);
            // NEVER call IsUserMoving() on idle polls — ONLY evaluate when CastSequence is active and StopCastAllOnUserAction is enabled!
            bool userMoving = shouldCheckMovement && IsUserMoving();

            BuffHudSnapshot snapshot;
            Settings settingsCopy;
            bool settingsMutatedByLearn = false;
            QueuedBuffItem? nextSeqItem = null;
            string? seqCompletionMsg = null;
            ActiveBuffObservation[] seqBaseline = Array.Empty<ActiveBuffObservation>();

            lock (_stateLock)
            {
                if (_disposed)
                    return _lastSnapshot;

                _characterHasExtend = characterHasExtend;

                if (needSeedEffects && currentCharId.HasValue && seededEffects is not null && _lastCharacterId == currentCharId)
                {
                    bool sameChar = _effectsSeededForCharId == currentCharId;
                    _effectsSeededForCharId = currentCharId;
                    _effectsSeedAttempts = sameChar ? Math.Min(MaxStartupEffectSeedAttempts, _effectsSeedAttempts + 1) : 1;
                    _lastEffectsSeedAttemptMono = now;

                    for (int i = 0; i < seededEffects.Length; i++)
                    {
                        var eff = seededEffects[i];
                        if (!_liveEffectsById.ContainsKey(eff.EffectId))
                        {
                            _liveEffectsById[eff.EffectId] = new LiveEffectState(eff, eff.RemainingSeconds, now);
                        }
                    }

                    if (seededEffects.Length > 0 || _liveEffectsById.Count > 0 || _effectsSeedAttempts >= MaxStartupEffectSeedAttempts)
                        _effectsSeedFinalized = true;
                }

                ActiveBuffObservation[] activeEffects = SnapshotLiveEffectsLocked(now);

                if (serverTs > 0.0 || timerObservations is not null)
                {
                    _cooldowns.UpdateServerTimerObservations(
                        serverTs,
                        timerObservations,
                        chargeObservations: null,
                        hydrationSucceeded: character is not null,
                        now: now);
                }

                _cooldowns.UpdateGlobalCastState(
                    serverSpellGcd,
                    serverActionGcd,
                    serverTs,
                    spellCastStage,
                    actionEffectStage,
                    IsProgressBarActiveLocked(now),
                    now);

                if (userMoving && HardStopOnUserActionLocked())
                {
                    seqCompletionMsg = "Cast sequence stopped (user action)";
                }

                if (_settings.AutoLearnEffectDids && _pendingLearns.Count > 0)
                {
                    settingsMutatedByLearn = TryProcessPendingLearnsLocked(activeEffects, now, actionMeta);
                }

                snapshot = _queueEngine.Evaluate(
                    _settings.Buffs,
                    activeEffects,
                    _settings,
                    _cooldowns,
                    inTown,
                    isDead,
                    now,
                    actionMeta,
                    currentSelfSp,
                    characterHasExtend);

                _lastActiveEffects = activeEffects;
                _lastActionMeta = actionMeta;
                _lastSnapshot = snapshot;

                if (allowSequenceStep && seqCompletionMsg is null)
                {
                    if (_queueEngine.TryStepCastSequence(_settings, now, out nextSeqItem, out seqCompletionMsg))
                    {
                        seqBaseline = activeEffects;
                    }
                    else if (seqCompletionMsg is not null)
                    {
                        snapshot = _queueEngine.Evaluate(
                            _settings.Buffs,
                            activeEffects,
                            _settings,
                            _cooldowns,
                            inTown,
                            isDead,
                            now,
                            actionMeta,
                            currentSelfSp,
                            characterHasExtend);
                        _lastSnapshot = snapshot;
                    }
                }

                SyncPollCadenceLocked();
                settingsCopy = _settings.Copy();
            }

            if (settingsMutatedByLearn)
            {
                ScheduleDebouncedSave();
                SettingsChanged?.Invoke(settingsCopy);
            }

            if (seqCompletionMsg is not null)
            {
                sequenceStatusMessage = seqCompletionMsg;
                RaiseStatus(seqCompletionMsg);
            }

            if (nextSeqItem is not null)
            {
                if (settingsCopy.StopCastAllOnUserAction && IsUserMoving())
                {
                    sequenceStatusMessage = "Cast sequence stopped (user action)";
                    CancelCastAll(sequenceStatusMessage, monotonicNowOverride);
                    return GetLastSnapshot();
                }

                BuffDefinition def = nextSeqItem.Status.Definition;
                uint resolvedDid = def.ActionDid;
                if (actionMeta is not null && actionMeta.TryGetValue(def.Id, out var resolvedMeta) && resolvedMeta.ResolvedActionDid > 0)
                    resolvedDid = resolvedMeta.ResolvedActionDid;

                double dispatchNow = monotonicNowOverride ?? GetMonotonicNow();
                lock (_stateLock)
                {
                    if (_disposed || !_queueEngine.IsCastSequenceActive)
                        return _lastSnapshot;

                    _expectedDispatchHotbar = def.IsHotbar ? def.Hotbar : 0;
                    _expectedDispatchSlot = def.IsHotbar ? def.Slot : 0;
                    _expectedDispatchActionDid = resolvedDid;
                    _expectedDispatchBuffId = def.Id;
                    _expectedDispatchUntil = dispatchNow + ExpectedDispatchWindowSeconds;
                    _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, dispatchNow + DispatchInputGuardSeconds);

                    // Do-Not-Drop-Clicks: record retry attempt WITHOUT marking PendingCast or starting animation gate yet.
                    _queueEngine.RecordSequenceAttemptDispatched(def.Id, dispatchNow, _cooldowns);
                    if (_settings.AutoLearnEffectDids)
                        _pendingLearns[def.Id] = new PendingLearnEntry(def.Id, dispatchNow, seqBaseline);
                }

                if (DispatchCastAction(def, monotonicNowOverride, out string dispatchError, out _))
                {
                    double postDispatchNow = monotonicNowOverride ?? GetMonotonicNow();
                    lock (_stateLock)
                    {
                        _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, postDispatchNow + DispatchInputGuardSeconds);
                        if (string.Equals(_expectedDispatchBuffId, def.Id, StringComparison.OrdinalIgnoreCase))
                            _expectedDispatchUntil = Math.Max(_expectedDispatchUntil, postDispatchNow + ExpectedDispatchWindowSeconds);
                    }
                    sequenceStatusMessage = $"Attempting {def.DisplayName} ({def.FormatCastSource()})...";
                    RaiseStatus(sequenceStatusMessage);
                    return PollOnceCore(monotonicNowOverride, allowSequenceStep: false);
                }

                LogWarning("cast-all-dispatch", $"Cast All failed on '{def.DisplayName}': {dispatchError}");
                sequenceStatusMessage = $"Cast All cannot cast {def.DisplayName}: {dispatchError}";
                RaiseStatus(sequenceStatusMessage);
            }

            SnapshotUpdated?.Invoke(snapshot, settingsCopy);
            return snapshot;
        }
        catch (Exception ex)
        {
            LogError("poll-once", $"PollOnce failed: {ex.GetType().Name}: {ex.Message}");
            return GetLastSnapshot();
        }
    }

    public (bool Active, string Message) StartOrToggleCastAll(
        BuffCategory? categoryFilter = null,
        double? monotonicNowOverride = null,
        bool respectUnifiedScopeSettings = false)
    {
        if (_disposed)
            return (false, "Plugin disposed");

        // Refresh world snapshot first (without stepping a prior sequence) so town/dead/active effects are current.
        PollOnceCore(monotonicNowOverride, allowSequenceStep: false);

        double startNow = monotonicNowOverride ?? GetMonotonicNow();
        bool active;
        string message;
        lock (_stateLock)
        {
            (active, message) = _queueEngine.StartOrToggleCastSequence(categoryFilter, startNow, _settings, respectUnifiedScopeSettings);
            if (active)
                _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, startNow + StartSequenceInputGuardSeconds);
            else
                ClearExpectedDispatchLocked();
            SyncPollCadenceLocked();
        }

        if (active)
        {
            // Step immediately so Buff #1 fires right away when the global cast gate is clear.
            PollOnceCore(monotonicNowOverride, allowSequenceStep: true, out string? stepMessage);
            lock (_stateLock)
            {
                active = _queueEngine.IsCastSequenceActive;
                SyncPollCadenceLocked();
            }

            if (!active)
            {
                // Immediate completion/stop (e.g. "All buffs active.") was already raised by PollOnceCore;
                // do not overwrite it with "Cast All started.".
                string finalMsg = !string.IsNullOrWhiteSpace(stepMessage) ? stepMessage : message;
                return (false, finalMsg);
            }

            if (!string.IsNullOrWhiteSpace(stepMessage))
                return (true, $"{message} {stepMessage}");
        }
        else
        {
            PollOnceCore(monotonicNowOverride, allowSequenceStep: false);
        }

        RaiseStatus(message);
        return (active, message);
    }

    public bool CancelCastAll(string reason = "Cancelled", double? monotonicNowOverride = null)
    {
        if (_disposed)
            return false;

        bool cancelled;
        lock (_stateLock)
        {
            cancelled = _queueEngine.CancelCastSequence(reason);
            ClearExpectedDispatchLocked();
            SyncPollCadenceLocked();
        }

        if (cancelled)
        {
            PollOnceCore(monotonicNowOverride, allowSequenceStep: false);
            RaiseStatus(string.IsNullOrWhiteSpace(reason) || reason == "Cancelled" ? "Cast sequence stopped." : reason);
        }

        return cancelled;
    }

    private void SyncPollCadenceLocked()
    {
        if (!_pollingEnabled || _disposed)
            return;

        bool wantFast = _queueEngine.IsCastSequenceActive;
        if (wantFast == _fastPollActive)
            return;

        _fastPollActive = wantFast;
        int interval = wantFast ? FastSequencePollMs : PollIntervalMs;
        try
        {
            _pollTimer.Change(interval, interval);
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

    private bool HardStopOnUserActionLocked()
    {
        if (!_queueEngine.IsCastSequenceActive || !_settings.StopCastAllOnUserAction)
            return false;

        _queueEngine.CancelCastSequence("Cast sequence stopped (user action)");
        ClearExpectedDispatchLocked();
        SyncPollCadenceLocked();
        return true;
    }

    private bool IsUserMoving()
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
                || _data.StrafeRight;
        }
        catch
        {
            return false;
        }
    }

    public CastDispatchOutcome TryCastNext(BuffCategory? categoryFilter = null, double? monotonicNowOverride = null)
    {
        if (_disposed)
            return new CastDispatchOutcome(false, null, null, "Plugin disposed");

        // Ensure snapshot is fresh before selecting the #1 castable buff.
        BuffHudSnapshot snapshot = PollOnceCore(monotonicNowOverride, allowSequenceStep: false);

        double selectNow = monotonicNowOverride ?? GetMonotonicNow();
        Settings settingsCopy;
        CastSelectionResult selection;
        ActiveBuffObservation[] baselineEffects;
        lock (_stateLock)
        {
            settingsCopy = _settings.Copy();
            selection = _queueEngine.SelectNextCastable(snapshot, categoryFilter, settingsCopy, selectNow);
            baselineEffects = _lastActiveEffects;
        }

        if (selection.Item is null)
        {
            RaiseStatus(selection.Reason);
            return new CastDispatchOutcome(false, null, null, selection.Reason);
        }

        BuffDefinition def = selection.Item.Status.Definition;
        if (!DispatchCastAction(def, monotonicNowOverride, out string dispatchError, out ResolvedBuffActionMeta? meta))
        {
            LogWarning("cast-dispatch", $"Failed to cast '{def.DisplayName}': {dispatchError}");
            RaiseStatus($"Cannot cast {def.DisplayName}: {dispatchError}");
            return new CastDispatchOutcome(false, def.Id, def.DisplayName, dispatchError);
        }

        double postDispatchNow = monotonicNowOverride ?? GetMonotonicNow();
        lock (_stateLock)
        {
            double effectiveGrace = BuffQueueEngine.ResolveEffectivePendingCastGrace(def, _settings);
            _queueEngine.RecordCastDispatched(
                def.Id,
                postDispatchNow,
                effectiveGrace,
                _cooldowns,
                def,
                meta,
                _settings.CastAnimationDelaySeconds,
                _settings.GlobalCooldownFloorSeconds);

            if (_settings.AutoLearnEffectDids)
            {
                _pendingLearns[def.Id] = new PendingLearnEntry(def.Id, postDispatchNow, baselineEffects);
            }
        }

        // Immediately advance the queue so #1 -> #2 reflects PendingCast grace without waiting for next poll.
        PollOnceCore(monotonicNowOverride, allowSequenceStep: false);

        string okMsg = $"Cast {def.DisplayName} ({def.FormatCastSource()})";
        RaiseStatus(okMsg);
        return new CastDispatchOutcome(true, def.Id, def.DisplayName, okMsg);
    }

    public string SnoozePrimary(double? monotonicNowOverride = null)
    {
        double now = monotonicNowOverride ?? GetMonotonicNow();
        string? snoozedName = null;
        double snoozeSec;

        lock (_stateLock)
        {
            snoozeSec = _settings.SnoozeSeconds;
            var primary = _lastSnapshot.PrimaryItem;
            if (primary is not null)
            {
                snoozedName = primary.Status.Definition.DisplayName;
                _cooldowns.Snooze(primary.Status.Definition.Id, now, snoozeSec);
            }
        }

        if (snoozedName is null)
        {
            const string msg = "No active buff in queue to snooze.";
            RaiseStatus(msg);
            return msg;
        }

        PollOnce(now);
        string result = string.Create(CultureInfo.InvariantCulture, $"Snoozed {snoozedName} for {snoozeSec:0}s.");
        RaiseStatus(result);
        return result;
    }

    public string ArmPreFight(double? monotonicNowOverride = null)
    {
        double now = monotonicNowOverride ?? GetMonotonicNow();
        double window;
        lock (_stateLock)
        {
            window = _settings.PreFightWindowSeconds;
            _queueEngine.ArmPreFight(now, window);
        }

        PollOnce(now);
        string result = string.Create(CultureInfo.InvariantCulture, $"Pre-Fight armed for {window:0}s.");
        RaiseStatus(result);
        return result;
    }

    public string TogglePreFight(double? monotonicNowOverride = null)
    {
        double now = monotonicNowOverride ?? GetMonotonicNow();
        bool armed;
        double window;
        lock (_stateLock)
        {
            window = _settings.PreFightWindowSeconds;
            if (_queueEngine.IsPreFightArmed(now))
            {
                _queueEngine.CancelPreFight();
                armed = false;
            }
            else
            {
                _queueEngine.ArmPreFight(now, window);
                armed = true;
            }
        }

        PollOnce(now);
        string result = armed
            ? string.Create(CultureInfo.InvariantCulture, $"Pre-Fight armed for {window:0}s.")
            : "Pre-Fight disarmed.";
        RaiseStatus(result);
        return result;
    }

    public string ExecuteCommand(string? rawCommand, double? monotonicNowOverride = null)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
            return FormatHelpText();

        string trimmed = rawCommand.Trim();
        string[] parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return FormatHelpText();

        int idx = 0;
        if (parts[0].Equals("/bb", StringComparison.OrdinalIgnoreCase)
            || parts[0].Equals("/buffbot", StringComparison.OrdinalIgnoreCase)
            || parts[0].Equals("bb", StringComparison.OrdinalIgnoreCase)
            || parts[0].Equals("buffbot", StringComparison.OrdinalIgnoreCase))
        {
            idx = 1;
        }

        if (idx >= parts.Length)
            return BuildStatusSummary(monotonicNowOverride);

        string cmd = parts[idx].ToLowerInvariant();
        string arg = idx + 1 < parts.Length ? parts[idx + 1] : "";
        string arg2 = idx + 2 < parts.Length ? parts[idx + 2] : "";

        switch (cmd)
        {
            case "status":
                return BuildStatusSummary(monotonicNowOverride);

            case "cast":
                return TryCastNext(null, monotonicNowOverride).Message;

            case "castall":
            {
                string scopeArg = arg.ToLowerInvariant();
                BuffCategory? filter = scopeArg switch
                {
                    "core" or "essential" => BuffCategory.Essential,
                    "opt" or "optional" or "sec" or "secondary" => BuffCategory.Optional,
                    "prep" or "prefight" => BuffCategory.PreFight,
                    _ => null
                };
                return StartOrToggleCastAll(filter, monotonicNowOverride).Message;
            }

            case "stop":
            case "cancel":
                return CancelCastAll("Stopped by command", monotonicNowOverride)
                    ? "Cast sequence stopped."
                    : "No cast sequence active.";

            case "single":
            case "singlebutton":
            {
                bool nextSingle = false;
                UpdateSettings(s =>
                {
                    s.SingleButtonCastAll = arg.Equals("on", StringComparison.OrdinalIgnoreCase)
                        ? true
                        : arg.Equals("off", StringComparison.OrdinalIgnoreCase)
                            ? false
                            : !s.SingleButtonCastAll;
                    nextSingle = s.SingleButtonCastAll;
                });
                return nextSingle
                    ? "Single-button Cast All: ON (one press casts full queue sequentially)."
                    : "Single-button Cast All: OFF (one press casts 1 buff; use /bb castall for sequence).";
            }

            case "delay":
            {
                if (!SettingsInput.TryDoubleRange(arg, 0.0, 4.0, out double delaySec))
                    return "Usage: /bb delay <0.0-4.0>";
                double rounded = Math.Round(delaySec, 2);
                UpdateSettings(s => s.CastAnimationDelaySeconds = rounded);
                return string.Create(CultureInfo.InvariantCulture, $"Cast animation delay set to {rounded:0.00}s.");
            }

            case "retry":
            {
                if (!SettingsInput.TryDoubleRange(arg, 0.25, 2.0, out double retrySec))
                    return "Usage: /bb retry <0.25-2.0>";
                double rounded = Math.Round(retrySec, 2);
                UpdateSettings(s => s.CastRetryIntervalSeconds = rounded);
                return string.Create(CultureInfo.InvariantCulture, $"Cast retry interval set to {rounded:0.00}s.");
            }

            case "gcd":
            {
                if (!SettingsInput.TryDoubleRange(arg, 0.0, 3.0, out double gcdSec))
                    return "Usage: /bb gcd <0.0-3.0>";
                double rounded = Math.Round(gcdSec, 2);
                UpdateSettings(s => s.GlobalCooldownFloorSeconds = rounded);
                return string.Create(CultureInfo.InvariantCulture, $"Global cooldown floor set to {rounded:0.00}s.");
            }

            case "extend":
            {
                if (idx + 2 >= parts.Length)
                    return "Usage: /bb extend <buff|index> <on|off|std>";

                string modeToken = parts[^1];
                if (!BuffExtendModeExtensions.TryParse(modeToken, out var parsedMode))
                    return "Usage: /bb extend <buff|index> <on|off|std>";

                string targetToken = string.Join(' ', parts[(idx + 1)..^1]).Trim();
                string? matchedId = ResolveBuffIdByToken(targetToken);
                if (matchedId is null)
                    return $"Buff '{targetToken}' not found.";

                return SetBuffExtendMode(matchedId, parsedMode).Message;
            }

            case "core":
                return TryCastNext(BuffCategory.Essential, monotonicNowOverride).Message;

            case "opt":
            case "optional":
                return TryCastNext(BuffCategory.Optional, monotonicNowOverride).Message;

            case "prep":
            case "prefight":
                if (arg.Equals("off", StringComparison.OrdinalIgnoreCase) || arg.Equals("cancel", StringComparison.OrdinalIgnoreCase))
                {
                    lock (_stateLock) { _queueEngine.CancelPreFight(); }
                    PollOnce(monotonicNowOverride);
                    return "Pre-Fight disarmed.";
                }
                if (arg.Equals("cast", StringComparison.OrdinalIgnoreCase))
                {
                    double now = monotonicNowOverride ?? GetMonotonicNow();
                    lock (_stateLock)
                    {
                        if (!_queueEngine.IsPreFightArmed(now))
                            _queueEngine.ArmPreFight(now, _settings.PreFightWindowSeconds);
                    }
                    return TryCastNext(BuffCategory.PreFight, now).Message;
                }
                return ArmPreFight(monotonicNowOverride);

            case "snooze":
                if (arg.Equals("clear", StringComparison.OrdinalIgnoreCase))
                {
                    lock (_stateLock) { _cooldowns.ClearAllSnoozes(); }
                    PollOnce(monotonicNowOverride);
                    return "Cleared all buff snoozes.";
                }
                return SnoozePrimary(monotonicNowOverride);

            case "town":
                {
                    bool nextTown = false;
                    UpdateSettings(s =>
                    {
                        s.SuppressInTown = arg.Equals("on", StringComparison.OrdinalIgnoreCase)
                            ? true
                            : arg.Equals("off", StringComparison.OrdinalIgnoreCase)
                                ? false
                                : !s.SuppressInTown;
                        nextTown = s.SuppressInTown;
                    });
                    return $"Suppress in town: {(nextTown ? "ON" : "OFF")}.";
                }

            case "hud":
                {
                    string hudArg = arg.ToLowerInvariant();
                    if (hudArg is "pill" or "compact")
                    {
                        UpdateSettings(s =>
                        {
                            s.HudEnabled = true;
                            s.HudStyle = HudDisplayStyle.CompactPill;
                        });
                        return "Micro-HUD set to CompactPill.";
                    }
                    if (hudArg is "strip" or "chips" or "chipstrip")
                    {
                        UpdateSettings(s =>
                        {
                            s.HudEnabled = true;
                            s.HudStyle = HudDisplayStyle.ChipStrip;
                        });
                        return "Micro-HUD set to ChipStrip.";
                    }
                    if (hudArg is "radial" or "ring" or "radialring")
                    {
                        UpdateSettings(s =>
                        {
                            s.HudEnabled = true;
                            s.HudStyle = HudDisplayStyle.RadialRing;
                        });
                        return "Micro-HUD set to RadialRing.";
                    }
                    if (hudArg is "autohide" or "auto-hide")
                    {
                        string toggleArg = arg2.ToLowerInvariant();
                        bool nextAutoHide = false;
                        UpdateSettings(s =>
                        {
                            s.AutoHideWhenAllActive = toggleArg == "on"
                                ? true
                                : toggleArg == "off"
                                    ? false
                                    : !s.AutoHideWhenAllActive;
                            nextAutoHide = s.AutoHideWhenAllActive;
                        });
                        return $"Micro-HUD auto-hide when all active: {(nextAutoHide ? "ON" : "OFF")}.";
                    }
                    if (hudArg == "reset")
                    {
                        UpdateSettings(s =>
                        {
                            s.HudX = Settings.DefaultHudX;
                            s.HudY = Settings.DefaultHudY;
                        });
                        return "Micro-HUD position reset.";
                    }

                    bool nextHud = false;
                    UpdateSettings(s =>
                    {
                        s.HudEnabled = hudArg == "on"
                            ? true
                            : hudArg == "off"
                                ? false
                                : !s.HudEnabled;
                        nextHud = s.HudEnabled;
                    });
                    return $"Micro-HUD: {(nextHud ? "ON" : "OFF")}.";
                }

            case "theme":
                {
                    if (string.IsNullOrWhiteSpace(arg))
                    {
                        var cur = GetSettingsSnapshot().Theme;
                        var next = (UiTheme)(((int)cur + 1) % UiThemePalette.All.Length);
                        UpdateSettings(s => s.Theme = next);
                        return $"Theme set to {UiThemePalette.For(next).DisplayName}.";
                    }
                    if (UiThemePalette.TryParse(arg, out var parsedTheme))
                    {
                        UpdateSettings(s => s.Theme = parsedTheme);
                        return $"Theme set to {UiThemePalette.For(parsedTheme).DisplayName}.";
                    }
                    return "Unknown theme. Valid themes: eberron, cannith, feywild.";
                }

            case "help":
            default:
                return FormatHelpText();
        }
    }

    public void FlushPendingSave()
    {
        Settings? toSave = null;
        string? charKey = null;

        lock (_stateLock)
        {
            if (!_savePending)
                return;
            _savePending = false;
            toSave = _settings.Copy();
            charKey = _characterKey;
        }

        if (toSave is null)
            return;

        lock (_diskLock)
        {
            try
            {
                if (!string.IsNullOrEmpty(charKey))
                    _store.SaveForCharacter(charKey, toSave);
                else
                    _store.Save(toSave);
            }
            catch (Exception ex)
            {
                LogError("save-settings", $"Failed saving settings: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        try { _pollTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch (ObjectDisposedException) { }
        try { _saveTimer.Change(Timeout.Infinite, Timeout.Infinite); } catch (ObjectDisposedException) { }

        FlushPendingSave();

        try { _pollTimer.Dispose(); } catch (Exception ex) { LogWarning("dispose-poll", ex.Message); }
        try { _saveTimer.Dispose(); } catch (Exception ex) { LogWarning("dispose-save", ex.Message); }
    }

    private void SubscribeSdkEvents()
    {
        IDdoEventProvider? events = null;
        try
        {
            events = _data.EventProvider;
        }
        catch (Exception ex)
        {
            LogError("event-provider", $"Failed accessing EventProvider: {ex.Message}");
            return;
        }

        if (events is null)
            return;

        TryRegister(events.OnEffectExpress, OnEffectExpressAsync, "OnEffectExpress");
        TryRegister(events.OnEffectSuppress, OnEffectSuppressAsync, "OnEffectSuppress");
        TryRegister(events.OnEffectUpdateDuration, OnEffectUpdateDurationAsync, "OnEffectUpdateDuration");
        TryRegister(events.OnEffectAblativeUse, OnEffectAblativeUseAsync, "OnEffectAblativeUse");
        TryRegister(events.OnEffectDialog, OnEffectDialogAsync, "OnEffectDialog");
        TryRegister(events.OnHotbarUsage, OnHotbarUsageAsync, "OnHotbarUsage");
        TryRegister(events.OnRunScript, OnRunScriptAsync, "OnRunScript");
        TryRegister(events.OnUserInput, OnUserInputAsync, "OnUserInput");
        TryRegister(events.OnProgressStart, OnProgressStartAsync, "OnProgressStart");
        TryRegister(events.OnProgressStop, OnProgressStopAsync, "OnProgressStop");
        TryRegister(events.OnLogin, OnLoginAsync, "OnLogin");
        TryRegister(events.OnLogout, OnLogoutAsync, "OnLogout");
        TryRegister(events.OnLevelup, OnLevelupAsync, "OnLevelup");
        TryRegister(events.OnAllEnhancementsUpdated, OnAllEnhancementsUpdatedAsync, "OnAllEnhancementsUpdated");
        TryRegister(events.OnEnhancementTreeUpdated, OnEnhancementTreeUpdatedAsync, "OnEnhancementTreeUpdated");
        TryRegister(events.KeyDown, OnKeyDownAsync, "KeyDown");
        TryRegister(events.KeyUp, OnKeyUpAsync, "KeyUp");
    }

    private void TryRegister<T1, T2>(IEventRegistrar<T1, T2>? registrar, Func<T1, T2, Task> handler, string name)
    {
        if (registrar is null)
            return;
        try
        {
            registrar.AddHandler(handler);
        }
        catch (Exception ex)
        {
            LogWarning($"reg-{name}", $"Could not subscribe to {name}: {ex.Message}");
        }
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

    private Task OnProgressStartAsync(string? _)
    {
        if (_disposed)
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        bool confirmed = false;
        lock (_stateLock)
        {
            _progressBarActive = true;
            _progressBarDeadline = now + BuffCooldownTracker.ProgressBarSafetyCapSeconds;
            _cooldowns.SetProgressBarActive(true, now);
            if (_queueEngine.IsCastSequenceActive
                && _queueEngine.ActiveSequenceBuffId is not null
                && now >= _queueEngine.ActiveSequenceLastAttemptAt)
            {
                confirmed = _queueEngine.ConfirmActiveSequenceAttempt(now, _settings, _cooldowns, _settings.Buffs, _lastActionMeta);
            }
        }

        if (confirmed)
            PollOnceCore(now, allowSequenceStep: false);

        return Task.CompletedTask;
    }

    private Task OnProgressStopAsync(string? _)
    {
        if (_disposed)
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        lock (_stateLock)
        {
            _progressBarActive = false;
            _progressBarDeadline = double.NegativeInfinity;
            _cooldowns.SetProgressBarActive(false, now);
        }

        return Task.CompletedTask;
    }

    private Task OnHotbarUsageAsync(IHotbarSlot? slot)
    {
        if (_disposed || slot is null)
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        bool confirmed = false;
        bool hardStopped = false;
        lock (_stateLock)
        {
            if (_disposed)
                return Task.CompletedTask;

            bool matchesSlot = _expectedDispatchHotbar > 0
                && ((slot.Bar == (uint)_expectedDispatchHotbar && slot.Slot == (uint)_expectedDispatchSlot)
                    || ((slot.Bar + 1) == (uint)_expectedDispatchHotbar && (slot.Slot + 1) == (uint)_expectedDispatchSlot));
            bool matchesDid = _expectedDispatchActionDid > 0 && slot.ReferenceDid == _expectedDispatchActionDid;
            bool matchesExpected = now <= _expectedDispatchUntil
                && !string.IsNullOrWhiteSpace(_expectedDispatchBuffId)
                && (matchesSlot || matchesDid);

            if (matchesExpected)
            {
                string expectedId = _expectedDispatchBuffId!;
                if (_queueEngine.IsCastSequenceActive && _cooldowns.IsServerCastAndGcdClear(now))
                {
                    int idx = FindBuffIndexLocked(expectedId);
                    BuffDefinition? def = idx >= 0 ? _settings.Buffs[idx].Normalize() : null;
                    ResolvedBuffActionMeta? meta = null;
                    _lastActionMeta?.TryGetValue(expectedId, out meta);
                    confirmed = _queueEngine.ConfirmSequenceAttemptClicked(expectedId, now, _settings, _cooldowns, def, meta);
                }
            }
            else if (_queueEngine.IsCastSequenceActive && _settings.StopCastAllOnUserAction)
            {
                hardStopped = HardStopOnUserActionLocked();
            }
        }

        if (hardStopped)
        {
            PollOnceCore(now, allowSequenceStep: false);
            RaiseStatus("Cast sequence stopped (user action)");
        }
        else if (confirmed)
        {
            PollOnceCore(now, allowSequenceStep: false);
        }

        return Task.CompletedTask;
    }

    private Task OnRunScriptAsync(ScriptEventArgs? args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        ulong selfId = _lastCharacterId ?? 0ul;
        if (selfId == 0)
        {
            try { selfId = _data.GetCurrentCharacterId() ?? 0ul; } catch { }
        }
        if (selfId == 0 || args.ScriptSourceIid != selfId)
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        bool confirmed = false;
        lock (_stateLock)
        {
            if (!_disposed
                && _queueEngine.IsCastSequenceActive
                && _queueEngine.ActiveSequenceBuffId is not null
                && now >= _queueEngine.ActiveSequenceLastAttemptAt)
            {
                confirmed = _queueEngine.ConfirmActiveSequenceAttempt(now, _settings, _cooldowns, _settings.Buffs, _lastActionMeta);
            }
        }

        if (confirmed)
            PollOnceCore(now, allowSequenceStep: false);

        return Task.CompletedTask;
    }

    private Task OnUserInputAsync(uint inputAction, ulong timestamp)
    {
        if (_disposed)
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        bool stopped = false;
        lock (_stateLock)
        {
            if (_disposed || now <= _ignoreUserInputUntil)
                return Task.CompletedTask;

            stopped = HardStopOnUserActionLocked();
        }

        if (stopped)
        {
            PollOnceCore(now, allowSequenceStep: false);
            RaiseStatus("Cast sequence stopped (user action)");
        }

        return Task.CompletedTask;
    }

    private void TryRegister<T>(IEventRegistrar<T>? registrar, Func<T, Task> handler, string name)
    {
        if (registrar is null)
            return;
        try
        {
            registrar.AddHandler(handler);
        }
        catch (Exception ex)
        {
            LogWarning($"reg-{name}", $"Could not subscribe to {name}: {ex.Message}");
        }
    }

    private void TryRegister(IEventRegistrar? registrar, Func<Task> handler, string name)
    {
        if (registrar is null)
            return;
        try
        {
            registrar.AddHandler(handler);
        }
        catch (Exception ex)
        {
            LogWarning($"reg-{name}", $"Could not subscribe to {name}: {ex.Message}");
        }
    }

    private Task OnEffectExpressAsync(IEffectExpress? effect)
    {
        if (_disposed || effect is null)
            return Task.CompletedTask;

        try
        {
            double now = GetMonotonicNow();
            int effectId = effect.EffectId ?? effect.EffectDid;
            int effectDid = effect.EffectDid;

            ActiveBuffObservation obs = BuildObservationFromExpress(effectId, effectDid, effect, now, out bool isInstantaneous);

            lock (_stateLock)
            {
                if (_disposed)
                    return Task.CompletedTask;

                if (isInstantaneous)
                    _liveEffectsById.Remove(effectId);
                else
                    _liveEffectsById[effectId] = new LiveEffectState(obs, obs.RemainingSeconds, now);
                if (_lastCharacterId is > 0 and < ulong.MaxValue)
                    _effectsSeedFinalized = true;
            }

            PollOnceCore(now, allowSequenceStep: false);
        }
        catch (Exception ex)
        {
            LogWarning("evt-effect-express", $"OnEffectExpress failed: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    private Task OnEffectSuppressAsync(int effectId)
    {
        if (_disposed)
            return Task.CompletedTask;

        bool removed;
        lock (_stateLock)
        {
            _effectDurationHints.Remove(effectId);
            _effectDialogByEffectId.Remove(effectId);
            removed = _liveEffectsById.Remove(effectId);
        }

        if (removed)
            PollOnceCore(GetMonotonicNow(), allowSequenceStep: false);

        return Task.CompletedTask;
    }

    private Task OnEffectUpdateDurationAsync(IEffectUpdateDuration? update)
    {
        if (_disposed || update is null)
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        bool updated = false;
        lock (_stateLock)
        {
            double rem = Math.Max(0.0, update.RemainingSeconds);
            double orig = float.IsFinite(update.OriginalDuration) && update.OriginalDuration > 0f
                ? update.OriginalDuration
                : rem;
            if (_effectDurationHints.Count >= MaxEffectDialogCacheEntries)
                _effectDurationHints.Clear();
            _effectDurationHints[update.EffectId] = new EffectDurationHint(rem, orig, update.IsPaused, now);

            if (_liveEffectsById.TryGetValue(update.EffectId, out var existing))
            {
                double? nextOrig = float.IsFinite(update.OriginalDuration) && update.OriginalDuration > 0f
                    ? update.OriginalDuration
                    : existing.Observation.DurationSeconds;
                var updatedObs = existing.Observation with
                {
                    RemainingSeconds = rem,
                    DurationSeconds = nextOrig,
                    IsPermanent = false,
                    IsPaused = update.IsPaused
                };
                _liveEffectsById[update.EffectId] = new LiveEffectState(updatedObs, rem, now);
                updated = true;
            }
        }

        if (updated)
            PollOnceCore(now, allowSequenceStep: false);

        return Task.CompletedTask;
    }

    private Task OnEffectAblativeUseAsync(IEffectAblativeUse? args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        bool updated = false;
        lock (_stateLock)
        {
            if (_liveEffectsById.TryGetValue(args.EffectId, out var existing))
            {
                int nextAblative = Math.Max(0, existing.Observation.AblativeReduction - Math.Max(0, args.DamageAmount));
                _liveEffectsById[args.EffectId] = existing with
                {
                    Observation = existing.Observation with { AblativeReduction = nextAblative }
                };
                updated = true;
            }
        }

        if (updated)
            PollOnceCore(GetMonotonicNow(), allowSequenceStep: false);

        return Task.CompletedTask;
    }

    private Task OnEffectDialogAsync(IEffectDialog? args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        try
        {
            uint spellDid = args.EffectSpellDid > 0 ? unchecked((uint)args.EffectSpellDid) : 0u;
            uint sourceDid = args.EffectSource > 0 ? unchecked((uint)(args.EffectSource & 0xFFFFFFFFUL)) : 0u;
            var info = new EffectDialogInfo(spellDid, sourceDid);

            CachedWeenieInfo? weenie = args.EffectDid > 0 ? GetWeenieInfoCached(unchecked((uint)args.EffectDid)) : null;
            bool dialogGuild = IsGuildOrShipBuff(args.Properties, weenie?.Name ?? "", weenie);
            bool dialogHarmful = ExtractIsHarmful(args.Properties, weenie);

            bool enriched = false;
            lock (_stateLock)
            {
                if (_effectDialogByEffectId.Count >= MaxEffectDialogCacheEntries)
                    _effectDialogByEffectId.Clear();
                if (_effectDialogByDid.Count >= MaxEffectDialogCacheEntries)
                    _effectDialogByDid.Clear();

                if (args.EffectId != 0)
                    _effectDialogByEffectId[args.EffectId] = info;
                if (args.EffectDid > 0)
                    _effectDialogByDid[args.EffectDid] = info;

                if (_liveEffectsById.TryGetValue(args.EffectId, out var existing))
                {
                    _liveEffectsById[args.EffectId] = existing with
                    {
                        Observation = existing.Observation with
                        {
                            SpellDid = spellDid > 0 ? spellDid : existing.Observation.SpellDid,
                            SourceDid = sourceDid > 0 ? sourceDid : existing.Observation.SourceDid,
                            IsGuildBuff = existing.Observation.IsGuildBuff || dialogGuild,
                            IsHarmful = existing.Observation.IsHarmful || dialogHarmful
                        }
                    };
                    enriched = true;
                }
            }

            if (enriched)
                PollOnceCore(GetMonotonicNow(), allowSequenceStep: false);
        }
        catch (Exception ex)
        {
            LogWarning("evt-effect-dialog", $"OnEffectDialog failed: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    private void ResetEffectsSeedStateLocked()
    {
        _effectsSeededForCharId = null;
        _effectsSeedAttempts = 0;
        _lastEffectsSeedAttemptMono = double.NegativeInfinity;
        _effectsSeedFinalized = false;
    }

    private Task OnLoginAsync(ulong characterId)
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_stateLock)
        {
            ResetEffectsSeedStateLocked();
            _liveEffectsById.Clear();
            _effectDialogByEffectId.Clear();
            _effectDialogByDid.Clear();
            _effectDurationHints.Clear();
            _lastHotbarRefreshMono = double.NegativeInfinity;
            _buildExtendDirty = true;
        }

        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnLevelupAsync(ILevelupData? _)
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_stateLock)
        {
            _buildExtendDirty = true;
        }

        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnAllEnhancementsUpdatedAsync()
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_stateLock)
        {
            _buildExtendDirty = true;
        }

        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnEnhancementTreeUpdatedAsync(uint _)
    {
        if (_disposed)
            return Task.CompletedTask;

        lock (_stateLock)
        {
            _buildExtendDirty = true;
        }

        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnLogoutAsync()
    {
        if (_disposed)
            return Task.CompletedTask;

        FlushPendingSave();

        Settings sharedSettings;
        lock (_diskLock)
        {
            sharedSettings = _store.Load();
        }

        lock (_stateLock)
        {
            _characterKey = null;
            _activeProfileCharacterId = null;
            _lastCharacterId = null;
            ResetEffectsSeedStateLocked();
            _lastServerName = "";
            _lastCharacterName = "";
            _characterHasExtend = false;
            _buildHasExtend = false;
            _buildExtendDirty = true;
            _settings = sharedSettings;
            _progressBarActive = false;
            _progressBarDeadline = double.NegativeInfinity;
            ClearExpectedDispatchLocked();
            _ignoreUserInputUntil = double.NegativeInfinity;
            _lastSyntheticSendKeyUntil = double.NegativeInfinity;
            _queueEngine.Reset();
            SyncPollCadenceLocked();
            _cooldowns.Reset();
            _hotkeyMatcher.Reset();
            _liveEffectsById.Clear();
            _effectDialogByEffectId.Clear();
            _effectDialogByDid.Clear();
            _effectDurationHints.Clear();
            _pendingLearns.Clear();
            _cachedHotbar = Array.Empty<IHotbarSlot>();
            _lastHotbarRefreshMono = double.NegativeInfinity;
            _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
            _lastActionMeta = null;
        }

        SettingsChanged?.Invoke(sharedSettings.Copy());
        PollOnce();
        return Task.CompletedTask;
    }

    private Task OnKeyDownAsync(HotKeyEventArgs? args)
    {
        if (_disposed || args is null || args.Win || args.KeyUp)
            return Task.CompletedTask;

        int vk = args.Key;
        if (vk <= 0 || vk > 0xFE || HotkeyMatcher.IsModifierKey(vk))
            return Task.CompletedTask;

        double now = GetMonotonicNow();
        bool firstPress;
        bool sequenceActive;
        bool isSyntheticSendKey;
        Settings snapshotSettings;

        lock (_stateLock)
        {
            firstPress = _hotkeyMatcher.UpdateSdkKeyState(vk, isDown: true);
            if (!firstPress)
                return Task.CompletedTask;
            sequenceActive = _queueEngine.IsCastSequenceActive;
            isSyntheticSendKey = vk == _lastSyntheticSendKeyVk && now <= _lastSyntheticSendKeyUntil;
            snapshotSettings = _settings.Copy();
        }

        if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.TogglePluginHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            bool nextEnabled = false;
            UpdateSettings(s =>
            {
                s.PluginEnabled = !s.PluginEnabled;
                nextEnabled = s.PluginEnabled;
            });
            RaiseStatus(nextEnabled ? "Buff Bot enabled." : "Buff Bot paused.");
            return Task.CompletedTask;
        }

        if (sequenceActive && vk == VkEscape && !args.Control && !args.Shift && !args.Alt)
        {
            CancelCastAll("Cast sequence stopped (user action)");
            return Task.CompletedTask;
        }

        if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CancelCastAllHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            CancelCastAll("Cast sequence stopped (user action)");
            return Task.CompletedTask;
        }

        if (!snapshotSettings.PluginEnabled)
            return Task.CompletedTask;

        if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastAllHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            StartOrToggleCastAll(null);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastAllEssentialHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            StartOrToggleCastAll(BuffCategory.Essential);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastAllOptionalHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            StartOrToggleCastAll(BuffCategory.Optional);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastAllPreFightHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            StartOrToggleCastAll(BuffCategory.PreFight);
        }
        else if (snapshotSettings.SingleButtonCastAll
            && _hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextUnifiedHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            StartOrToggleCastAll(null, respectUnifiedScopeSettings: true);
        }
        else if (snapshotSettings.SingleButtonCastAll
            && _hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextEssentialHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            StartOrToggleCastAll(BuffCategory.Essential);
        }
        else if (snapshotSettings.SingleButtonCastAll
            && _hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextOptionalHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            StartOrToggleCastAll(BuffCategory.Optional);
        }
        else if (snapshotSettings.SingleButtonCastAll
            && _hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextPreFightHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            StartOrToggleCastAll(BuffCategory.PreFight);
        }
        else if (sequenceActive && snapshotSettings.StopCastAllOnUserAction && !isSyntheticSendKey)
        {
            CancelCastAll("Cast sequence stopped (user action)");
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextUnifiedHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            TryCastNext(null);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextEssentialHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            TryCastNext(BuffCategory.Essential);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextOptionalHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            TryCastNext(BuffCategory.Optional);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.CastNextPreFightHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            double prepNow = GetMonotonicNow();
            lock (_stateLock)
            {
                if (!_queueEngine.IsPreFightArmed(prepNow))
                    _queueEngine.ArmPreFight(prepNow, _settings.PreFightWindowSeconds);
            }
            TryCastNext(BuffCategory.PreFight);
        }
        else if (_hotkeyMatcher.ShouldTrigger(snapshotSettings.SnoozeCurrentHotkey, vk, args.Control, args.Shift, args.Alt, now))
        {
            SnoozePrimary();
        }

        return Task.CompletedTask;
    }

    private Task OnKeyUpAsync(HotKeyEventArgs? args)
    {
        if (_disposed || args is null)
            return Task.CompletedTask;

        int vk = args.Key;
        if (vk > 0 && vk <= 0xFE)
        {
            lock (_stateLock)
            {
                _hotkeyMatcher.ReleaseSdkKey(vk);
            }
        }

        return Task.CompletedTask;
    }

    private void OnPollTimerElapsed(object? state)
    {
        if (_disposed)
            return;
        if (Interlocked.CompareExchange(ref _pollInProgress, 1, 0) != 0)
            return;

        try
        {
            PollOnce();
        }
        finally
        {
            Interlocked.Exchange(ref _pollInProgress, 0);
        }
    }

    private void OnSaveTimerElapsed(object? state)
    {
        if (!_disposed)
            FlushPendingSave();
    }

    private void ScheduleDebouncedSave()
    {
        if (_disposed)
            return;
        try
        {
            _saveTimer.Change(SaveDebounceMs, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void CheckCharacterIdentity()
    {
        ulong? charId = null;
        string server = "";
        string charName = "";

        try { charId = _data.GetCurrentCharacterId(); }
        catch (Exception ex) { LogWarning("char-id", $"GetCurrentCharacterId failed: {ex.Message}"); }

        try { server = _data.GetServerName() ?? ""; }
        catch (Exception ex) { LogWarning("server-name", $"GetServerName failed: {ex.Message}"); }

        try { charName = _data.GetCurrentCharacterName() ?? ""; }
        catch (Exception ex) { LogWarning("char-name", $"GetCurrentCharacterName failed: {ex.Message}"); }

        bool hasValidCharId = charId is > 0 and < ulong.MaxValue;
        string? nextKey = hasValidCharId ? SettingsStore.BuildCharacterKey(server, charName) : null;

        ulong? prevCharId;
        string? activeCharKey;
        ulong? activeProfileCharId;
        lock (_stateLock)
        {
            prevCharId = _lastCharacterId;
            activeCharKey = _characterKey;
            activeProfileCharId = _activeProfileCharacterId;
        }

        bool characterChanged = hasValidCharId
            && prevCharId.HasValue
            && prevCharId.Value != charId!.Value;

        bool shouldFallbackToShared =
            (activeCharKey is not null || activeProfileCharId.HasValue)
            && (!hasValidCharId || (characterChanged && nextKey is null));

        bool shouldLoadCharProfile =
            hasValidCharId
            && nextKey is not null
            && (!string.Equals(nextKey, activeCharKey, StringComparison.OrdinalIgnoreCase)
                || (activeProfileCharId.HasValue && activeProfileCharId.Value != charId!.Value));

        if (shouldFallbackToShared)
        {
            // Flush previous character profile before reverting to shared settings.
            FlushPendingSave();

            Settings shared;
            lock (_diskLock)
            {
                shared = _store.Load();
            }

            lock (_stateLock)
            {
                _characterKey = null;
                _activeProfileCharacterId = null;
                _lastCharacterId = hasValidCharId ? charId : null;
                ResetEffectsSeedStateLocked();
                _lastServerName = server;
                _lastCharacterName = charName;
                _characterHasExtend = false;
                _buildHasExtend = false;
                _buildExtendDirty = true;
                _settings = shared;
                _progressBarActive = false;
                _progressBarDeadline = double.NegativeInfinity;
                ClearExpectedDispatchLocked();
                _queueEngine.Reset();
                _cooldowns.Reset();
                _liveEffectsById.Clear();
                _effectDialogByEffectId.Clear();
                _effectDialogByDid.Clear();
                _effectDurationHints.Clear();
                _pendingLearns.Clear();
                _cachedHotbar = Array.Empty<IHotbarSlot>();
                _lastHotbarRefreshMono = double.NegativeInfinity;
                _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
                _lastActionMeta = null;
            }

            SettingsChanged?.Invoke(shared.Copy());
            return;
        }

        if (shouldLoadCharProfile && nextKey is not null)
        {
            // Flush previous character profile before loading the new one.
            FlushPendingSave();

            Settings loaded;
            lock (_diskLock)
            {
                loaded = _store.LoadForCharacter(nextKey);
            }

            lock (_stateLock)
            {
                _characterKey = nextKey;
                _activeProfileCharacterId = charId;
                _lastCharacterId = charId;
                ResetEffectsSeedStateLocked();
                _lastServerName = server;
                _lastCharacterName = charName;
                _characterHasExtend = false;
                _buildHasExtend = false;
                _buildExtendDirty = true;
                _settings = loaded;
                _progressBarActive = false;
                _progressBarDeadline = double.NegativeInfinity;
                ClearExpectedDispatchLocked();
                _queueEngine.Reset();
                _cooldowns.Reset();
                _liveEffectsById.Clear();
                _effectDialogByEffectId.Clear();
                _effectDialogByDid.Clear();
                _effectDurationHints.Clear();
                _pendingLearns.Clear();
                _cachedHotbar = Array.Empty<IHotbarSlot>();
                _lastHotbarRefreshMono = double.NegativeInfinity;
                _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
                _lastActionMeta = null;
            }

            SettingsChanged?.Invoke(loaded.Copy());
            return;
        }

        lock (_stateLock)
        {
            _lastCharacterId = hasValidCharId ? charId : null;
            _lastServerName = server;
            _lastCharacterName = charName;
            if (characterChanged)
            {
                ResetEffectsSeedStateLocked();
                _characterHasExtend = false;
                _buildHasExtend = false;
                _buildExtendDirty = true;
                _progressBarActive = false;
                _progressBarDeadline = double.NegativeInfinity;
                ClearExpectedDispatchLocked();
                _queueEngine.Reset();
                _cooldowns.Reset();
                _liveEffectsById.Clear();
                _effectDialogByEffectId.Clear();
                _effectDialogByDid.Clear();
                _effectDurationHints.Clear();
                _pendingLearns.Clear();
                _cachedHotbar = Array.Empty<IHotbarSlot>();
                _lastHotbarRefreshMono = double.NegativeInfinity;
                _lastActiveEffects = Array.Empty<ActiveBuffObservation>();
                _lastActionMeta = null;
            }
        }
    }

    private bool SafeReadInTown()
    {
        try
        {
            return _data.InTown() == true;
        }
        catch (Exception ex)
        {
            LogWarning("in-town", $"InTown failed: {ex.Message}");
            return false;
        }
    }

    private IEntity? SafeGetCurrentCharacter()
    {
        try
        {
            return _data.GetCurrentCharacter();
        }
        catch (Exception ex)
        {
            LogWarning("current-char", $"GetCurrentCharacter failed: {ex.Message}");
            return null;
        }
    }

    private bool EvaluateIsDead(IEntity? character)
    {
        if (character is null)
            return false;

        try
        {
            if (character.LifeState is LifeState ls && ls is LifeState.Dead or LifeState.Incapacitated)
                return true;

            if (character.HitPoints_Current is int hp && hp <= 0)
                return true;

            IProperty? lifeProp = character.GetProperty(PropLifeState)
                ?? character.PropertyCollection?.GetProperty(PropLifeState)
                ?? character.InstanceProperties?.GetProperty(PropLifeState);
            if (lifeProp is not null)
            {
                uint rawLife = lifeProp.RawUInt32;
                if (rawLife == (uint)LifeState.Dead || rawLife == (uint)LifeState.Incapacitated)
                    return true;
            }

            IProperty? soulProp = character.GetProperty(PropSoulStone)
                ?? character.PropertyCollection?.GetProperty(PropSoulStone)
                ?? character.InstanceProperties?.GetProperty(PropSoulStone);
            if (soulProp is not null && TryReadPositiveUInt(soulProp))
                return true;
        }
        catch (Exception ex)
        {
            LogWarning("is-dead", $"Death check failed: {ex.Message}");
        }

        return false;
    }

    private static bool TryReadPositiveUInt(IProperty prop)
    {
        if (prop.RawUInt32 > 0)
            return true;
        if (prop is IUInt32Property u32 && u32.UInt32Value is > 0)
            return true;
        if (prop is IInt32Property i32 && i32.Int32Value is > 0)
            return true;
        if (prop is IUInt64Property u64 && u64.UInt64Value is > 0)
            return true;
        if (prop.Value is bool b && b)
            return true;
        return false;
    }

    private double SafeGetServerTimestamp()
    {
        try
        {
            double ts = _data.GetServerTimestamp();
            return double.IsFinite(ts) && ts > 0.0 ? ts : 0.0;
        }
        catch (Exception ex)
        {
            LogWarning("server-ts", $"GetServerTimestamp failed: {ex.Message}");
            return 0.0;
        }
    }

    private static Dictionary<uint, ServerTimerObservation>? ReadServerCooldownObservations(
        IEntity? character,
        Dictionary<string, ResolvedBuffActionMeta>? actionMeta,
        double serverTs)
    {
        if (actionMeta is null || actionMeta.Count == 0)
            return null;

        Dictionary<uint, ServerTimerObservation>? result = null;
        foreach (var meta in actionMeta.Values)
        {
            if (meta?.CooldownTimerPropIds is not { Length: > 0 } timerIds)
                continue;

            for (int i = 0; i < timerIds.Length; i++)
            {
                uint tid = timerIds[i];
                if (tid == 0)
                    continue;
                result ??= new Dictionary<uint, ServerTimerObservation>();
                if (result.ContainsKey(tid))
                    continue;

                if (character is null)
                    result[tid] = ServerTimerObservation.ReadFailed("Character entity unavailable");
                else if (serverTs <= 0.0)
                    result[tid] = ServerTimerObservation.ReadFailed("Server clock unavailable");
                else
                    result[tid] = ReadEntityServerTimerObservation(character, tid);
            }
        }

        return result;
    }

    private static ServerTimerObservation ReadEntityServerTimerObservation(IEntity character, uint propId)
    {
        try
        {
            IProperty? prop = character.GetProperty(propId)
                ?? character.PropertyCollection?.GetProperty(propId)
                ?? character.InstanceProperties?.GetProperty(propId);
            if (prop is null)
            {
                double? instD = character.InstanceProperties?.GetDoublePropertyValue(propId)
                    ?? character.PropertyCollection?.GetDoublePropertyValue(propId);
                if (instD.HasValue)
                    return double.IsFinite(instD.Value)
                        ? ServerTimerObservation.Present(instD.Value)
                        : ServerTimerObservation.ReadFailed("Non-finite double timer value");

                float? instF = character.InstanceProperties?.GetFloatPropertyValue(propId)
                    ?? character.PropertyCollection?.GetFloatPropertyValue(propId);
                if (instF.HasValue)
                    return float.IsFinite(instF.Value)
                        ? ServerTimerObservation.Present(instF.Value)
                        : ServerTimerObservation.ReadFailed("Non-finite float timer value");

                int? instI = character.InstanceProperties?.GetInt32PropertyValue(propId)
                    ?? character.PropertyCollection?.GetInt32PropertyValue(propId);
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

    private static double? TryReadEntityNumericProperty(IEntity character, uint propId)
    {
        var obs = ReadEntityServerTimerObservation(character, propId);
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
        if (prop is IUInt64Property u64 && u64.UInt64Value.HasValue)
        {
            value = u64.UInt64Value.Value;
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

    private static int? TryReadEntityInt32Property(IEntity character, uint propId)
    {
        try
        {
            IProperty? prop = character.GetProperty(propId)
                ?? character.PropertyCollection?.GetProperty(propId)
                ?? character.InstanceProperties?.GetProperty(propId);
            if (prop is IInt32Property i32 && i32.Int32Value.HasValue)
                return i32.Int32Value.Value;
            if (prop is IUInt32Property u32 && u32.UInt32Value.HasValue)
                return unchecked((int)u32.UInt32Value.Value);
            if (prop?.Value is int iv)
                return iv;
            if (prop?.Value is uint uv)
                return unchecked((int)uv);
            if (prop is not null && prop.RawUInt32 != 0)
                return unchecked((int)prop.RawUInt32);

            return character.InstanceProperties?.GetInt32PropertyValue(propId)
                ?? character.PropertyCollection?.GetInt32PropertyValue(propId);
        }
        catch
        {
            return null;
        }
    }

    private ActiveBuffObservation[]? ReadActiveEffectsFromSdk(double now)
    {
        IReadOnlyDictionary<int, IActiveEffect>? rawEffects;
        try
        {
            rawEffects = _data.GetActiveEffects();
        }
        catch (Exception ex)
        {
            LogWarning("active-effects", $"GetActiveEffects failed: {ex.Message}");
            return null;
        }

        if (rawEffects is null)
            return null;

        if (rawEffects.Count == 0)
            return Array.Empty<ActiveBuffObservation>();

        DateTime utcNow = DateTime.UtcNow;
        var list = new List<ActiveBuffObservation>(rawEffects.Count);

        foreach (var kv in rawEffects)
        {
            IActiveEffect? eff = kv.Value;
            if (eff is null)
                continue;

            int effectId = eff.EffectId != 0 ? eff.EffectId : kv.Key;
            int effectDid = eff.EffectDid;

            CachedWeenieInfo? weenieInfo = effectDid > 0 ? GetWeenieInfoCached((uint)effectDid) : null;
            if (ExtractIsInstantaneous(eff.Properties, weenieInfo))
                continue;

            string name = ExtractEffectName(effectId, effectDid, eff.Properties, weenieInfo);
            bool isHarmful = ExtractIsHarmful(eff.Properties, weenieInfo);
            uint spellDid = ExtractUIntProp(eff.Properties, PropEffectSpellDid) ?? weenieInfo?.SpellDid ?? 0u;
            uint sourceDid = ExtractUIntProp(eff.Properties, PropEffectSource) ?? weenieInfo?.SourceDid ?? 0u;
            ApplyDialogInfoLocked(effectId, effectDid, ref spellDid, ref sourceDid);
            bool isGuild = IsGuildOrShipBuff(eff.Properties, name, weenieInfo);

            double? durationSec = null;
            double? remainingSec = null;
            bool isPaused = eff.IsPaused;
            bool isPermanent = false;

            if (eff.Duration is float rawDur && (!float.IsFinite(rawDur) || rawDur < 0f))
            {
                isPermanent = true;
            }
            else
            {
                durationSec = eff.Duration is float d && float.IsFinite(d) && d > 0f
                    ? (double)d
                    : weenieInfo?.DurationSeconds;
                remainingSec = ComputeSeedRemainingSeconds(effectId, eff, ref durationSec, ref isPaused, out isPermanent, now, utcNow);
                if (!isPermanent && !remainingSec.HasValue && (!durationSec.HasValue || durationSec.Value <= 0.0))
                {
                    isPermanent = true;
                    durationSec = null;
                    remainingSec = null;
                }
            }

            list.Add(new ActiveBuffObservation(
                effectId,
                effectDid,
                name,
                remainingSec,
                durationSec,
                isPermanent,
                isPaused,
                isHarmful,
                isGuild,
                Math.Max(0, eff.AblativeReduction),
                spellDid,
                sourceDid));
        }

        return list.ToArray();
    }

    private ActiveBuffObservation BuildObservationFromExpress(
        int effectId,
        int effectDid,
        IEffectExpress effect,
        double now,
        out bool isInstantaneous)
    {
        CachedWeenieInfo? weenieInfo = effectDid > 0 ? GetWeenieInfoCached((uint)effectDid) : null;
        string name = ExtractEffectName(effectId, effectDid, effect.Properties, weenieInfo);
        bool isHarmful = ExtractIsHarmful(effect.Properties, weenieInfo);
        isInstantaneous = ExtractIsInstantaneous(effect.Properties, weenieInfo);
        uint spellDid = ExtractUIntProp(effect.Properties, PropEffectSpellDid) ?? weenieInfo?.SpellDid ?? 0u;
        uint sourceDid = ExtractUIntProp(effect.Properties, PropEffectSource) ?? weenieInfo?.SourceDid ?? 0u;
        ApplyDialogInfoLocked(effectId, effectDid, ref spellDid, ref sourceDid);
        bool isGuild = IsGuildOrShipBuff(effect.Properties, name, weenieInfo);

        double? durationSec = null;
        double? remainingSec = null;
        bool isPermanent = false;
        bool isPaused = false;

        if (isInstantaneous)
        {
            durationSec = 0.0;
            remainingSec = 0.0;
        }
        else if (effect.Duration is float rawDur && (!float.IsFinite(rawDur) || rawDur < 0f))
        {
            isPermanent = true;
        }
        else if ((effect.Duration is float posDur && float.IsFinite(posDur) && posDur > 0f)
            || (weenieInfo?.DurationSeconds is double wDur && wDur > 0.0))
        {
            double dur = (effect.Duration is float pd && float.IsFinite(pd) && pd > 0f)
                ? (double)pd
                : weenieInfo!.DurationSeconds!.Value;
            durationSec = dur;

            // Only apply negative elapsed offsets (e.g. -45.0s on zone-in); NEVER subtract GetServerTimestamp()!
            double negElapsedOffset = effect.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && appTs < 0.0
                ? appTs
                : 0.0;
            remainingSec = Math.Max(0.0, dur + negElapsedOffset);

            EffectDurationHint? recentHint = null;
            lock (_stateLock)
            {
                if (_effectDurationHints.TryGetValue(effectId, out var hint))
                {
                    double hintAge = now - hint.UpdatedAtMono;
                    if (double.IsFinite(hintAge) && hintAge >= 0.0 && hintAge < 1.0)
                        recentHint = hint;
                }
            }

            if (recentHint is not null)
            {
                double hintAge = Math.Max(0.0, now - recentHint.UpdatedAtMono);
                isPaused = recentHint.IsPaused;
                remainingSec = Math.Max(0.0, recentHint.RemainingSeconds - (isPaused ? 0.0 : hintAge));
                if (recentHint.OriginalDuration > 0.0)
                    durationSec = recentHint.OriginalDuration;
            }
        }
        else
        {
            isPermanent = true;
        }

        return new ActiveBuffObservation(
            effectId,
            effectDid,
            name,
            remainingSec,
            durationSec,
            isPermanent,
            isPaused,
            isHarmful,
            isGuild,
            Math.Max(0, effect.AblativeReduction ?? 0),
            spellDid,
            sourceDid);
    }

    private void ApplyDialogInfoLocked(int effectId, int effectDid, ref uint spellDid, ref uint sourceDid)
    {
        if (spellDid != 0 && sourceDid != 0)
            return;

        lock (_stateLock)
        {
            if (_effectDialogByEffectId.TryGetValue(effectId, out var dlg)
                || (effectDid > 0 && _effectDialogByDid.TryGetValue(effectDid, out dlg)))
            {
                if (spellDid == 0) spellDid = dlg.SpellDid;
                if (sourceDid == 0) sourceDid = dlg.SourceDid;
            }
        }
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

    private double? ComputeSeedRemainingSeconds(
        int effectId,
        IActiveEffect eff,
        ref double? durationSec,
        ref bool isPaused,
        out bool isPermanent,
        double now,
        DateTime utcNow)
    {
        isPermanent = false;
        try
        {
            DateTime? exp = eff.CalculateExpiration();
            if (exp.HasValue)
            {
                if (exp.Value == DateTime.MaxValue)
                {
                    isPermanent = true;
                    durationSec = null;
                    return null;
                }
                if (exp.Value.Year > 2000)
                {
                    DateTime targetUtc = exp.Value.Kind == DateTimeKind.Local
                        ? exp.Value.ToUniversalTime()
                        : DateTime.SpecifyKind(exp.Value, DateTimeKind.Utc);
                    double delta = (targetUtc - utcNow).TotalSeconds;
                    if (double.IsFinite(delta))
                        return Math.Max(0.0, delta);
                }
            }
        }
        catch (Exception ex)
        {
            LogWarning("calc-exp", $"CalculateExpiration failed: {ex.Message}");
        }

        EffectDurationHint? hint = null;
        lock (_stateLock)
        {
            _effectDurationHints.TryGetValue(effectId, out hint);
        }
        if (hint is not null)
        {
            isPaused = isPaused || hint.IsPaused;
            double elapsed = isPaused ? 0.0 : Math.Max(0.0, now - hint.UpdatedAtMono);
            if (!durationSec.HasValue && hint.OriginalDuration > 0.0)
                durationSec = hint.OriginalDuration;
            return Math.Max(0.0, hint.RemainingSeconds - elapsed);
        }

        if (durationSec is double dur && dur > 0.0)
        {
            // Only apply negative elapsed offsets (e.g. -45.0s on zone-in); NEVER subtract GetServerTimestamp()!
            double negElapsedOffset = eff.ApplicationTimestamp is double appTs && double.IsFinite(appTs) && appTs < 0.0
                ? appTs
                : 0.0;
            return Math.Max(0.0, dur + negElapsedOffset);
        }

        return null;
    }

    private CachedWeenieInfo? GetWeenieInfoCached(uint weenieDid)
    {
        if (weenieDid == 0)
            return null;

        lock (_stateLock)
        {
            if (_weenieCache.TryGetValue(weenieDid, out var cached))
                return cached;
        }

        IPropertyCollection? props = null;
        try
        {
            props = _data.GetWeenieProperties(weenieDid);
        }
        catch (Exception ex)
        {
            LogWarning("weenie-props", $"GetWeenieProperties(0x{weenieDid:X8}) failed: {ex.Message}");
            return null;
        }

        if (props is null)
            return null;

        string name = ReadCollectionName(props, weenieDid);
        bool isHarmful = ReadBoolProperty(props, PropEffectIsHarmful);
        bool isGuildBuff = ReadBoolProperty(props, PropEffectIsGuildBuff);
        bool isInstantaneous = ReadBoolProperty(props, PropEffectIsInstantaneous);
        uint spellDid = props.GetUInt32PropertyValue(PropEffectSpellDid) ?? 0u;
        uint sourceDid = props.GetUInt32PropertyValue(PropEffectSource) ?? 0u;
        float? durF = props.GetFloatPropertyValue(PropEffectDuration);
        double? durSec = durF is float df && float.IsFinite(df) && df > 0f ? (double)df : null;

        // Resolve Timer1 (0x10001DCA), Timer2 (0x10001DC6), Timer3 (0x10001DC7) in exact precedence:
        // 1. Item action (0x10001AE9) / Recipe Spell (0x100011AF)
        // 2. Item action / Recipe Spell's Spell_Master (0x100011CB)
        // 3. Base's Spell_Master (0x100011CB)
        // 4. Base weenie itself
        // 5. Enhancement / feat chain (incl. Feat_BaseFeat 0x10001809)
        // 6. GrantedSpell fallback (0x1000354D / 0x100087D6 -> Spell_Master)
        IPropertyCollection? usageActionProps = null;
        IPropertyCollection? usageSpellMasterProps = null;
        IPropertyCollection? baseSpellMasterProps = null;
        List<IPropertyCollection>? featChainProps = null;
        List<IPropertyCollection>? grantedSpellProps = null;
        var visited = new HashSet<uint> { weenieDid };
        var grantedEffectDids = new List<int>(4);
        var grantedEffectSet = new HashSet<int>();
        var subSpells = new List<uint>(4);
        var subSpellSet = new HashSet<uint>();
        uint resolvedActionDid = weenieDid;
        bool hasActiveOuter = ReadBoolProperty(props, PropActionIsActive);
        uint? togglePropId = TryExtractTogglePropId(props);
        bool sawExtendSupported = TryReadBitFieldFlag(props, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true;

        CollectGrantedEffectDids(props, grantedEffectDids, grantedEffectSet);
        CollectSpellArrayDids(props, subSpells, subSpellSet, maxSubSpells: 12);

        void InspectGrantedSpellChain(IPropertyCollection ownerProps)
        {
            uint grantedDid = ReadPropertyIdRef(ownerProps, PropFeatGrantedSpell) ?? 0u;
            if (grantedDid != 0 && visited.Add(grantedDid))
            {
                IPropertyCollection? gsProps = _data.GetWeenieProperties(grantedDid);
                if (gsProps is not null)
                {
                    grantedSpellProps ??= new List<IPropertyCollection>(2);
                    grantedSpellProps.Add(gsProps);
                    CollectGrantedEffectDids(gsProps, grantedEffectDids, grantedEffectSet);
                    CollectSpellArrayDids(gsProps, subSpells, subSpellSet, maxSubSpells: 12);
                    togglePropId ??= TryExtractTogglePropId(gsProps);
                    if (!sawExtendSupported && TryReadBitFieldFlag(gsProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                        sawExtendSupported = true;
                    if (!hasActiveOuter)
                    {
                        resolvedActionDid = grantedDid;
                        if (ReadBoolProperty(gsProps, PropActionIsActive))
                            hasActiveOuter = true;
                    }

                    uint gsSmDid = ReadPropertyIdRef(gsProps, PropSpellMaster) ?? 0u;
                    if (gsSmDid != 0 && visited.Add(gsSmDid))
                    {
                        IPropertyCollection? gsSmProps = _data.GetWeenieProperties(gsSmDid);
                        if (gsSmProps is not null)
                        {
                            grantedSpellProps.Add(gsSmProps);
                            CollectGrantedEffectDids(gsSmProps, grantedEffectDids, grantedEffectSet);
                            CollectSpellArrayDids(gsSmProps, subSpells, subSpellSet, maxSubSpells: 12);
                            if (!sawExtendSupported && TryReadBitFieldFlag(gsSmProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                                sawExtendSupported = true;
                        }
                    }
                }
            }

            var grantedArr = CollectDidsFromArrayProp(ownerProps, PropFeatGrantedSpellsArray, maxItems: 8);
            for (int g = 0; g < grantedArr.Count; g++)
            {
                uint gDid = grantedArr[g];
                if (gDid == 0 || !visited.Add(gDid))
                    continue;

                IPropertyCollection? gaProps = _data.GetWeenieProperties(gDid);
                if (gaProps is null)
                    continue;

                grantedSpellProps ??= new List<IPropertyCollection>(2);
                grantedSpellProps.Add(gaProps);
                CollectGrantedEffectDids(gaProps, grantedEffectDids, grantedEffectSet);
                CollectSpellArrayDids(gaProps, subSpells, subSpellSet, maxSubSpells: 12);
                togglePropId ??= TryExtractTogglePropId(gaProps);
                if (!sawExtendSupported && TryReadBitFieldFlag(gaProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                    sawExtendSupported = true;
                if (!hasActiveOuter)
                {
                    resolvedActionDid = gDid;
                    if (ReadBoolProperty(gaProps, PropActionIsActive))
                        hasActiveOuter = true;
                }

                uint gaSmDid = ReadPropertyIdRef(gaProps, PropSpellMaster) ?? 0u;
                if (gaSmDid != 0 && visited.Add(gaSmDid))
                {
                    IPropertyCollection? gaSmProps = _data.GetWeenieProperties(gaSmDid);
                    if (gaSmProps is not null)
                    {
                        grantedSpellProps.Add(gaSmProps);
                        CollectGrantedEffectDids(gaSmProps, grantedEffectDids, grantedEffectSet);
                        CollectSpellArrayDids(gaSmProps, subSpells, subSpellSet, maxSubSpells: 12);
                        if (!sawExtendSupported && TryReadBitFieldFlag(gaSmProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                            sawExtendSupported = true;
                    }
                }
            }
        }

        try
        {
            uint usageDid = ReadPropertyIdRef(props, PropUsageActionDid) ?? 0u;
            if (usageDid != 0 && visited.Add(usageDid))
            {
                usageActionProps = _data.GetWeenieProperties(usageDid);
                if (usageActionProps is not null)
                {
                    resolvedActionDid = usageDid;
                    if (ReadBoolProperty(usageActionProps, PropActionIsActive))
                        hasActiveOuter = true;
                    togglePropId ??= TryExtractTogglePropId(usageActionProps);
                    if (!sawExtendSupported && TryReadBitFieldFlag(usageActionProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                        sawExtendSupported = true;
                    CollectGrantedEffectDids(usageActionProps, grantedEffectDids, grantedEffectSet);
                    CollectSpellArrayDids(usageActionProps, subSpells, subSpellSet, maxSubSpells: 12);

                    uint usageSmDid = ReadPropertyIdRef(usageActionProps, PropSpellMaster) ?? 0u;
                    if (usageSmDid != 0 && visited.Add(usageSmDid))
                    {
                        usageSpellMasterProps = _data.GetWeenieProperties(usageSmDid);
                        if (usageSpellMasterProps is not null)
                        {
                            if (!sawExtendSupported && TryReadBitFieldFlag(usageSpellMasterProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                                sawExtendSupported = true;
                            CollectGrantedEffectDids(usageSpellMasterProps, grantedEffectDids, grantedEffectSet);
                            CollectSpellArrayDids(usageSpellMasterProps, subSpells, subSpellSet, maxSubSpells: 12);
                        }
                    }
                }
            }

            uint linkedSpellDid = ReadPropertyIdRef(props, PropSpell) ?? 0u;
            if (linkedSpellDid != 0 && visited.Add(linkedSpellDid))
            {
                IPropertyCollection? linkedSpellProps = _data.GetWeenieProperties(linkedSpellDid);
                if (linkedSpellProps is not null)
                {
                    usageActionProps ??= linkedSpellProps;
                    if (!hasActiveOuter)
                    {
                        resolvedActionDid = linkedSpellDid;
                        if (ReadBoolProperty(linkedSpellProps, PropActionIsActive))
                            hasActiveOuter = true;
                    }
                    togglePropId ??= TryExtractTogglePropId(linkedSpellProps);
                    if (!sawExtendSupported && TryReadBitFieldFlag(linkedSpellProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                        sawExtendSupported = true;
                    CollectGrantedEffectDids(linkedSpellProps, grantedEffectDids, grantedEffectSet);
                    CollectSpellArrayDids(linkedSpellProps, subSpells, subSpellSet, maxSubSpells: 12);

                    uint linkedSpellSmDid = ReadPropertyIdRef(linkedSpellProps, PropSpellMaster) ?? 0u;
                    if (linkedSpellSmDid != 0 && visited.Add(linkedSpellSmDid))
                    {
                        IPropertyCollection? linkedSpellSmProps = _data.GetWeenieProperties(linkedSpellSmDid);
                        if (linkedSpellSmProps is not null)
                        {
                            usageSpellMasterProps ??= linkedSpellSmProps;
                            if (!sawExtendSupported && TryReadBitFieldFlag(linkedSpellSmProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                                sawExtendSupported = true;
                            CollectGrantedEffectDids(linkedSpellSmProps, grantedEffectDids, grantedEffectSet);
                            CollectSpellArrayDids(linkedSpellSmProps, subSpells, subSpellSet, maxSubSpells: 12);
                        }
                    }
                }
            }

            uint baseSmDid = ReadPropertyIdRef(props, PropSpellMaster) ?? 0u;
            if (baseSmDid != 0 && visited.Add(baseSmDid))
            {
                baseSpellMasterProps = _data.GetWeenieProperties(baseSmDid);
                if (baseSpellMasterProps is not null)
                {
                    if (!sawExtendSupported && TryReadBitFieldFlag(baseSpellMasterProps, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                        sawExtendSupported = true;
                    CollectGrantedEffectDids(baseSpellMasterProps, grantedEffectDids, grantedEffectSet);
                    CollectSpellArrayDids(baseSpellMasterProps, subSpells, subSpellSet, maxSubSpells: 12);
                }
            }

            InspectGrantedSpellChain(props);

            IPropertyCollection? cursor = props;
            for (int hop = 0; hop < 3 && cursor is not null; hop++)
            {
                uint? primaryFeatDid = ReadPropertyIdRef(cursor, PropEnhancementCellFeat)
                    ?? ReadPropertyIdRef(cursor, PropFeat);
                bool viaBaseFeat = false;
                uint nextFeatDid = primaryFeatDid ?? 0u;
                if (nextFeatDid == 0)
                {
                    nextFeatDid = ReadPropertyIdRef(cursor, PropFeatBaseFeat) ?? 0u;
                    viaBaseFeat = nextFeatDid != 0;
                }
                if (nextFeatDid == 0 || !visited.Add(nextFeatDid))
                    break;
                IPropertyCollection? fp = _data.GetWeenieProperties(nextFeatDid);
                if (fp is null)
                    break;
                featChainProps ??= new List<IPropertyCollection>(2);
                featChainProps.Add(fp);
                bool fpActive = ReadBoolProperty(fp, PropActionIsActive);
                if ((!viaBaseFeat || !hasActiveOuter) && (fpActive || !hasActiveOuter))
                {
                    resolvedActionDid = nextFeatDid;
                    if (fpActive)
                        hasActiveOuter = true;
                }
                togglePropId ??= TryExtractTogglePropId(fp);
                if (!sawExtendSupported && TryReadBitFieldFlag(fp, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                    sawExtendSupported = true;
                CollectGrantedEffectDids(fp, grantedEffectDids, grantedEffectSet);
                CollectSpellArrayDids(fp, subSpells, subSpellSet, maxSubSpells: 12);

                uint featSpellDid = ReadPropertyIdRef(fp, PropSpell) ?? 0u;
                if (featSpellDid != 0 && visited.Add(featSpellDid))
                {
                    IPropertyCollection? fpSpell = _data.GetWeenieProperties(featSpellDid);
                    if (fpSpell is not null)
                    {
                        usageActionProps ??= fpSpell;
                        togglePropId ??= TryExtractTogglePropId(fpSpell);
                        CollectGrantedEffectDids(fpSpell, grantedEffectDids, grantedEffectSet);
                        uint fpSpellSm = ReadPropertyIdRef(fpSpell, PropSpellMaster) ?? 0u;
                        if (fpSpellSm != 0 && visited.Add(fpSpellSm))
                        {
                            IPropertyCollection? fpSpellSmProps = _data.GetWeenieProperties(fpSpellSm);
                            if (fpSpellSmProps is not null)
                            {
                                usageSpellMasterProps ??= fpSpellSmProps;
                                CollectGrantedEffectDids(fpSpellSmProps, grantedEffectDids, grantedEffectSet);
                            }
                        }
                    }
                }

                InspectGrantedSpellChain(fp);

                cursor = fp;
            }

            // Depth-1 sub-spells from 0x100011AD (Spell_Array, up to 12)
            List<IPropertyCollection>? subSpellPropsList = null;
            for (int s = 0; s < subSpells.Count && grantedEffectDids.Count < BuffDefinition.MaxEffectDids; s++)
            {
                uint subDid = subSpells[s];
                if (subDid == 0 || !visited.Add(subDid))
                    continue;

                IPropertyCollection? subProps = _data.GetWeenieProperties(subDid);
                if (subProps is null)
                    continue;

                subSpellPropsList ??= new List<IPropertyCollection>(4);
                subSpellPropsList.Add(subProps);
                CollectGrantedEffectDids(subProps, grantedEffectDids, grantedEffectSet);
                uint subSmDid = ReadPropertyIdRef(subProps, PropSpellMaster) ?? 0u;
                if (subSmDid != 0 && visited.Add(subSmDid))
                {
                    IPropertyCollection? subSmProps = _data.GetWeenieProperties(subSmDid);
                    if (subSmProps is not null)
                        CollectGrantedEffectDids(subSmProps, grantedEffectDids, grantedEffectSet);
                }
            }

            if (grantedEffectDids.Count == 0)
            {
                void HarvestSpellChoices(IPropertyCollection owner)
                {
                    var choiceDids = CollectDidsFromArrayProp(owner, PropSpellChoiceArray, maxItems: 8);
                    for (int c = 0; c < choiceDids.Count && grantedEffectDids.Count < BuffDefinition.MaxEffectDids; c++)
                    {
                        uint cDid = choiceDids[c];
                        if (cDid == 0 || !visited.Add(cDid))
                            continue;

                        IPropertyCollection? cProps = _data.GetWeenieProperties(cDid);
                        if (cProps is null)
                            continue;

                        CollectGrantedEffectDids(cProps, grantedEffectDids, grantedEffectSet);
                        uint cSmDid = ReadPropertyIdRef(cProps, PropSpellMaster) ?? 0u;
                        if (cSmDid != 0 && visited.Add(cSmDid))
                        {
                            IPropertyCollection? cSmProps = _data.GetWeenieProperties(cSmDid);
                            if (cSmProps is not null)
                                CollectGrantedEffectDids(cSmProps, grantedEffectDids, grantedEffectSet);
                        }
                    }
                }

                HarvestSpellChoices(props);
                if (grantedEffectDids.Count == 0 && subSpellPropsList is not null)
                {
                    for (int i = 0; i < subSpellPropsList.Count && grantedEffectDids.Count == 0; i++)
                        HarvestSpellChoices(subSpellPropsList[i]);
                }
            }
        }
        catch (Exception ex)
        {
            LogWarning("weenie-chain", $"Weenie chain resolution for 0x{weenieDid:X8} failed: {ex.Message}");
        }

        uint ResolveTimerSlot(uint timerSlotPropId)
        {
            if (usageActionProps is not null && ReadPropertyIdRef(usageActionProps, timerSlotPropId) is > 0 and uint u1)
                return u1;
            if (usageSpellMasterProps is not null && ReadPropertyIdRef(usageSpellMasterProps, timerSlotPropId) is > 0 and uint u2)
                return u2;
            if (baseSpellMasterProps is not null && ReadPropertyIdRef(baseSpellMasterProps, timerSlotPropId) is > 0 and uint u3)
                return u3;
            if (ReadPropertyIdRef(props, timerSlotPropId) is > 0 and uint u4)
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
            return 0u;
        }

        var timers = new List<uint>(3);
        uint t1 = ResolveTimerSlot(PropCooldownTimer1);
        uint t2 = ResolveTimerSlot(PropCooldownTimer2);
        uint t3 = ResolveTimerSlot(PropCooldownTimer3);
        if (t1 > 0) timers.Add(t1);
        if (t2 > 0 && !timers.Contains(t2)) timers.Add(t2);
        if (t3 > 0 && !timers.Contains(t3)) timers.Add(t3);

        double knownCd = 0.0;
        knownCd = Math.Max(knownCd, ReadCooldownDurationProperty(props, PropCooldownDuration1));
        knownCd = Math.Max(knownCd, ReadCooldownDurationProperty(props, PropCooldownDuration2));
        knownCd = Math.Max(knownCd, ReadCooldownDurationProperty(props, PropCooldownDuration3));
        if (usageActionProps is not null)
            knownCd = Math.Max(knownCd, ReadCooldownDurationProperty(usageActionProps, PropCooldownDuration1));
        if (baseSpellMasterProps is not null)
            knownCd = Math.Max(knownCd, ReadCooldownDurationProperty(baseSpellMasterProps, PropCooldownDuration1));

        bool? supportsExtend = sawExtendSupported ? true : ResolveSupportsExtendFromWeenie(weenieDid, props);

        var info = new CachedWeenieInfo(
            name,
            isHarmful,
            isGuildBuff,
            spellDid,
            sourceDid,
            durSec,
            timers.Count > 0 ? timers.ToArray() : null,
            knownCd,
            supportsExtend,
            grantedEffectDids.Count > 0 ? grantedEffectDids.ToArray() : null,
            resolvedActionDid,
            togglePropId,
            isInstantaneous);

        lock (_stateLock)
        {
            if (_weenieCache.Count >= MaxWeenieCacheEntries)
                _weenieCache.Clear();
            _weenieCache[weenieDid] = info;
        }

        return info;
    }

    private string ReadCollectionName(IPropertyCollection props, uint weenieDid)
    {
        try
        {
            IStringInfoProperty? effNameInfo = props.GetStringInfoProperty(PropEffectName);
            string? resolved = ResolveStringInfo(effNameInfo, weenieDid, props);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved.Trim();

            IStringProperty? effNameStr = props.GetStringProperty(PropEffectName);
            if (!string.IsNullOrWhiteSpace(effNameStr?.StringValue))
                return effNameStr.StringValue.Trim();

            IStringInfoProperty? nameInfo = props.GetStringInfoProperty(PropName);
            resolved = ResolveStringInfo(nameInfo, weenieDid, props);
            if (!string.IsNullOrWhiteSpace(resolved))
                return resolved.Trim();

            IStringProperty? nameStr = props.GetStringProperty(PropName);
            if (!string.IsNullOrWhiteSpace(nameStr?.StringValue))
                return nameStr.StringValue.Trim();

            if (!string.IsNullOrWhiteSpace(props.Name))
                return props.Name.Trim();
        }
        catch (Exception ex)
        {
            LogWarning("read-name", $"Failed reading name for 0x{weenieDid:X8}: {ex.Message}");
        }

        return "";
    }

    private string? ResolveStringInfo(IStringInfoProperty? prop, uint weenieDid, IPropertyCollection props)
    {
        if (prop is null)
            return null;
        if (!string.IsNullOrWhiteSpace(prop.Text))
            return prop.Text;

        IPropertyMaster? pm = _data.PropertyMaster;
        if (pm is not null)
        {
            try
            {
                string? text = prop.GetText(pm, weenieDid, props);
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }
            catch (Exception ex)
            {
                LogWarning("str-info", $"GetText failed: {ex.Message}");
            }
        }

        return null;
    }

    private static string ExtractEffectName(int effectId, int effectDid, List<IProperty>? props, CachedWeenieInfo? weenie)
    {
        if (props is { Count: > 0 })
        {
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (p is null) continue;
                if (p.PropertyId == PropEffectName || p.PropertyId == PropName)
                {
                    if (p is IStringProperty sp && !string.IsNullOrWhiteSpace(sp.StringValue))
                        return sp.StringValue.Trim();
                    if (p is IStringInfoProperty sip && !string.IsNullOrWhiteSpace(sip.Text))
                        return sip.Text.Trim();
                    if (p.Value is string s && !string.IsNullOrWhiteSpace(s))
                        return s.Trim();
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(weenie?.Name))
            return weenie.Name;

        return effectDid > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Effect 0x{effectDid:X8}")
            : string.Create(CultureInfo.InvariantCulture, $"Effect #{effectId}");
    }

    private static bool ExtractIsHarmful(List<IProperty>? props, CachedWeenieInfo? weenie)
    {
        if (props is { Count: > 0 })
        {
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (p is not null && p.PropertyId == PropEffectIsHarmful)
                    return TryReadPositiveUInt(p);
            }
        }

        return weenie?.IsHarmful ?? false;
    }

    private static bool ExtractIsInstantaneous(List<IProperty>? props, CachedWeenieInfo? weenie)
    {
        if (props is { Count: > 0 })
        {
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (p is not null && p.PropertyId == PropEffectIsInstantaneous)
                    return TryReadPositiveUInt(p);
            }
        }

        return weenie?.IsInstantaneous ?? false;
    }

    private static uint? ExtractUIntProp(List<IProperty>? props, uint propId)
    {
        if (props is null || props.Count == 0)
            return null;
        for (int i = 0; i < props.Count; i++)
        {
            var p = props[i];
            if (p is null || p.PropertyId != propId)
                continue;
            if (p is IUInt32Property u32 && u32.UInt32Value.HasValue)
                return u32.UInt32Value.Value;
            if (p is IInt32Property i32 && i32.Int32Value is > 0)
                return (uint)i32.Int32Value.Value;
            if (p.RawUInt32 > 0)
                return p.RawUInt32;
        }
        return null;
    }

    private static bool ReadBoolProperty(IPropertyCollection props, uint propId)
    {
        try
        {
            IProperty? raw = props.GetProperty(propId);
            if (raw is not null && TryReadPositiveUInt(raw))
                return true;
            if ((props.GetBytePropertyValue(propId) ?? 0) != 0)
                return true;
            if ((props.GetInt32PropertyValue(propId) ?? 0) != 0)
                return true;
            if ((props.GetUInt32PropertyValue(propId) ?? 0) != 0)
                return true;
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static uint? ReadPropertyIdRef(IPropertyCollection props, uint propId)
    {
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
            if (raw is not null && raw.RawUInt32 > 0)
                return raw.RawUInt32;
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static double ReadCooldownDurationProperty(IPropertyCollection props, uint propId)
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
            return 0.0;
        }
        catch
        {
            return 0.0;
        }
    }

    private static bool IsGuildOrShipBuff(List<IProperty>? props, string name, CachedWeenieInfo? weenie)
    {
        if (props is { Count: > 0 })
        {
            for (int i = 0; i < props.Count; i++)
            {
                var p = props[i];
                if (p is not null && p.PropertyId == PropEffectIsGuildBuff && TryReadPositiveUInt(p))
                    return true;
            }
        }

        if (weenie?.IsGuildBuff == true)
            return true;

        if (string.IsNullOrWhiteSpace(name))
            return false;

        return name.Contains("Guild", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Airship", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Ship Buff", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Amenity", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Cargo Hold", StringComparison.OrdinalIgnoreCase);
    }

    private IHotbarSlot[] GetHotbarCached(double now, bool forceRefresh = false)
    {
        lock (_stateLock)
        {
            if (!forceRefresh && (now - _lastHotbarRefreshMono) < 2.0 && _cachedHotbar.Length > 0)
                return _cachedHotbar;
        }

        try
        {
            IHotbarSlot[]? map = _data.GetHotbarMap();
            IHotbarSlot[] normalized = map ?? Array.Empty<IHotbarSlot>();
            lock (_stateLock)
            {
                _cachedHotbar = normalized;
                _lastHotbarRefreshMono = now;
            }
            return normalized;
        }
        catch (Exception ex)
        {
            LogWarning("hotbar-map", $"GetHotbarMap failed: {ex.Message}");
            lock (_stateLock)
            {
                return _cachedHotbar;
            }
        }
    }

    private Dictionary<string, ResolvedBuffActionMeta>? ResolveActionMetadata(
        double now,
        IHotbarSlot[]? preloadedHotbar = null,
        IEntity? character = null)
    {
        BuffDefinition[] buffs;
        ulong? charId;
        lock (_stateLock)
        {
            buffs = _settings.Buffs;
            charId = _lastCharacterId;
        }

        if (buffs.Length == 0)
            return null;

        IHotbarSlot[] hotbar = preloadedHotbar ?? GetHotbarCached(now);
        var map = new Dictionary<string, ResolvedBuffActionMeta>(buffs.Length, StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < buffs.Length; i++)
        {
            var def = buffs[i];
            if (def is null || !def.IsCastConfigured)
                continue;

            uint resolvedDid = def.ActionDid;
            if (def.IsHotbar && TryFindHotbarSlot(hotbar, def.Hotbar, def.Slot, out var slot) && slot is not null && slot.ReferenceDid > 0)
                resolvedDid = slot.ReferenceDid;

            if (resolvedDid == 0)
            {
                map[def.Id] = new ResolvedBuffActionMeta(0u, MetadataReadFailed: true);
                continue;
            }

            CachedWeenieInfo? info = GetWeenieInfoCached(resolvedDid);
            uint effectiveActionDid = info is { ResolvedActionDid: > 0 } ? info.ResolvedActionDid : resolvedDid;
            bool isToggleActive = info?.TogglePropertyId is > 0 and uint togglePropId
                && IsEntityToggleActive(character, charId, togglePropId);
            map[def.Id] = new ResolvedBuffActionMeta(
                effectiveActionDid,
                info?.CooldownTimerPropIds,
                null,
                0,
                info?.KnownCooldownSeconds ?? 0.0,
                info?.SupportsExtend,
                MetadataReadFailed: info is null,
                GrantedEffectDids: info?.GrantedEffectDids,
                IsToggleActiveOnEntity: isToggleActive);
        }

        return map;
    }

    private bool IsEntityToggleActive(IEntity? character, ulong? charId, uint togglePropId)
    {
        if (togglePropId == 0)
            return false;

        if (character is not null && (TryReadEntityInt32Property(character, togglePropId) ?? 0) != 0)
            return true;

        if (charId is > 0 and < ulong.MaxValue)
        {
            try
            {
                IProperty? entityProp = _data.GetEntityProperty(charId.Value, togglePropId);
                if (entityProp is not null && TryReadPositiveUInt(entityProp))
                    return true;
            }
            catch
            {
                // Ignore if GetEntityProperty is unavailable.
            }
        }

        return false;
    }

    private bool DispatchCastAction(BuffDefinition def, double? monotonicNowOverride, out string error, out ResolvedBuffActionMeta? meta)
    {
        error = "";
        meta = null;

        if (!def.IsHotbar)
        {
            error = def.IsDirectAction
                ? "Direct ActionDid cast requires a bound Hotbar/Slot in DH 4."
                : "Buff is not bound to a hotbar slot.";
            return false;
        }

        double hotbarNow = monotonicNowOverride ?? GetMonotonicNow();
        IHotbarSlot[] hotbar = GetHotbarCached(hotbarNow, forceRefresh: true);
        if (!TryFindHotbarSlot(hotbar, def.Hotbar, def.Slot, out IHotbarSlot? slot) || slot is null)
        {
            error = $"Hotbar {def.Hotbar} Slot {def.Slot} not found.";
            return false;
        }

        uint? inputAction = slot.GetInputAction();
        if (!inputAction.HasValue)
        {
            error = $"Hotbar {def.Hotbar} Slot {def.Slot} has no input action.";
            return false;
        }

        IKeymap? keymap = _data.Keymap;
        if (keymap is null)
        {
            error = "Game keymap is unavailable.";
            return false;
        }

        HotKeyEventArgs? hotkey = ResolveHotkeyForInputAction(keymap, inputAction.Value);
        if (hotkey is null)
        {
            error = $"No keybind mapped for Hotbar {def.Hotbar} Slot {def.Slot}.";
            return false;
        }

        double sendNow = monotonicNowOverride ?? GetMonotonicNow();
        lock (_stateLock)
        {
            _lastSyntheticSendKeyVk = hotkey.Key;
            _lastSyntheticSendKeyUntil = sendNow + SyntheticSendKeyGuardSeconds;
            _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, sendNow + DispatchInputGuardSeconds);
        }

        try
        {
            _data.SendKey(hotkey);
        }
        catch (Exception ex)
        {
            error = $"SendKey failed: {ex.Message}";
            return false;
        }

        double postSendNow = monotonicNowOverride ?? GetMonotonicNow();
        lock (_stateLock)
        {
            _lastSyntheticSendKeyUntil = Math.Max(_lastSyntheticSendKeyUntil, postSendNow + SyntheticSendKeyGuardSeconds);
            _ignoreUserInputUntil = Math.Max(_ignoreUserInputUntil, postSendNow + DispatchInputGuardSeconds);
        }

        uint resolvedDid = slot.ReferenceDid > 0 ? slot.ReferenceDid : def.ActionDid;
        CachedWeenieInfo? info = resolvedDid > 0 ? GetWeenieInfoCached(resolvedDid) : null;
        meta = new ResolvedBuffActionMeta(
            resolvedDid,
            info?.CooldownTimerPropIds,
            null,
            0,
            info?.KnownCooldownSeconds ?? 0.0,
            info?.SupportsExtend,
            MetadataReadFailed: false,
            GrantedEffectDids: info?.GrantedEffectDids);

        return true;
    }

    private static HotKeyEventArgs? ResolveHotkeyForInputAction(IKeymap keymap, uint inputAction)
    {
        string? enumName = Enum.GetName(typeof(InputActions), inputAction);
        if (!string.IsNullOrEmpty(enumName))
        {
            HotKeyEventArgs? hk = keymap.GetHotkey(enumName);
            if (hk is not null)
                return hk;
        }

        return keymap.GetHotkey(inputAction.ToString(CultureInfo.InvariantCulture));
    }

    private static bool TryFindHotbarSlot(IHotbarSlot[] hotbar, int bar1, int slot1, out IHotbarSlot? matched)
    {
        matched = null;
        if (hotbar is null || hotbar.Length == 0)
            return false;

        // First try exact 1-based match (Bar == bar1 && Slot == slot1).
        for (int i = 0; i < hotbar.Length; i++)
        {
            var s = hotbar[i];
            if (s is not null && s.Bar == (uint)bar1 && s.Slot == (uint)slot1)
            {
                matched = s;
                return true;
            }
        }

        // Fallback to 0-based match (Bar + 1 == bar1 && Slot + 1 == slot1).
        for (int i = 0; i < hotbar.Length; i++)
        {
            var s = hotbar[i];
            if (s is not null && (s.Bar + 1) == (uint)bar1 && (s.Slot + 1) == (uint)slot1)
            {
                matched = s;
                return true;
            }
        }

        return false;
    }

    private bool TryProcessPendingLearnsLocked(
        ActiveBuffObservation[] currentEffects,
        double now,
        Dictionary<string, ResolvedBuffActionMeta>? actionMeta = null)
    {
        bool mutated = false;
        List<string>? toRemove = null;

        foreach (var kv in _pendingLearns)
        {
            PendingLearnEntry entry = kv.Value;
            if ((now - entry.CastDispatchedAt) > EffectLearningWindowSeconds)
            {
                (toRemove ??= new List<string>()).Add(kv.Key);
                continue;
            }

            int idx = FindBuffIndexLocked(entry.BuffId);
            if (idx < 0)
            {
                (toRemove ??= new List<string>()).Add(kv.Key);
                continue;
            }

            BuffDefinition def = _settings.Buffs[idx];
            ResolvedBuffActionMeta? meta = null;
            actionMeta?.TryGetValue(def.Id, out meta);
            int? learnedDid = BuffEffectMatcher.SelectLearnedEffectDid(
                def,
                entry.PreviousEffects,
                currentEffects,
                entry.CastDispatchedAt,
                now,
                EffectLearningWindowSeconds,
                meta);

            if (learnedDid is int did && did > 0)
            {
                _settings.Buffs[idx] = def.WithLearnedEffectDid(did);
                _savePending = true;
                mutated = true;
                (toRemove ??= new List<string>()).Add(kv.Key);
            }
        }

        if (toRemove is not null)
        {
            for (int i = 0; i < toRemove.Count; i++)
                _pendingLearns.Remove(toRemove[i]);
        }

        return mutated;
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

    private string BuildStatusSummary(double? nowOverride)
    {
        var snap = PollOnce(nowOverride);
        string primary = snap.PrimaryItem is not null
            ? $"Next: {snap.PrimaryItem.Status.Definition.DisplayName} ({snap.PrimaryItem.ReasonText})"
            : "Queue empty";
        return $"{snap.StatusLine} | {primary}";
    }

    private string? ResolveBuffIdByToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;

        BuffDefinition[] buffs;
        lock (_stateLock)
        {
            buffs = _settings.Buffs;
        }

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

    private bool DetectCharacterHasExtend(IEntity? character, IHotbarSlot[] hotbar)
    {
        ulong? charId;
        bool buildDirty;
        bool cachedBuildHasExtend;
        lock (_stateLock)
        {
            charId = _lastCharacterId;
            buildDirty = _buildExtendDirty;
            cachedBuildHasExtend = _buildHasExtend;
        }

        if (charId is not (> 0 and < ulong.MaxValue))
        {
            try { charId = _data.GetCurrentCharacterId(); }
            catch { charId = null; }
        }

        if (charId is not (> 0 and < ulong.MaxValue))
            return false;

        // 1. Authoritative self-entity property 0x1000203D (Feat_Metamagic_Extend) > 0
        bool selfEntityHasExtend = character is not null
            && (TryReadEntityInt32Property(character, PropFeatMetamagicExtend) ?? 0) > 0;
        if (!selfEntityHasExtend)
        {
            try
            {
                IProperty? entityProp = _data.GetEntityProperty(charId.Value, PropFeatMetamagicExtend);
                if (entityProp is not null && TryReadPositiveUInt(entityProp))
                    selfEntityHasExtend = true;
            }
            catch
            {
                // Ignore if GetEntityProperty is unavailable.
            }
        }

        // 2. Cached character build feat arrays + enhancement/destiny/reaper trees
        bool buildHasExtend = cachedBuildHasExtend;
        if (buildDirty)
        {
            buildHasExtend = EvaluateBuildHasExtend(charId.Value, character);
            lock (_stateLock)
            {
                if (_lastCharacterId == charId)
                {
                    _buildHasExtend = buildHasExtend;
                    _buildExtendDirty = false;
                }
            }
        }

        // 3. Hotbar shortcut referencing Extend Spell / Improved Extend Spell or feat with 0x1000204D bit 0x1
        bool hotbarHasExtend = false;
        if (hotbar is { Length: > 0 })
        {
            for (int i = 0; i < hotbar.Length; i++)
            {
                var slot = hotbar[i];
                if (slot is null || slot.ItemIid != 0 || slot.ShortcutType == WeaponSetShortcutType || slot.ReferenceDid == 0)
                    continue;
                if (IsExtendGrantingFeatDid(slot.ReferenceDid))
                {
                    hotbarHasExtend = true;
                    break;
                }
            }
        }

        return selfEntityHasExtend || buildHasExtend || hotbarHasExtend;
    }

    private bool EvaluateBuildHasExtend(ulong charId, IEntity? character)
    {
        var featDids = new HashSet<uint>();
        try
        {
            IPropertyCollection? buildProps = _data.GetCharacterBuildData(charId);
            if (buildProps is not null)
            {
                if ((buildProps.GetInt32PropertyValue(PropFeatMetamagicExtend) ?? 0) > 0)
                    return true;
                CollectFeatDidsFromProperties(buildProps, featDids, depth: 0);
            }
        }
        catch
        {
            // Ignore unavailable build data.
        }

        try
        {
            if (character?.PropertyCollection is { } charProps)
                CollectFeatDidsFromProperties(charProps, featDids, depth: 0);
            if (character?.InstanceProperties is { } instProps)
                CollectFeatDidsFromProperties(instProps, featDids, depth: 0);
        }
        catch
        {
            // Ignore entity property collection errors.
        }

        foreach (uint featDid in featDids)
        {
            if (IsExtendGrantingFeatDid(featDid))
                return true;
        }

        if (TreesGrantExtend(() => _data.Enhancements)
            || TreesGrantExtend(() => _data.DestinyTrees)
            || TreesGrantExtend(() => _data.ReaperTrees))
        {
            return true;
        }

        return false;
    }

    private bool TreesGrantExtend(Func<IReadOnlyCollection<IEnhancementTree>?> getter)
    {
        IReadOnlyCollection<IEnhancementTree>? trees;
        try { trees = getter(); }
        catch { return false; }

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

                try
                {
                    IPropertyCollection? props = _data.GetWeenieProperties(enhDid);
                    if (props is null)
                        continue;
                    uint? cellFeat = ReadPropertyIdRef(props, PropEnhancementCellFeat)
                        ?? ReadPropertyIdRef(props, PropFeat);
                    if (cellFeat is > 0 && IsExtendGrantingFeatDid(cellFeat.Value))
                        return true;
                    IArrayProperty? arr = props.GetArrayProperty(PropEnhancementCellFeatArray);
                    if (arr?.Properties is not null)
                    {
                        foreach (var item in arr.Properties)
                        {
                            if (item is null) continue;
                            uint? itemDid = ExtractDidFromProperty(item);
                            if (itemDid is > 0 && IsExtendGrantingFeatDid(itemDid.Value))
                                return true;
                        }
                    }
                }
                catch
                {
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
            return TryReadBitFieldFlag(props, PropFeatMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true;
        }
        catch
        {
            return false;
        }
    }

    private bool? ResolveSupportsExtendFromWeenie(uint rootDid, IPropertyCollection rootProps)
    {
        uint currentDid = rootDid;
        IPropertyCollection? props = rootProps;
        Span<uint> visited = stackalloc uint[4];
        int visitedCount = 0;

        for (int hop = 0; hop < 4 && currentDid != 0 && props is not null; hop++)
        {
            bool seen = false;
            for (int v = 0; v < visitedCount; v++)
            {
                if (visited[v] == currentDid)
                {
                    seen = true;
                    break;
                }
            }
            if (seen)
                break;
            visited[visitedCount++] = currentDid;

            if (TryReadBitFieldFlag(props, PropSpellMetamagicFlags, MetamagicHelper.MetamagicExtendMask) == true)
                return true;

            uint nextDid = ReadPropertyIdRef(props, PropUsageActionDid)
                ?? ReadPropertyIdRef(props, PropSpell)
                ?? ReadPropertyIdRef(props, PropSpellMaster)
                ?? 0u;
            if (nextDid == 0 || nextDid == currentDid)
                break;

            currentDid = nextDid;
            try { props = _data.GetWeenieProperties(currentDid); }
            catch { props = null; }
        }

        return false;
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
                if (bfp.RawValue is ulong rawVal)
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
            if (raw?.Value is ulong ulv) return (ulv & bitMask) != 0;
            if (raw?.Value is long lv) return (lv & bitMask) != 0;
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

    private static void CollectFeatDidsFromProperties(IPropertyCollection props, HashSet<uint> target, int depth)
    {
        if (props?.Properties is null || depth > 4)
            return;

        foreach (var kv in props.Properties)
        {
            IProperty? prop = kv.Value;
            if (prop is null)
                continue;
            uint pid = prop.PropertyId != 0 ? prop.PropertyId : kv.Key;
            CollectFeatDidsFromProperty(pid, prop, target, depth);
        }
    }

    private static void CollectFeatDidsFromArray(IArrayProperty arr, HashSet<uint> target, int depth)
    {
        if (arr.Properties is null || depth > 4)
            return;

        foreach (var prop in arr.Properties)
        {
            if (prop is null)
                continue;
            CollectFeatDidsFromProperty(prop.PropertyId, prop, target, depth);
        }
    }

    private static void CollectFeatDidsFromProperty(uint pid, IProperty prop, HashSet<uint> target, int depth)
    {
        if (pid is PropGrantedFeat or PropAdvancementFeat or PropAdvancementGrsFeatTrained or PropFeat)
        {
            uint? did = ExtractDidFromProperty(prop);
            if (did is > 0)
                target.Add(did.Value);
        }
        else if (pid is PropGrantedFeatArray or PropAdvancementFeatArray or PropFeatList1 or PropFeatList2)
        {
            if (prop is IArrayProperty arr)
                CollectAllDidsInFeatArray(arr, target, depth + 1);
            else if (ExtractDidFromProperty(prop) is > 0 and uint d)
                target.Add(d);
        }
        else if (prop is IArrayProperty nested && depth < 3)
        {
            CollectFeatDidsFromArray(nested, target, depth + 1);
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
                CollectAllDidsInFeatArray(nested, target, depth + 1);
            else if (ExtractDidFromProperty(item) is > 0 and uint did)
                target.Add(did);
        }
    }

    private static uint? ExtractDidFromProperty(IProperty prop)
    {
        if (prop is IUInt32Property u32 && u32.UInt32Value is > 0)
            return u32.UInt32Value;
        if (prop is IInt32Property i32 && i32.Int32Value is > 0)
            return unchecked((uint)i32.Int32Value.Value);
        if (prop.RawUInt32 > 0)
            return prop.RawUInt32;
        if (prop is IArrayProperty nested)
        {
            uint? direct = ReadPropertyIdRef(nested, PropEnhancementCellFeat)
                ?? ReadPropertyIdRef(nested, PropFeat)
                ?? ReadPropertyIdRef(nested, PropUsageActionDid);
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

    private static string FormatHelpText() =>
        "/bb status | cast | castall [core|opt|prep] | single [on|off] | stop | extend <buff|index> <on|off|std> | retry <sec> | delay <sec> | gcd <sec> | core | opt | prep [off|cast] | snooze [clear] | town [on|off] | hud [on|off|pill|strip|radial|autohide [on|off]|reset] | theme [eberron|cannith|feywild] | help";

    private void RaiseStatus(string message) => StatusMessageRaised?.Invoke(message);

    private void LogWarning(string key, string message) => WriteLogRateLimited("WARN", key, message);
    private void LogError(string key, string message) => WriteLogRateLimited("ERR", key, message);

    private void WriteLogRateLimited(string level, string key, string message)
    {
        double now = GetMonotonicNow();
        lock (_logLock)
        {
            if (_lastLogByKey.TryGetValue(key, out double last) && (now - last) < LogRateLimitSeconds)
                return;
            _lastLogByKey[key] = now;

            try
            {
                string logPath = Path.Combine(_folder, "buff-bot.log");
                if (File.Exists(logPath) && new FileInfo(logPath).Length > MaxLogFileBytes)
                {
                    string prevPath = Path.Combine(_folder, "buff-bot.prev.log");
                    File.Move(logPath, prevPath, overwrite: true);
                }

                string line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z] [{level}] [{key}] {message}{Environment.NewLine}");
                File.AppendAllText(logPath, line, Encoding.UTF8);
            }
            catch
            {
                // Last-resort guard so logging I/O failure never crashes the game host.
            }
        }
    }

    private static uint? TryExtractTogglePropId(IPropertyCollection props)
    {
        if (!ReadBoolProperty(props, PropActionIsToggle))
            return null;
        if (TryReadBitFieldFlag(props, PropFeatMetamagicFlags, 0xFFFFFFFFu) == true
            || (ReadPropertyIdRef(props, PropFeatMetamagicFlags) ?? 0u) != 0u)
        {
            return null;
        }
        return ReadPropertyIdRef(props, PropActionTogglePropertyName);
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

    private static void CollectGrantedEffectDids(
        IPropertyCollection props,
        List<int> target,
        HashSet<int> seen)
    {
        if (target.Count >= BuffDefinition.MaxEffectDids)
            return;

        ReadOnlySpan<uint> effectArrayPropIds =
        [
            PropEffectOnSpellEffects,
            PropEffectOnExecutionEffects,
            PropEffectOnUseEffects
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

        if (entry is not IArrayProperty && (depth == 0 || entry.PropertyId == PropEffectDid))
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
            uint? direct = ReadPropertyIdRef(nested, PropEffectDid);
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

                    if (child.PropertyId == PropEffectDid || child.PropertyId == PropEffectEntry || child is IArrayProperty)
                        ExtractEffectDidsFromOnSpellEntry(child, target, seen, depth + 1);
                }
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
            IArrayProperty? spellArr = props.GetArrayProperty(PropSpellArray)
                ?? props.GetProperty(PropSpellArray) as IArrayProperty;
            if (spellArr?.Properties is null)
                return;

            foreach (var item in spellArr.Properties)
            {
                if (item is null || target.Count >= maxSubSpells)
                    break;

                uint? spellDid = null;
                if (item is IArrayProperty nested)
                {
                    spellDid = ReadPropertyIdRef(nested, PropSpell);
                    if (spellDid is null or 0u && nested.Properties is not null)
                    {
                        foreach (var child in nested.Properties)
                        {
                            if (child is null) continue;
                            if (child.PropertyId == PropSpell)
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

    private sealed record CachedWeenieInfo(
        string Name,
        bool IsHarmful,
        bool IsGuildBuff,
        uint SpellDid,
        uint SourceDid,
        double? DurationSeconds,
        uint[]? CooldownTimerPropIds,
        double KnownCooldownSeconds,
        bool? SupportsExtend = null,
        int[]? GrantedEffectDids = null,
        uint ResolvedActionDid = 0,
        uint? TogglePropertyId = null,
        bool IsInstantaneous = false);

    private sealed record EffectDurationHint(
        double RemainingSeconds,
        double OriginalDuration,
        bool IsPaused,
        double UpdatedAtMono);

    private sealed record LiveEffectState(
        ActiveBuffObservation Observation,
        double? SampledRemainingSeconds,
        double SampledAtMono);

    private sealed record EffectDialogInfo(
        uint SpellDid,
        uint SourceDid);

    private sealed record PendingLearnEntry(
        string BuffId,
        double CastDispatchedAt,
        ActiveBuffObservation[] PreviousEffects);
}
