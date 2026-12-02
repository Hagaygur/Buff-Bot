using System;
using System.Collections.Generic;
using System.Text;

namespace VoK.BuffBot;

public static class BuffEffectMatcher
{
    private static readonly string[] LeadingPrefixes =
    [
        "scroll of ",
        "potion of ",
        "wand of ",
        "clickie: ",
        "clickie ",
        "sla: ",
        "sla ",
        "mass "
    ];

    private static readonly string[] TrailingSuffixes =
    [
        ", mass",
        " mass",
        " (mass)",
        " (sla)",
        " sla",
        " clickie"
    ];

    public static string NormalizeBuffName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "";

        string working = name.Trim().ToLowerInvariant();

        // Iteratively strip prefixes/suffixes so stacked variants like
        // "Scroll of Mass Death Ward (SLA)" collapse cleanly to "death ward".
        bool changed = true;
        int guard = 0;
        while (changed && guard++ < 8)
        {
            changed = false;
            working = working.Trim();

            for (int i = 0; i < LeadingPrefixes.Length; i++)
            {
                string prefix = LeadingPrefixes[i];
                if (working.StartsWith(prefix, StringComparison.Ordinal))
                {
                    working = working[prefix.Length..].TrimStart();
                    changed = true;
                }
            }

            for (int i = 0; i < TrailingSuffixes.Length; i++)
            {
                string suffix = TrailingSuffixes[i];
                if (working.EndsWith(suffix, StringComparison.Ordinal))
                {
                    working = working[..^suffix.Length].TrimEnd();
                    changed = true;
                }
            }
        }

        // Strip punctuation and collapse whitespace into single ASCII spaces.
        var sb = new StringBuilder(working.Length);
        bool prevSpace = true;
        for (int i = 0; i < working.Length; i++)
        {
            char c = working[i];
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
                prevSpace = false;
            }
            else if (!prevSpace)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }

        int len = sb.Length;
        while (len > 0 && sb[len - 1] == ' ')
            len--;

        string cleaned = len > 0 ? sb.ToString(0, len) : "";

        // Second pass on normalized tokens in case punctuation separated "mass" / "sla"
        // (e.g., "Death Ward, Mass" or "Clickie: Displacement").
        if (cleaned.Length > 0)
        {
            bool tokenChanged = true;
            int tokenGuard = 0;
            while (tokenChanged && tokenGuard++ < 6)
            {
                tokenChanged = false;
                if (cleaned.StartsWith("scroll of ", StringComparison.Ordinal)) { cleaned = cleaned["scroll of ".Length..]; tokenChanged = true; }
                else if (cleaned.StartsWith("potion of ", StringComparison.Ordinal)) { cleaned = cleaned["potion of ".Length..]; tokenChanged = true; }
                else if (cleaned.StartsWith("wand of ", StringComparison.Ordinal)) { cleaned = cleaned["wand of ".Length..]; tokenChanged = true; }
                else if (cleaned.StartsWith("clickie ", StringComparison.Ordinal)) { cleaned = cleaned["clickie ".Length..]; tokenChanged = true; }
                else if (cleaned.StartsWith("sla ", StringComparison.Ordinal)) { cleaned = cleaned["sla ".Length..]; tokenChanged = true; }
                else if (cleaned.StartsWith("mass ", StringComparison.Ordinal)) { cleaned = cleaned["mass ".Length..]; tokenChanged = true; }

                if (cleaned.EndsWith(" mass", StringComparison.Ordinal)) { cleaned = cleaned[..^" mass".Length]; tokenChanged = true; }
                else if (cleaned.EndsWith(" sla", StringComparison.Ordinal)) { cleaned = cleaned[..^" sla".Length]; tokenChanged = true; }
                else if (cleaned.EndsWith(" clickie", StringComparison.Ordinal)) { cleaned = cleaned[..^" clickie".Length]; tokenChanged = true; }

                cleaned = cleaned.Trim();
            }
        }

        return cleaned;
    }

    public static bool TryMatchActiveEffect(
        BuffDefinition def,
        IReadOnlyList<ActiveBuffObservation>? activeEffects,
        out ActiveBuffObservation? matched) =>
        TryMatchActiveEffect(def, activeEffects, out matched, actionMeta: null);

    public static bool TryMatchActiveEffect(
        BuffDefinition def,
        IReadOnlyList<ActiveBuffObservation>? activeEffects,
        out ActiveBuffObservation? matched,
        ResolvedBuffActionMeta? actionMeta)
    {
        ArgumentNullException.ThrowIfNull(def);
        matched = null;

        if (activeEffects is null || activeEffects.Count == 0)
            return false;

        // Layer A: Exact EffectDid match (def.EffectDids or actionMeta.GrantedEffectDids) or
        // SpellDid / SourceDid match against def.ActionDid or actionMeta.ResolvedActionDid.
        ActiveBuffObservation? bestLayerA = null;
        for (int i = 0; i < activeEffects.Count; i++)
        {
            var eff = activeEffects[i];
            if (eff is null || eff.IsHarmful)
                continue;

            if (MatchesLayerA(def, eff, actionMeta))
                bestLayerA = PickBetterMatch(bestLayerA, eff);
        }

        if (bestLayerA is not null)
        {
            matched = bestLayerA;
            return true;
        }

        // Layer B: Normalized buff-family name match (exact preferred, then strong word-boundary match).
        string targetNorm = NormalizeBuffName(def.DisplayName);
        if (targetNorm.Length == 0)
            return false;

        ActiveBuffObservation? bestLayerBExact = null;
        ActiveBuffObservation? bestLayerBBoundary = null;
        for (int i = 0; i < activeEffects.Count; i++)
        {
            var eff = activeEffects[i];
            if (eff is null || eff.IsHarmful)
                continue;

            string effNorm = NormalizeBuffName(eff.Name);
            if (effNorm.Length == 0)
                continue;

            if (string.Equals(targetNorm, effNorm, StringComparison.Ordinal))
                bestLayerBExact = PickBetterMatch(bestLayerBExact, eff);
            else if (IsStrongWordBoundaryMatch(targetNorm, effNorm))
                bestLayerBBoundary = PickBetterMatch(bestLayerBBoundary, eff);
        }

        if (bestLayerBExact is not null)
        {
            matched = bestLayerBExact;
            return true;
        }

        if (bestLayerBBoundary is not null)
        {
            matched = bestLayerBBoundary;
            return true;
        }

        return false;
    }

    public static bool IsCandidateLearnedEffect(
        BuffDefinition def,
        ActiveBuffObservation effect) =>
        IsCandidateLearnedEffect(def, effect, actionMeta: null);

    public static bool IsCandidateLearnedEffect(
        BuffDefinition def,
        ActiveBuffObservation effect,
        ResolvedBuffActionMeta? actionMeta)
    {
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(effect);

        if (effect.IsHarmful || effect.IsGuildBuff || effect.EffectDid <= 0)
            return false;

        if (def.EffectDids is { Length: > 0 } existing)
        {
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i] == effect.EffectDid)
                    return false;
            }
        }

        if (actionMeta?.GrantedEffectDids is { Length: > 0 } granted)
        {
            for (int i = 0; i < granted.Length; i++)
            {
                if (granted[i] == effect.EffectDid)
                    return true;
            }
        }

        if (def.ActionDid > 0 && (effect.SpellDid == def.ActionDid || effect.SourceDid == def.ActionDid))
            return true;

        if (actionMeta is { ResolvedActionDid: > 0 }
            && (effect.SpellDid == actionMeta.ResolvedActionDid || effect.SourceDid == actionMeta.ResolvedActionDid))
        {
            return true;
        }

        string defNorm = NormalizeBuffName(def.DisplayName);
        string effNorm = NormalizeBuffName(effect.Name);
        if (defNorm.Length == 0 || effNorm.Length == 0)
            return false;

        if (string.Equals(defNorm, effNorm, StringComparison.Ordinal))
            return true;

        return IsStrongWordBoundaryMatch(defNorm, effNorm);
    }

    public static int? SelectLearnedEffectDid(
        BuffDefinition def,
        IReadOnlyList<ActiveBuffObservation>? previousEffects,
        IReadOnlyList<ActiveBuffObservation>? currentEffects,
        double castDispatchedAt,
        double now,
        double learningWindowSeconds = 3.0) =>
        SelectLearnedEffectDid(def, previousEffects, currentEffects, castDispatchedAt, now, learningWindowSeconds, actionMeta: null);

    public static int? SelectLearnedEffectDid(
        BuffDefinition def,
        IReadOnlyList<ActiveBuffObservation>? previousEffects,
        IReadOnlyList<ActiveBuffObservation>? currentEffects,
        double castDispatchedAt,
        double now,
        double learningWindowSeconds,
        ResolvedBuffActionMeta? actionMeta)
    {
        ArgumentNullException.ThrowIfNull(def);

        if (currentEffects is null || currentEffects.Count == 0)
            return null;

        if (!double.IsFinite(castDispatchedAt) || !double.IsFinite(now))
            return null;

        double elapsed = now - castDispatchedAt;
        if (elapsed < 0.0 || elapsed > learningWindowSeconds)
            return null;

        var previousByDid = new Dictionary<int, double>();
        if (previousEffects is not null)
        {
            for (int i = 0; i < previousEffects.Count; i++)
            {
                var prev = previousEffects[i];
                if (prev is null || prev.EffectDid <= 0)
                    continue;

                double prevRem = prev.IsPermanent
                    ? double.PositiveInfinity
                    : (prev.RemainingSeconds is double r && double.IsFinite(r) ? r : 0.0);
                if (!previousByDid.TryGetValue(prev.EffectDid, out double existingRem) || prevRem > existingRem)
                    previousByDid[prev.EffectDid] = prevRem;
            }
        }

        ActiveBuffObservation? best = null;
        for (int i = 0; i < currentEffects.Count; i++)
        {
            var curr = currentEffects[i];
            if (curr is null || !IsCandidateLearnedEffect(def, curr, actionMeta))
                continue;

            bool isNewOrRefreshed = !previousByDid.TryGetValue(curr.EffectDid, out double oldRem)
                || (!double.IsPositiveInfinity(oldRem) && (curr.IsPermanent || (curr.RemainingSeconds is double curRem && curRem > oldRem + 0.5)));

            if (isNewOrRefreshed)
                best = PickBetterMatch(best, curr);
        }

        return best?.EffectDid;
    }

    private static bool MatchesLayerA(BuffDefinition def, ActiveBuffObservation effect, ResolvedBuffActionMeta? actionMeta)
    {
        if (effect.EffectDid > 0)
        {
            if (def.EffectDids is { Length: > 0 } dids)
            {
                for (int i = 0; i < dids.Length; i++)
                {
                    if (dids[i] == effect.EffectDid)
                        return true;
                }
            }

            if (actionMeta?.GrantedEffectDids is { Length: > 0 } granted)
            {
                for (int i = 0; i < granted.Length; i++)
                {
                    if (granted[i] == effect.EffectDid)
                        return true;
                }
            }
        }

        if (def.ActionDid > 0 && (effect.SpellDid == def.ActionDid || effect.SourceDid == def.ActionDid))
            return true;

        if (actionMeta is { ResolvedActionDid: > 0 }
            && (effect.SpellDid == actionMeta.ResolvedActionDid || effect.SourceDid == actionMeta.ResolvedActionDid))
        {
            return true;
        }

        return false;
    }

    private static bool IsStrongWordBoundaryMatch(string a, string b)
    {
        string shorter = a.Length <= b.Length ? a : b;
        string longer = a.Length <= b.Length ? b : a;
        if (shorter.Length < 4)
            return false;

        int idx = longer.IndexOf(shorter, StringComparison.Ordinal);
        while (idx >= 0)
        {
            bool leftOk = idx == 0 || longer[idx - 1] == ' ';
            int rightIdx = idx + shorter.Length;
            bool rightOk = rightIdx == longer.Length || longer[rightIdx] == ' ';
            if (leftOk && rightOk)
                return true;

            idx = longer.IndexOf(shorter, idx + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static ActiveBuffObservation PickBetterMatch(ActiveBuffObservation? current, ActiveBuffObservation candidate)
    {
        if (current is null)
            return candidate;

        if (candidate.IsPermanent != current.IsPermanent)
            return candidate.IsPermanent ? candidate : current;

        double candRem = candidate.RemainingSeconds is double cr && double.IsFinite(cr) ? cr : -1.0;
        double currRem = current.RemainingSeconds is double er && double.IsFinite(er) ? er : -1.0;

        if (Math.Abs(candRem - currRem) > 0.001)
            return candRem > currRem ? candidate : current;

        if (candidate.AblativeReduction != current.AblativeReduction)
            return candidate.AblativeReduction > current.AblativeReduction ? candidate : current;

        return candidate.EffectId < current.EffectId ? candidate : current;
    }
}
