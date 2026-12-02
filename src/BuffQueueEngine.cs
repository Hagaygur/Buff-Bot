using System;
using System.Collections.Generic;
using System.Globalization;

namespace VoK.BuffBot;

public sealed class BuffQueueEngine
{
    public const double PulseDurationSeconds = 4.0;
    public const double PulseCycleSeconds = 1.8;
    public const double PulseMinAlpha = 0.45;
    public const double PulseMaxAlpha = 0.95;
    public const double LongBuffDurationThresholdSeconds = 180.0;
    public const double CastSequenceStallTimeoutSeconds = 10.0;

    private readonly Dictionary<string, BuffStateKind> _previousStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double?> _pendingBaselineRemaining = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lastMatchedRemaining = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lastMatchedPresent = new(StringComparer.OrdinalIgnoreCase);

    private double _preFightArmedUntil;
    private double _essentialNewlyExpiredAt = double.NegativeInfinity;
    private BuffHudSnapshot? _lastSnapshot;
    private BuffCooldownTracker? _lastCooldowns;

    // Paced Cast All / Cast Category sequence state machine (0.5s retry-until-DH-confirms)
    private bool _castSequenceActive;
    private BuffCategory? _castSequenceCategory;
    private bool _castSequenceRespectUnifiedScope;
    private int _castSequenceCastCount;
    private double _castSequenceStallSince = double.NegativeInfinity;
    private string? _pendingSequenceAutoCancelMessage;
    private string? _activeSequenceBuffId;
    private int _activeSequenceAttemptCount;
    private double _activeSequenceLastAttemptAt = double.NegativeInfinity;
    private double _activeSequencePreAttemptSpellGcdExpiry;
    private double _activeSequencePreAttemptActionGcdExpiry;
    private bool _activeSequenceBaselinePresent;
    private double? _activeSequenceBaselineRemaining;
    private readonly Dictionary<string, int> _sequenceTotalAttemptsByBuffId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _sequenceLastAttemptAtByBuffId = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _skippedBuffIds = new(StringComparer.OrdinalIgnoreCase);
    private string? _lastSequenceNote;

    public BuffHudSnapshot? LastSnapshot => _lastSnapshot;
    public bool IsCastSequenceActive => _castSequenceActive;
    public BuffCategory? ActiveCastSequenceCategory => _castSequenceActive ? _castSequenceCategory : null;
    public string? ActiveSequenceBuffId => _castSequenceActive ? _activeSequenceBuffId : null;
    public int ActiveSequenceAttemptCount => _castSequenceActive ? _activeSequenceAttemptCount : 0;
    public double ActiveSequenceLastAttemptAt => _castSequenceActive ? _activeSequenceLastAttemptAt : double.NegativeInfinity;
    public IReadOnlyCollection<string> SkippedSequenceBuffIds => _skippedBuffIds;
    public string? LastSequenceNote => _lastSequenceNote;

    public static double ResolveEffectiveAnimationDelay(BuffDefinition? definition, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (definition is { CastAnimationOverrideSeconds: > 0.0 })
            return Math.Clamp(definition.CastAnimationOverrideSeconds, 0.0, 6.0);
        return Math.Clamp(settings.CastAnimationDelaySeconds, 0.0, 4.0);
    }

    public static double ResolveEffectivePendingCastGrace(BuffDefinition? definition, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        double anim = ResolveEffectiveAnimationDelay(definition, settings);
        return Math.Max(settings.PendingCastGraceSeconds, anim + 0.5);
    }

    public static bool HasExplicitOrLearnedCastWindup(BuffDefinition? definition, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return definition is { CastAnimationOverrideSeconds: > 0.0 }
            || (double.IsFinite(settings.CastAnimationDelaySeconds) && settings.CastAnimationDelaySeconds > 0.0)
            || definition is { LearnedCastWindupSeconds: > 0.0 };
    }

    public static double ResolveEffectiveCastWindup(BuffDefinition? definition, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        double raw;
        if (definition is { CastAnimationOverrideSeconds: > 0.0 })
            raw = definition.CastAnimationOverrideSeconds;
        else if (double.IsFinite(settings.CastAnimationDelaySeconds) && settings.CastAnimationDelaySeconds > 0.0)
            raw = settings.CastAnimationDelaySeconds;
        else if (definition is { LearnedCastWindupSeconds: > 0.0 })
            raw = definition.LearnedCastWindupSeconds;
        else
            raw = BuffCooldownTracker.DefaultCastWindupBridgeSeconds;

        return Math.Clamp(raw, BuffCooldownTracker.MinCastWindupBridgeSeconds, BuffCooldownTracker.MaxCastWindupBridgeSeconds);
    }

    public (bool Active, string Message) StartOrToggleCastSequence(
        BuffCategory? category,
        double now,
        Settings settings,
        bool respectUnifiedScopeSettings = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        double t = double.IsFinite(now) ? now : 0.0;

        if (_castSequenceActive && _castSequenceCategory == category)
        {
            CancelCastSequence("Cancelled");
            return (false, "Cast sequence cancelled.");
        }

        if (!settings.PluginEnabled)
        {
            CancelCastSequence("Paused");
            return (false, "Buff Bot is paused.");
        }

        if (_lastSnapshot is { SuppressActive: true } suppressed)
        {
            CancelCastSequence(suppressed.SuppressReason);
            return (false, $"Cannot start Cast All ({suppressed.SuppressReason}).");
        }

        if (category == BuffCategory.PreFight)
        {
            ArmPreFight(t, settings.PreFightWindowSeconds);
        }

        _castSequenceActive = true;
        _castSequenceCategory = category;
        _castSequenceRespectUnifiedScope = category is null && respectUnifiedScopeSettings;
        _castSequenceCastCount = 0;
        _castSequenceStallSince = double.NegativeInfinity;
        _pendingSequenceAutoCancelMessage = null;
        ClearActiveSequenceTarget();
        _sequenceTotalAttemptsByBuffId.Clear();
        _sequenceLastAttemptAtByBuffId.Clear();
        _skippedBuffIds.Clear();
        _lastSequenceNote = null;

        string scope = FormatScopeLabel(category);
        return (true, $"Cast {scope} started.");
    }

    public bool CancelCastSequence(string reason = "Cancelled")
    {
        if (!_castSequenceActive)
            return false;

        _castSequenceActive = false;
        _castSequenceCategory = null;
        _castSequenceRespectUnifiedScope = false;
        _castSequenceCastCount = 0;
        _castSequenceStallSince = double.NegativeInfinity;
        _pendingSequenceAutoCancelMessage = null;
        ClearActiveSequenceTarget();
        _sequenceTotalAttemptsByBuffId.Clear();
        _sequenceLastAttemptAtByBuffId.Clear();
        _skippedBuffIds.Clear();
        _lastSequenceNote = reason;
        return true;
    }

    public void RecordSequenceAttemptDispatched(string buffId, double now, BuffCooldownTracker? cooldowns = null)
    {
        if (!_castSequenceActive || string.IsNullOrWhiteSpace(buffId) || !double.IsFinite(now))
            return;

        bool isNewTarget = !string.Equals(_activeSequenceBuffId, buffId, StringComparison.OrdinalIgnoreCase);
        _activeSequenceBuffId = buffId;
        _activeSequenceLastAttemptAt = now;
        _sequenceLastAttemptAtByBuffId[buffId] = now;
        _castSequenceStallSince = double.NegativeInfinity;

        int nextTotal = _sequenceTotalAttemptsByBuffId.TryGetValue(buffId, out int existing) ? existing + 1 : 1;
        _sequenceTotalAttemptsByBuffId[buffId] = nextTotal;
        _activeSequenceAttemptCount = nextTotal;

        _activeSequencePreAttemptSpellGcdExpiry = cooldowns?.LastServerSpellGcdExpiry ?? 0.0;
        _activeSequencePreAttemptActionGcdExpiry = cooldowns?.LastServerActionGcdExpiry ?? 0.0;

        if (isNewTarget)
        {
            _activeSequenceBaselinePresent = _lastMatchedPresent.Contains(buffId);
            _activeSequenceBaselineRemaining = _activeSequenceBaselinePresent && _lastMatchedRemaining.TryGetValue(buffId, out double rem)
                ? rem
                : null;
        }
    }

    public bool ConfirmSequenceAttemptClicked(
        string buffId,
        double now,
        Settings settings,
        BuffCooldownTracker? cooldowns = null,
        BuffDefinition? definition = null,
        ResolvedBuffActionMeta? meta = null,
        bool alreadyLanded = false,
        bool recordWindupBridge = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!_castSequenceActive
            || string.IsNullOrWhiteSpace(buffId)
            || string.IsNullOrWhiteSpace(_activeSequenceBuffId)
            || !string.Equals(_activeSequenceBuffId, buffId, StringComparison.OrdinalIgnoreCase)
            || !double.IsFinite(now))
        {
            return false;
        }

        double attemptStartedAt = _activeSequenceLastAttemptAt;
        _sequenceLastAttemptAtByBuffId.Remove(buffId);
        ClearActiveSequenceTarget();

        if (alreadyLanded)
        {
            cooldowns?.ClearCastWindupBridge(buffId);
            double effectiveAnim = ResolveEffectiveAnimationDelay(definition, settings);
            double castStartMono = double.IsFinite(attemptStartedAt) ? Math.Min(now, attemptStartedAt) : now;
            if (effectiveAnim > 0.0 || settings.GlobalCooldownFloorSeconds > 0.0)
                cooldowns?.RecordGlobalCastStarted(castStartMono, effectiveAnim, settings.GlobalCooldownFloorSeconds);
            _castSequenceCastCount++;
            _castSequenceStallSince = double.NegativeInfinity;
            return true;
        }

        double effectiveGrace = ResolveEffectivePendingCastGrace(definition, settings);
        RecordCastDispatched(
            buffId,
            now,
            effectiveGrace,
            cooldowns,
            definition,
            meta,
            settings.CastAnimationDelaySeconds,
            settings.GlobalCooldownFloorSeconds);

        if (recordWindupBridge && cooldowns is not null)
        {
            double effectiveWindup = ResolveEffectiveCastWindup(definition, settings);
            bool allowServerGcdRelease = !HasExplicitOrLearnedCastWindup(definition, settings);
            uint[] bridgeTimers = BuffCooldownTracker.MergeTimerPropIds(meta?.CooldownTimerPropIds, definition?.LearnedTimerPropIds);
            cooldowns.RecordCastWindupBridge(
                buffId,
                now,
                effectiveWindup,
                bridgeTimers,
                allowServerGcdRelease: allowServerGcdRelease,
                castStartMono: attemptStartedAt);
        }

        return true;
    }

    public bool ConfirmActiveSequenceAttempt(
        double now,
        Settings settings,
        BuffCooldownTracker? cooldowns = null,
        IReadOnlyList<BuffDefinition>? buffs = null,
        IReadOnlyDictionary<string, ResolvedBuffActionMeta>? actionMetadata = null)
    {
        if (!_castSequenceActive || string.IsNullOrWhiteSpace(_activeSequenceBuffId))
            return false;

        string targetId = _activeSequenceBuffId;
        BuffDefinition? def = null;
        if (buffs is not null)
        {
            for (int i = 0; i < buffs.Count; i++)
            {
                if (buffs[i] is not null && string.Equals(buffs[i].Id, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    def = buffs[i].Normalize();
                    break;
                }
            }
        }

        ResolvedBuffActionMeta? meta = null;
        actionMetadata?.TryGetValue(targetId, out meta);
        return ConfirmSequenceAttemptClicked(targetId, now, settings, cooldowns, def, meta, alreadyLanded: false);
    }

    private void ClearActiveSequenceTarget()
    {
        _activeSequenceBuffId = null;
        _activeSequenceAttemptCount = 0;
        _activeSequenceLastAttemptAt = double.NegativeInfinity;
        _activeSequencePreAttemptSpellGcdExpiry = 0.0;
        _activeSequencePreAttemptActionGcdExpiry = 0.0;
        _activeSequenceBaselinePresent = false;
        _activeSequenceBaselineRemaining = null;
    }

    public bool TryStepCastSequence(
        Settings settings,
        double now,
        out QueuedBuffItem? nextToCast,
        out string? completionMessage)
    {
        ArgumentNullException.ThrowIfNull(settings);
        nextToCast = null;
        completionMessage = null;

        if (_pendingSequenceAutoCancelMessage is not null)
        {
            completionMessage = _pendingSequenceAutoCancelMessage;
            _pendingSequenceAutoCancelMessage = null;
            return false;
        }

        if (!_castSequenceActive)
            return false;

        double t = double.IsFinite(now) ? now : 0.0;

        if (!settings.PluginEnabled)
        {
            CancelCastSequence("Paused");
            completionMessage = "Cast All stopped (Paused).";
            return false;
        }

        if (_lastSnapshot is null)
            return false;

        if (_lastSnapshot.SuppressActive)
        {
            string reason = string.IsNullOrWhiteSpace(_lastSnapshot.SuppressReason) ? "Suppressed" : _lastSnapshot.SuppressReason;
            CancelCastSequence(reason);
            completionMessage = $"Cast All stopped ({reason}).";
            return false;
        }

        if (_castSequenceCategory == BuffCategory.PreFight && !_lastSnapshot.PreFightArmed)
        {
            CancelCastSequence("Pre-Fight ended");
            completionMessage = "Cast Pre-Fight stopped (Pre-Fight window ended).";
            return false;
        }

        double retryInterval = double.IsFinite(settings.CastRetryIntervalSeconds)
            ? Math.Clamp(settings.CastRetryIntervalSeconds, 0.25, 2.0)
            : Settings.DefaultCastRetryIntervalSeconds;
        int maxRetries = Math.Clamp(settings.MaxRetriesPerBuff, 2, 30);

        // Complete immediately if every unskipped buff in scope is already Active/Snoozed (no need to wait on post-cast GCD when 0 buffs remain).
        bool anyRemainingInScope = false;
        for (int i = 0; i < _lastSnapshot.Queue.Length; i++)
        {
            var qDef = _lastSnapshot.Queue[i].Status.Definition;
            if (MatchesCastSequenceFilter(qDef.Category, _castSequenceCategory, _lastSnapshot.PreFightArmed, _castSequenceRespectUnifiedScope, settings)
                && !_skippedBuffIds.Contains(qDef.Id))
            {
                anyRemainingInScope = true;
                break;
            }
        }

        if (!anyRemainingInScope)
        {
            int castCount = _castSequenceCastCount;
            int skippedCount = _skippedBuffIds.Count;
            BuffCategory? completedCategory = _castSequenceCategory;
            string scopeName = FormatScopeLabel(completedCategory);
            string? note = _lastSequenceNote;
            CancelCastSequence("Complete");
            if (skippedCount > 0 && castCount > 0)
                completionMessage = string.Create(CultureInfo.InvariantCulture, $"Cast {scopeName} complete ({castCount} cast, {skippedCount} skipped).");
            else if (skippedCount > 0)
                completionMessage = note ?? string.Create(CultureInfo.InvariantCulture, $"Cast {scopeName} complete ({skippedCount} skipped).");
            else if (castCount > 0)
                completionMessage = string.Create(CultureInfo.InvariantCulture, $"Cast {scopeName} complete ({castCount} cast).");
            else
                completionMessage = completedCategory is null
                    ? "All buffs active."
                    : $"All {scopeName.ToLowerInvariant()} buffs active.";
            return false;
        }

        // Wait if known server GCD, casting/effect stage, progress bar, or post-confirm animation gate is active.
        if (_lastCooldowns is not null)
        {
            var gate = _lastCooldowns.EvaluateGlobalCastGate(t);
            if (!gate.CanCastNow)
                return false;
        }

        // Re-check what is most urgent right now in priority order (0..N-1):
        // never lock onto a lower-priority buff if a higher-priority buff just became Missing/Expiring & Ready,
        // while enforcing per-buff retryInterval spacing and MaxRetriesPerBuff cap.
        int totalInScope = 0;
        int pendingInScope = 0;
        bool waitingOnTopReadyRetry = false;
        QueuedBuffItem? firstReady = null;
        QueuedBuffItem? firstBlocked = null;

        for (int i = 0; i < _lastSnapshot.Queue.Length; i++)
        {
            var item = _lastSnapshot.Queue[i];
            if (!MatchesCastSequenceFilter(item.Status.Definition.Category, _castSequenceCategory, _lastSnapshot.PreFightArmed, _castSequenceRespectUnifiedScope, settings))
                continue;
            if (_skippedBuffIds.Contains(item.Status.Definition.Id))
                continue;

            if (item.Status.Readiness == CastReadinessKind.PendingCast || item.Status.State == BuffStateKind.PendingCast)
            {
                totalInScope++;
                pendingInScope++;
                continue;
            }

            if (item.IsActionableNow && item.Status.Readiness == CastReadinessKind.Ready)
            {
                string buffId = item.Status.Definition.Id;
                int prevAttempts = _sequenceTotalAttemptsByBuffId.TryGetValue(buffId, out int a) ? a : 0;
                bool hasLastAttempt = _sequenceLastAttemptAtByBuffId.TryGetValue(buffId, out double lastAttemptAt);
                double sinceLast = hasLastAttempt ? (t - lastAttemptAt) : double.PositiveInfinity;

                if (prevAttempts >= maxRetries)
                {
                    if (sinceLast < retryInterval)
                    {
                        totalInScope++;
                        if (firstReady is null)
                            waitingOnTopReadyRetry = true;
                        continue;
                    }

                    _skippedBuffIds.Add(buffId);
                    _lastSequenceNote = string.Create(
                        CultureInfo.InvariantCulture,
                        $"Skipped {item.Status.Definition.DisplayName} (unconfirmed after {maxRetries} tries)");
                    if (string.Equals(_activeSequenceBuffId, buffId, StringComparison.OrdinalIgnoreCase))
                        ClearActiveSequenceTarget();
                    continue;
                }

                totalInScope++;
                if (firstReady is null && !waitingOnTopReadyRetry)
                {
                    if (sinceLast < retryInterval)
                    {
                        // The single most urgent Ready buff right now was just attempted within retryInterval;
                        // wait for DH confirmation/retry spacing rather than jumping to a lower-priority buff.
                        waitingOnTopReadyRetry = true;
                    }
                    else
                    {
                        firstReady = item;
                    }
                }
                continue;
            }

            totalInScope++;
            firstBlocked ??= item;
        }

        if (totalInScope == 0)
        {
            int castCount = _castSequenceCastCount;
            int skippedCount = _skippedBuffIds.Count;
            BuffCategory? completedCategory = _castSequenceCategory;
            string scopeName = FormatScopeLabel(completedCategory);
            string? note = _lastSequenceNote;
            CancelCastSequence("Complete");
            if (skippedCount > 0 && castCount > 0)
                completionMessage = string.Create(CultureInfo.InvariantCulture, $"Cast {scopeName} complete ({castCount} cast, {skippedCount} skipped).");
            else if (skippedCount > 0)
                completionMessage = note ?? string.Create(CultureInfo.InvariantCulture, $"Cast {scopeName} complete ({skippedCount} skipped).");
            else if (castCount > 0)
                completionMessage = string.Create(CultureInfo.InvariantCulture, $"Cast {scopeName} complete ({castCount} cast).");
            else
                completionMessage = completedCategory is null
                    ? "All buffs active."
                    : $"All {scopeName.ToLowerInvariant()} buffs active.";
            return false;
        }

        if (firstReady is not null)
        {
            _castSequenceStallSince = double.NegativeInfinity;
            nextToCast = firstReady;
            return true;
        }

        if (waitingOnTopReadyRetry || pendingInScope > 0)
        {
            _castSequenceStallSince = double.NegativeInfinity;
            return false;
        }

        if (!double.IsFinite(_castSequenceStallSince))
            _castSequenceStallSince = t;

        if ((t - _castSequenceStallSince) >= CastSequenceStallTimeoutSeconds)
        {
            int castCount = _castSequenceCastCount;
            string blockReason = firstBlocked?.ReasonText ?? "Blocked";
            string scopeName = FormatScopeLabel(_castSequenceCategory);
            CancelCastSequence("Stalled");
            completionMessage = castCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $"Cast {scopeName} stopped after {castCount} cast ({blockReason}).")
                : $"Cast {scopeName} stopped ({blockReason}).";
            return false;
        }

        return false;
    }

    public void ArmPreFight(double now, double windowSeconds)
    {
        if (!double.IsFinite(now))
            return;

        double clamped = double.IsFinite(windowSeconds) ? Math.Clamp(windowSeconds, 1.0, 300.0) : 30.0;
        _preFightArmedUntil = now + clamped;
    }

    public void CancelPreFight() => _preFightArmedUntil = 0.0;

    public double GetPreFightRemaining(double now) =>
        double.IsFinite(now) && _preFightArmedUntil > now ? _preFightArmedUntil - now : 0.0;

    public bool IsPreFightArmed(double now) => GetPreFightRemaining(now) > 0.0;

    public void RecordCastDispatched(
        string buffId,
        double now,
        double graceSeconds,
        BuffCooldownTracker? cooldowns = null,
        BuffDefinition? definition = null,
        ResolvedBuffActionMeta? meta = null,
        double animationDelaySeconds = 0.0,
        double gcdFloorSeconds = 0.0)
    {
        if (string.IsNullOrWhiteSpace(buffId) || !double.IsFinite(now))
            return;

        double effectiveAnim = definition is { CastAnimationOverrideSeconds: > 0.0 }
            ? Math.Clamp(definition.CastAnimationOverrideSeconds, 0.0, 6.0)
            : (double.IsFinite(animationDelaySeconds) && animationDelaySeconds > 0.0
                ? Math.Clamp(animationDelaySeconds, 0.0, 6.0)
                : 0.0);

        double effectiveGrace = effectiveAnim > 0.0
            ? Math.Max(graceSeconds, effectiveAnim + 0.5)
            : graceSeconds;

        cooldowns?.RecordPendingCast(buffId, now, effectiveGrace);

        if (effectiveAnim > 0.0 || (double.IsFinite(gcdFloorSeconds) && gcdFloorSeconds > 0.0))
        {
            cooldowns?.RecordGlobalCastStarted(now, effectiveAnim, gcdFloorSeconds);
        }

        if (_castSequenceActive)
        {
            _castSequenceCastCount++;
            _castSequenceStallSince = double.NegativeInfinity;
        }

        if (_lastMatchedPresent.Contains(buffId))
            _pendingBaselineRemaining[buffId] = _lastMatchedRemaining.TryGetValue(buffId, out double rem) ? rem : null;
        else
            _pendingBaselineRemaining[buffId] = null;

        if (cooldowns is not null && definition is not null)
        {
            uint resolvedDid = definition.ActionDid > 0
                ? definition.ActionDid
                : (meta?.ResolvedActionDid ?? 0u);

            if (definition.CooldownOverrideSeconds > 0.0)
            {
                cooldowns.RecordLocalCooldown(definition.Hotbar, definition.Slot, resolvedDid, definition.CooldownOverrideSeconds, now);
            }
        }
    }

    public void Reset()
    {
        _previousStates.Clear();
        _pendingBaselineRemaining.Clear();
        _lastMatchedRemaining.Clear();
        _lastMatchedPresent.Clear();
        _preFightArmedUntil = 0.0;
        _essentialNewlyExpiredAt = double.NegativeInfinity;
        _lastSnapshot = null;
        _lastCooldowns = null;
        CancelCastSequence("Reset");
        _pendingSequenceAutoCancelMessage = null;
    }

    public BuffHudSnapshot Evaluate(
        IReadOnlyList<BuffDefinition>? buffs,
        IReadOnlyList<ActiveBuffObservation>? activeEffects,
        Settings settings,
        BuffCooldownTracker cooldowns,
        bool inTown,
        bool isDead,
        double monotonicNow,
        IReadOnlyDictionary<string, ResolvedBuffActionMeta>? actionMetadata = null,
        int? currentSelfSp = null,
        bool characterHasExtend = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(cooldowns);

        _lastCooldowns = cooldowns;
        double now = double.IsFinite(monotonicNow) ? monotonicNow : 0.0;

        bool suppressActive = false;
        string suppressReason = "";
        if (!settings.PluginEnabled)
        {
            suppressActive = true;
            suppressReason = "Paused";
        }
        else if (settings.SuppressWhileDead && isDead)
        {
            suppressActive = true;
            suppressReason = "Dead";
        }
        else if (settings.SuppressInTown && inTown)
        {
            suppressActive = true;
            suppressReason = "In Town";
        }

        double preFightRem = GetPreFightRemaining(now);
        bool preFightArmed = preFightRem > 0.0;
        if (!preFightArmed && _preFightArmedUntil > 0.0)
            _preFightArmedUntil = 0.0;

        if (_castSequenceActive && suppressActive)
        {
            CancelCastSequence(suppressReason);
            _pendingSequenceAutoCancelMessage = $"Cast All stopped ({suppressReason}).";
        }
        else if (_castSequenceActive && _castSequenceCategory == BuffCategory.PreFight && !preFightArmed)
        {
            CancelCastSequence("Pre-Fight ended");
            _pendingSequenceAutoCancelMessage = "Cast Pre-Fight stopped (Pre-Fight window ended).";
        }

        var statuses = new List<BuffRuntimeStatus>(buffs?.Count ?? 0);
        var queueCandidates = new List<(BuffRuntimeStatus Status, int ListOrder)>(buffs?.Count ?? 0);

        int totalEnabled = 0;
        int activeCount = 0;
        int essentialMissing = 0;
        int optionalMissing = 0;
        int preFightMissing = 0;
        bool anyEssentialNewlyExpired = false;

        var nextStates = new Dictionary<string, BuffStateKind>(StringComparer.OrdinalIgnoreCase);
        _lastMatchedPresent.Clear();
        _lastMatchedRemaining.Clear();

        if (buffs is not null)
        {
            for (int i = 0; i < buffs.Count; i++)
            {
                var raw = buffs[i];
                if (raw is null || !raw.Enabled)
                    continue;

                var def = raw.Normalize();
                totalEnabled++;

                ResolvedBuffActionMeta? meta = null;
                actionMetadata?.TryGetValue(def.Id, out meta);

                bool hasMatch = BuffEffectMatcher.TryMatchActiveEffect(def, activeEffects, out var matched, meta);
                double? remSeconds = hasMatch ? NormalizeNullableSeconds(matched!.RemainingSeconds) : null;
                double? durSeconds = hasMatch ? NormalizeNullableSeconds(matched!.DurationSeconds) : null;
                bool isPermanent = hasMatch && matched!.IsPermanent;
                bool isPaused = hasMatch && matched!.IsPaused;
                int ablative = hasMatch ? Math.Max(0, matched!.AblativeReduction) : 0;
                string matchedName = hasMatch ? (matched!.Name ?? "") : "";

                // Protect active toggles/stances/imbues/shrouds/Epic Destiny mantles (0x10001D47 on selfEntity):
                // recasting an already-ON toggle turns it OFF, so treat it as Active (Permanent)!
                if (!hasMatch && meta is { IsToggleActiveOnEntity: true })
                {
                    hasMatch = true;
                    remSeconds = null;
                    durSeconds = null;
                    isPermanent = true;
                    isPaused = false;
                    ablative = 0;
                    matchedName = def.DisplayName;
                }

                if (hasMatch)
                {
                    _lastMatchedPresent.Add(def.Id);
                    if (remSeconds.HasValue)
                        _lastMatchedRemaining[def.Id] = remSeconds.Value;
                }

                // Auto-confirm active CastSequence retry target ONLY on genuine server/engine acceptance:
                // (a) buff landed/refreshed, (b) server casting/progress bar active,
                // (d) post-attempt hydrated server GCD jumped or buff's personal/learned cooldown timer became active (> 0.05s).
                if (_castSequenceActive
                    && !suppressActive
                    && !string.IsNullOrWhiteSpace(_activeSequenceBuffId)
                    && string.Equals(_activeSequenceBuffId, def.Id, StringComparison.OrdinalIgnoreCase))
                {
                    bool landedNow = HasSequenceAttemptLanded(hasMatch, isPermanent, remSeconds);
                    if (landedNow)
                    {
                        ConfirmSequenceAttemptClicked(def.Id, now, settings, cooldowns, def, meta, alreadyLanded: true, recordWindupBridge: false);
                    }
                    else if (cooldowns.IsActivelyCasting(now))
                    {
                        ConfirmSequenceAttemptClicked(def.Id, now, settings, cooldowns, def, meta, alreadyLanded: false, recordWindupBridge: true);
                    }
                    else
                    {
                        bool confirmedByServerGcd = false;
                        bool confirmedByPersonalTimer = false;
                        bool hasPostAttemptGlobalHydration = double.IsFinite(_activeSequenceLastAttemptAt)
                            && double.IsFinite(cooldowns.LastGlobalHydratedSampleMono)
                            && cooldowns.LastGlobalHydratedSampleMono > _activeSequenceLastAttemptAt;
                        if (hasPostAttemptGlobalHydration
                            && cooldowns.HasActiveServerGcdJump(_activeSequencePreAttemptSpellGcdExpiry, _activeSequencePreAttemptActionGcdExpiry, now))
                        {
                            confirmedByServerGcd = true;
                        }

                        if (!confirmedByServerGcd
                            && double.IsFinite(_activeSequenceLastAttemptAt)
                            && double.IsFinite(cooldowns.LastHydratedServerSampleMono)
                            && cooldowns.LastHydratedServerSampleMono > _activeSequenceLastAttemptAt)
                        {
                            cooldowns.EvaluateReadiness(def, meta, currentSelfSp, now, out double probeCdRem, out _, out _, out _);
                            if (probeCdRem > BuffCooldownTracker.ServerCooldownEpsilonSeconds)
                                confirmedByPersonalTimer = true;
                        }

                        if (confirmedByServerGcd || confirmedByPersonalTimer)
                        {
                            // For unlearned casts where shared server GCD is already active, hand off directly to server GCD;
                            // for off-GCD personal-timer abilities OR learned slow casts, keep the windup bridge active until buff lands or windup elapses!
                            bool armBridge = !confirmedByServerGcd || HasExplicitOrLearnedCastWindup(def, settings);
                            ConfirmSequenceAttemptClicked(def.Id, now, settings, cooldowns, def, meta, alreadyLanded: false, recordWindupBridge: armBridge);
                        }
                    }
                }

                // Clear PendingCast and post-confirm cast-windup bridge immediately if the buff just landed or refreshed.
                bool hasPendingOrBridge = cooldowns.GetPendingCastRemaining(def.Id, now) > 0.0
                    || cooldowns.IsCastWindupBridgeActiveFor(def.Id, now);
                if (hasPendingOrBridge && HasBuffLanded(def.Id, hasMatch, isPermanent, remSeconds))
                {
                    cooldowns.ClearPendingCast(def.Id);
                    cooldowns.ClearCastWindupBridge(def.Id);
                    cooldowns.ConfirmSpeculativeCooldown(def.Id);
                    _pendingBaselineRemaining.Remove(def.Id);
                }

                // If a previously-recorded PendingCast expired without the buff landing (e.g. interrupted cast),
                // clear its speculative local cooldown so it re-queues as Ready after grace instead of locking out.
                if (_pendingBaselineRemaining.ContainsKey(def.Id) && cooldowns.GetPendingCastRemaining(def.Id, now) <= 0.0)
                {
                    if (HasBuffLanded(def.Id, hasMatch, isPermanent, remSeconds))
                        cooldowns.ConfirmSpeculativeCooldown(def.Id);
                    else
                        cooldowns.ClearSpeculativeCooldown(def.Id);
                    _pendingBaselineRemaining.Remove(def.Id);
                }

                CastReadinessKind readiness = cooldowns.EvaluateReadiness(
                    def,
                    meta,
                    currentSelfSp,
                    now,
                    out double cdRem,
                    out int? chargesRem,
                    out double snoozeRem,
                    out double pendingRem);

                double earlyRefresh = ResolveEarlyRefreshSeconds(def, durSeconds, settings);
                bool isHealthyActive = hasMatch
                    && (isPermanent || isPaused || (remSeconds.HasValue && remSeconds.Value > earlyRefresh));

                BuffStateKind state;
                if (suppressActive)
                {
                    state = BuffStateKind.Suppressed;
                }
                else if (snoozeRem > 0.0)
                {
                    state = BuffStateKind.Snoozed;
                }
                else if (isHealthyActive)
                {
                    state = BuffStateKind.Active;
                }
                else if (pendingRem > 0.0)
                {
                    state = BuffStateKind.PendingCast;
                }
                else if (!hasMatch)
                {
                    state = BuffStateKind.Missing;
                }
                else if (remSeconds.HasValue && remSeconds.Value <= 0.0)
                {
                    state = BuffStateKind.Missing;
                }
                else if (remSeconds.HasValue && remSeconds.Value <= earlyRefresh)
                {
                    state = BuffStateKind.Expiring;
                }
                else
                {
                    state = BuffStateKind.Active;
                }

                var status = new BuffRuntimeStatus(
                    def,
                    state,
                    readiness,
                    remSeconds,
                    durSeconds,
                    isPermanent,
                    ablative,
                    cdRem,
                    chargesRem,
                    snoozeRem,
                    pendingRem,
                    matchedName,
                    isPaused);

                statuses.Add(status);
                nextStates[def.Id] = state;

                if (state == BuffStateKind.Active)
                    activeCount++;

                if (suppressActive || state is BuffStateKind.Active or BuffStateKind.Snoozed)
                    continue;

                if (def.Category == BuffCategory.PreFight && !preFightArmed)
                    continue;

                switch (def.Category)
                {
                    case BuffCategory.Essential:
                        essentialMissing++;
                        if (state == BuffStateKind.Missing
                            && (!_previousStates.TryGetValue(def.Id, out var prevState) || prevState != BuffStateKind.Missing))
                        {
                            anyEssentialNewlyExpired = true;
                        }
                        break;
                    case BuffCategory.Optional:
                        optionalMissing++;
                        break;
                    case BuffCategory.PreFight:
                        preFightMissing++;
                        break;
                }

                queueCandidates.Add((status, i));
            }
        }

        _previousStates.Clear();
        foreach (var kv in nextStates)
            _previousStates[kv.Key] = kv.Value;

        if (anyEssentialNewlyExpired)
            _essentialNewlyExpiredAt = now;

        if (suppressActive || essentialMissing == 0)
            _essentialNewlyExpiredAt = double.NegativeInfinity;

        queueCandidates.Sort(CompareQueueEntries);

        var queue = new QueuedBuffItem[queueCandidates.Count];
        QueuedBuffItem? firstActionable = null;
        for (int i = 0; i < queueCandidates.Count; i++)
        {
            var st = queueCandidates[i].Status;
            bool actionable = st.Readiness == CastReadinessKind.Ready;
            string reason = FormatQueueReason(st);
            var item = new QueuedBuffItem(st, i, actionable, reason);
            queue[i] = item;
            if (firstActionable is null && actionable)
                firstActionable = item;
        }

        QueuedBuffItem? primary = firstActionable ?? (queue.Length > 0 ? queue[0] : null);

        bool shouldPulse = false;
        double pulseAlpha = 0.0;
        if (!suppressActive && essentialMissing > 0 && double.IsFinite(_essentialNewlyExpiredAt))
        {
            double elapsed = now - _essentialNewlyExpiredAt;
            if (elapsed >= 0.0 && elapsed < PulseDurationSeconds)
            {
                shouldPulse = true;
                double phase = (elapsed % PulseCycleSeconds) / PulseCycleSeconds;
                double wave = 0.5 - 0.5 * Math.Cos(phase * 2.0 * Math.PI);
                pulseAlpha = PulseMinAlpha + (PulseMaxAlpha - PulseMinAlpha) * wave;
            }
        }

        var globalGate = cooldowns.EvaluateGlobalCastGate(now);
        double globalCooldownRem = cooldowns.GetGlobalCooldownRemaining(now);
        bool isActivelyCasting = cooldowns.IsActivelyCasting(now);

        CastSequenceState? castSequenceState = null;
        if (_castSequenceActive)
        {
            int remainingInScope = 0;
            for (int i = 0; i < queue.Length; i++)
            {
                var qDef = queue[i].Status.Definition;
                if (MatchesCastSequenceFilter(qDef.Category, _castSequenceCategory, preFightArmed, _castSequenceRespectUnifiedScope, settings)
                    && !_skippedBuffIds.Contains(qDef.Id))
                {
                    remainingInScope++;
                }
            }

            int totalPlanned = Math.Max(1, _castSequenceCastCount + remainingInScope);
            string seqStatus;
            if (!globalGate.CanCastNow)
            {
                seqStatus = string.Create(CultureInfo.InvariantCulture, $"Casting {_castSequenceCastCount}/{totalPlanned} • {globalGate.Reason}");
            }
            else if (!string.IsNullOrWhiteSpace(_activeSequenceBuffId) && _activeSequenceAttemptCount > 0)
            {
                int maxRetries = Math.Clamp(settings.MaxRetriesPerBuff, 2, 30);
                seqStatus = string.Create(CultureInfo.InvariantCulture, $"Casting {_castSequenceCastCount}/{totalPlanned} • Try {_activeSequenceAttemptCount}/{maxRetries}");
            }
            else if (remainingInScope > 0)
            {
                seqStatus = string.Create(CultureInfo.InvariantCulture, $"Casting {_castSequenceCastCount}/{totalPlanned} • {FormatScopeLabel(_castSequenceCategory)}");
            }
            else
            {
                seqStatus = string.Create(CultureInfo.InvariantCulture, $"Casting {_castSequenceCastCount}/{totalPlanned}");
            }

            double nextWait = !globalGate.CanCastNow
                ? globalGate.WaitSeconds
                : (!string.IsNullOrWhiteSpace(_activeSequenceBuffId) && double.IsFinite(_activeSequenceLastAttemptAt)
                    ? Math.Max(0.0, (_activeSequenceLastAttemptAt + Math.Clamp(settings.CastRetryIntervalSeconds, 0.25, 2.0)) - now)
                    : 0.0);

            castSequenceState = new CastSequenceState(
                Active: true,
                CategoryFilter: _castSequenceCategory,
                CastCount: _castSequenceCastCount,
                RemainingCount: remainingInScope,
                StatusText: seqStatus,
                NextCastWaitSeconds: nextWait);
        }

        int hudQueueCount = essentialMissing + preFightMissing + (settings.ShowOptionalOnHud ? optionalMissing : 0);
        bool visible = settings.PluginEnabled
            && settings.HudEnabled
            && !suppressActive
            && totalEnabled > 0
            && (!settings.AutoHideWhenAllActive || hudQueueCount > 0 || _castSequenceActive);

        string statusLine = BuildStatusLine(
            suppressActive,
            suppressReason,
            totalEnabled,
            activeCount,
            essentialMissing,
            optionalMissing,
            preFightArmed,
            preFightMissing,
            preFightRem);

        var snapshot = new BuffHudSnapshot(
            visible,
            suppressActive,
            suppressReason,
            preFightArmed,
            preFightRem,
            primary,
            queue,
            statuses.ToArray(),
            totalEnabled,
            activeCount,
            essentialMissing,
            optionalMissing,
            preFightMissing,
            _essentialNewlyExpiredAt,
            shouldPulse,
            pulseAlpha,
            statusLine,
            globalCooldownRem,
            isActivelyCasting,
            castSequenceState,
            characterHasExtend);

        _lastSnapshot = snapshot;
        return snapshot;
    }

    public CastSelectionResult SelectNextCastable(BuffCategory? categoryFilter, Settings settings, double now) =>
        SelectNextCastable(_lastSnapshot, categoryFilter, settings, now);

    public CastSelectionResult SelectNextCastable(
        BuffHudSnapshot? snapshot,
        BuffCategory? categoryFilter,
        Settings settings,
        double now)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (snapshot is null)
            return new CastSelectionResult(null, "No buff snapshot available");

        if (snapshot.SuppressActive)
            return new CastSelectionResult(null, snapshot.SuppressReason);

        if (categoryFilter == BuffCategory.PreFight && !snapshot.PreFightArmed)
            return new CastSelectionResult(null, "Pre-fight window not armed");

        if (settings.RespectGlobalCooldownOnSingleCast && _lastCooldowns is not null)
        {
            var gate = _lastCooldowns.EvaluateGlobalCastGate(now);
            if (!gate.CanCastNow)
                return new CastSelectionResult(null, $"Waiting on {gate.Reason}");
        }

        QueuedBuffItem? firstBlocked = null;
        for (int i = 0; i < snapshot.Queue.Length; i++)
        {
            var item = snapshot.Queue[i];
            var cat = item.Status.Definition.Category;

            if (!MatchesCategoryFilter(cat, categoryFilter, snapshot.PreFightArmed, settings))
                continue;

            if (item.IsActionableNow && item.Status.Readiness == CastReadinessKind.Ready)
                return new CastSelectionResult(item, "Ready");

            firstBlocked ??= item;
        }

        if (firstBlocked is not null)
            return new CastSelectionResult(null, firstBlocked.ReasonText);

        return categoryFilter switch
        {
            BuffCategory.Essential => new CastSelectionResult(null, "All core buffs active"),
            BuffCategory.Optional => new CastSelectionResult(null, "All secondary buffs active"),
            BuffCategory.PreFight => new CastSelectionResult(null, "All pre-fight buffs active"),
            _ => new CastSelectionResult(null, "All buffs active")
        };
    }

    private bool HasSequenceAttemptLanded(bool hasMatch, bool isPermanent, double? remainingSeconds)
    {
        if (!hasMatch)
            return false;

        if (!_activeSequenceBaselinePresent || _activeSequenceBaselineRemaining is null)
            return isPermanent || (remainingSeconds is double r && r > 0.0);

        if (isPermanent)
            return true;

        return remainingSeconds is double cur && cur > _activeSequenceBaselineRemaining.Value + 0.75;
    }

    private bool HasBuffLanded(string buffId, bool hasMatch, bool isPermanent, double? remainingSeconds)
    {
        if (!hasMatch)
            return false;

        if (!_pendingBaselineRemaining.TryGetValue(buffId, out double? baseline))
            return isPermanent || (remainingSeconds is double r && r > 0.0);

        if (baseline is null)
            return isPermanent || (remainingSeconds is double r && r > 0.0);

        if (isPermanent)
            return true;

        return remainingSeconds is double cur && cur > baseline.Value + 0.75;
    }

    public static double ResolveEarlyRefreshSeconds(BuffDefinition def, double? durationSeconds, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(settings);

        if (def.EarlyRefreshSeconds > 0.0)
            return def.EarlyRefreshSeconds;

        if (durationSeconds is double dur && dur >= LongBuffDurationThresholdSeconds)
            return settings.LongBuffEarlyRefreshSeconds;

        return settings.EarlyRefreshSeconds;
    }

    private static double? NormalizeNullableSeconds(double? value) =>
        value is double v && double.IsFinite(v) ? Math.Max(0.0, v) : null;

    private static int CategoryOrder(BuffCategory category) => category switch
    {
        BuffCategory.Essential => 0,
        BuffCategory.PreFight => 1,
        BuffCategory.Optional => 2,
        _ => 3
    };

    private static int StateOrder(BuffStateKind state) => state switch
    {
        BuffStateKind.Missing => 0,
        BuffStateKind.Expiring => 1,
        BuffStateKind.PendingCast => 2,
        _ => 3
    };

    private static int CompareQueueEntries(
        (BuffRuntimeStatus Status, int ListOrder) a,
        (BuffRuntimeStatus Status, int ListOrder) b)
    {
        int catCmp = CategoryOrder(a.Status.Definition.Category).CompareTo(CategoryOrder(b.Status.Definition.Category));
        if (catCmp != 0)
            return catCmp;

        int stateCmp = StateOrder(a.Status.State).CompareTo(StateOrder(b.Status.State));
        if (stateCmp != 0)
            return stateCmp;

        if (a.Status.State == BuffStateKind.Expiring && b.Status.State == BuffStateKind.Expiring)
        {
            double remA = a.Status.RemainingSeconds ?? double.MaxValue;
            double remB = b.Status.RemainingSeconds ?? double.MaxValue;
            int remCmp = remA.CompareTo(remB);
            if (remCmp != 0)
                return remCmp;
        }

        return a.ListOrder.CompareTo(b.ListOrder);
    }

    private static bool MatchesCastSequenceFilter(
        BuffCategory category,
        BuffCategory? filter,
        bool preFightArmed,
        bool respectUnifiedScope,
        Settings settings)
    {
        if (filter.HasValue)
            return category == filter.Value;

        if (respectUnifiedScope)
            return MatchesCategoryFilter(category, null, preFightArmed, settings);

        return category switch
        {
            BuffCategory.Essential => true,
            BuffCategory.Optional => true,
            BuffCategory.PreFight => preFightArmed,
            _ => false
        };
    }

    private static bool MatchesCategoryFilter(
        BuffCategory category,
        BuffCategory? filter,
        bool preFightArmed,
        Settings settings)
    {
        if (filter.HasValue)
            return category == filter.Value;

        return category switch
        {
            BuffCategory.Essential => true,
            BuffCategory.PreFight => preFightArmed && settings.UnifiedHotkeyIncludesPreFightWhenArmed,
            BuffCategory.Optional => settings.UnifiedHotkeyIncludesOptional,
            _ => false
        };
    }

    private static string FormatQueueReason(BuffRuntimeStatus status) => status.Readiness switch
    {
        CastReadinessKind.Ready => status.State == BuffStateKind.Missing
            ? "Missing"
            : string.Create(CultureInfo.InvariantCulture, $"Expiring ({TabularMetrics.FormatRemainingCompact(status.RemainingSeconds, status.IsPermanent)})"),
        CastReadinessKind.PendingCast => string.Create(CultureInfo.InvariantCulture, $"Casting ({status.PendingCastRemainingSeconds:0.0}s)"),
        CastReadinessKind.OnCooldown => string.Create(CultureInfo.InvariantCulture, $"Cooldown ({status.CooldownRemainingSeconds:0.0}s)"),
        CastReadinessKind.CooldownUnreadable => "Cooldown unreadable",
        CastReadinessKind.NoCharges => "No charges",
        CastReadinessKind.LowSpellPoints => "Low SP",
        CastReadinessKind.Snoozed => string.Create(CultureInfo.InvariantCulture, $"Snoozed ({status.SnoozeRemainingSeconds:0.0}s)"),
        CastReadinessKind.Unconfigured => "Not bound",
        _ => "Unavailable"
    };

    private static string BuildStatusLine(
        bool suppressActive,
        string suppressReason,
        int totalEnabled,
        int activeCount,
        int essentialMissing,
        int optionalMissing,
        bool preFightArmed,
        int preFightMissing,
        double preFightRem)
    {
        if (suppressActive)
            return suppressReason;

        if (totalEnabled == 0)
            return "No buffs tracked";

        if (essentialMissing == 0 && preFightMissing == 0 && optionalMissing == 0)
            return string.Create(CultureInfo.InvariantCulture, $"All active ({activeCount}/{totalEnabled})");

        if (preFightArmed)
            return string.Create(CultureInfo.InvariantCulture, $"Core {essentialMissing} | Prep {preFightMissing} ({preFightRem:0.0}s) | Opt {optionalMissing}");

        return string.Create(CultureInfo.InvariantCulture, $"Core {essentialMissing} | Opt {optionalMissing}");
    }

    private static string FormatScopeLabel(BuffCategory? category) => category switch
    {
        BuffCategory.Essential => "Core",
        BuffCategory.Optional => "Secondary",
        BuffCategory.PreFight => "Pre-Fight",
        _ => "All"
    };
}
