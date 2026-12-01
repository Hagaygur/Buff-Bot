using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using VoK.BuffBot;

internal static class Program
{
    private static int _assertions;

    private static int Main(string[] args)
    {
        try
        {
            RunBuffDefinitionTests();
            RunBuffEffectMatcherTests();
            RunBuffQueueOrderingAndPromotionTests();
            RunPendingCastGraceTests();
            RunCooldownChargeAndSpTests();
            RunPreFightAndOptionalTests();
            RunSuppressionSnoozeAndLongBuffTests();
            RunSubtlePulseTests();
            RunHudPresentationAndTabularTests();
            RunHotkeyTests();
            RunSettingsAndStoreTests();

            string? contractPath = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--contracts")
                    contractPath = args[i + 1];
            }

            if (!string.IsNullOrWhiteSpace(contractPath))
                ContractSnapshot.Write(contractPath);

            Console.WriteLine($"PASS: {_assertions} behavioral assertions passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL after {_assertions} assertions: {ex.Message}");
            Console.Error.WriteLine(ex.StackTrace);
            return 1;
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("Assertion failed: " + message);
        _assertions++;
    }

    private static void CheckEqual<T>(T actual, T expected, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
            throw new InvalidOperationException($"Assertion failed: {message} (expected={expected}, actual={actual})");
        _assertions++;
    }

    private static void RunBuffDefinitionTests()
    {
        var raw = new BuffDefinition(
            Id: "  Death_Ward!!  ",
            DisplayName: "  Death Ward  ",
            Category: (BuffCategory)99,
            Hotbar: 25,
            Slot: 0,
            ActionDid: 0x70001234u,
            EffectDids: [101, 0, -5, 101, 202],
            EarlyRefreshSeconds: double.NaN,
            CooldownOverrideSeconds: -4.0,
            Enabled: true);

        var norm = raw.Normalize();
        CheckEqual(norm.Id, "death-ward", "Id sanitized to slug");
        CheckEqual(norm.DisplayName, "Death Ward", "DisplayName trimmed");
        CheckEqual(norm.Category, BuffCategory.Essential, "Invalid category falls back to Essential");
        CheckEqual(norm.Hotbar, 20, "Hotbar clamped to 20");
        CheckEqual(norm.Slot, 1, "Slot clamped to 1 when hotbar > 0");
        Check(norm.IsHotbar, "Hotbar 20 slot 1 is hotbar");
        Check(!norm.IsDirectAction, "Hotbar definition is not direct action");
        Check(norm.IsCastConfigured, "Hotbar definition is cast configured");
        CheckEqual(norm.FormatCastSource(), "Bar 20 Slot 1", "Hotbar cast source format");
        CheckEqual(norm.EffectDids!.Length, 2, "EffectDids deduplicated and non-positive dropped");
        CheckEqual(norm.EffectDids[0], 101, "First EffectDid preserved");
        CheckEqual(norm.EffectDids[1], 202, "Second EffectDid preserved");
        CheckEqual(norm.EarlyRefreshSeconds, 0.0, "NaN early refresh normalized to 0");
        CheckEqual(norm.CooldownOverrideSeconds, 0.0, "Negative cooldown normalized to 0");

        // Deep clone isolation
        int[] srcDids = [555];
        var withSrc = new BuffDefinition("shield", "Shield", Hotbar: 0, Slot: 0, ActionDid: 0x00ABCDEFu, EffectDids: srcDids).Normalize();
        srcDids[0] = 999;
        CheckEqual(withSrc.EffectDids![0], 555, "Normalize deep-clones EffectDids array");
        Check(withSrc.IsDirectAction, "ActionDid with Hotbar=0 is direct action");
        Check(withSrc.IsCastConfigured, "Direct action is cast configured");
        CheckEqual(withSrc.FormatCastSource(), "Action 0x00ABCDEF", "Direct action cast source format");

        var unconfigured = new BuffDefinition("", "   ", Hotbar: 0, Slot: 0, ActionDid: 0).Normalize();
        CheckEqual(unconfigured.Id, "buff", "Blank ID and name default to 'buff'");
        CheckEqual(unconfigured.DisplayName, "buff", "Blank DisplayName falls back to ID");
        Check(!unconfigured.IsCastConfigured, "Zero hotbar and zero ActionDid is unconfigured");
        CheckEqual(unconfigured.FormatCastSource(), "Unconfigured", "Unconfigured cast source format");

        var learned = withSrc.WithLearnedEffectDid(777);
        CheckEqual(learned.EffectDids!.Length, 2, "WithLearnedEffectDid appends new DID");
        CheckEqual(learned.WithLearnedEffectDid(777).EffectDids!.Length, 2, "WithLearnedEffectDid deduplicates existing DID");
        CheckEqual(learned.WithLearnedEffectDid(0).EffectDids!.Length, 2, "WithLearnedEffectDid ignores non-positive DID");

        CheckEqual(BuffCategory.Essential.DisplayName(), "Core (Always On)", "Essential UI display name");
        CheckEqual(BuffCategory.Optional.DisplayName(), "Secondary (Nice to Have)", "Optional UI display name");
        CheckEqual(BuffCategory.PreFight.DisplayName(), "Pre-Fight (Combat Prep)", "PreFight UI display name");
    }

    private static void RunBuffEffectMatcherTests()
    {
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("Mass Death Ward"), "death ward", "Strip leading Mass");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("Death Ward, Mass"), "death ward", "Strip trailing ', Mass'");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("Scroll of Mass Death Ward"), "death ward", "Strip Scroll of + Mass");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("Potion of Aid"), "aid", "Strip Potion of");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("Wand of Shield"), "shield", "Strip Wand of");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("Clickie: Displacement"), "displacement", "Strip Clickie:");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("Displacement SLA"), "displacement", "Strip trailing SLA");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("SLA: Nightshield"), "nightshield", "Strip leading SLA:");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName("  True-Seeing (SLA)  "), "true seeing", "Strip punctuation and (SLA)");
        CheckEqual(BuffEffectMatcher.NormalizeBuffName(""), "", "Empty name normalizes to empty");

        var dwDef = new BuffDefinition("dw", "Death Ward", ActionDid: 0x1001u, EffectDids: [5001]);

        // Layer A: Exact EffectDid match wins even if name is renamed
        var effectsLayerA = new[]
        {
            new ActiveBuffObservation(1, 5001, "Renamed Ward Icon", 120.0, 600.0, false, false),
            new ActiveBuffObservation(2, 9999, "Death Ward", 30.0, 600.0, false, false)
        };
        Check(BuffEffectMatcher.TryMatchActiveEffect(dwDef, effectsLayerA, out var matchedA), "Layer A matches exact EffectDid");
        CheckEqual(matchedA!.EffectDid, 5001, "Layer A prefers exact EffectDid over name match");

        // Layer A: SpellDid / SourceDid match against ActionDid
        var effectsSpellDid = new[]
        {
            new ActiveBuffObservation(3, 6001, "Unrelated Name", 240.0, 300.0, false, false, SpellDid: 0x1001u)
        };
        Check(BuffEffectMatcher.TryMatchActiveEffect(dwDef, effectsSpellDid, out var matchedSpell), "Layer A matches SpellDid == ActionDid");
        CheckEqual(matchedSpell!.EffectId, 3, "SpellDid match returned");

        var effectsSourceDid = new[]
        {
            new ActiveBuffObservation(4, 6002, "Item Aura", 180.0, 300.0, false, false, SourceDid: 0x1001u)
        };
        Check(BuffEffectMatcher.TryMatchActiveEffect(dwDef, effectsSourceDid, out var matchedSource), "Layer A matches SourceDid == ActionDid");
        CheckEqual(matchedSource!.EffectId, 4, "SourceDid match returned");

        // Layer B: Normalized name match ("Mass Death Ward" -> "Death Ward")
        var dwNameOnly = new BuffDefinition("dw", "Death Ward");
        var massEffects = new[]
        {
            new ActiveBuffObservation(5, 7001, "Mass Death Ward", 420.0, 600.0, false, false)
        };
        Check(BuffEffectMatcher.TryMatchActiveEffect(dwNameOnly, massEffects, out var matchedMass), "Layer B matches Mass Death Ward to Death Ward");
        CheckEqual(matchedMass!.EffectId, 5, "Matched Mass Death Ward observation");

        // Harmful effects are excluded from both layers
        var harmfulEffects = new[]
        {
            new ActiveBuffObservation(6, 5001, "Death Ward", 120.0, 600.0, false, false, IsHarmful: true, SpellDid: 0x1001u)
        };
        Check(!BuffEffectMatcher.TryMatchActiveEffect(dwDef, harmfulEffects, out _), "Harmful effect never matches beneficial buff");

        // Tie-breaker: permanent toggle beats finite; longest remaining beats shorter
        var multiEffects = new[]
        {
            new ActiveBuffObservation(10, 7100, "Displacement", 25.0, 60.0, false, false),
            new ActiveBuffObservation(11, 7101, "Displacement SLA", 85.0, 90.0, false, false)
        };
        var dispDef = new BuffDefinition("disp", "Displacement");
        Check(BuffEffectMatcher.TryMatchActiveEffect(dispDef, multiEffects, out var longestDisp), "Matches multiple Displacement instances");
        CheckEqual(longestDisp!.EffectId, 11, "Prefers longest remaining instance");

        var permEffects = new[]
        {
            new ActiveBuffObservation(12, 7200, "True Seeing", 400.0, 600.0, false, false),
            new ActiveBuffObservation(13, 7201, "True Seeing", null, null, true, false)
        };
        Check(BuffEffectMatcher.TryMatchActiveEffect(new BuffDefinition("ts", "True Seeing"), permEffects, out var permMatch), "Matches permanent toggle");
        Check(permMatch!.IsPermanent && permMatch.EffectId == 13, "Prefers permanent match over finite duration");

        // Ablative shield observation preserved
        var shieldEffects = new[]
        {
            new ActiveBuffObservation(14, 7300, "Stoneskin", 120.0, 300.0, false, false, AblativeReduction: 150)
        };
        Check(BuffEffectMatcher.TryMatchActiveEffect(new BuffDefinition("ss", "Stoneskin"), shieldEffects, out var ssMatch), "Matches Stoneskin");
        CheckEqual(ssMatch!.AblativeReduction, 150, "Ablative reduction preserved");

        // On-cast learning candidate checks
        var learnDef = new BuffDefinition("blur", "Blur", ActionDid: 0x2002u, EffectDids: [8001]);
        Check(BuffEffectMatcher.IsCandidateLearnedEffect(learnDef, new ActiveBuffObservation(20, 8002, "Blur", 180.0, 180.0, false, false)),
            "New beneficial non-guild matching name is candidate for learning");
        Check(BuffEffectMatcher.IsCandidateLearnedEffect(learnDef, new ActiveBuffObservation(21, 8003, "Shroud of Mist", 180.0, 180.0, false, false, SpellDid: 0x2002u)),
            "New beneficial effect with matching SpellDid is candidate for learning");
        Check(!BuffEffectMatcher.IsCandidateLearnedEffect(learnDef, new ActiveBuffObservation(22, 8001, "Blur", 180.0, 180.0, false, false)),
            "Already-known EffectDid is not re-learned");
        Check(!BuffEffectMatcher.IsCandidateLearnedEffect(learnDef, new ActiveBuffObservation(23, 8004, "Blur", 180.0, 180.0, false, false, IsGuildBuff: true)),
            "Guild ship buff is never learned");
        Check(!BuffEffectMatcher.IsCandidateLearnedEffect(learnDef, new ActiveBuffObservation(24, 8005, "Blur", 180.0, 180.0, false, false, IsHarmful: true)),
            "Harmful effect is never learned");
        Check(!BuffEffectMatcher.IsCandidateLearnedEffect(learnDef, new ActiveBuffObservation(25, 8006, "Heroism", 180.0, 180.0, false, false)),
            "Unrelated beneficial buff is not learned");

        int? learnedWithinWindow = BuffEffectMatcher.SelectLearnedEffectDid(
            learnDef,
            previousEffects: Array.Empty<ActiveBuffObservation>(),
            currentEffects: [new ActiveBuffObservation(26, 8010, "Mass Blur", 180.0, 180.0, false, false)],
            castDispatchedAt: 50.0,
            now: 52.5);
        CheckEqual(learnedWithinWindow, 8010, "SelectLearnedEffectDid learns newly expressed DID within 3.0s");

        int? learnedOutsideWindow = BuffEffectMatcher.SelectLearnedEffectDid(
            learnDef,
            previousEffects: Array.Empty<ActiveBuffObservation>(),
            currentEffects: [new ActiveBuffObservation(26, 8010, "Mass Blur", 180.0, 180.0, false, false)],
            castDispatchedAt: 50.0,
            now: 53.5);
        CheckEqual(learnedOutsideWindow, (int?)null, "SelectLearnedEffectDid rejects effect after 3.0s window");
    }

    private static void RunBuffQueueOrderingAndPromotionTests()
    {
        var settings = new Settings { EarlyRefreshSeconds = 12.0 };
        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();

        // 5 buffs simultaneously missing/expiring across all categories
        var buffs = new[]
        {
            new BuffDefinition("opt-miss", "Jump", BuffCategory.Optional, Hotbar: 1, Slot: 1),
            new BuffDefinition("ess-exp-late", "Displacement", BuffCategory.Essential, Hotbar: 1, Slot: 2),
            new BuffDefinition("ess-miss-2", "Freedom of Movement", BuffCategory.Essential, Hotbar: 1, Slot: 3),
            new BuffDefinition("ess-exp-soon", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 4),
            new BuffDefinition("ess-miss-1", "Nightshield", BuffCategory.Essential, Hotbar: 1, Slot: 5)
        };

        var effects = new[]
        {
            new ActiveBuffObservation(1, 1001, "Displacement", 9.0, 60.0, false, false),
            new ActiveBuffObservation(2, 1002, "Death Ward", 3.5, 60.0, false, false)
        };

        var snap = engine.Evaluate(buffs, effects, settings, cooldowns, false, false, 100.0);
        CheckEqual(snap.Queue.Length, 5, "All 5 buffs queued");
        // Expected order:
        // 0: ess-miss-2 (Essential Missing, list order 2)
        // 1: ess-miss-1 (Essential Missing, list order 4)
        // 2: ess-exp-soon (Essential Expiring, 3.5s)
        // 3: ess-exp-late (Essential Expiring, 9.0s)
        // 4: opt-miss (Optional Missing)
        CheckEqual(snap.Queue[0].Status.Definition.Id, "ess-miss-2", "First Essential Missing by list order wins #0");
        CheckEqual(snap.Queue[1].Status.Definition.Id, "ess-miss-1", "Second Essential Missing by list order wins #1");
        CheckEqual(snap.Queue[2].Status.Definition.Id, "ess-exp-soon", "Shortest remaining Essential Expiring wins #2");
        CheckEqual(snap.Queue[3].Status.Definition.Id, "ess-exp-late", "Longer remaining Essential Expiring wins #3");
        CheckEqual(snap.Queue[4].Status.Definition.Id, "opt-miss", "Optional Missing sorts behind Essential Expiring");
        CheckEqual(snap.EssentialMissingCount, 4, "Essential missing/expiring count = 4");
        CheckEqual(snap.OptionalMissingCount, 1, "Optional missing count = 1");

        // Mid-queue expiry promotion: Death Ward drops to Missing (0s) while Nightshield lands Active
        var effectsTick2 = new[]
        {
            new ActiveBuffObservation(1, 1001, "Displacement", 5.0, 60.0, false, false),
            new ActiveBuffObservation(3, 1003, "Nightshield", 180.0, 180.0, false, false),
            new ActiveBuffObservation(4, 1004, "Freedom of Movement", 180.0, 180.0, false, false)
        };
        var snap2 = engine.Evaluate(buffs, effectsTick2, settings, cooldowns, false, false, 104.0);
        CheckEqual(snap2.Queue.Length, 3, "3 buffs remain queued after 2 land");
        CheckEqual(snap2.Queue[0].Status.Definition.Id, "ess-exp-soon", "Death Ward promoted to #0 upon expiring to Missing");
        CheckEqual(snap2.Queue[1].Status.Definition.Id, "ess-exp-late", "Displacement stays #1 as Essential Expiring");
        CheckEqual(snap2.Queue[2].Status.Definition.Id, "opt-miss", "Optional Jump stays last");
    }

    private static void RunPendingCastGraceTests()
    {
        var settings = new Settings { PendingCastGraceSeconds = 2.2 };
        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();

        var buffs = new[]
        {
            new BuffDefinition("b1", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("b2", "Displacement", BuffCategory.Essential, Hotbar: 1, Slot: 2)
        };

        var snap0 = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 10.0);
        var sel1 = engine.SelectNextCastable(null, settings, 10.0);
        CheckEqual(sel1.Item!.Status.Definition.Id, "b1", "First hotkey press selects #1 (Death Ward)");

        // Dispatch #1 -> enters 2.2s PendingCast grace -> next press advances immediately to #2!
        engine.RecordCastDispatched("b1", 10.0, settings.PendingCastGraceSeconds, cooldowns);
        var snap1 = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 10.5);
        var sel2 = engine.SelectNextCastable(null, settings, 10.5);
        CheckEqual(sel2.Item!.Status.Definition.Id, "b2", "During 2.2s grace, next press advances #1 -> #2");
        CheckEqual(snap1.PrimaryItem!.Status.Definition.Id, "b2", "Primary HUD item advances to actionable #2");

        var b1Status = snap1.AllStatuses.Single(s => s.Definition.Id == "b1");
        CheckEqual(b1Status.State, BuffStateKind.PendingCast, "#1 is PendingCast during grace");
        CheckEqual(b1Status.Readiness, CastReadinessKind.PendingCast, "#1 readiness is PendingCast");

        // Interrupt scenario: 2.3s later, #1 never landed -> re-queues right back to #1!
        var snapInterrupted = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 12.3);
        var selInterrupted = engine.SelectNextCastable(null, settings, 12.3);
        CheckEqual(selInterrupted.Item!.Status.Definition.Id, "b1", "Interrupted #1 re-queues to top after 2.2s grace");
        CheckEqual(snapInterrupted.PrimaryItem!.Status.Definition.Id, "b1", "Primary HUD returns to interrupted #1");

        // Early landing clears PendingCast immediately (before 2.2s elapses)
        engine.RecordCastDispatched("b1", 12.3, settings.PendingCastGraceSeconds, cooldowns);
        var landedEffects = new[] { new ActiveBuffObservation(1, 500, "Death Ward", 300.0, 300.0, false, false) };
        var snapLanded = engine.Evaluate(buffs, landedEffects, settings, cooldowns, false, false, 12.8);
        var b1Landed = snapLanded.AllStatuses.Single(s => s.Definition.Id == "b1");
        CheckEqual(b1Landed.State, BuffStateKind.Active, "PendingCast clears immediately when buff lands");
        CheckEqual(cooldowns.GetPendingCastRemaining("b1", 12.8), 0.0, "Tracker pending grace cleared upon landing");

        // Bug #5A: Interrupted cast with speculative KnownCooldownSeconds (12s) must re-queue as Ready after 2.2s grace,
        // whereas explicit CooldownOverrideSeconds (10s) continues enforcing user override cooldown.
        var specEngine = new BuffQueueEngine();
        var specCooldowns = new BuffCooldownTracker();
        var specBuffs = new[]
        {
            new BuffDefinition("cocoon", "Rejuvenation Cocoon", BuffCategory.Essential, Hotbar: 1, Slot: 5, ActionDid: 0x7001C188u),
            new BuffDefinition("manual-cd", "Manual CD Buff", BuffCategory.Essential, Hotbar: 1, Slot: 6, ActionDid: 0x7001C199u, CooldownOverrideSeconds: 10.0)
        };
        var specMeta = new Dictionary<string, ResolvedBuffActionMeta>
        {
            ["cocoon"] = new(0x7001C188u, CooldownTimerPropIds: [0x100076A6u], KnownCooldownSeconds: 12.0),
            ["manual-cd"] = new(0x7001C199u, KnownCooldownSeconds: 12.0)
        };
        specEngine.Evaluate(specBuffs, Array.Empty<ActiveBuffObservation>(), settings, specCooldowns, false, false, 100.0, specMeta);
        specEngine.RecordCastDispatched("cocoon", 100.0, settings.PendingCastGraceSeconds, specCooldowns, specBuffs[0], specMeta["cocoon"]);
        specEngine.RecordCastDispatched("manual-cd", 100.0, settings.PendingCastGraceSeconds, specCooldowns, specBuffs[1], specMeta["manual-cd"]);

        var snapAfterSpecInterrupt = specEngine.Evaluate(specBuffs, Array.Empty<ActiveBuffObservation>(), settings, specCooldowns, false, false, 102.5, specMeta);
        var cocoonAfterInterrupt = snapAfterSpecInterrupt.AllStatuses.Single(s => s.Definition.Id == "cocoon");
        var manualAfterInterrupt = snapAfterSpecInterrupt.AllStatuses.Single(s => s.Definition.Id == "manual-cd");
        CheckEqual(cocoonAfterInterrupt.State, BuffStateKind.Missing, "Interrupted speculative buff returns to Missing after 2.2s grace");
        CheckEqual(cocoonAfterInterrupt.Readiness, CastReadinessKind.Ready, "Interrupted speculative KnownCooldownSeconds clears after 2.2s grace instead of locking out for 12s");
        CheckEqual(manualAfterInterrupt.Readiness, CastReadinessKind.OnCooldown, "Explicit CooldownOverrideSeconds remains OnCooldown after grace");

        // Post-cast hydrated server snapshot showing all timers inactive clears speculative cooldown even if buff landed
        specEngine.RecordCastDispatched("cocoon", 120.0, settings.PendingCastGraceSeconds, specCooldowns, specBuffs[0], specMeta["cocoon"]);
        var cocoonLanded = new[] { new ActiveBuffObservation(9, 900, "Rejuvenation Cocoon", 180.0, 180.0, false, false) };
        specEngine.Evaluate(specBuffs, cocoonLanded, settings, specCooldowns, false, false, 120.4, specMeta);
        // Server hydration after cast (t=121.0 >= 120.0) reports timer 0x100076A6 = 0 (not on cooldown, e.g. shrined)
        specCooldowns.UpdateServerSnapshot(
            serverTimestamp: 5000.0,
            timerExpiries: new Dictionary<uint, double> { [0x100076A6u] = 0.0 },
            chargeObservations: null,
            hydrationSucceeded: true,
            now: 121.0);
        var snapShrined = specEngine.Evaluate(specBuffs, Array.Empty<ActiveBuffObservation>(), settings, specCooldowns, false, false, 121.5, specMeta);
        CheckEqual(snapShrined.AllStatuses.Single(s => s.Definition.Id == "cocoon").Readiness, CastReadinessKind.Ready,
            "Hydrated post-cast server snapshot with inactive timers overrides speculative KnownCooldownSeconds");

        // Bug #5B: Already-healthy self-buff (550s remaining > earlyRefresh) stays Active and does NOT drop to PendingCast
        // or pop up auto-hidden Micro-HUD when player casts the same spell on a party member via hotbar.
        var healthySettings = new Settings { AutoHideWhenAllActive = true, EarlyRefreshSeconds = 12.0, LongBuffEarlyRefreshSeconds = 25.0 };
        var healthyEngine = new BuffQueueEngine();
        var healthyCooldowns = new BuffCooldownTracker();
        var dwOnly = new[] { new BuffDefinition("dw-self", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1) };
        var healthyDwEffect = new[] { new ActiveBuffObservation(10, 501, "Death Ward", 550.0, 600.0, false, false) };
        healthyEngine.Evaluate(dwOnly, healthyDwEffect, healthySettings, healthyCooldowns, false, false, 200.0);
        healthyEngine.RecordCastDispatched("dw-self", 200.5, healthySettings.PendingCastGraceSeconds, healthyCooldowns, dwOnly[0]);
        var snapPartyCast = healthyEngine.Evaluate(dwOnly, healthyDwEffect, healthySettings, healthyCooldowns, false, false, 200.6);
        CheckEqual(snapPartyCast.AllStatuses[0].State, BuffStateKind.Active, "Healthy 550s self-buff stays Active during party cast");
        CheckEqual(snapPartyCast.EssentialMissingCount, 0, "Healthy self-buff does not increment EssentialMissingCount");
        Check(!snapPartyCast.Visible, "Auto-hidden Micro-HUD stays hidden when casting healthy self-buff on party member");
    }

    private static void RunCooldownChargeAndSpTests()
    {
        var settings = new Settings();
        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();

        var buffs = new[]
        {
            new BuffDefinition("cd-buff", "Shield", BuffCategory.Essential, Hotbar: 1, Slot: 1, ActionDid: 0x3001u, CooldownOverrideSeconds: 10.0),
            new BuffDefinition("charge-buff", "Clickie Haste", BuffCategory.Essential, Hotbar: 1, Slot: 2, ActionDid: 0x3002u),
            new BuffDefinition("sp-buff", "Greater Heroism", BuffCategory.Essential, Hotbar: 1, Slot: 3, ActionDid: 0x3003u),
            new BuffDefinition("unconf-buff", "Unbound Buff", BuffCategory.Essential, Hotbar: 0, Slot: 0, ActionDid: 0u),
            new BuffDefinition("ready-buff", "Blur", BuffCategory.Essential, Hotbar: 1, Slot: 4, ActionDid: 0x3004u)
        };

        var meta = new Dictionary<string, ResolvedBuffActionMeta>
        {
            ["cd-buff"] = new(0x3001u, CooldownTimerPropIds: [0x20000001u]),
            ["charge-buff"] = new(0x3002u, ChargePropId: BuffCooldownTracker.ChargePropChargesRemaining),
            ["sp-buff"] = new(0x3003u, SpellPointCost: 40),
            ["ready-buff"] = new(0x3004u, ChargePropId: BuffCooldownTracker.ChargePropUsesRemaining, SpellPointCost: 15)
        };

        // Absent charge prop never observed positive must NOT false-positive NoCharges
        cooldowns.UpdateServerSnapshot(
            serverTimestamp: 1000.0,
            timerExpiries: new Dictionary<uint, double> { [0x20000001u] = 1008.0 },
            chargeObservations: new Dictionary<uint, int?>
            {
                [BuffCooldownTracker.ChargePropUsesRemaining] = null,
                [BuffCooldownTracker.ChargePropChargesRemaining] = 2
            },
            hydrationSucceeded: true,
            now: 10.0);

        // Observe charge-buff positive (2), then absent on hydrated snapshot -> becomes 0 (NoCharges)
        cooldowns.UpdateServerSnapshot(
            serverTimestamp: 1001.0,
            timerExpiries: new Dictionary<uint, double> { [0x20000001u] = 1008.0 },
            chargeObservations: new Dictionary<uint, int?>
            {
                [BuffCooldownTracker.ChargePropUsesRemaining] = null,
                [BuffCooldownTracker.ChargePropChargesRemaining] = null
            },
            hydrationSucceeded: true,
            now: 11.0);

        var snap = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 12.0, meta, currentSelfSp: 25);

        var cdStatus = snap.AllStatuses.Single(s => s.Definition.Id == "cd-buff");
        CheckEqual(cdStatus.Readiness, CastReadinessKind.OnCooldown, "Server cooldown projected monotonically marks OnCooldown");
        Check(cdStatus.CooldownRemainingSeconds > 5.5 && cdStatus.CooldownRemainingSeconds < 6.5, "Server cooldown remaining ~6.0s");

        var chgStatus = snap.AllStatuses.Single(s => s.Definition.Id == "charge-buff");
        CheckEqual(chgStatus.Readiness, CastReadinessKind.NoCharges, "Previously-positive charge prop absent after hydration marks NoCharges");
        CheckEqual(chgStatus.ChargesRemaining, (int?)0, "Observed charges depleted to 0");

        var spStatus = snap.AllStatuses.Single(s => s.Definition.Id == "sp-buff");
        CheckEqual(spStatus.Readiness, CastReadinessKind.LowSpellPoints, "SP 25 < cost 40 marks LowSpellPoints");

        var unconfStatus = snap.AllStatuses.Single(s => s.Definition.Id == "unconf-buff");
        CheckEqual(unconfStatus.Readiness, CastReadinessKind.Unconfigured, "No hotbar/ActionDid marks Unconfigured");

        var readyStatus = snap.AllStatuses.Single(s => s.Definition.Id == "ready-buff");
        CheckEqual(readyStatus.Readiness, CastReadinessKind.Ready, "Never-seen charge prop stays Ready with sufficient SP");

        var next = engine.SelectNextCastable(null, settings, 12.0);
        CheckEqual(next.Item!.Status.Definition.Id, "ready-buff", "SelectNextCastable skips cooldown/charges/SP/unconfigured to ready buff");

        // Shared local cooldown by hotbar+slot and actionDid
        cooldowns.RecordLocalCooldown(1, 4, 0x3004u, 5.0, 12.0);
        var snapAllBlocked = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 13.0, meta, currentSelfSp: 25);
        var noneReady = engine.SelectNextCastable(null, settings, 13.0);
        Check(noneReady.Item is null, "No castable item when every queued buff is blocked");
        Check(noneReady.Reason.Contains("Cooldown", StringComparison.OrdinalIgnoreCase), "Reason explains why top buff is blocked");
        CheckEqual(snapAllBlocked.Queue.Count(q => q.IsActionableNow), 0, "Zero actionable items in queue");
    }

    private static void RunPreFightAndOptionalTests()
    {
        var settings = new Settings
        {
            AutoHideWhenAllActive = true,
            PreFightWindowSeconds = 30.0,
            ShowOptionalOnHud = true,
            UnifiedHotkeyIncludesOptional = true,
            UnifiedHotkeyIncludesPreFightWhenArmed = true
        };
        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();

        var buffs = new[]
        {
            new BuffDefinition("ess", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("opt", "Jump", BuffCategory.Optional, Hotbar: 1, Slot: 2),
            new BuffDefinition("pre", "Tenser's Transformation", BuffCategory.PreFight, Hotbar: 1, Slot: 3)
        };

        var activeAllEssentialAndOpt = new[]
        {
            new ActiveBuffObservation(1, 10, "Death Ward", 300.0, 600.0, false, false),
            new ActiveBuffObservation(2, 20, "Jump", 300.0, 600.0, false, false)
        };

        // Unarmed: PreFight is completely silent
        var snapUnarmed = engine.Evaluate(buffs, activeAllEssentialAndOpt, settings, cooldowns, false, false, 100.0);
        Check(!snapUnarmed.PreFightArmed, "PreFight unarmed by default");
        CheckEqual(snapUnarmed.Queue.Length, 0, "PreFight silent when unarmed");
        CheckEqual(snapUnarmed.PreFightMissingCount, 0, "PreFightMissingCount is 0 when unarmed");
        Check(!snapUnarmed.Visible, "HUD auto-hides when only unarmed PreFight is missing");
        var preUnarmedSel = engine.SelectNextCastable(BuffCategory.PreFight, settings, 100.0);
        Check(preUnarmedSel.Item is null && preUnarmedSel.Reason.Contains("not armed", StringComparison.OrdinalIgnoreCase),
            "Selecting PreFight while unarmed reports not armed");

        // Armed: PreFight queues right behind Essential and ahead of Optional
        engine.ArmPreFight(100.0, settings.PreFightWindowSeconds);
        var snapArmed = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 105.0);
        Check(snapArmed.PreFightArmed, "PreFight armed after ArmPreFight");
        CheckEqual(snapArmed.PreFightRemainingSeconds, 25.0, "PreFight remaining = 25s");
        CheckEqual(snapArmed.Queue.Length, 3, "Essential, PreFight, and Optional all queued when armed");
        CheckEqual(snapArmed.Queue[0].Status.Definition.Id, "ess", "Essential ranks #0");
        CheckEqual(snapArmed.Queue[1].Status.Definition.Id, "pre", "Armed PreFight ranks #1 ahead of Optional");
        CheckEqual(snapArmed.Queue[2].Status.Definition.Id, "opt", "Optional ranks #2 behind armed PreFight");

        // Window expires after 30s
        var snapExpired = engine.Evaluate(buffs, activeAllEssentialAndOpt, settings, cooldowns, false, false, 130.1);
        Check(!snapExpired.PreFightArmed, "PreFight auto-disarms after window expires");
        CheckEqual(snapExpired.Queue.Length, 0, "PreFight drops from queue once window expires");

        // CancelPreFight disarms immediately
        engine.ArmPreFight(140.0, 30.0);
        Check(engine.IsPreFightArmed(141.0), "PreFight armed before cancel");
        engine.CancelPreFight();
        Check(!engine.IsPreFightArmed(141.0), "CancelPreFight immediately disarms");

        // Optional visibility & unified hotkey toggle
        var noOptHud = settings.Copy();
        noOptHud.ShowOptionalOnHud = false;
        noOptHud.UnifiedHotkeyIncludesOptional = false;
        var onlyEssActive = new[] { new ActiveBuffObservation(1, 10, "Death Ward", 300.0, 600.0, false, false) };
        var snapOptHidden = engine.Evaluate(buffs, onlyEssActive, noOptHud, cooldowns, false, false, 150.0);
        Check(!snapOptHidden.Visible, "HUD auto-hides when only Optional is missing and ShowOptionalOnHud=false");
        Check(engine.SelectNextCastable(null, noOptHud, 150.0).Item is null, "Unified hotkey skips Optional when UnifiedHotkeyIncludesOptional=false");
        CheckEqual(engine.SelectNextCastable(BuffCategory.Optional, noOptHud, 150.0).Item!.Status.Definition.Id, "opt",
            "Dedicated Optional hotkey still casts Optional buff");
    }

    private static void RunSuppressionSnoozeAndLongBuffTests()
    {
        var settings = new Settings
        {
            SuppressInTown = true,
            SuppressWhileDead = true,
            EarlyRefreshSeconds = 12.0,
            LongBuffEarlyRefreshSeconds = 25.0,
            SnoozeSeconds = 60.0
        };
        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();

        var buffs = new[]
        {
            new BuffDefinition("short-buff", "Haste", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("long-buff", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 2),
            new BuffDefinition("custom-buff", "Displacement", BuffCategory.Essential, Hotbar: 1, Slot: 3, EarlyRefreshSeconds: 5.0)
        };

        // Town suppression
        var snapTown = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, inTown: true, isDead: false, 10.0);
        Check(snapTown.SuppressActive && !snapTown.Visible, "Town suppresses HUD");
        CheckEqual(snapTown.SuppressReason, "In Town", "Town suppression reason");
        Check(engine.SelectNextCastable(null, settings, 10.0).Item is null, "Town suppresses hotkey cast");

        // Dead suppression
        var snapDead = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, inTown: false, isDead: true, 11.0);
        Check(snapDead.SuppressActive && !snapDead.Visible, "Dead suppresses HUD");
        CheckEqual(snapDead.SuppressReason, "Dead", "Dead suppression reason");

        // PluginEnabled = false suppression
        var disabled = settings.Copy();
        disabled.PluginEnabled = false;
        var snapOff = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), disabled, cooldowns, false, false, 12.0);
        Check(snapOff.SuppressActive && !snapOff.Visible, "Disabled plugin suppresses HUD");

        // Long buff vs short buff vs per-buff EarlyRefreshSeconds
        var mixedEffects = new[]
        {
            new ActiveBuffObservation(1, 1, "Haste", 20.0, 60.0, false, false),          // short (<180s): 20s > 12s -> Active
            new ActiveBuffObservation(2, 2, "Death Ward", 20.0, 600.0, false, false),    // long (>=180s): 20s <= 25s -> Expiring
            new ActiveBuffObservation(3, 3, "Displacement", 8.0, 60.0, false, false)     // custom 5s: 8s > 5s -> Active
        };
        var snapThresholds = engine.Evaluate(buffs, mixedEffects, settings, cooldowns, false, false, 20.0);
        CheckEqual(snapThresholds.AllStatuses.Single(s => s.Definition.Id == "short-buff").State, BuffStateKind.Active, "Short buff uses EarlyRefreshSeconds");
        CheckEqual(snapThresholds.AllStatuses.Single(s => s.Definition.Id == "long-buff").State, BuffStateKind.Expiring, "Long buff uses LongBuffEarlyRefreshSeconds");
        CheckEqual(snapThresholds.AllStatuses.Single(s => s.Definition.Id == "custom-buff").State, BuffStateKind.Active, "Per-buff EarlyRefreshSeconds overrides defaults");

        // Snooze hides buff from queue for 60s, then re-queues after expiry
        cooldowns.Snooze("long-buff", 20.0, settings.SnoozeSeconds);
        var snapSnoozed = engine.Evaluate(buffs, mixedEffects, settings, cooldowns, false, false, 25.0);
        CheckEqual(snapSnoozed.Queue.Length, 0, "Snoozed buff excluded from queue");
        CheckEqual(snapSnoozed.AllStatuses.Single(s => s.Definition.Id == "long-buff").State, BuffStateKind.Snoozed, "Status reflects Snoozed");
        Check(!snapSnoozed.Visible, "HUD hides when remaining queue items are snoozed");

        var snapUnsnoozed = engine.Evaluate(buffs, mixedEffects, settings, cooldowns, false, false, 80.5);
        CheckEqual(snapUnsnoozed.Queue.Length, 1, "Buff returns to queue after 60s snooze expires");
    }

    private static void RunSubtlePulseTests()
    {
        var settings = new Settings();
        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();
        var buffs = new[] { new BuffDefinition("dw", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1) };

        // Initially active -> no pulse
        var active = new[] { new ActiveBuffObservation(1, 10, "Death Ward", 120.0, 600.0, false, false) };
        var s0 = engine.Evaluate(buffs, active, settings, cooldowns, false, false, 100.0);
        Check(!s0.ShouldPulseBorder, "No pulse while Essential buff is active");
        CheckEqual(s0.PulseAlpha, 0.0, "Zero pulse alpha while active");

        // Transition to Missing at t=110.0 -> pulse starts for 4.0s
        var sStart = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 110.0);
        Check(sStart.ShouldPulseBorder, "Pulse activates when Essential transitions to Missing");
        CheckEqual(sStart.EssentialNewlyExpiredAt, 110.0, "EssentialNewlyExpiredAt recorded at transition time");
        Check(Math.Abs(sStart.PulseAlpha - 0.45) < 0.001, "Sine-wave starts smoothly at 0.45");

        // Peak at half cycle (0.9s into 1.8s cycle) -> ~0.95
        var sPeak = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 110.9);
        Check(sPeak.ShouldPulseBorder, "Still pulsing at +0.9s");
        Check(Math.Abs(sPeak.PulseAlpha - 0.95) < 0.001, "Sine-wave peaks at 0.95 at half cycle");

        // Trough at full cycle (+1.8s) -> ~0.45
        var sTrough = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 111.8);
        Check(sTrough.ShouldPulseBorder, "Still pulsing at +1.8s");
        Check(Math.Abs(sTrough.PulseAlpha - 0.45) < 0.001, "Sine-wave returns to 0.45 at 1.8s cycle");

        // Sample entire 4.0s window to verify PulseAlpha always stays within [0.45, 0.95]
        for (int step = 0; step < 40; step++)
        {
            double t = 110.0 + step * 0.1;
            var st = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, t);
            if (!st.ShouldPulseBorder || st.PulseAlpha < 0.449 || st.PulseAlpha > 0.951)
                throw new InvalidOperationException($"Pulse out of bounds at t={t}: pulsing={st.ShouldPulseBorder}, alpha={st.PulseAlpha}");
        }
        _assertions++;

        // Settles calm at +4.0s
        var sCalm = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 114.0);
        Check(!sCalm.ShouldPulseBorder, "Pulse settles calm at 4.0s");
        CheckEqual(sCalm.PulseAlpha, 0.0, "Pulse alpha is 0.0 after settling");
    }

    private static void RunHudPresentationAndTabularTests()
    {
        // Compact formatting checks (:0.0 never :0.1)
        CheckEqual(TabularMetrics.FormatRemainingCompact(0.0), "0.0s", "Zero formats as 0.0s");
        CheckEqual(TabularMetrics.FormatRemainingCompact(0.1), "0.1s", "0.1s formats cleanly");
        CheckEqual(TabularMetrics.FormatRemainingCompact(9.44), "9.4s", "Sub-minute formats with single decimal");
        CheckEqual(TabularMetrics.FormatRemainingCompact(59.94), "59.9s", "59.94s stays 59.9s");
        CheckEqual(TabularMetrics.FormatRemainingCompact(59.96), "1:00", "59.96s promotes cleanly to 1:00 (never 60.0s)");
        CheckEqual(TabularMetrics.FormatRemainingCompact(60.0), "1:00", "60s formats as 1:00");
        CheckEqual(TabularMetrics.FormatRemainingCompact(3599.0), "59:59", "3599s formats as 59:59");
        CheckEqual(TabularMetrics.FormatRemainingCompact(3660.0), "1h01m", "Over 1 hour formats as 1h01m");
        CheckEqual(TabularMetrics.FormatRemainingCompact(null, isPermanent: true), "PERM", "Permanent formats as PERM");
        CheckEqual(TabularMetrics.FormatRemainingCompact(null, isPaused: true), "PAUSE", "Paused formats as PAUSE");
        CheckEqual(TabularMetrics.FormatRemainingCompact(null), "--", "Null remaining formats as --");
        Check(!TabularMetrics.FormatRemainingCompact(60.1).Contains(":0.1", StringComparison.Ordinal), "Never produces :0.1");

        // 0.000 px layout stability across 999s -> 0.1s and 59:59 -> 0.1s
        double digitW = 8.4;
        double punctW = 4.6;
        double expectedSlot = TabularMetrics.FixedCountdownSlotWidthPx(digitW, punctW);
        double[] samples = [3599.0, 1800.0, 999.9, 600.0, 125.0, 60.0, 59.9, 12.3, 9.9, 1.0, 0.1, 0.0];
        foreach (double sec in samples)
        {
            string formatted = TabularMetrics.FormatRemainingCompact(sec);
            var layout = TabularMetrics.LayoutCountdownSlot(formatted, digitW, punctW);
            if (Math.Abs(layout.SlotWidthPx - expectedSlot) > 0.0)
                throw new InvalidOperationException($"Layout jitter detected for {sec}s ({formatted}): {layout.SlotWidthPx} != {expectedSlot}");
            if (layout.ContentWidthPx > layout.SlotWidthPx + 0.0001)
                throw new InvalidOperationException($"Formatted text '{formatted}' overflowed fixed slot");
        }
        _assertions++;

        string fixedZero = TabularMetrics.FormatSecondsFixed(0.0);
        CheckEqual(fixedZero, "0.0s", "FormatSecondsFixed uses :0.0");

        // All 3 themes
        CheckEqual(UiThemePalette.All.Length, 3, "Three dark themes registered");
        Check(UiThemePalette.TryParse("eberron", out var t0) && t0 == UiTheme.EberronGold, "Parse EberronGold");
        Check(UiThemePalette.TryParse("cannith", out var t1) && t1 == UiTheme.CannithArcane, "Parse CannithArcane");
        Check(UiThemePalette.TryParse("feywild", out var t2) && t2 == UiTheme.FeywildTwilight, "Parse FeywildTwilight");
        Check(!UiThemePalette.TryParse("unknown", out var tDef) && tDef == UiTheme.EberronGold, "Unknown theme falls back cleanly");

        // HudPresentation rendering for CompactPill & ChipStrip + Demo preview
        var settings = new Settings { HudStyle = HudDisplayStyle.ChipStrip, Theme = UiTheme.CannithArcane };
        var emptySnap = new BuffQueueEngine().Evaluate(Array.Empty<BuffDefinition>(), Array.Empty<ActiveBuffObservation>(), settings, new BuffCooldownTracker(), false, false, 1.0);
        var hiddenFrame = HudPresentation.Compute(emptySnap, settings, demo: false, editing: false);
        Check(!hiddenFrame.Visible, "Empty auto-hide snapshot produces hidden frame");

        var demoFrame = HudPresentation.Compute(emptySnap, settings, demo: true, editing: true);
        Check(demoFrame.Visible, "Demo/edit preview forces HUD visible");
        CheckEqual(demoFrame.Style, HudDisplayStyle.ChipStrip, "ChipStrip style propagated");
        CheckEqual(demoFrame.Chips.Length, 3, "Demo frame exposes 3 chips");
        Check(demoFrame.SecondaryLine.Contains("DRAG", StringComparison.Ordinal), "Edit mode adds DRAG cue");

        var pos = HudPresentation.ComputeWindowPosition(0, 0, 1920, 1080, 220, 48, 0.82, 0.16);
        Check(pos.X > 1000 && pos.Y > 100 && pos.X + 220 <= 1920, "Normalized HUD position stays on screen");
    }

    private static void RunHotkeyTests()
    {
        var defKey = Settings.DefaultCastNextUnifiedHotkey;
        CheckEqual(defKey.Format(), "Ctrl+Shift+B", "Default unified hotkey formats as Ctrl+Shift+B");
        Check(HotkeyBinding.TryParse("Ctrl+Shift+B", out var parsedDef) && parsedDef == defKey, "Round-trip parse Ctrl+Shift+B");
        Check(HotkeyBinding.TryParse("alt+f12", out var f12) && f12.Format() == "Alt+F12", "Parse case-insensitive Alt+F12");
        Check(HotkeyBinding.TryParse("Ctrl+Num+", out var numPlus) && numPlus.Format() == "Ctrl+Num+", "Parse Ctrl+Num+");
        Check(HotkeyBinding.TryParse("None", out var none) && none.IsEmpty, "Parse None as empty");
        Check(!HotkeyBinding.TryParse("Ctrl+Shift", out _), "Reject modifier-only binding");
        Check(!HotkeyBinding.TryParse("", out _), "Reject empty string");

        var matcher = new HotkeyMatcher(dedupeWindowSeconds: 0.25);
        Check(HotkeyMatcher.IsModifierKey(0x11), "VK_CONTROL is modifier key");
        Check(!HotkeyMatcher.IsModifierKey(0x42), "VK_B is not modifier key");
        Check(matcher.UpdatePollKeyState(0x42, true), "First key-down is rising edge");
        Check(!matcher.UpdatePollKeyState(0x42, true), "Held key does not re-fire rising edge");
        Check(!matcher.UpdatePollKeyState(0x42, false), "Key-up returns false");
        Check(matcher.UpdatePollKeyState(0x42, true), "Re-press after release fires rising edge");

        Check(matcher.ShouldTrigger(defKey, 0x42, true, true, false, 10.0), "Exact modifier+key triggers");
        Check(!matcher.ShouldTrigger(defKey, 0x42, true, true, false, 10.1), "Duplicate within dedupe window suppressed");
        Check(matcher.ShouldTrigger(defKey, 0x42, true, true, false, 10.3), "Trigger allowed after dedupe window");
        Check(!matcher.ShouldTrigger(defKey, 0x42, true, false, false, 11.0), "Wrong modifier combination does not trigger");
    }

    private static void RunSettingsAndStoreTests()
    {
        // Validation & clamping
        var wild = new Settings
        {
            HudX = double.PositiveInfinity,
            HudY = -5.0,
            HudOpacity = 5,
            FontSizePixels = 99,
            EarlyRefreshSeconds = -10.0,
            LongBuffEarlyRefreshSeconds = 9999.0,
            PendingCastGraceSeconds = 0.01,
            PreFightWindowSeconds = 999.0,
            SnoozeSeconds = 1.0,
            Theme = (UiTheme)77,
            HudStyle = (HudDisplayStyle)77,
            Buffs = Enumerable.Range(0, 80)
                .Select(i => new BuffDefinition("same-id", $"Buff {i}", Hotbar: 1, Slot: (i % 10) + 1))
                .ToArray()
        };
        wild.Validate();
        CheckEqual(wild.HudX, Settings.DefaultHudX, "Infinite HudX resets to default");
        CheckEqual(wild.HudY, 0.0, "Negative HudY clamped to 0");
        CheckEqual(wild.HudOpacity, HudPresentation.MinOpacity, "HudOpacity clamped to minimum");
        CheckEqual(wild.FontSizePixels, HudPresentation.MaxFontSizePixels, "FontSizePixels clamped to maximum");
        CheckEqual(wild.EarlyRefreshSeconds, 0.0, "EarlyRefreshSeconds clamped to 0");
        CheckEqual(wild.LongBuffEarlyRefreshSeconds, 600.0, "LongBuffEarlyRefreshSeconds clamped to 600");
        CheckEqual(wild.PendingCastGraceSeconds, 0.3, "PendingCastGraceSeconds clamped to 0.3");
        CheckEqual(wild.PreFightWindowSeconds, 180.0, "PreFightWindowSeconds clamped to 180");
        CheckEqual(wild.SnoozeSeconds, 5.0, "SnoozeSeconds clamped to 5");
        CheckEqual(wild.Theme, UiTheme.EberronGold, "Invalid theme reset to EberronGold");
        CheckEqual(wild.HudStyle, HudDisplayStyle.CompactPill, "Invalid HudStyle reset to CompactPill");
        CheckEqual(wild.Buffs.Length, Settings.MaxBuffCount, "Buffs capped at 64");
        CheckEqual(wild.Buffs.Select(b => b.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count(), 64, "Duplicate buff IDs disambiguated uniquely");

        // Character key sanitization & Windows reserved names
        CheckEqual(SettingsStore.BuildCharacterKey("Thrane", "Aragorn"), "Thrane_Aragorn", "Standard character key");
        CheckEqual(SettingsStore.BuildCharacterKey("Thrane", "Self"), null, "Placeholder 'Self' rejected");
        CheckEqual(SettingsStore.BuildCharacterKey("Thrane", "Player 0x1234"), null, "Placeholder 'Player 0x...' rejected");
        CheckEqual(SettingsStore.BuildCharacterKey("Thrane", "Member 2"), null, "Placeholder 'Member ...' rejected");
        string? reservedKey = SettingsStore.BuildCharacterKey("NUL", "CON");
        Check(reservedKey is not null && !reservedKey.Equals("CON", StringComparison.OrdinalIgnoreCase) && reservedKey.Contains("char_CON", StringComparison.Ordinal),
            "Windows reserved names guarded safely");

        // SettingsStore persistence, shared Theme, per-character isolation, JSON round-trip, and .corrupt quarantine
        string tempDir = Path.Combine(Path.GetTempPath(), "buffbot-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var warnings = new List<string>();
            var store = new SettingsStore(tempDir, w => warnings.Add(w));
            Check(store.ConfigPath.EndsWith("buff-bot.json", StringComparison.OrdinalIgnoreCase), "Config filename is buff-bot.json");

            var loadedDefault = store.Load();
            Check(File.Exists(store.ConfigPath), "Initial Load writes buff-bot.json");
            CheckEqual(loadedDefault.Theme, UiTheme.EberronGold, "Default theme persisted");

            string charA = SettingsStore.BuildCharacterKey("Cormyr", "ClericOne")!;
            string charB = SettingsStore.BuildCharacterKey("Cormyr", "WizardTwo")!;

            var clericSettings = store.LoadForCharacter(charA);
            clericSettings.Theme = UiTheme.FeywildTwilight;
            clericSettings.HudStyle = HudDisplayStyle.ChipStrip;
            clericSettings.Buffs =
            [
                new BuffDefinition("dw", "Death Ward", BuffCategory.Essential, Hotbar: 2, Slot: 4, ActionDid: 0x1122u, EffectDids: [901, 902])
            ];
            store.SaveForCharacter(charA, clericSettings);

            // Second character inherits shared Theme without inheriting ClericOne's buffs
            var wizardSettings = store.LoadForCharacter(charB);
            CheckEqual(wizardSettings.Theme, UiTheme.FeywildTwilight, "Theme is shared across characters via buff-bot.json");
            CheckEqual(wizardSettings.Buffs.Length, 0, "Character buff lists stay isolated");

            // Round-trip reload of ClericOne verifies BuffDefinition array and hotkeys
            var reloadedCleric = store.LoadForCharacter(charA);
            CheckEqual(reloadedCleric.HudStyle, HudDisplayStyle.ChipStrip, "HudStyle round-trips");
            CheckEqual(reloadedCleric.Buffs.Length, 1, "Buff list round-trips");
            CheckEqual(reloadedCleric.Buffs[0].DisplayName, "Death Ward", "Buff DisplayName round-trips");
            CheckEqual(reloadedCleric.Buffs[0].EffectDids!.Length, 2, "Buff EffectDids round-trip");

            // Corrupt JSON quarantine
            string charAPath = store.GetCharacterConfigPath(charA);
            File.WriteAllText(charAPath, "{ not valid json !!!");
            var recovered = store.LoadForCharacter(charA);
            CheckEqual(warnings.Count, 1, "Corrupt JSON emits warning callback");
            Check(File.Exists(charAPath + ".corrupt"), "Corrupt file quarantined to .corrupt");
            CheckEqual(recovered.Theme, UiTheme.FeywildTwilight, "Recovered character still inherits shared Theme");
            CheckEqual(recovered.Buffs.Length, 0, "Recovered character resets to clean defaults");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
