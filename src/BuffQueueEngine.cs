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

    private readonly Dictionary<string, BuffStateKind> _previousStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double?> _pendingBaselineRemaining = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lastMatchedRemaining = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _lastMatchedPresent = new(StringComparer.OrdinalIgnoreCase);

    private double _preFightArmedUntil;
    private double _essentialNewlyExpiredAt = double.NegativeInfinity;
    private BuffHudSnapshot? _lastSnapshot;

    public BuffHudSnapshot? LastSnapshot => _lastSnapshot;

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
        ResolvedBuffActionMeta? meta = null)
    {
        if (string.IsNullOrWhiteSpace(buffId) || !double.IsFinite(now))
            return;

        cooldowns?.RecordPendingCast(buffId, now, graceSeconds);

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
            else if (meta is { KnownCooldownSeconds: > 0.0 })
            {
                cooldowns.RecordSpeculativeCooldown(buffId, definition.Hotbar, definition.Slot, resolvedDid, meta.KnownCooldownSeconds, now);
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
        int? currentSelfSp = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(cooldowns);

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

                bool hasMatch = BuffEffectMatcher.TryMatchActiveEffect(def, activeEffects, out var matched);
                double? remSeconds = hasMatch ? NormalizeNullableSeconds(matched!.RemainingSeconds) : null;
                double? durSeconds = hasMatch ? NormalizeNullableSeconds(matched!.DurationSeconds) : null;
                bool isPermanent = hasMatch && matched!.IsPermanent;
                bool isPaused = hasMatch && matched!.IsPaused;
                int ablative = hasMatch ? Math.Max(0, matched!.AblativeReduction) : 0;
                string matchedName = hasMatch ? (matched!.Name ?? "") : "";

                if (hasMatch)
                {
                    _lastMatchedPresent.Add(def.Id);
                    if (remSeconds.HasValue)
                        _lastMatchedRemaining[def.Id] = remSeconds.Value;
                }

                // Clear PendingCast immediately if the buff just landed or refreshed.
                if (cooldowns.GetPendingCastRemaining(def.Id, now) > 0.0 && HasBuffLanded(def.Id, hasMatch, isPermanent, remSeconds))
                {
                    cooldowns.ClearPendingCast(def.Id);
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
                    matchedName);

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

        int hudQueueCount = essentialMissing + preFightMissing + (settings.ShowOptionalOnHud ? optionalMissing : 0);
        bool visible = settings.PluginEnabled
            && settings.HudEnabled
            && !suppressActive
            && (!settings.AutoHideWhenAllActive || hudQueueCount > 0);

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
            statusLine);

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

    private static double ResolveEarlyRefreshSeconds(BuffDefinition def, double? durationSeconds, Settings settings)
    {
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
}
