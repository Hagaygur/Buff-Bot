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
            RunGlobalCastGateTests();
            RunCastSequenceTests();
            RunExtendMetamagicTests();
            RunSingleButtonCastAllTests();
            RunClosestToRefreshAndRadialHudTests();
            RunCooldownSpecAndMigrationTests();
            RunV121ActiveBuffAndDynamicTextFitterTests();
            RunV130CastWindupAndLearningTests();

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
            AutoHideWhenAllActive = true,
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

        // v1.1.0 Settings clamping & BuffDefinition.CastAnimationOverrideSeconds normalization/DeepCopy
        var v110Wild = new Settings
        {
            GlobalCooldownFloorSeconds = 9.5,
            CastAnimationDelaySeconds = -0.5,
            CastRetryIntervalSeconds = 0.05,
            MaxRetriesPerBuff = 99,
            RespectGlobalCooldownOnSingleCast = false,
            StopCastAllOnUserAction = false,
            CastAllHotkey = new HotkeyBinding(0x10, true, false, false), // modifier-only -> Empty
            CastAllEssentialHotkey = new HotkeyBinding(0x43, true, true, false),
            CastAllOptionalHotkey = new HotkeyBinding(0x4F, true, true, false),
            CastAllPreFightHotkey = new HotkeyBinding(0x50, true, true, false),
            CancelCastAllHotkey = new HotkeyBinding(0x1B, false, false, false),
            Buffs =
            [
                new BuffDefinition("scroll-dw", "Scroll of Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1, CastAnimationOverrideSeconds: 12.5),
                new BuffDefinition("neg-anim", "Haste", BuffCategory.Optional, Hotbar: 1, Slot: 2, CastAnimationOverrideSeconds: -2.0),
                new BuffDefinition("nan-anim", "Blur", BuffCategory.Optional, Hotbar: 1, Slot: 3, CastAnimationOverrideSeconds: double.NaN)
            ]
        };
        var v110Copy = v110Wild.Copy();
        CheckEqual(v110Copy.GlobalCooldownFloorSeconds, 3.0, "GlobalCooldownFloorSeconds clamped to 3.0");
        CheckEqual(v110Copy.CastAnimationDelaySeconds, 0.0, "CastAnimationDelaySeconds clamped to 0.0");
        CheckEqual(v110Copy.CastRetryIntervalSeconds, 0.25, "CastRetryIntervalSeconds clamped to 0.25");
        CheckEqual(v110Copy.MaxRetriesPerBuff, 30, "MaxRetriesPerBuff clamped to 30");
        CheckEqual(v110Copy.RespectGlobalCooldownOnSingleCast, false, "RespectGlobalCooldownOnSingleCast preserved by Copy()");
        CheckEqual(v110Copy.StopCastAllOnUserAction, false, "StopCastAllOnUserAction preserved by Copy()");
        Check(v110Copy.CastAllHotkey.IsEmpty, "Modifier-only CastAllHotkey normalized to Empty");
        CheckEqual(v110Copy.CastAllEssentialHotkey.Format(), "Ctrl+Shift+C", "CastAllEssentialHotkey preserved");
        CheckEqual(v110Copy.CastAllOptionalHotkey.Format(), "Ctrl+Shift+O", "CastAllOptionalHotkey preserved");
        CheckEqual(v110Copy.CastAllPreFightHotkey.Format(), "Ctrl+Shift+P", "CastAllPreFightHotkey preserved");
        CheckEqual(v110Copy.CancelCastAllHotkey.Format(), "Esc", "CancelCastAllHotkey preserved");
        CheckEqual(v110Copy.Buffs[0].CastAnimationOverrideSeconds, 6.0, "CastAnimationOverrideSeconds clamped to 6.0");
        CheckEqual(v110Copy.Buffs[1].CastAnimationOverrideSeconds, 0.0, "Negative CastAnimationOverrideSeconds clamped to 0.0");
        CheckEqual(v110Copy.Buffs[2].CastAnimationOverrideSeconds, 0.0, "NaN CastAnimationOverrideSeconds normalized to 0.0");

        var preservedAnim = new BuffDefinition("scroll-a", "Scroll of Heal", Hotbar: 1, Slot: 4, CastAnimationOverrideSeconds: 2.25).DeepCopy();
        CheckEqual(preservedAnim.CastAnimationOverrideSeconds, 2.25, "DeepCopy preserves CastAnimationOverrideSeconds");
    }

    private static void RunGlobalCastGateTests()
    {
        var tracker = new BuffCooldownTracker();

        // Idle by default
        var idle = tracker.EvaluateGlobalCastGate(10.0);
        Check(idle.CanCastNow, "Global cast gate open when idle");
        CheckEqual(idle.WaitSeconds, 0.0, "Zero wait when idle");
        CheckEqual(idle.Reason, "", "Blank reason when idle");

        // Server Spell GCD (0x10001DCE) blocks until within 0.05s epsilon, formatted as :0.0 (never :0.1)
        tracker.UpdateGlobalCastState(
            serverSpellGcdExpiry: 1001.0,
            serverActionGcdExpiry: 0.0,
            serverNow: 1000.0,
            spellCastStage: 0,
            actionEffectStage: 0,
            progressActive: false,
            monotonicNow: 10.0);
        var spellGcdBlocked = tracker.EvaluateGlobalCastGate(10.4);
        Check(!spellGcdBlocked.CanCastNow, "Server Spell GCD blocks at +0.4s (0.6s remaining)");
        Check(Math.Abs(spellGcdBlocked.WaitSeconds - 0.6) < 0.01, "Server Spell GCD wait is ~0.6s");
        CheckEqual(spellGcdBlocked.Reason, "GCD 0.6s", "Server Spell GCD reason formatted with :0.0");
        Check(!spellGcdBlocked.Reason.Contains(":0.", StringComparison.Ordinal), "Reason never uses :0.1");

        var spellGcdClear = tracker.EvaluateGlobalCastGate(10.96);
        Check(spellGcdClear.CanCastNow, "Server Spell GCD clears once remaining <= 0.05s");

        // Server Action GCD (0x10001DCF) blocks independently
        tracker.Reset();
        tracker.UpdateGlobalCastState(
            serverSpellGcdExpiry: 0.0,
            serverActionGcdExpiry: 2000.8,
            serverNow: 2000.0,
            spellCastStage: 0,
            actionEffectStage: 0,
            progressActive: false,
            monotonicNow: 20.0);
        var actionGcdBlocked = tracker.EvaluateGlobalCastGate(20.2);
        Check(!actionGcdBlocked.CanCastNow, "Server Action GCD blocks at +0.2s (0.6s remaining)");
        CheckEqual(actionGcdBlocked.Reason, "GCD 0.6s", "Server Action GCD formats cleanly");
        Check(tracker.EvaluateGlobalCastGate(20.8).CanCastNow, "Server Action GCD clears at expiry");

        // Spell_CastStage (0x10000B7B): 1=Fire, 2=Charge, 3=ChargeComplete block; 0=NotCasting clears
        tracker.Reset();
        foreach (int activeStage in new[] { 1, 2, 3 })
        {
            tracker.UpdateGlobalCastState(0.0, 0.0, 0.0, spellCastStage: activeStage, actionEffectStage: 0, progressActive: false, monotonicNow: 30.0);
            var g = tracker.EvaluateGlobalCastGate(30.0);
            Check(!g.CanCastNow && g.Reason == "Casting...", $"Spell_CastStage={activeStage} blocks with 'Casting...'");
            Check(tracker.IsActivelyCasting(30.0), $"IsActivelyCasting true for Spell_CastStage={activeStage}");
        }
        tracker.UpdateGlobalCastState(0.0, 0.0, 0.0, spellCastStage: 0, actionEffectStage: 0, progressActive: false, monotonicNow: 30.2);
        Check(tracker.EvaluateGlobalCastGate(30.2).CanCastNow, "Spell_CastStage=0 clears gate");

        // Action_CurrentEffectStage (0x10001A79): 1,2,4,6,7,8,9 block; 0,3,5 clear
        tracker.Reset();
        foreach (int activeEffStage in new[] { 1, 2, 4, 6, 7, 8, 9 })
        {
            tracker.UpdateGlobalCastState(0.0, 0.0, 0.0, spellCastStage: 0, actionEffectStage: activeEffStage, progressActive: false, monotonicNow: 40.0);
            var g = tracker.EvaluateGlobalCastGate(40.0);
            Check(!g.CanCastNow && g.Reason == "Casting...", $"ActionEffectStage={activeEffStage} blocks with 'Casting...'");
        }
        foreach (int idleEffStage in new[] { 0, 3, 5 })
        {
            tracker.UpdateGlobalCastState(0.0, 0.0, 0.0, spellCastStage: 0, actionEffectStage: idleEffStage, progressActive: false, monotonicNow: 40.5);
            Check(tracker.EvaluateGlobalCastGate(40.5).CanCastNow, $"ActionEffectStage={idleEffStage} clears gate");
        }

        // Progress bar (scrolls/clickies/shrines) blocks while active, clears on stop, AND auto-clears at 10.0s safety cap
        tracker.Reset();
        tracker.UpdateGlobalCastState(0.0, 0.0, 0.0, 0, 0, progressActive: true, monotonicNow: 50.0);
        Check(!tracker.EvaluateGlobalCastGate(55.0).CanCastNow, "Active progress bar blocks at +5.0s");
        CheckEqual(tracker.EvaluateGlobalCastGate(55.0).Reason, "Casting...", "Progress bar reason is Casting...");
        // Missed OnProgressStop: at +10.0s safety cap trips even if progressActive is still reported true!
        tracker.UpdateGlobalCastState(0.0, 0.0, 0.0, 0, 0, progressActive: true, monotonicNow: 60.0);
        Check(tracker.EvaluateGlobalCastGate(60.0).CanCastNow, "Progress bar 10.0s safety cap prevents permanent wedge");

        // Local animation delay vs GCD floor
        tracker.Reset();
        tracker.RecordGlobalCastStarted(monotonicNow: 70.0, animationDelaySeconds: 1.35, gcdFloorSeconds: 1.0);
        var animGate = tracker.EvaluateGlobalCastGate(70.45);
        Check(!animGate.CanCastNow, "Local animation delay blocks at +0.45s");
        CheckEqual(animGate.Reason, "Animation 0.9s", "Local animation delay reports 'Animation 0.9s'");
        Check(tracker.EvaluateGlobalCastGate(71.35).CanCastNow, "Local animation delay clears at +1.35s");

        // Single-tap Cast Next with RespectGlobalCooldownOnSingleCast true vs false
        var engine = new BuffQueueEngine();
        var buffs = new[]
        {
            new BuffDefinition("b1", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("b2", "Displacement", BuffCategory.Essential, Hotbar: 1, Slot: 2)
        };
        var strictSettings = new Settings
        {
            CastAnimationDelaySeconds = 1.35,
            GlobalCooldownFloorSeconds = 1.0,
            RespectGlobalCooldownOnSingleCast = true
        };
        engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), strictSettings, tracker, false, false, 80.0);
        engine.RecordCastDispatched("b1", 80.0, strictSettings.PendingCastGraceSeconds, tracker, buffs[0], null,
            strictSettings.CastAnimationDelaySeconds, strictSettings.GlobalCooldownFloorSeconds);
        engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), strictSettings, tracker, false, false, 80.4);

        var blockedSingle = engine.SelectNextCastable(null, strictSettings, 80.4);
        Check(blockedSingle.Item is null, "Single-tap blocked during GCD/animation when RespectGlobalCooldownOnSingleCast=true");
        Check(blockedSingle.Reason.StartsWith("Waiting on ", StringComparison.Ordinal), $"Single-tap reason starts with 'Waiting on ', got '{blockedSingle.Reason}'");

        var bypassSettings = strictSettings.Copy();
        bypassSettings.RespectGlobalCooldownOnSingleCast = false;
        var bypassedSingle = engine.SelectNextCastable(null, bypassSettings, 80.4);
        CheckEqual(bypassedSingle.Item?.Status.Definition.Id, "b2", "Single-tap bypasses global gate when RespectGlobalCooldownOnSingleCast=false");
    }

    private static void RunCastSequenceTests()
    {
        var settings = new Settings
        {
            CastAnimationDelaySeconds = 1.35,
            GlobalCooldownFloorSeconds = 1.0,
            PendingCastGraceSeconds = 2.2,
            PreFightWindowSeconds = 30.0
        };
        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();

        var buffs = new[]
        {
            new BuffDefinition("b1", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("b2", "Scroll of Protection", BuffCategory.Essential, Hotbar: 1, Slot: 2, CastAnimationOverrideSeconds: 2.0),
            new BuffDefinition("b3", "Haste", BuffCategory.Optional, Hotbar: 1, Slot: 3),
            new BuffDefinition("b4", "Tenser's Transformation", BuffCategory.PreFight, Hotbar: 1, Slot: 4)
        };

        // 1. Paced CastAll across 3 buffs (2 Essential + 1 Optional) waiting on GCD + per-buff animation between each
        var active = new List<ActiveBuffObservation>();
        engine.Evaluate(buffs, active, settings, cooldowns, false, false, 100.0);
        var (started, startMsg) = engine.StartOrToggleCastSequence(null, 100.0, settings);
        Check(started && engine.IsCastSequenceActive, "StartOrToggleCastSequence activates CastAll");
        Check(startMsg.Contains("Cast All", StringComparison.OrdinalIgnoreCase), "Start message mentions Cast All");

        // Step 1 at t=100.0 -> immediately emits b1 (Death Ward)
        var snap0 = engine.Evaluate(buffs, active, settings, cooldowns, false, false, 100.0);
        Check(snap0.CastSequence is { Active: true }, "Snapshot exposes active CastSequenceState");
        Check(engine.TryStepCastSequence(settings, 100.0, out var step1, out var comp1) && step1 is not null && comp1 is null, "Step 1 emits Buff #1");
        CheckEqual(step1!.Status.Definition.Id, "b1", "Buff #1 is Death Ward");
        engine.RecordCastDispatched("b1", 100.0, BuffQueueEngine.ResolveEffectivePendingCastGrace(buffs[0], settings),
            cooldowns, buffs[0], null, settings.CastAnimationDelaySeconds, settings.GlobalCooldownFloorSeconds);

        // At t=100.8 (still inside 1.35s animation delay): gate blocks Buff #2!
        var snapMid1 = engine.Evaluate(buffs, active, settings, cooldowns, false, false, 100.8);
        Check(snapMid1.CastSequence is { Active: true, CastCount: 1 }, "CastCount incremented to 1");
        Check(snapMid1.GlobalCooldownRemainingSeconds > 0.4, "Snapshot exposes remaining GCD/animation");
        Check(!engine.TryStepCastSequence(settings, 100.8, out var blockedMid1, out var compMid1) && blockedMid1 is null && compMid1 is null,
            "CastAll waits while Buff #1 animation/GCD is active");

        // At t=101.4 (past 1.35s animation & 1.0s GCD, while b1 still in 2.2s pending grace!): emits Buff #2 (scroll with 2.0s override!)
        engine.Evaluate(buffs, active, settings, cooldowns, false, false, 101.4);
        Check(engine.TryStepCastSequence(settings, 101.4, out var step2, out _) && step2 is not null, "Step 2 emits Buff #2 after Buff #1 animation clears");
        CheckEqual(step2!.Status.Definition.Id, "b2", "Buff #2 is Scroll of Protection");
        double b2Grace = BuffQueueEngine.ResolveEffectivePendingCastGrace(buffs[1], settings);
        CheckEqual(b2Grace, 2.5, "Effective pending grace for 2.0s anim override is max(2.2, 2.0 + 0.5) = 2.5s");
        engine.RecordCastDispatched("b2", 101.4, b2Grace, cooldowns, buffs[1], null,
            settings.CastAnimationDelaySeconds, settings.GlobalCooldownFloorSeconds);

        // Buff #1 lands; at t=102.9 (+1.5s after b2, still < b2's 2.0s CastAnimationOverrideSeconds!): must STILL wait!
        active.Add(new ActiveBuffObservation(1, 501, "Death Ward", 600.0, 600.0, false, false));
        engine.Evaluate(buffs, active, settings, cooldowns, false, false, 102.9);
        Check(!engine.TryStepCastSequence(settings, 102.9, out var blockedB2Anim, out _) && blockedB2Anim is null,
            "Per-buff 2.0s CastAnimationOverrideSeconds keeps gate closed at +1.5s");

        // At t=103.5 (+2.1s after b2, past 2.0s anim override while b2 is still protected by 2.5s pending grace!): emits Buff #3 (Haste)
        engine.Evaluate(buffs, active, settings, cooldowns, false, false, 103.5);
        Check(engine.TryStepCastSequence(settings, 103.5, out var step3, out _) && step3 is not null, "Step 3 emits Buff #3 (Haste) after 2.0s scroll anim clears");
        CheckEqual(step3!.Status.Definition.Id, "b3", "Buff #3 is Haste");
        engine.RecordCastDispatched("b3", 103.5, BuffQueueEngine.ResolveEffectivePendingCastGrace(buffs[2], settings),
            cooldowns, buffs[2], null, settings.CastAnimationDelaySeconds, settings.GlobalCooldownFloorSeconds);

        // All 3 buffs land -> sequence completes cleanly!
        active.Add(new ActiveBuffObservation(2, 502, "Scroll of Protection", 300.0, 300.0, false, false));
        active.Add(new ActiveBuffObservation(3, 503, "Haste", 60.0, 60.0, false, false));
        engine.Evaluate(buffs, active, settings, cooldowns, false, false, 104.0);
        Check(!engine.TryStepCastSequence(settings, 104.0, out var stepDone, out var completeMsg) && stepDone is null, "Step returns false on completion");
        Check(completeMsg is not null && completeMsg.Contains("complete (3 cast)", StringComparison.OrdinalIgnoreCase),
            $"Completion message reports 3 cast, got '{completeMsg}'");
        Check(!engine.IsCastSequenceActive, "Sequence auto-deactivates on completion");

        // 2. Category filtering (Optional only) + toggle-to-cancel
        active.Clear();
        cooldowns.Reset();
        engine.Evaluate(buffs, active, settings, cooldowns, false, false, 200.0);
        var (optStarted, _) = engine.StartOrToggleCastSequence(BuffCategory.Optional, 200.0, settings);
        Check(optStarted, "CastAll Optional starts");
        engine.Evaluate(buffs, active, settings, cooldowns, false, false, 200.0);
        Check(engine.TryStepCastSequence(settings, 200.0, out var optItem, out _) && optItem!.Status.Definition.Id == "b3",
            "CastAll Optional skips Essential buffs and selects Haste");
        // Pressing same scope again toggles/cancels cleanly!
        var (toggledOff, toggleMsg) = engine.StartOrToggleCastSequence(BuffCategory.Optional, 200.2, settings);
        Check(!toggledOff && !engine.IsCastSequenceActive && toggleMsg.Contains("cancelled", StringComparison.OrdinalIgnoreCase),
            "Pressing same CastAll scope toggles/cancels cleanly");

        // 3. CastAll PreFight automatically arms PreFight window!
        Check(!engine.IsPreFightArmed(210.0), "PreFight initially unarmed");
        var (prepStarted, _) = engine.StartOrToggleCastSequence(BuffCategory.PreFight, 210.0, settings);
        Check(prepStarted && engine.IsPreFightArmed(210.0), "Starting CastAll PreFight auto-arms PreFight window");
        engine.Evaluate(buffs, active, settings, cooldowns, false, false, 210.0);
        Check(engine.TryStepCastSequence(settings, 210.0, out var prepItem, out _) && prepItem!.Status.Definition.Id == "b4",
            "CastAll PreFight emits Tenser's Transformation");
        engine.CancelCastSequence("Done");

        // 4. Town / Death / PluginDisabled auto-cancel
        engine.StartOrToggleCastSequence(null, 220.0, settings);
        var snapTown = engine.Evaluate(buffs, active, settings, cooldowns, inTown: true, isDead: false, 220.5);
        Check(!engine.IsCastSequenceActive && snapTown.CastSequence is null, "Entering town auto-cancels CastSequence");
        Check(!engine.TryStepCastSequence(settings, 220.5, out _, out var townStopMsg) && townStopMsg is not null && townStopMsg.Contains("In Town", StringComparison.OrdinalIgnoreCase),
            "Town auto-cancel emits clear stop message");

        engine.Evaluate(buffs, active, settings, cooldowns, inTown: false, isDead: false, 221.0);
        engine.StartOrToggleCastSequence(null, 221.0, settings);
        var snapDead = engine.Evaluate(buffs, active, settings, cooldowns, inTown: false, isDead: true, 221.5);
        Check(!engine.IsCastSequenceActive && snapDead.CastSequence is null, "Dying auto-cancels CastSequence");

        engine.Evaluate(buffs, active, settings, cooldowns, inTown: false, isDead: false, 222.0);
        engine.StartOrToggleCastSequence(null, 222.0, settings);
        var disabledSettings = settings.Copy();
        disabledSettings.PluginEnabled = false;
        var snapDisabled = engine.Evaluate(buffs, active, disabledSettings, cooldowns, false, false, 222.5);
        Check(!engine.IsCastSequenceActive && snapDisabled.CastSequence is null, "Disabling plugin auto-cancels CastSequence");

        // 5. 10.0s stall auto-stop when all remaining buffs are blocked by long personal cooldowns / 0 charges / low SP
        var blockedBuffs = new[]
        {
            new BuffDefinition("long-cd", "Long CD Buff", BuffCategory.Essential, Hotbar: 1, Slot: 1, CooldownOverrideSeconds: 120.0)
        };
        cooldowns.Reset();
        cooldowns.RecordLocalCooldown(1, 1, 0u, 120.0, 300.0);
        engine.Evaluate(blockedBuffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 300.0);
        engine.StartOrToggleCastSequence(BuffCategory.Essential, 300.0, settings);
        engine.Evaluate(blockedBuffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 300.0);
        // At t=300.0 -> starts stall timer, still active
        Check(!engine.TryStepCastSequence(settings, 300.0, out _, out var stallMsg0) && stallMsg0 is null && engine.IsCastSequenceActive,
            "Blocked sequence remains active before 10s stall timeout");
        // At t=309.5 -> still waiting (< 10.0s)
        engine.Evaluate(blockedBuffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 309.5);
        Check(!engine.TryStepCastSequence(settings, 309.5, out _, out var stallMsg9) && stallMsg9 is null && engine.IsCastSequenceActive,
            "Blocked sequence still active at 9.5s");
        // At t=310.1 -> >= 10.0s stall -> auto-stops!
        engine.Evaluate(blockedBuffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 310.1);
        Check(!engine.TryStepCastSequence(settings, 310.1, out _, out var stallMsg10) && !engine.IsCastSequenceActive,
            "Blocked sequence auto-stops after 10.0s stall timeout");
        Check(stallMsg10 is not null && stallMsg10.Contains("Cooldown", StringComparison.OrdinalIgnoreCase),
            $"Stall stop message explains block reason, got '{stallMsg10}'");

        // 6. Addendum #219: 0.5s retry-until-DH-confirms loop (Attempts #1 & #2 unconfirmed -> #3 confirmed -> advances to #2)
        var retrySettings = new Settings
        {
            CastAnimationDelaySeconds = 1.25,
            GlobalCooldownFloorSeconds = 1.0,
            CastRetryIntervalSeconds = 0.5,
            MaxRetriesPerBuff = 10,
            PendingCastGraceSeconds = 2.2,
            UnifiedHotkeyIncludesOptional = false // CastAll MUST still cast Optional!
        };
        var retryEngine = new BuffQueueEngine();
        var retryCooldowns = new BuffCooldownTracker();
        var retryBuffs = new[]
        {
            new BuffDefinition("r1", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("r2", "Haste", BuffCategory.Optional, Hotbar: 1, Slot: 2)
        };
        var retryActive = new List<ActiveBuffObservation>();
        retryEngine.Evaluate(retryBuffs, retryActive, retrySettings, retryCooldowns, false, false, 400.0);
        retryEngine.StartOrToggleCastSequence(null, 400.0, retrySettings);

        // Attempt #1 at t=400.0 (unconfirmed -> MUST NOT mark PendingCast or advance to r2!)
        Check(retryEngine.TryStepCastSequence(retrySettings, 400.0, out var att1, out _) && att1!.Status.Definition.Id == "r1",
            "Retry loop attempt #1 targets r1");
        retryEngine.RecordSequenceAttemptDispatched("r1", 400.0, retryCooldowns);
        var snapAtt1 = retryEngine.Evaluate(retryBuffs, retryActive, retrySettings, retryCooldowns, false, false, 400.2);
        CheckEqual(snapAtt1.AllStatuses.Single(s => s.Definition.Id == "r1").State, BuffStateKind.Missing,
            "Unconfirmed attempt #1 must NOT prematurely mark r1 as PendingCast");
        Check(!retryEngine.TryStepCastSequence(retrySettings, 400.2, out _, out _),
            "Within 0.5s retry interval, does not spam attempt #2 yet");

        // Attempt #2 at t=400.5 (still targets r1!)
        retryEngine.Evaluate(retryBuffs, retryActive, retrySettings, retryCooldowns, false, false, 400.5);
        Check(retryEngine.TryStepCastSequence(retrySettings, 400.5, out var att2, out _) && att2!.Status.Definition.Id == "r1",
            "Retry loop attempt #2 at +0.5s keeps targeting r1");
        retryEngine.RecordSequenceAttemptDispatched("r1", 400.5, retryCooldowns);

        // Attempt #3 at t=401.0 -> DH confirms r1 clicked -> enters PendingCast + GCD/animation gate!
        retryEngine.Evaluate(retryBuffs, retryActive, retrySettings, retryCooldowns, false, false, 401.0);
        Check(retryEngine.TryStepCastSequence(retrySettings, 401.0, out var att3, out _) && att3!.Status.Definition.Id == "r1",
            "Retry loop attempt #3 at +1.0s still targets r1");
        retryEngine.RecordSequenceAttemptDispatched("r1", 401.0, retryCooldowns);
        Check(retryEngine.ConfirmSequenceAttemptClicked("r1", 401.05, retrySettings, retryCooldowns, retryBuffs[0]),
            "ConfirmSequenceAttemptClicked confirms r1");
        var snapConfirmed = retryEngine.Evaluate(retryBuffs, retryActive, retrySettings, retryCooldowns, false, false, 401.2);
        CheckEqual(snapConfirmed.AllStatuses.Single(s => s.Definition.Id == "r1").State, BuffStateKind.PendingCast,
            "Confirmed r1 enters PendingCast");
        Check(!retryEngine.TryStepCastSequence(retrySettings, 401.5, out _, out _),
            "Post-confirm animation/GCD gate holds before advancing to r2");

        // At t=402.4 (past 1.25s anim delay while r1 still in 2.2s PendingCast): advances to Optional r2 even though UnifiedHotkeyIncludesOptional=false!
        retryEngine.Evaluate(retryBuffs, retryActive, retrySettings, retryCooldowns, false, false, 402.4);
        Check(retryEngine.TryStepCastSequence(retrySettings, 402.4, out var attR2, out _) && attR2!.Status.Definition.Id == "r2",
            "CastAll advances to Optional r2 even when UnifiedHotkeyIncludesOptional=false");
        retryEngine.RecordSequenceAttemptDispatched("r2", 402.4, retryCooldowns);
        // Simulate r1's click having been swallowed (never landed after 2.2s PendingCast expires) while r2 lands Active!
        retryActive.Add(new ActiveBuffObservation(2, 602, "Haste", 60.0, 60.0, false, false));
        retryEngine.Evaluate(retryBuffs, retryActive, retrySettings, retryCooldowns, false, false, 404.0);
        // r1 re-entered Missing & Ready -> sequence automatically retries r1 until it lands!
        Check(retryEngine.TryStepCastSequence(retrySettings, 404.0, out var retrySwallowed, out _) && retrySwallowed!.Status.Definition.Id == "r1",
            "Swallowed click on r1 re-queues after PendingCast expires and sequence retries r1");
        retryEngine.RecordSequenceAttemptDispatched("r1", 404.0, retryCooldowns);
        retryActive.Add(new ActiveBuffObservation(1, 601, "Death Ward", 600.0, 600.0, false, false));
        retryEngine.Evaluate(retryBuffs, retryActive, retrySettings, retryCooldowns, false, false, 404.2);
        Check(!retryEngine.TryStepCastSequence(retrySettings, 405.6, out _, out var retryDoneMsg) && retryDoneMsg is not null && !retryEngine.IsCastSequenceActive,
            "Sequence completes cleanly once retried r1 lands");

        // 7. Addendum #219: MaxRetriesPerBuff skips unresponsive buff cleanly and casts Buff #2!
        var capSettings = retrySettings.Copy();
        capSettings.MaxRetriesPerBuff = 3; // cap at 3 tries for concise deterministic check
        var capEngine = new BuffQueueEngine();
        var capCooldowns = new BuffCooldownTracker();
        capEngine.Evaluate(retryBuffs, Array.Empty<ActiveBuffObservation>(), capSettings, capCooldowns, false, false, 500.0);
        capEngine.StartOrToggleCastSequence(null, 500.0, capSettings);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            double ts = 500.0 + attempt * 0.5;
            capEngine.Evaluate(retryBuffs, Array.Empty<ActiveBuffObservation>(), capSettings, capCooldowns, false, false, ts);
            Check(capEngine.TryStepCastSequence(capSettings, ts, out var tryR1, out _) && tryR1!.Status.Definition.Id == "r1",
                $"Cap test attempt {attempt + 1} targets r1");
            capEngine.RecordSequenceAttemptDispatched("r1", ts, capCooldowns);
        }
        // At +1.5s (after 3 unconfirmed tries == MaxRetriesPerBuff): r1 is skipped and r2 is emitted!
        capEngine.Evaluate(retryBuffs, Array.Empty<ActiveBuffObservation>(), capSettings, capCooldowns, false, false, 501.5);
        Check(capEngine.TryStepCastSequence(capSettings, 501.5, out var nextAfterSkip, out _) && nextAfterSkip!.Status.Definition.Id == "r2",
            "Unresponsive buff skipped after MaxRetriesPerBuff and sequence advances to Buff #2");
        Check(capEngine.SkippedSequenceBuffIds.Contains("r1"), "r1 recorded in SkippedSequenceBuffIds");
        Check(capEngine.LastSequenceNote is not null && capEngine.LastSequenceNote.Contains("Skipped Death Ward", StringComparison.OrdinalIgnoreCase),
            $"Skip note populated: '{capEngine.LastSequenceNote}'");

        // 8. Audit #224 regression: SetProgressBarActive(true/false) MUST preserve hydrated server GCD & cast stages
        var progTracker = new BuffCooldownTracker();
        progTracker.UpdateGlobalCastState(
            serverSpellGcdExpiry: 2001.2,
            serverActionGcdExpiry: 2000.9,
            serverNow: 2000.0,
            spellCastStage: 2,
            actionEffectStage: 4,
            progressActive: false,
            monotonicNow: 600.0);
        progTracker.SetProgressBarActive(true, 600.05);
        Check(progTracker.IsActivelyCasting(600.05), "SetProgressBarActive(true) keeps IsActivelyCasting=true");
        Check(progTracker.GetGlobalCooldownRemaining(600.05) > 1.0,
            $"SetProgressBarActive(true) preserves hydrated server Spell GCD, got {progTracker.GetGlobalCooldownRemaining(600.05):0.00}s");
        progTracker.SetProgressBarActive(false, 600.10);
        Check(progTracker.IsActivelyCasting(600.10),
            "SetProgressBarActive(false) preserves hydrated Spell_CastStage=2 / Action_CurrentEffectStage=4");
        Check(progTracker.GetGlobalCooldownRemaining(600.10) > 1.0,
            $"SetProgressBarActive(false) preserves hydrated server Spell GCD, got {progTracker.GetGlobalCooldownRemaining(600.10):0.00}s");
        var gateAfterProgStop = progTracker.EvaluateGlobalCastGate(600.10);
        Check(!gateAfterProgStop.CanCastNow, "Global cast gate stays closed after SetProgressBarActive(false) while server stage/GCD active");

        // Progress bar safety cap (10.0s) still enforced when server stages are cleared
        var capProgTracker = new BuffCooldownTracker();
        capProgTracker.SetProgressBarActive(true, 700.0);
        Check(capProgTracker.IsActivelyCasting(705.0), "SetProgressBarActive(true) active within 10s cap");
        capProgTracker.SetProgressBarActive(true, 710.1);
        Check(!capProgTracker.IsActivelyCasting(710.1), "SetProgressBarActive(true) auto-clears at 10.0s safety cap");

        // 9. Audit #224 regression: All buffs active completion string is "All buffs active." (never "All all buffs active.")
        var allActiveEngine = new BuffQueueEngine();
        var allActiveCooldowns = new BuffCooldownTracker();
        var allActiveObs = new[]
        {
            new ActiveBuffObservation(1, 601, "Death Ward", 600.0, 600.0, false, false),
            new ActiveBuffObservation(2, 602, "Haste", 60.0, 60.0, false, false)
        };
        allActiveEngine.Evaluate(retryBuffs, allActiveObs, retrySettings, allActiveCooldowns, false, false, 800.0);
        allActiveEngine.StartOrToggleCastSequence(null, 800.0, retrySettings);
        Check(!allActiveEngine.TryStepCastSequence(retrySettings, 800.0, out _, out var allActiveMsg) && !allActiveEngine.IsCastSequenceActive,
            "All-active CastAll completes immediately");
        CheckEqual(allActiveMsg, "All buffs active.", "Unfiltered completion message must be 'All buffs active.' (never 'All all buffs active.')");

        allActiveEngine.StartOrToggleCastSequence(BuffCategory.Essential, 801.0, retrySettings);
        Check(!allActiveEngine.TryStepCastSequence(retrySettings, 801.0, out _, out var coreActiveMsg) && !allActiveEngine.IsCastSequenceActive,
            "All-active Core-filtered CastAll completes immediately");
        CheckEqual(coreActiveMsg, "All core buffs active.", "Filtered Core completion message stays 'All core buffs active.'");
    }

    private static void RunExtendMetamagicTests()
    {
        // 1. BuffExtendMode display/short helpers and TryParse
        CheckEqual(BuffExtendMode.Standard.ShortLabel(), "Std", "Standard short label");
        CheckEqual(BuffExtendMode.AlwaysOn.ShortLabel(), "On", "AlwaysOn short label");
        CheckEqual(BuffExtendMode.AlwaysOff.ShortLabel(), "Off", "AlwaysOff short label");
        CheckEqual(BuffExtendMode.Standard.DisplayName(), "Standard (Global)", "Standard display name");
        CheckEqual(BuffExtendMode.AlwaysOn.DisplayName(), "Always On", "AlwaysOn display name");
        CheckEqual(BuffExtendMode.AlwaysOff.DisplayName(), "Always Off", "AlwaysOff display name");

        Check(BuffExtendModeExtensions.TryParse("std", out var mStd) && mStd == BuffExtendMode.Standard, "TryParse 'std'");
        Check(BuffExtendModeExtensions.TryParse("Standard", out var mStd2) && mStd2 == BuffExtendMode.Standard, "TryParse 'Standard'");
        Check(BuffExtendModeExtensions.TryParse("on", out var mOn) && mOn == BuffExtendMode.AlwaysOn, "TryParse 'on'");
        Check(BuffExtendModeExtensions.TryParse("AlwaysOn", out var mOn2) && mOn2 == BuffExtendMode.AlwaysOn, "TryParse 'AlwaysOn'");
        Check(BuffExtendModeExtensions.TryParse("off", out var mOff) && mOff == BuffExtendMode.AlwaysOff, "TryParse 'off'");
        Check(BuffExtendModeExtensions.TryParse("always-off", out var mOff2) && mOff2 == BuffExtendMode.AlwaysOff, "TryParse 'always-off'");
        Check(!BuffExtendModeExtensions.TryParse("maybe", out _), "TryParse rejects unknown token");
        Check(!BuffExtendModeExtensions.TryParse("", out _), "TryParse rejects empty token");

        // 2. BuffDefinition.Normalize() clamping & DeepCopy() preservation
        var invalidExtend = new BuffDefinition("haste", "Haste", Hotbar: 1, Slot: 2, ExtendMode: (BuffExtendMode)99).Normalize();
        CheckEqual(invalidExtend.ExtendMode, BuffExtendMode.Standard, "Invalid BuffExtendMode clamps to Standard");

        var onCopy = new BuffDefinition("haste", "Haste", Hotbar: 1, Slot: 2, ExtendMode: BuffExtendMode.AlwaysOn).DeepCopy();
        CheckEqual(onCopy.ExtendMode, BuffExtendMode.AlwaysOn, "DeepCopy preserves AlwaysOn");

        var offCopy = new BuffDefinition("blur", "Blur", Hotbar: 1, Slot: 3, ExtendMode: BuffExtendMode.AlwaysOff).DeepCopy();
        CheckEqual(offCopy.ExtendMode, BuffExtendMode.AlwaysOff, "DeepCopy preserves AlwaysOff");

        // 3. v1.0.1 JSON backwards-compatibility (no ExtendMode field) + v1.1.0 round-trip
        string tmpDir = Path.Combine(Path.GetTempPath(), "bb-extend-json-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(tmpDir);
            string legacyJson = """
            {
              "PluginEnabled": true,
              "Buffs": [
                {
                  "Id": "haste",
                  "DisplayName": "Haste",
                  "Category": "Optional",
                  "Hotbar": 1,
                  "Slot": 3,
                  "ActionDid": 0,
                  "EffectDids": [501],
                  "EarlyRefreshSeconds": 10.0,
                  "CooldownOverrideSeconds": 0.0,
                  "Enabled": true
                }
              ]
            }
            """;
            File.WriteAllText(store.ConfigPath, legacyJson);
            Settings loadedLegacy = store.Load();
            CheckEqual(loadedLegacy.Buffs.Length, 1, "Legacy v1.0.1 JSON loads 1 buff");
            CheckEqual(loadedLegacy.Buffs[0].ExtendMode, BuffExtendMode.Standard, "Legacy v1.0.1 JSON defaults ExtendMode to Standard");

            loadedLegacy.Buffs =
            [
                loadedLegacy.Buffs[0] with { ExtendMode = BuffExtendMode.AlwaysOn },
                new BuffDefinition("dw", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1, ExtendMode: BuffExtendMode.AlwaysOff)
            ];
            store.Save(loadedLegacy);
            Settings reloaded = store.Load();
            CheckEqual(reloaded.Buffs[0].ExtendMode, BuffExtendMode.AlwaysOn, "Round-trip preserves AlwaysOn");
            CheckEqual(reloaded.Buffs[1].ExtendMode, BuffExtendMode.AlwaysOff, "Round-trip preserves AlwaysOff");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }

        // 4. MetamagicHelper.ComputeHotbarMetamagicsForExtend preserves Quicken (0x0010) & Maximize (0x0008) and guarantees (on & off) == 0
        const ushort quicken = 0x0010;
        const ushort maximize = 0x0008;
        const ushort extend = MetamagicHelper.MetamagicExtendMask;
        CheckEqual(extend, (ushort)0x0001, "MetamagicExtendMask == 0x0001");

        var (on1, off1) = MetamagicHelper.ComputeHotbarMetamagicsForExtend(quicken, extend, BuffExtendMode.AlwaysOn);
        CheckEqual(on1, (ushort)(quicken | extend), "AlwaysOn sets Extend bit while preserving Quicken 0x0010");
        CheckEqual(off1, (ushort)0x0000, "AlwaysOn clears Extend off bit");
        CheckEqual((ushort)(on1 & off1), (ushort)0, "(on & off) == 0 for AlwaysOn");

        var (on2, off2) = MetamagicHelper.ComputeHotbarMetamagicsForExtend((ushort)(quicken | extend), maximize, BuffExtendMode.AlwaysOff);
        CheckEqual(on2, quicken, "AlwaysOff clears Extend on bit while preserving Quicken 0x0010");
        CheckEqual(off2, (ushort)(maximize | extend), "AlwaysOff sets Extend off bit while preserving Maximize 0x0008");
        CheckEqual((ushort)(on2 & off2), (ushort)0, "(on & off) == 0 for AlwaysOff");

        var (on3, off3) = MetamagicHelper.ComputeHotbarMetamagicsForExtend((ushort)(quicken | extend), maximize, BuffExtendMode.Standard);
        CheckEqual(on3, quicken, "Standard clears Extend on bit while preserving Quicken 0x0010");
        CheckEqual(off3, maximize, "Standard preserves Maximize off bit 0x0008");
        CheckEqual((ushort)(on3 & off3), (ushort)0, "(on & off) == 0 for Standard from AlwaysOn");

        var (on4, off4) = MetamagicHelper.ComputeHotbarMetamagicsForExtend(quicken, (ushort)(maximize | extend), BuffExtendMode.Standard);
        CheckEqual(on4, quicken, "Standard from AlwaysOff preserves Quicken 0x0010");
        CheckEqual(off4, maximize, "Standard from AlwaysOff clears Extend off bit while preserving Maximize 0x0008");
        CheckEqual((ushort)(on4 & off4), (ushort)0, "(on & off) == 0 for Standard from AlwaysOff");

        // Adversarial overlapping bits in input still guarantee disjoint (on & off) == 0
        var (onOv, offOv) = MetamagicHelper.ComputeHotbarMetamagicsForExtend((ushort)(quicken | maximize), (ushort)(quicken | maximize | extend), BuffExtendMode.AlwaysOn);
        CheckEqual((ushort)(onOv & offOv), (ushort)0, "Adversarial overlapping bits yield disjoint (on & off) == 0");

        CheckEqual(MetamagicHelper.ReadExtendModeFromHotbar(0x0011, 0x0008), BuffExtendMode.AlwaysOn, "ReadExtendModeFromHotbar AlwaysOn");
        CheckEqual(MetamagicHelper.ReadExtendModeFromHotbar(0x0010, 0x0009), BuffExtendMode.AlwaysOff, "ReadExtendModeFromHotbar AlwaysOff");
        CheckEqual(MetamagicHelper.ReadExtendModeFromHotbar(0x0010, 0x0008), BuffExtendMode.Standard, "ReadExtendModeFromHotbar Standard");
        Check(MetamagicHelper.HotbarMatchesExtendMode(0x0011, 0x0008, BuffExtendMode.AlwaysOn), "HotbarMatchesExtendMode true when disjoint and matching");
        Check(!MetamagicHelper.HotbarMatchesExtendMode(0x0011, 0x0001, BuffExtendMode.AlwaysOn), "HotbarMatchesExtendMode false when overlapping bits present");

        // 5. BuffQueueEngine.Evaluate propagates CharacterHasExtend onto BuffHudSnapshot
        var eng = new BuffQueueEngine();
        var cd = new BuffCooldownTracker();
        var settings = new Settings();
        var snapNoExtend = eng.Evaluate([onCopy], Array.Empty<ActiveBuffObservation>(), settings, cd, false, false, 10.0, characterHasExtend: false);
        Check(!snapNoExtend.CharacterHasExtend, "Snapshot CharacterHasExtend defaults/propagates false");
        var snapWithExtend = eng.Evaluate([onCopy], Array.Empty<ActiveBuffObservation>(), settings, cd, false, false, 11.0, characterHasExtend: true);
        Check(snapWithExtend.CharacterHasExtend, "Snapshot CharacterHasExtend propagates true");
    }

    private static void RunSingleButtonCastAllTests()
    {
        // 1. Default SingleButtonCastAll == true, Copy() preserves both states, legacy JSON defaults true
        var defaults = new Settings();
        Check(defaults.SingleButtonCastAll, "SingleButtonCastAll defaults to true");
        Check(defaults.Copy().SingleButtonCastAll, "Settings.Copy preserves SingleButtonCastAll=true");

        defaults.SingleButtonCastAll = false;
        Check(!defaults.Copy().SingleButtonCastAll, "Settings.Copy preserves SingleButtonCastAll=false");

        string tmpDir = Path.Combine(Path.GetTempPath(), "bb-singlebtn-json-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(tmpDir);
            File.WriteAllText(store.ConfigPath, """{"PluginEnabled": true}""");
            Settings loadedLegacy = store.Load();
            Check(loadedLegacy.SingleButtonCastAll, "Legacy JSON without SingleButtonCastAll defaults to true");

            loadedLegacy.SingleButtonCastAll = false;
            store.Save(loadedLegacy);
            Check(!store.Load().SingleButtonCastAll, "SettingsStore round-trips SingleButtonCastAll=false");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }

        // 2. respectUnifiedScopeSettings=true honors UnifiedHotkeyIncludesOptional and UnifiedHotkeyIncludesPreFightWhenArmed
        var buffs = new[]
        {
            new BuffDefinition("dw", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("haste", "Haste", BuffCategory.Optional, Hotbar: 1, Slot: 2),
            new BuffDefinition("tensers", "Tenser's Transformation", BuffCategory.PreFight, Hotbar: 1, Slot: 3)
        };

        var scopeSettings = new Settings
        {
            SingleButtonCastAll = true,
            UnifiedHotkeyIncludesOptional = false,
            UnifiedHotkeyIncludesPreFightWhenArmed = false,
            CastAnimationDelaySeconds = 0.0,
            GlobalCooldownFloorSeconds = 0.0
        };

        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();
        engine.ArmPreFight(100.0, 30.0);
        engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), scopeSettings, cooldowns, false, false, 100.0);

        var (startedUnified, _) = engine.StartOrToggleCastSequence(null, 100.0, scopeSettings, respectUnifiedScopeSettings: true);
        Check(startedUnified && engine.IsCastSequenceActive, "Unified single-button sequence starts");
        Check(engine.TryStepCastSequence(scopeSettings, 100.0, out var firstUnified, out _), "Unified sequence yields Essential buff first");
        CheckEqual(firstUnified?.Status.Definition.Id, "dw", "First unified buff is Death Ward");

        // Land Death Ward -> Optional & PreFight are excluded by UnifiedHotkeyIncludes* = false, so sequence completes immediately!
        engine.RecordSequenceAttemptDispatched("dw", 100.0, cooldowns);
        engine.Evaluate(
            buffs,
            [new ActiveBuffObservation(1, 501, "Death Ward", 300.0, 600.0, false, false)],
            scopeSettings,
            cooldowns,
            false,
            false,
            100.2);
        Check(!engine.TryStepCastSequence(scopeSettings, 100.2, out _, out var doneMsg) && !engine.IsCastSequenceActive,
            "Unified scope sequence completes after Essential when Optional & PreFight unified toggles are false");
        Check(doneMsg is not null && doneMsg.Contains("1 cast", StringComparison.Ordinal),
            $"Expected completion message with '1 cast', got '{doneMsg}'");

        // 3. Dedicated CastAll (respectUnifiedScopeSettings=false) STILL casts Optional + armed PreFight even when unified toggles are false
        var (startedDedicated, _) = engine.StartOrToggleCastSequence(null, 101.0, scopeSettings, respectUnifiedScopeSettings: false);
        Check(startedDedicated && engine.IsCastSequenceActive, "Dedicated CastAll starts");
        Check(engine.TryStepCastSequence(scopeSettings, 101.0, out var firstDed, out _), "Dedicated CastAll yields armed PreFight next");
        CheckEqual(firstDed?.Status.Definition.Id, "tensers", "Dedicated CastAll includes armed PreFight regardless of unified toggle");

        // Land PreFight -> Optional still queued for dedicated CastAll
        engine.RecordSequenceAttemptDispatched("tensers", 101.0, cooldowns);
        engine.Evaluate(
            buffs,
            [
                new ActiveBuffObservation(1, 501, "Death Ward", 299.0, 600.0, false, false),
                new ActiveBuffObservation(2, 502, "Tenser's Transformation", 60.0, 60.0, false, false)
            ],
            scopeSettings,
            cooldowns,
            false,
            false,
            101.2);
        Check(engine.TryStepCastSequence(scopeSettings, 101.2, out var secondDed, out _), "Dedicated CastAll yields Optional next");
        CheckEqual(secondDed?.Status.Definition.Id, "haste", "Dedicated CastAll includes Optional regardless of unified toggle");

        // Second call toggles sequence off cleanly
        var (toggledOff, toggleMsg) = engine.StartOrToggleCastSequence(null, 101.5, scopeSettings, respectUnifiedScopeSettings: true);
        Check(!toggledOff && !engine.IsCastSequenceActive, "Second press toggles active sequence off cleanly");
        CheckEqual(toggleMsg, "Cast sequence cancelled.", "Toggle-off message");
    }

    private static void RunClosestToRefreshAndRadialHudTests()
    {
        // 1. AutoHideWhenAllActive defaults to false; empty Buffs=[] still stays hidden; AutoHide=true hides healthy buffs
        var defaults = new Settings();
        Check(!defaults.AutoHideWhenAllActive, "AutoHideWhenAllActive defaults to false");
        CheckEqual((int)HudDisplayStyle.RadialRing, 2, "HudDisplayStyle.RadialRing == 2");

        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();
        var emptySnap = engine.Evaluate(Array.Empty<BuffDefinition>(), Array.Empty<ActiveBuffObservation>(), defaults, cooldowns, false, false, 10.0);
        Check(!emptySnap.Visible, "Empty Buffs=[] stays hidden even when AutoHideWhenAllActive == false");

        // 2. Closest-to-refresh ranks by smallest (Remaining - EarlyRefresh):
        //    LongBuff (28s remaining, 600s dur, 25s early refresh -> 3s until refresh)
        //    beats ShortBuff (20s remaining, 60s dur, 12s early refresh -> 8s until refresh)!
        var settings = new Settings
        {
            AutoHideWhenAllActive = false,
            HudOpacity = 210,
            EarlyRefreshSeconds = 12.0,
            LongBuffEarlyRefreshSeconds = 25.0,
            ShowOptionalOnHud = true
        };
        var buffs = new[]
        {
            new BuffDefinition("short-haste", "Haste", BuffCategory.Optional, Hotbar: 1, Slot: 1),
            new BuffDefinition("long-dw", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 2),
            new BuffDefinition("prep-tensers", "Tenser's Transformation", BuffCategory.PreFight, Hotbar: 1, Slot: 3)
        };
        var healthyEffects = new[]
        {
            new ActiveBuffObservation(1, 101, "Haste", 20.0, 60.0, false, false),
            new ActiveBuffObservation(2, 102, "Death Ward", 28.0, 600.0, false, false),
            new ActiveBuffObservation(3, 103, "Tenser's Transformation", 15.0, 60.0, false, false) // unarmed PreFight excluded!
        };

        var healthySnap = engine.Evaluate(buffs, healthyEffects, settings, cooldowns, false, false, 20.0);
        Check(healthySnap.Visible, "Healthy buffs remain visible when AutoHideWhenAllActive == false");
        Check(healthySnap.PrimaryItem is null, "No actionable primary item when all visible buffs are healthy");

        var palette = UiThemePalette.For(settings.Theme);
        var ambientFrame = HudPresentation.Compute(healthySnap, settings);
        Check(ambientFrame.Visible, "Ambient healthy frame is visible");
        Check(ambientFrame.IsAmbientHealthy, "Ambient healthy frame sets IsAmbientHealthy = true");
        CheckEqual(ambientFrame.PrimaryTitle, "Death Ward", "LongBuff at 28s (3s until 25s early refresh) beats ShortBuff at 20s (8s until 12s early refresh)");
        CheckEqual(ambientFrame.PrimaryTimerText, "28.0s", "PrimaryTimerText formats closest-to-refresh remaining compactly");
        Check(ambientFrame.ProgressFraction is double pf && Math.Abs(pf - (28.0 / 600.0)) < 1e-6,
            $"ProgressFraction matches 28/600, got {ambientFrame.ProgressFraction}");
        int expectedDimOpacity = (int)Math.Round(210 * 0.62);
        CheckEqual(ambientFrame.OpacityByte, expectedDimOpacity, "Ambient healthy dims OpacityByte to ~62%");
        CheckEqual(ambientFrame.AccentColorArgb, palette.ActiveAccentArgb, "Ambient healthy uses calm ActiveAccentArgb");
        CheckEqual(ambientFrame.SecondaryLine, "Next refresh • 3/3 active", "Ambient healthy secondary line shows next refresh & active ratio");

        // AutoHideWhenAllActive == true still hides healthy buffs
        var autoHideSettings = settings.Copy();
        autoHideSettings.AutoHideWhenAllActive = true;
        var autoHiddenSnap = engine.Evaluate(buffs, healthyEffects, autoHideSettings, cooldowns, false, false, 21.0);
        Check(!autoHiddenSnap.Visible, "AutoHideWhenAllActive == true continues hiding healthy buffs");

        // Stepping into EarlyRefreshSeconds raises full opacity + category accent + IsAmbientHealthy=false
        var expiringEffects = new[]
        {
            new ActiveBuffObservation(1, 101, "Haste", 16.0, 60.0, false, false),
            new ActiveBuffObservation(2, 102, "Death Ward", 24.0, 600.0, false, false) // <= 25s -> Expiring
        };
        var expiringSnap = engine.Evaluate(buffs, expiringEffects, settings, cooldowns, false, false, 24.0);
        var expiringFrame = HudPresentation.Compute(expiringSnap, settings);
        Check(!expiringFrame.IsAmbientHealthy, "Expiring buff clears IsAmbientHealthy");
        CheckEqual(expiringFrame.OpacityByte, 210, "Expiring buff restores full OpacityByte");
        CheckEqual(expiringFrame.AccentColorArgb, palette.EssentialAccentArgb, "Expiring Essential uses EssentialAccentArgb");
        Check(expiringFrame.ProgressFraction is double epf && Math.Abs(epf - (24.0 / 600.0)) < 1e-6,
            $"Expiring ProgressFraction matches 24/600, got {expiringFrame.ProgressFraction}");

        // 3. Missing primary + active Haste sets NextRefreshHint & appends to SecondaryLine
        var missingDwEffects = new[]
        {
            new ActiveBuffObservation(1, 101, "Haste", 24.5, 60.0, false, false)
        };
        var missingSnap = engine.Evaluate(buffs, missingDwEffects, settings, cooldowns, false, false, 30.0);
        var missingFrame = HudPresentation.Compute(missingSnap, settings);
        Check(!missingFrame.IsAmbientHealthy, "Missing primary is not ambient healthy");
        CheckEqual(missingFrame.PrimaryTitle, "Death Ward", "Missing primary title is Death Ward");
        CheckEqual(missingFrame.PrimaryTimerText, "MISS", "Missing primary timer text is MISS");
        CheckEqual(missingFrame.ProgressFraction, (double?)null, "Missing primary has null ProgressFraction");
        CheckEqual(missingFrame.NextRefreshHint, "Next: Haste 24.5s", "NextRefreshHint formatted cleanly");
        Check(missingFrame.SecondaryLine.Contains("Next: Haste 24.5s", StringComparison.Ordinal),
            $"SecondaryLine contains NextRefreshHint, got '{missingFrame.SecondaryLine}'");

        // 4. Tie-breaker check (equal timeUntilRefresh -> smallest RemainingSeconds, then category priority) + PERM fallback
        var tieBuffs = new[]
        {
            new BuffDefinition("opt-tie", "Opt Tie", BuffCategory.Optional, Hotbar: 1, Slot: 1),
            new BuffDefinition("ess-tie", "Ess Tie", BuffCategory.Essential, Hotbar: 1, Slot: 2)
        };
        var tieEffects = new[]
        {
            new ActiveBuffObservation(11, 201, "Opt Tie", 30.0, 60.0, false, false),
            new ActiveBuffObservation(12, 202, "Ess Tie", 30.0, 60.0, false, false)
        };
        var tieSnap = engine.Evaluate(tieBuffs, tieEffects, settings, cooldowns, false, false, 40.0);
        var tieClosest = HudPresentation.FindClosestRefreshStatus(tieSnap, settings);
        CheckEqual(tieClosest?.Definition.Id, "ess-tie", "Equal remaining & time-until-refresh breaks tie by Essential > Optional");

        var permOnlyBuff = new[] { new BuffDefinition("perm-ts", "True Seeing", BuffCategory.Essential, Hotbar: 1, Slot: 1) };
        var permEffects = new[] { new ActiveBuffObservation(13, 203, "True Seeing", null, null, true, false) };
        var permSnap = engine.Evaluate(permOnlyBuff, permEffects, settings, cooldowns, false, false, 41.0);
        var permFrame = HudPresentation.Compute(permSnap, settings);
        Check(permFrame.IsAmbientHealthy, "Permanent-only healthy frame sets IsAmbientHealthy = true");
        CheckEqual(permFrame.PrimaryTitle, "All Buffs Active", "Permanent-only healthy frame shows 'All Buffs Active'");
        CheckEqual(permFrame.PrimaryTimerText, "1/1", "Permanent-only healthy frame shows active ratio");
        CheckEqual(permFrame.ProgressFraction, (double?)null, "Permanent-only healthy frame has null ProgressFraction");

        // 5. Paused buffs (IsPaused == true) are excluded from closest-to-refresh ranking
        var pausedMixBuffs = new[]
        {
            new BuffDefinition("paused-short", "Paused Aura", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("ticking-haste", "Haste", BuffCategory.Essential, Hotbar: 1, Slot: 2)
        };
        var pausedMixEffects = new[]
        {
            new ActiveBuffObservation(21, 301, "Paused Aura", 8.0, 60.0, IsPermanent: false, IsPaused: true),
            new ActiveBuffObservation(22, 302, "Haste", 20.0, 60.0, IsPermanent: false, IsPaused: false)
        };
        var pausedMixSnap = engine.Evaluate(pausedMixBuffs, pausedMixEffects, settings, cooldowns, false, false, 45.0);
        Check(pausedMixSnap.AllStatuses.Single(s => s.Definition.Id == "paused-short").IsPaused, "BuffRuntimeStatus propagates IsPaused = true");
        Check(!pausedMixSnap.AllStatuses.Single(s => s.Definition.Id == "ticking-haste").IsPaused, "BuffRuntimeStatus propagates IsPaused = false");
        var pausedMixClosest = HudPresentation.FindClosestRefreshStatus(pausedMixSnap, settings);
        CheckEqual(pausedMixClosest?.Definition.Id, "ticking-haste", "Paused buff at 8.0s does NOT outrank ticking buff at 20.0s");
        var pausedMixFrame = HudPresentation.Compute(pausedMixSnap, settings);
        CheckEqual(pausedMixFrame.PrimaryTitle, "Haste", "Ambient healthy HUD selects ticking buff over paused buff");
        CheckEqual(pausedMixFrame.PrimaryTimerText, "20.0s", "Ambient healthy HUD formats ticking buff timer");

        var allPausedEffects = new[]
        {
            new ActiveBuffObservation(21, 301, "Paused Aura", 8.0, 60.0, IsPermanent: false, IsPaused: true),
            new ActiveBuffObservation(22, 302, "Haste", 20.0, 60.0, IsPermanent: false, IsPaused: true)
        };
        var allPausedSnap = engine.Evaluate(pausedMixBuffs, allPausedEffects, settings, cooldowns, false, false, 46.0);
        Check(HudPresentation.FindClosestRefreshStatus(allPausedSnap, settings) is null, "FindClosestRefreshStatus returns null when all active buffs are paused");
        var allPausedFrame = HudPresentation.Compute(allPausedSnap, settings);
        Check(allPausedFrame.IsAmbientHealthy, "All-paused healthy frame sets IsAmbientHealthy = true");
        CheckEqual(allPausedFrame.PrimaryTitle, "All Buffs Active", "All-paused healthy frame falls back to 'All Buffs Active'");
        CheckEqual(allPausedFrame.PrimaryTimerText, "2/2", "All-paused healthy frame shows active ratio");
        CheckEqual(allPausedFrame.ProgressFraction, (double?)null, "All-paused healthy frame has null ProgressFraction");

        // 6. HudDisplayStyle.RadialRing computes cleanly with 0.000 px slot width jitter & persists via SettingsStore
        var radialSettings = settings.Copy();
        radialSettings.HudStyle = HudDisplayStyle.RadialRing;
        radialSettings.Validate();
        CheckEqual(radialSettings.HudStyle, HudDisplayStyle.RadialRing, "Settings.Validate preserves HudDisplayStyle.RadialRing");

        double? baselineRadialSlotW = null;
        foreach (double rem in new[] { 3599.0, 120.0, 59.9, 28.0, 12.0, 4.5, 0.1 })
        {
            var obs = new[] { new ActiveBuffObservation(2, 102, "Death Ward", rem, 3600.0, false, false) };
            var snap = engine.Evaluate(buffs, obs, radialSettings, cooldowns, false, false, 50.0);
            var rf = HudPresentation.Compute(snap, radialSettings);
            CheckEqual(rf.Style, HudDisplayStyle.RadialRing, "RadialRing style propagated onto HudRenderFrame");
            baselineRadialSlotW ??= rf.CountdownSlotWidthPx;
            CheckEqual(rf.CountdownSlotWidthPx, baselineRadialSlotW.Value, $"RadialRing CountdownSlotWidthPx zero jitter at {rem}s");
        }
    }

    private static void RunCooldownSpecAndMigrationTests()
    {
        // 1. Default global pacing floors are 0.0 + schema v2 migration rules
        var fresh = new Settings();
        CheckEqual(fresh.GlobalCooldownFloorSeconds, 0.0, "DefaultGlobalCooldownFloorSeconds == 0.0");
        CheckEqual(fresh.CastAnimationDelaySeconds, 0.0, "DefaultCastAnimationDelaySeconds == 0.0");
        CheckEqual(fresh.CooldownTimingSchemaVersion, Settings.CurrentCooldownTimingSchemaVersion, "CooldownTimingSchemaVersion defaults to 2");
        CheckEqual(fresh.Copy().CooldownTimingSchemaVersion, Settings.CurrentCooldownTimingSchemaVersion, "Settings.Copy preserves CooldownTimingSchemaVersion");

        string tmpDir = Path.Combine(Path.GetTempPath(), "bb-v120-migration-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(tmpDir);

            // Legacy v1.1.1 JSON without CooldownTimingSchemaVersion with default 1.0/1.25 -> migrates to 0.0/0.0
            File.WriteAllText(store.ConfigPath, """
            {
              "PluginEnabled": true,
              "GlobalCooldownFloorSeconds": 1.0,
              "CastAnimationDelaySeconds": 1.25
            }
            """);
            Settings migratedLegacy = store.Load();
            CheckEqual(migratedLegacy.GlobalCooldownFloorSeconds, 0.0, "Legacy 1.0 GlobalCooldownFloorSeconds migrates to 0.0");
            CheckEqual(migratedLegacy.CastAnimationDelaySeconds, 0.0, "Legacy 1.25 CastAnimationDelaySeconds migrates to 0.0");
            CheckEqual(migratedLegacy.CooldownTimingSchemaVersion, 2, "Migrated settings stamped with CooldownTimingSchemaVersion = 2");

            // Legacy JSON with custom user values (0.75 / 0.65) -> preserved untouched!
            File.WriteAllText(store.ConfigPath, """
            {
              "PluginEnabled": true,
              "GlobalCooldownFloorSeconds": 0.75,
              "CastAnimationDelaySeconds": 0.65
            }
            """);
            Settings preservedCustom = store.Load();
            CheckEqual(preservedCustom.GlobalCooldownFloorSeconds, 0.75, "Legacy custom GlobalCooldownFloorSeconds (0.75) preserved");
            CheckEqual(preservedCustom.CastAnimationDelaySeconds, 0.65, "Legacy custom CastAnimationDelaySeconds (0.65) preserved");
            CheckEqual(preservedCustom.CooldownTimingSchemaVersion, 2, "Custom legacy profile stamped with schema v2");

            // Explicit schema v1 JSON with 1.0/1.25 -> migrates to 0.0/0.0
            File.WriteAllText(store.ConfigPath, """
            {
              "PluginEnabled": true,
              "CooldownTimingSchemaVersion": 1,
              "GlobalCooldownFloorSeconds": 1.0,
              "CastAnimationDelaySeconds": 1.25
            }
            """);
            Settings migratedV1 = store.Load();
            CheckEqual(migratedV1.GlobalCooldownFloorSeconds, 0.0, "Schema v1 default 1.0 migrates to 0.0");
            CheckEqual(migratedV1.CastAnimationDelaySeconds, 0.0, "Schema v1 default 1.25 migrates to 0.0");

            // Explicit schema v2 JSON where user intentionally set 1.0/1.25 -> preserved!
            migratedV1.GlobalCooldownFloorSeconds = 1.0;
            migratedV1.CastAnimationDelaySeconds = 1.25;
            store.Save(migratedV1);
            Settings intentionalV2 = store.Load();
            CheckEqual(intentionalV2.GlobalCooldownFloorSeconds, 1.0, "Schema v2 intentional 1.0 preserved across reload");
            CheckEqual(intentionalV2.CastAnimationDelaySeconds, 1.25, "Schema v2 intentional 1.25 preserved across reload");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }

        // 2. 3-way ServerTimerObservation (NotOnCharacter / Present / ReadFailed), max(t1,t2,t3), 0.05s epsilon & CooldownUnreadable ("CD?")
        var tracker = new BuffCooldownTracker { RequireHydratedTimers = true };
        var engine = new BuffQueueEngine();
        var settings = new Settings();

        const uint t1 = 0x10001F2Cu;
        const uint t2 = 0x10001DCEu;
        const uint t3 = 0x10001DCFu;

        var buffHaste = new BuffDefinition("haste", "Haste", BuffCategory.Essential, Hotbar: 1, Slot: 1, ActionDid: 0x70000678u);
        var buffUnreadableMeta = new BuffDefinition("broken", "Broken Slot", BuffCategory.Essential, Hotbar: 1, Slot: 2);
        var metaMap = new Dictionary<string, ResolvedBuffActionMeta>(StringComparer.OrdinalIgnoreCase)
        {
            ["haste"] = new(0x70000678u, CooldownTimerPropIds: [t1, t2, t3], KnownCooldownSeconds: 12.0),
            ["broken"] = new(0u, MetadataReadFailed: true)
        };

        // Before first hydration: RequireHydratedTimers=true -> Haste is CooldownUnreadable (NEVER Ready!)
        var snapUnhydrated = engine.Evaluate([buffHaste, buffUnreadableMeta], Array.Empty<ActiveBuffObservation>(), settings, tracker, false, false, 10.0, metaMap);
        CheckEqual(snapUnhydrated.AllStatuses[0].Readiness, CastReadinessKind.CooldownUnreadable, "Unhydrated server timers must be CooldownUnreadable, never Ready");
        CheckEqual(snapUnhydrated.AllStatuses[1].Readiness, CastReadinessKind.CooldownUnreadable, "MetadataReadFailed must be CooldownUnreadable");
        Check(!snapUnhydrated.Queue[0].IsActionableNow, "CooldownUnreadable item is not actionable");
        CheckEqual(snapUnhydrated.Queue[0].ReasonText, "Cooldown unreadable", "Queue reason text for CooldownUnreadable");
        var frameUnreadable = HudPresentation.Compute(snapUnhydrated, settings);
        CheckEqual(frameUnreadable.PrimaryTimerText, "CD?", "HUD badge for CooldownUnreadable is 'CD?'");
        Check(engine.SelectNextCastable(null, settings, 10.0).Item is null, "SelectNextCastable never returns CooldownUnreadable item");

        // Hydrate t1=NotOnCharacter, t2=Present(1000.04 <= serverNow+0.05 -> ready), t3=Present(1000.00 -> ready) -> Ready!
        tracker.UpdateServerTimerObservations(
            serverTimestamp: 1000.0,
            timerObservations: new Dictionary<uint, ServerTimerObservation>
            {
                [t1] = ServerTimerObservation.NotOnCharacter,
                [t2] = ServerTimerObservation.Present(1000.04),
                [t3] = ServerTimerObservation.Present(1000.00)
            },
            chargeObservations: null,
            hydrationSucceeded: true,
            now: 11.0);
        Check(tracker.TryGetServerTimerObservation(t1, out var obs1) && obs1.Kind == ServerTimerStateKind.NotOnCharacter, "TryGetServerTimerObservation exposes NotOnCharacter");
        Check(tracker.TryGetServerTimerObservation(t2, out var obs2) && obs2.Kind == ServerTimerStateKind.Present && Math.Abs(obs2.RawEndsAt - 1000.04) < 1e-9, "TryGetServerTimerObservation exposes Present");

        var snapReady = engine.Evaluate([buffHaste], Array.Empty<ActiveBuffObservation>(), settings, tracker, false, false, 11.0, metaMap);
        CheckEqual(snapReady.AllStatuses[0].Readiness, CastReadinessKind.Ready, "NotOnCharacter + timers within 0.05s epsilon evaluate to Ready");

        // max(t1, t2, t3): t1=1002.0, t2=1006.5, t3=1001.0 -> OnCooldown with ~6.5s remaining
        tracker.UpdateServerTimerObservations(
            serverTimestamp: 1000.0,
            timerObservations: new Dictionary<uint, ServerTimerObservation>
            {
                [t1] = ServerTimerObservation.Present(1002.0),
                [t2] = ServerTimerObservation.Present(1006.5),
                [t3] = ServerTimerObservation.Present(1001.0)
            },
            chargeObservations: null,
            hydrationSucceeded: true,
            now: 12.0);
        var snapMax = engine.Evaluate([buffHaste], Array.Empty<ActiveBuffObservation>(), settings, tracker, false, false, 12.0, metaMap);
        CheckEqual(snapMax.AllStatuses[0].Readiness, CastReadinessKind.OnCooldown, "max(t1,t2,t3) marks OnCooldown");
        Check(Math.Abs(snapMax.AllStatuses[0].CooldownRemainingSeconds - 6.5) < 0.01, $"max(t1,t2,t3) remaining == 6.5s, got {snapMax.AllStatuses[0].CooldownRemainingSeconds}");

        // ReadFailed on ANY timer (or NaN) when remaining==0 -> CooldownUnreadable!
        tracker.UpdateServerTimerObservations(
            serverTimestamp: 1000.0,
            timerObservations: new Dictionary<uint, ServerTimerObservation>
            {
                [t1] = ServerTimerObservation.NotOnCharacter,
                [t2] = ServerTimerObservation.NotOnCharacter,
                [t3] = ServerTimerObservation.ReadFailed("Corrupt property")
            },
            chargeObservations: null,
            hydrationSucceeded: true,
            now: 13.0);
        Check(tracker.TryGetServerTimerObservation(t3, out var obs3) && obs3.Kind == ServerTimerStateKind.ReadFailed && obs3.Error == "Corrupt property",
            "TryGetServerTimerObservation exposes ReadFailed and Error");
        var snapReadFail = engine.Evaluate([buffHaste], Array.Empty<ActiveBuffObservation>(), settings, tracker, false, false, 13.0, metaMap);
        CheckEqual(snapReadFail.AllStatuses[0].Readiness, CastReadinessKind.CooldownUnreadable, "ReadFailed on any timer returns CooldownUnreadable");

        // NaN Present observation converted to ReadFailed -> CooldownUnreadable
        tracker.UpdateServerTimerObservations(
            serverTimestamp: 1000.0,
            timerObservations: new Dictionary<uint, ServerTimerObservation>
            {
                [t1] = ServerTimerObservation.Present(double.NaN),
                [t2] = ServerTimerObservation.NotOnCharacter,
                [t3] = ServerTimerObservation.NotOnCharacter
            },
            chargeObservations: null,
            hydrationSucceeded: true,
            now: 14.0);
        var snapNaN = engine.Evaluate([buffHaste], Array.Empty<ActiveBuffObservation>(), settings, tracker, false, false, 14.0, metaMap);
        CheckEqual(snapNaN.AllStatuses[0].Readiness, CastReadinessKind.CooldownUnreadable, "NaN timer expiry must be CooldownUnreadable, never Ready");

        // 3. KnownCooldownSeconds (0x10001DCB..D) NEVER blocks readiness even after buff lands when server timer is ready!
        tracker.UpdateServerTimerObservations(
            serverTimestamp: 1010.0,
            timerObservations: new Dictionary<uint, ServerTimerObservation>
            {
                [t1] = ServerTimerObservation.NotOnCharacter,
                [t2] = ServerTimerObservation.NotOnCharacter,
                [t3] = ServerTimerObservation.NotOnCharacter
            },
            chargeObservations: null,
            hydrationSucceeded: true,
            now: 20.0);
        engine.Evaluate([buffHaste], Array.Empty<ActiveBuffObservation>(), settings, tracker, false, false, 20.0, metaMap);
        engine.RecordCastDispatched("haste", 20.0, settings.PendingCastGraceSeconds, tracker, buffHaste, metaMap["haste"], 0.0, 0.0);
        // Buff lands then is immediately dispelled (e.g. anti-magic / shrine) while server timers are NotOnCharacter
        engine.Evaluate([buffHaste], [new ActiveBuffObservation(1, 701, "Haste", 60.0, 60.0, false, false)], settings, tracker, false, false, 20.2, metaMap);
        var snapDispelled = engine.Evaluate([buffHaste], Array.Empty<ActiveBuffObservation>(), settings, tracker, false, false, 20.4, metaMap);
        CheckEqual(snapDispelled.AllStatuses[0].Readiness, CastReadinessKind.Ready,
            "KnownCooldownSeconds (12s) must NEVER create a speculative lockout when server timers are ready");

        // 4. Priority re-evaluation on retry: Essential #1 expiring mid-retry of Optional #2 fires IMMEDIATELY without waiting on Optional #2's retry timer!
        var prioEngine = new BuffQueueEngine();
        var prioCooldowns = new BuffCooldownTracker();
        var prioSettings = new Settings
        {
            CastRetryIntervalSeconds = 0.5,
            MaxRetriesPerBuff = 5,
            GlobalCooldownFloorSeconds = 0.0,
            CastAnimationDelaySeconds = 0.0
        };
        var prioBuffs = new[]
        {
            new BuffDefinition("core-dw", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("opt-haste", "Haste", BuffCategory.Optional, Hotbar: 1, Slot: 2)
        };

        // Initially Death Ward is Active, Haste is Missing -> CastAll attempts Haste at t=100.0 (unconfirmed)
        var dwActive = new[] { new ActiveBuffObservation(1, 501, "Death Ward", 300.0, 600.0, false, false) };
        prioEngine.Evaluate(prioBuffs, dwActive, prioSettings, prioCooldowns, false, false, 100.0);
        prioEngine.StartOrToggleCastSequence(null, 100.0, prioSettings);
        Check(prioEngine.TryStepCastSequence(prioSettings, 100.0, out var firstOpt, out _) && firstOpt!.Status.Definition.Id == "opt-haste",
            "CastAll starts with Missing Optional Haste while Essential Death Ward is active");
        prioEngine.RecordSequenceAttemptDispatched("opt-haste", 100.0, prioCooldowns);

        // At t=100.15 (still inside Haste's 0.5s retry interval!): Death Ward expires!
        // Next step MUST immediately cast Essential Death Ward without waiting on Haste's retry timer!
        prioEngine.Evaluate(prioBuffs, Array.Empty<ActiveBuffObservation>(), prioSettings, prioCooldowns, false, false, 100.15);
        Check(prioEngine.TryStepCastSequence(prioSettings, 100.15, out var urgentCore, out _) && urgentCore!.Status.Definition.Id == "core-dw",
            "Essential Death Ward expiring mid-retry of Optional Haste must fire IMMEDIATELY without waiting on Haste's retry delay");
        prioEngine.RecordSequenceAttemptDispatched("core-dw", 100.15, prioCooldowns);

        // Death Ward lands at t=100.25 -> at t=100.35 Haste is still within its own 0.5s retry interval (100.0 -> 100.5), so waits; at t=100.55 retries Haste!
        prioEngine.Evaluate(prioBuffs, dwActive, prioSettings, prioCooldowns, false, false, 100.35);
        Check(!prioEngine.TryStepCastSequence(prioSettings, 100.35, out _, out _),
            "Optional Haste still respects its own 0.5s retry interval after urgent Death Ward completes");
        prioEngine.Evaluate(prioBuffs, dwActive, prioSettings, prioCooldowns, false, false, 100.55);
        Check(prioEngine.TryStepCastSequence(prioSettings, 100.55, out var retryOpt, out _) && retryOpt!.Status.Definition.Id == "opt-haste",
            "Optional Haste retries once its own 0.5s retry interval elapses");
    }

    private static void RunV121ActiveBuffAndDynamicTextFitterTests()
    {
        // 1. Recipe / Alchemist differently-named buff matching via GrantedEffectDids & word-boundary Layer B
        var glcDef = new BuffDefinition("glc", "Greater Liquid Courage", BuffCategory.Essential, Hotbar: 1, Slot: 1);
        var glcMeta = new ResolvedBuffActionMeta(
            0x70032B5Cu,
            GrantedEffectDids: [1879049697, 1879052055, 1879072774]);
        var ghObs = new ActiveBuffObservation(
            EffectId: 9001,
            EffectDid: 1879049697,
            Name: "Greater Heroism",
            RemainingSeconds: 360.0,
            DurationSeconds: 360.0,
            IsPermanent: false,
            IsPaused: false);

        Check(BuffEffectMatcher.TryMatchActiveEffect(glcDef, [ghObs], out var matchedGlc, glcMeta) && matchedGlc?.EffectDid == 1879049697,
            "GrantedEffectDids on ResolvedBuffActionMeta matches 'Greater Liquid Courage' -> active 'Greater Heroism'");
        Check(BuffEffectMatcher.IsCandidateLearnedEffect(glcDef, ghObs, glcMeta),
            "IsCandidateLearnedEffect accepts GrantedEffectDids match");

        var queueEngine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();
        var settings = new Settings();
        var snap = queueEngine.Evaluate(
            [glcDef],
            [ghObs],
            settings,
            cooldowns,
            inTown: false,
            isDead: false,
            monotonicNow: 10.0,
            actionMetadata: new Dictionary<string, ResolvedBuffActionMeta> { ["glc"] = glcMeta });
        CheckEqual(snap.AllStatuses[0].State, BuffStateKind.Active, "BuffQueueEngine marks Greater Liquid Courage Active via GrantedEffectDids");
        CheckEqual(snap.Queue.Length, 0, "Active recipe buff must not queue for recast");

        // Strong word-boundary Layer B fallback for differently-named potions/draughts without .dat metadata
        var dispDraught = new BuffDefinition("disp-draught", "Displacement Draught", BuffCategory.Essential, Hotbar: 1, Slot: 2);
        var dispObs = new ActiveBuffObservation(9002, 77001, "Displacement", 90.0, 90.0, false, false);
        Check(BuffEffectMatcher.TryMatchActiveEffect(dispDraught, [dispObs], out var matchedDisp) && matchedDisp?.EffectDid == 77001,
            "Layer B word-boundary matches 'Displacement Draught' -> 'Displacement'");

        var goldskinPotion = new BuffDefinition("goldskin-pot", "Goldskin Potion", BuffCategory.Essential, Hotbar: 1, Slot: 3);
        var goldskinObs = new ActiveBuffObservation(9003, 77002, "Goldskin", 120.0, 120.0, false, false);
        Check(BuffEffectMatcher.TryMatchActiveEffect(goldskinPotion, [goldskinObs], out var matchedGold) && matchedGold?.EffectDid == 77002,
            "Layer B word-boundary matches 'Goldskin Potion' -> 'Goldskin'");

        // Exact Layer B match beats word-boundary match when both exist
        var heroismDef = new BuffDefinition("heroism", "Heroism", BuffCategory.Essential, Hotbar: 1, Slot: 4);
        var plainHeroismObs = new ActiveBuffObservation(9004, 77003, "Heroism", 60.0, 60.0, false, false);
        Check(BuffEffectMatcher.TryMatchActiveEffect(heroismDef, [ghObs, plainHeroismObs], out var exactHero) && exactHero?.EffectDid == 77003,
            "Exact Layer B match ('Heroism') beats word-boundary match ('Greater Heroism')");

        // 2. Anti-jitter DynamicTextFitter tests
        CheckEqual(DynamicTextFitter.CanonicalizeDigits("59.4s"), "88.8s", "CanonicalizeDigits replaces digits with '8'");
        CheckEqual(DynamicTextFitter.CanonicalizeDigits("11.1s"), "88.8s", "CanonicalizeDigits normalizes '11.1s' identically to '59.4s'");

        // Simulate proportional font where '1' is much narrower than '8' (to verify canonical digit stability)
        static float ProportionalWidth(string s, float scale)
        {
            float w = 0f;
            foreach (char c in s)
            {
                w += c switch
                {
                    '1' => 5.0f,
                    '8' => 10.0f,
                    '.' or ':' => 4.0f,
                    _ => 9.0f
                };
            }
            return w * scale;
        }

        var fitter = new DynamicTextFitter();
        float? firstScale = null;
        float? firstWidth = null;
        foreach (string tick in new[] { "59.9s", "41.7s", "23.4s", "11.1s", "10.0s" })
        {
            float sc = fitter.ComputeScale("timer", tick, availableWidthPx: 36f, ProportionalWidth, minScale: 0.62f);
            float canonW = ProportionalWidth(DynamicTextFitter.CanonicalizeDigits(tick), sc);
            Check(canonW <= 36.01f, $"Fitted canonical width {canonW} must be <= 36px for '{tick}'");
            firstScale ??= sc;
            firstWidth ??= canonW;
            Check(Math.Abs(sc - firstScale.Value) < 1e-6f, $"Zero scale jitter across 2-digit countdowns ('{tick}': {sc} vs {firstScale.Value})");
            Check(Math.Abs(canonW - firstWidth.Value) < 1e-6f, $"Zero width jitter across 2-digit countdowns ('{tick}')");
        }

        // Immediate shrink when text grows longer, then holds inside 5% hysteresis deadband without oscillating
        var hystFitter = new DynamicTextFitter();
        float sLong = hystFitter.ComputeScale("title", "Greater Evolution - Fox", availableWidthPx: 160f, ProportionalWidth, minScale: 0.62f);
        float wLong = ProportionalWidth("Greater Evolution - Fox", sLong);
        Check(wLong <= 160.01f, $"Long title fitted width {wLong} must be <= 160px");
        Check(sLong < 1.0f, $"Long title must scale down below 1.0 (got {sLong})");

        // Slightly narrower box shrinks immediately
        float sTighter = hystFitter.ComputeScale("title", "Greater Evolution - Fox", availableWidthPx: 145f, ProportionalWidth, minScale: 0.62f);
        Check(sTighter < sLong, $"Tighter box must shrink immediately ({sTighter} < {sLong})");
        Check(ProportionalWidth("Greater Evolution - Fox", sTighter) <= 145.01f, "Tighter fitted width must be <= 145px");

        // Slight expansion (< 5% scale increase) must hold previous scale inside hysteresis deadband
        float sDeadband = hystFitter.ComputeScale("title", "Greater Evolution - Fox", availableWidthPx: 150f, ProportionalWidth, minScale: 0.62f);
        Check(Math.Abs(sDeadband - sTighter) < 1e-6f, $"Small upward change (<5% hysteresis) must hold scale ({sDeadband} == {sTighter})");

        // Large expansion (>= 5% scale increase) allows upward step
        float sExpanded = hystFitter.ComputeScale("title", "Greater Evolution - Fox", availableWidthPx: 260f, ProportionalWidth, minScale: 0.62f);
        Check(Math.Abs(sExpanded - 1.0f) < 1e-6f, $"Large upward change (>=5% hysteresis) steps up to 1.0 (got {sExpanded})");

        // 3. RatchetWidthSmoother tests
        var smoother = new RatchetWidthSmoother();
        float w0 = smoother.Update(styleKey: 0, targetWidthPx: 260f, minWidthPx: 176f, maxWidthPx: 640f, nowSeconds: 10.0);
        CheckEqual(w0, 260f, "Initial width adopts target immediately");
        float wGrow = smoother.Update(styleKey: 0, targetWidthPx: 320f, minWidthPx: 176f, maxWidthPx: 640f, nowSeconds: 10.2);
        CheckEqual(wGrow, 320f, "Ratchet expands immediately");
        float wSmallDrop = smoother.Update(styleKey: 0, targetWidthPx: 312f, minWidthPx: 176f, maxWidthPx: 640f, nowSeconds: 12.0);
        CheckEqual(wSmallDrop, 320f, "Drop < 12px threshold does not shrink");
        float wEarlyShrink = smoother.Update(styleKey: 0, targetWidthPx: 250f, minWidthPx: 176f, maxWidthPx: 640f, nowSeconds: 12.5);
        CheckEqual(wEarlyShrink, 320f, "Large drop holds width before 1.2s delay");
        float wMidShrink = smoother.Update(styleKey: 0, targetWidthPx: 250f, minWidthPx: 176f, maxWidthPx: 640f, nowSeconds: 13.5);
        CheckEqual(wMidShrink, 320f, "Large drop still holds at 1.0s < 1.2s");
        float wDoneShrink = smoother.Update(styleKey: 0, targetWidthPx: 250f, minWidthPx: 176f, maxWidthPx: 640f, nowSeconds: 13.8);
        CheckEqual(wDoneShrink, 250f, "Large drop shrinks after >= 1.2s");
        float wStyleReset = smoother.Update(styleKey: 2, targetWidthPx: 290f, minWidthPx: 240f, maxWidthPx: 560f, nowSeconds: 13.9);
        CheckEqual(wStyleReset, 290f, "Style change resets ratchet immediately");

        // 4. Toggle / Stance / Mantle entity-property protection (IsToggleActiveOnEntity)
        var mantleDef = new BuffDefinition("angelic-form", "Angelic Form", BuffCategory.Essential, Hotbar: 1, Slot: 5);
        var mantleOnMeta = new Dictionary<string, ResolvedBuffActionMeta>
        {
            ["angelic-form"] = new(0x7003732Du, IsToggleActiveOnEntity: true)
        };
        var mantleOffMeta = new Dictionary<string, ResolvedBuffActionMeta>
        {
            ["angelic-form"] = new(0x7003732Du, IsToggleActiveOnEntity: false)
        };
        var toggleEngine = new BuffQueueEngine();
        var toggleSnapOn = toggleEngine.Evaluate(
            [mantleDef],
            Array.Empty<ActiveBuffObservation>(),
            settings,
            cooldowns,
            inTown: false,
            isDead: false,
            monotonicNow: 50.0,
            actionMetadata: mantleOnMeta);
        CheckEqual(toggleSnapOn.AllStatuses[0].State, BuffStateKind.Active, "Active entity toggle marks Mantle Active even with 0 active effects");
        Check(toggleSnapOn.AllStatuses[0].IsPermanent, "Active entity toggle is treated as Permanent");
        CheckEqual(toggleSnapOn.Queue.Length, 0, "Active entity toggle must NOT queue (never toggles off!)");

        var toggleSnapOff = toggleEngine.Evaluate(
            [mantleDef],
            Array.Empty<ActiveBuffObservation>(),
            settings,
            cooldowns,
            inTown: false,
            isDead: false,
            monotonicNow: 51.0,
            actionMetadata: mantleOffMeta);
        CheckEqual(toggleSnapOff.AllStatuses[0].State, BuffStateKind.Missing, "Inactive entity toggle transitions to Missing");
        CheckEqual(toggleSnapOff.Queue.Length, 1, "Inactive entity toggle queues for activation");
    }

    private static void RunV130CastWindupAndLearningTests()
    {
        // 1. BuffDefinition LearnedTimerPropIds & LearnedCastWindupSeconds normalization, immutability, and JSON compatibility
        var rawLearned = new BuffDefinition(
            Id: "alch-courage",
            DisplayName: "Greater Liquid Courage",
            Category: BuffCategory.Essential,
            Hotbar: 1,
            Slot: 1,
            LearnedTimerPropIds: [0u, 0x1000BEB8u, 0x1000BEB8u, 0x10001DCEu, 0x10001DCFu, 0x10002001u, 0x10002002u, 0x10002003u, 0x10002004u, 0x10002005u, 0x10002006u],
            LearnedCastWindupSeconds: 9.5).Normalize();
        CheckEqual(rawLearned.LearnedTimerPropIds!.Length, BuffDefinition.MaxLearnedTimerPropIds, "LearnedTimerPropIds capped at 8 distinct non-zero entries");
        Check(!rawLearned.LearnedTimerPropIds.Contains(0u), "LearnedTimerPropIds strips 0");
        CheckEqual(rawLearned.LearnedCastWindupSeconds, 6.0, "LearnedCastWindupSeconds clamped at 6.0s");

        var baseDef = new BuffDefinition("glc", "Greater Liquid Courage", BuffCategory.Essential, Hotbar: 1, Slot: 1).Normalize();
        var withTimers = baseDef.WithLearnedTimerPropIds([0u, 0x1000BEB8u, 0x10001DCEu]);
        CheckEqual(withTimers.LearnedTimerPropIds!.Length, 2, "WithLearnedTimerPropIds adds 2 non-zero timer IDs");
        var withDupTimers = withTimers.WithLearnedTimerPropIds([0x1000BEB8u]);
        Check(withDupTimers.LearnedTimerPropIds!.SequenceEqual(withTimers.LearnedTimerPropIds),
            "WithLearnedTimerPropIds preserves identical timer list when no new IDs added");
        var withWindup = withTimers.WithLearnedCastWindup(1.134);
        CheckEqual(withWindup.LearnedCastWindupSeconds, 1.13, "WithLearnedCastWindup rounds to 2 decimals");

        // Legacy JSON without LearnedTimerPropIds / LearnedCastWindupSeconds deserializes cleanly with defaults
        string legacyJson = """{"Id":"dw","DisplayName":"Death Ward","Category":"Essential","Hotbar":1,"Slot":1}""";
        var parsedLegacy = JsonSerializer.Deserialize<BuffDefinition>(legacyJson, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        })!.Normalize();
        CheckEqual(parsedLegacy.LearnedTimerPropIds!.Length, 0, "Legacy BuffDefinition JSON defaults LearnedTimerPropIds to empty");
        CheckEqual(parsedLegacy.LearnedCastWindupSeconds, 0.0, "Legacy BuffDefinition JSON defaults LearnedCastWindupSeconds to 0.0");

        // 2. ResolveEffectiveCastWindup precedence & clamping (0.25s..4.0s)
        var zeroDelaySettings = new Settings { GlobalCooldownFloorSeconds = 0.0, CastAnimationDelaySeconds = 0.0 };
        CheckEqual(BuffQueueEngine.ResolveEffectiveCastWindup(baseDef, zeroDelaySettings), 1.25, "Default cast windup falls back to 1.25s");
        CheckEqual(BuffQueueEngine.ResolveEffectiveCastWindup(baseDef.WithLearnedCastWindup(1.1), zeroDelaySettings), 1.1, "LearnedCastWindupSeconds used when override & global are 0");
        CheckEqual(BuffQueueEngine.ResolveEffectiveCastWindup(baseDef.WithLearnedCastWindup(0.10), zeroDelaySettings), 0.25, "Cast windup clamped to min 0.25s");
        CheckEqual(BuffQueueEngine.ResolveEffectiveCastWindup(baseDef.WithLearnedCastWindup(5.5), zeroDelaySettings), 4.0, "Cast windup clamped to max 4.0s");
        var globalDelaySettings = new Settings { CastAnimationDelaySeconds = 1.6 };
        CheckEqual(BuffQueueEngine.ResolveEffectiveCastWindup(baseDef.WithLearnedCastWindup(1.1), globalDelaySettings), 1.6, "Global CastAnimationDelaySeconds beats LearnedCastWindupSeconds");
        var perBuffOverride = baseDef with { CastAnimationOverrideSeconds = 2.1, LearnedCastWindupSeconds = 1.1 };
        CheckEqual(BuffQueueEngine.ResolveEffectiveCastWindup(perBuffOverride, globalDelaySettings), 2.1, "Per-buff CastAnimationOverrideSeconds beats global & learned");

        // 3. Delayed-timer Alchemist bottle throw windup bridge: holds until effect lands OR personal timer activates OR windup expires
        var bottleBuffs = new[]
        {
            new BuffDefinition("bottle1", "Greater Liquid Courage", BuffCategory.Essential, Hotbar: 1, Slot: 1, LearnedTimerPropIds: [0x1000BEB8u]),
            new BuffDefinition("bottle2", "Augment Armor", BuffCategory.Essential, Hotbar: 1, Slot: 2)
        };
        var bottleMeta = new Dictionary<string, ResolvedBuffActionMeta>
        {
            ["bottle1"] = new(0x70032B5Cu, [0x1000BEB8u]),
            ["bottle2"] = new(0x70032B5Du, [0x1000BEB9u])
        };
        var bottleEngine = new BuffQueueEngine();
        var bottleTracker = new BuffCooldownTracker { RequireHydratedTimers = true };
        bottleTracker.UpdateServerTimerObservations(
            1000.0,
            new Dictionary<uint, ServerTimerObservation>
            {
                [0x1000BEB8u] = ServerTimerObservation.NotOnCharacter,
                [0x1000BEB9u] = ServerTimerObservation.NotOnCharacter
            },
            null,
            hydrationSucceeded: true,
            now: 10.0);
        bottleTracker.UpdateGlobalCastState(0.0, 0.0, 1000.0, 0, 0, false, 10.0, hydrationSucceeded: true);
        bottleEngine.Evaluate(bottleBuffs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, bottleTracker, false, false, 10.0, bottleMeta);
        bottleEngine.StartOrToggleCastSequence(null, 10.0, zeroDelaySettings);

        Check(bottleEngine.TryStepCastSequence(zeroDelaySettings, 10.0, out var b1Step, out _) && b1Step!.Status.Definition.Id == "bottle1",
            "CastSequence selects Alchemist bottle #1");
        bottleEngine.RecordSequenceAttemptDispatched("bottle1", 10.0, bottleTracker);
        // OnRunScript confirms at t=10.02 while SpellCastStage=0 and bottle has not landed yet
        Check(bottleEngine.ConfirmSequenceAttemptClicked("bottle1", 10.02, zeroDelaySettings, bottleTracker, bottleBuffs[0], bottleMeta["bottle1"], alreadyLanded: false),
            "ConfirmSequenceAttemptClicked activates post-confirm cast-windup bridge");

        // At t=10.15, hydrated tick arrives with SpellCastStage=0, GCD=0, 0x1000BEB8=NotOnCharacter (bottle still mid-air!)
        bottleTracker.UpdateServerTimerObservations(
            1000.15,
            new Dictionary<uint, ServerTimerObservation>
            {
                [0x1000BEB8u] = ServerTimerObservation.NotOnCharacter,
                [0x1000BEB9u] = ServerTimerObservation.NotOnCharacter
            },
            null,
            hydrationSucceeded: true,
            now: 10.15);
        bottleTracker.UpdateGlobalCastState(0.0, 0.0, 1000.15, 0, 0, false, 10.15, hydrationSucceeded: true);
        bottleEngine.Evaluate(bottleBuffs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, bottleTracker, false, false, 10.15, bottleMeta);
        var midAirGate = bottleTracker.EvaluateGlobalCastGate(10.15);
        Check(!midAirGate.CanCastNow && midAirGate.Reason == "Casting...",
            $"Bottle in mid-air holds global cast gate ('Casting...'), got CanCast={midAirGate.CanCastNow} Reason='{midAirGate.Reason}'");
        Check(!bottleEngine.TryStepCastSequence(zeroDelaySettings, 10.15, out _, out _),
            "CastSequence must NOT fire Buff #2 while bottle #1 is mid-throw at +0.15s");

        // At t=11.05, bottle lands (0x1000BEB8 becomes active for 6.0s!) -> bridge releases seamlessly so Buff #2 fires immediately!
        bottleTracker.UpdateServerTimerObservations(
            1001.05,
            new Dictionary<uint, ServerTimerObservation>
            {
                [0x1000BEB8u] = ServerTimerObservation.Present(1007.05),
                [0x1000BEB9u] = ServerTimerObservation.NotOnCharacter
            },
            null,
            hydrationSucceeded: true,
            now: 11.05);
        bottleTracker.UpdateGlobalCastState(0.0, 0.0, 1001.05, 0, 0, false, 11.05, hydrationSucceeded: true);
        bottleEngine.Evaluate(bottleBuffs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, bottleTracker, false, false, 11.05, bottleMeta);
        Check(bottleTracker.EvaluateGlobalCastGate(11.05).CanCastNow,
            "Post-confirm hydrated personal timer (0x1000BEB8) releases cast-windup bridge seamlessly");
        Check(bottleEngine.TryStepCastSequence(zeroDelaySettings, 11.05, out var b2Step, out _) && b2Step!.Status.Definition.Id == "bottle2",
            "CastSequence advances cleanly to Buff #2 as soon as bottle #1 personal cooldown appears at t=1.05s");

        // 4. Instant skill: sets 0x10001DCE (0.5s GCD) at +0.10s -> bridge releases at +0.10s and tracks exact server GCD (zero extra floor!)
        var instantTracker = new BuffCooldownTracker();
        instantTracker.UpdateGlobalCastState(0.0, 0.0, 2000.0, 0, 0, false, 20.0, hydrationSucceeded: true);
        instantTracker.RecordCastWindupBridge("instant1", confirmMono: 20.0, windupSeconds: 1.25);
        Check(!instantTracker.EvaluateGlobalCastGate(20.05).CanCastNow && instantTracker.EvaluateGlobalCastGate(20.05).Reason == "Casting...",
            "Instant skill starts with cast-windup bridge active");
        instantTracker.UpdateGlobalCastState(serverSpellGcdExpiry: 2000.60, serverActionGcdExpiry: 0.0, serverNow: 2000.10, 0, 0, false, 20.10, hydrationSucceeded: true);
        Check(!instantTracker.HasActiveCastWindupBridge(20.10), "Post-confirm hydrated server GCD releases cast-windup bridge immediately");
        var gcdGate = instantTracker.EvaluateGlobalCastGate(20.10);
        Check(!gcdGate.CanCastNow && gcdGate.Reason.StartsWith("GCD", StringComparison.Ordinal),
            $"After bridge hands off to server GCD, gate tracks exact GCD reason ('{gcdGate.Reason}')");
        Check(instantTracker.EvaluateGlobalCastGate(20.65).CanCastNow,
            "Gate opens right at +0.65s (server GCD clear) with zero 1.25s fixed floor");

        // 5. Strictly post-attempt hydration guard: pre-attempt stale cooldown or failed hydration MUST NOT confirm CastSequence
        var guardEngine = new BuffQueueEngine();
        var guardTracker = new BuffCooldownTracker { RequireHydratedTimers = true };
        var guardBuffs = new[] { new BuffDefinition("g1", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1) };
        var guardMeta = new Dictionary<string, ResolvedBuffActionMeta> { ["g1"] = new(0x70001001u, [0x10003001u]) };
        guardTracker.UpdateServerTimerObservations(
            3000.0,
            new Dictionary<uint, ServerTimerObservation> { [0x10003001u] = ServerTimerObservation.NotOnCharacter },
            null,
            hydrationSucceeded: true,
            now: 30.0);
        guardTracker.UpdateGlobalCastState(0.0, 0.0, 3000.0, 0, 0, false, 30.0, hydrationSucceeded: true);
        guardEngine.Evaluate(guardBuffs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, guardTracker, false, false, 30.0, guardMeta);
        guardEngine.StartOrToggleCastSequence(null, 30.0, zeroDelaySettings);
        guardEngine.RecordSequenceAttemptDispatched("g1", 30.5, guardTracker);
        // Failed hydration tick at t=30.6 MUST NOT confirm attempt!
        guardTracker.UpdateServerTimerObservations(
            3000.6,
            new Dictionary<uint, ServerTimerObservation> { [0x10003001u] = ServerTimerObservation.Present(3010.0) },
            null,
            hydrationSucceeded: false,
            now: 30.6);
        guardTracker.UpdateGlobalCastState(3001.6, 0.0, 3000.6, 0, 0, false, 30.6, hydrationSucceeded: false);
        guardEngine.Evaluate(guardBuffs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, guardTracker, false, false, 30.6, guardMeta);
        CheckEqual(guardEngine.ActiveSequenceBuffId, "g1", "Failed hydration tick must NOT confirm active sequence attempt");
        // Strictly post-attempt successful hydration at t=30.7 DOES confirm!
        guardTracker.UpdateServerTimerObservations(
            3000.7,
            new Dictionary<uint, ServerTimerObservation> { [0x10003001u] = ServerTimerObservation.Present(3010.0) },
            null,
            hydrationSucceeded: true,
            now: 30.7);
        guardTracker.UpdateGlobalCastState(3001.7, 0.0, 3000.7, 0, 0, false, 30.7, hydrationSucceeded: true);
        guardEngine.Evaluate(guardBuffs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, guardTracker, false, false, 30.7, guardMeta);
        Check(guardEngine.ActiveSequenceBuffId is null, "Post-attempt hydrated server timer/GCD confirms active sequence attempt");

        // 6. Hotbar item charges (0 -> NoCharges, positive -> Ready) & LearnedTimerPropIds checked directly in ComputeCooldownState
        var itemTracker = new BuffCooldownTracker { RequireHydratedTimers = true };
        var itemDef = new BuffDefinition("scroll-hf", "Scroll of Heroes' Feast", BuffCategory.Essential, Hotbar: 5, Slot: 4, LearnedTimerPropIds: [0x1000C001u]).Normalize();
        itemTracker.UpdateServerTimerObservations(
            4000.0,
            new Dictionary<uint, ServerTimerObservation> { [0x1000C001u] = ServerTimerObservation.Present(4008.0) },
            null,
            hydrationSucceeded: true,
            now: 40.0);
        var rdCd = itemTracker.EvaluateReadiness(itemDef, meta: null, currentSelfSp: 500, now: 40.0, out double itemCdRem, out _, out _, out _);
        CheckEqual(rdCd, CastReadinessKind.OnCooldown, "LearnedTimerPropIds enforces OnCooldown even when static meta is null");
        Check(itemCdRem > 7.5, $"LearnedTimerPropIds remaining ~8.0s, got {itemCdRem:0.00}");

        itemTracker.UpdateServerTimerObservations(
            4010.0,
            new Dictionary<uint, ServerTimerObservation> { [0x1000C001u] = ServerTimerObservation.NotOnCharacter },
            null,
            hydrationSucceeded: true,
            now: 50.0);
        itemTracker.UpdateHotbarItemCharges(new Dictionary<(int, int), int?> { [(5, 4)] = 0 });
        var rdNoChg = itemTracker.EvaluateReadiness(itemDef, meta: null, currentSelfSp: 500, now: 50.0, out _, out int? itemChg, out _, out _);
        CheckEqual(rdNoChg, CastReadinessKind.NoCharges, "Hotbar item with 0 charges/quantity reports NoCharges");
        CheckEqual(itemChg, 0, "ChargesRemaining reports 0");

        itemTracker.UpdateHotbarItemCharges(new Dictionary<(int, int), int?> { [(5, 4)] = 3 });
        var rdReady = itemTracker.EvaluateReadiness(itemDef, meta: null, currentSelfSp: 500, now: 50.0, out _, out itemChg, out _, out _);
        CheckEqual(rdReady, CastReadinessKind.Ready, "Hotbar item with 3 charges reports Ready");
        CheckEqual(itemChg, 3, "ChargesRemaining reports 3");

        // 7. Off-GCD personal cooldown (0x1000BEB8 = 5.0s, 0 shared GCD) jumping immediately at t=+0.10s MUST NOT prematurely release windup bridge!
        var offGcdDefs = new[]
        {
            new BuffDefinition("offgcd-1", "Action Boost: Attack", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("offgcd-2", "Action Boost: Defense", BuffCategory.Essential, Hotbar: 1, Slot: 2)
        };
        var offGcdMeta = new Dictionary<string, ResolvedBuffActionMeta>
        {
            ["offgcd-1"] = new(0x70040001u, [0x1000BEB8u]),
            ["offgcd-2"] = new(0x70040002u, [0x1000BEB9u])
        };
        var offGcdEngine = new BuffQueueEngine();
        var offGcdTracker = new BuffCooldownTracker { RequireHydratedTimers = true };
        offGcdTracker.UpdateServerTimerObservations(
            5000.0,
            new Dictionary<uint, ServerTimerObservation>
            {
                [0x1000BEB8u] = ServerTimerObservation.NotOnCharacter,
                [0x1000BEB9u] = ServerTimerObservation.NotOnCharacter
            },
            null,
            hydrationSucceeded: true,
            now: 60.0);
        offGcdTracker.UpdateGlobalCastState(0.0, 0.0, 5000.0, 0, 0, false, 60.0, hydrationSucceeded: true);
        offGcdEngine.Evaluate(offGcdDefs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, offGcdTracker, false, false, 60.0, offGcdMeta);
        offGcdEngine.StartOrToggleCastSequence(null, 60.0, zeroDelaySettings);
        Check(offGcdEngine.TryStepCastSequence(zeroDelaySettings, 60.0, out _, out _), "Off-GCD sequence dispatches Buff #1");
        offGcdEngine.RecordSequenceAttemptDispatched("offgcd-1", 60.0, offGcdTracker);
        offGcdEngine.ConfirmSequenceAttemptClicked("offgcd-1", 60.01, zeroDelaySettings, offGcdTracker, offGcdDefs[0], offGcdMeta["offgcd-1"], alreadyLanded: false);

        // At t=60.10 (+0.09s): personal timer 0x1000BEB8 jumps to 5.0s while shared GCD is 0.0s and buff has NOT landed yet!
        offGcdTracker.UpdateServerTimerObservations(
            5000.10,
            new Dictionary<uint, ServerTimerObservation>
            {
                [0x1000BEB8u] = ServerTimerObservation.Present(5005.10),
                [0x1000BEB9u] = ServerTimerObservation.NotOnCharacter
            },
            null,
            hydrationSucceeded: true,
            now: 60.10);
        offGcdTracker.UpdateGlobalCastState(0.0, 0.0, 5000.10, 0, 0, false, 60.10, hydrationSucceeded: true);
        offGcdEngine.Evaluate(offGcdDefs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, offGcdTracker, false, false, 60.10, offGcdMeta);
        Check(!offGcdTracker.EvaluateGlobalCastGate(60.10).CanCastNow,
            "Immediate personal cooldown jump (0 shared GCD) at +0.10s must NOT prematurely clear windup bridge mid-animation");
        Check(!offGcdEngine.TryStepCastSequence(zeroDelaySettings, 60.10, out _, out _),
            "Off-GCD Buff #2 must NOT clip Buff #1 at +0.10s before Buff #1 lands");

        // At t=60.45 (+0.44s): Buff #1 lands -> HasBuffLanded releases windup bridge immediately (zero 1.25s floor!)
        offGcdEngine.Evaluate(
            offGcdDefs,
            [new ActiveBuffObservation(9901, 0x6A000001, "Action Boost: Attack", 20.0, 20.0, false, false)],
            zeroDelaySettings,
            offGcdTracker,
            false,
            false,
            60.45,
            offGcdMeta);
        Check(offGcdTracker.EvaluateGlobalCastGate(60.45).CanCastNow,
            "Buff #1 landing at +0.45s immediately releases off-GCD windup bridge");
        Check(offGcdEngine.TryStepCastSequence(zeroDelaySettings, 60.45, out var offGcdStep2, out _) && offGcdStep2!.Status.Definition.Id == "offgcd-2",
            "Off-GCD Buff #2 fires cleanly as soon as Buff #1 lands at +0.45s");

        // Also verify: if CastSequence confirms Buff #2 via hydrated personal timer (0 shared GCD, no OnRunScript), bridge STILL arms!
        offGcdEngine.RecordSequenceAttemptDispatched("offgcd-2", 60.45, offGcdTracker);
        offGcdTracker.UpdateServerTimerObservations(
            5000.55,
            new Dictionary<uint, ServerTimerObservation>
            {
                [0x1000BEB8u] = ServerTimerObservation.Present(5005.10),
                [0x1000BEB9u] = ServerTimerObservation.Present(5005.55)
            },
            null,
            hydrationSucceeded: true,
            now: 60.55);
        offGcdTracker.UpdateGlobalCastState(0.0, 0.0, 5000.55, 0, 0, false, 60.55, hydrationSucceeded: true);
        offGcdEngine.Evaluate(
            offGcdDefs,
            [new ActiveBuffObservation(9901, 0x6A000001, "Action Boost: Attack", 19.9, 20.0, false, false)],
            zeroDelaySettings,
            offGcdTracker,
            false,
            false,
            60.55,
            offGcdMeta);
        Check(offGcdEngine.ActiveSequenceBuffId is null && offGcdTracker.IsCastWindupBridgeActiveFor("offgcd-2", 60.55),
            "Personal-timer confirmation with 0 shared GCD arms windup bridge until buff lands");

        // 8. Learned slow cast (LearnedCastWindupSeconds = 1.45s > 1.0s shared GCD) MUST NOT be cut off at 1.0s when 0x10001DCE jumps!
        var slowDefs = new[]
        {
            new BuffDefinition("slow-1", "Greater Evolution - Fox", BuffCategory.Essential, Hotbar: 1, Slot: 1, LearnedCastWindupSeconds: 1.45).Normalize(),
            new BuffDefinition("slow-2", "Elemental Skin", BuffCategory.Essential, Hotbar: 1, Slot: 2)
        };
        var slowEngine = new BuffQueueEngine();
        var slowTracker = new BuffCooldownTracker();
        slowTracker.UpdateGlobalCastState(0.0, 0.0, 6000.0, 0, 0, false, 70.0, hydrationSucceeded: true);
        slowEngine.Evaluate(slowDefs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, slowTracker, false, false, 70.0);
        slowEngine.StartOrToggleCastSequence(null, 70.0, zeroDelaySettings);
        slowEngine.RecordSequenceAttemptDispatched("slow-1", 70.0, slowTracker);
        slowEngine.ConfirmSequenceAttemptClicked("slow-1", 70.02, zeroDelaySettings, slowTracker, slowDefs[0], null, alreadyLanded: false);

        // At t=70.10: shared 1.0s spell GCD (0x10001DCE) jumps (expires at serverTs 6001.00 -> mono 71.00)
        slowTracker.UpdateGlobalCastState(serverSpellGcdExpiry: 6001.00, serverActionGcdExpiry: 0.0, serverNow: 6000.10, 0, 0, false, 70.10, hydrationSucceeded: true);
        Check(slowTracker.IsCastWindupBridgeActiveFor("slow-1", 70.10),
            "1.0s server GCD jump at +0.10s must NOT wipe out 1.45s LearnedCastWindupSeconds bridge");
        // At t=71.10 (after 1.0s GCD has expired, but before 1.45s windup or buff landing!): gate MUST still hold!
        slowTracker.UpdateGlobalCastState(0.0, 0.0, 6001.10, 0, 0, false, 71.10, hydrationSucceeded: true);
        slowEngine.Evaluate(slowDefs, Array.Empty<ActiveBuffObservation>(), zeroDelaySettings, slowTracker, false, false, 71.10);
        Check(!slowTracker.EvaluateGlobalCastGate(71.10).CanCastNow,
            "LearnedCastWindupSeconds = 1.45s must continue holding gate at +1.10s after 1.0s GCD expires");
        Check(!slowEngine.TryStepCastSequence(zeroDelaySettings, 71.10, out _, out _),
            "Buff #2 must NOT clip 1.45s learned slow cast at +1.10s");
        // When slow buff lands at t=71.35 (or after 71.45s), gate opens immediately!
        slowEngine.Evaluate(
            slowDefs,
            [new ActiveBuffObservation(9902, 0x6A000002, "Greater Evolution - Fox", 300.0, 300.0, false, false)],
            zeroDelaySettings,
            slowTracker,
            false,
            false,
            71.35);
        Check(slowTracker.EvaluateGlobalCastGate(71.35).CanCastNow,
            "Slow cast landing at +1.35s releases 1.45s learned windup bridge immediately");

        // Explicit user CastAnimationOverrideSeconds = 2.0s holds _localAnimationUntil even after buff lands
        var userOverrideDef = new BuffDefinition("ovr-1", "Custom Slow Cast", BuffCategory.Essential, Hotbar: 1, Slot: 1, CastAnimationOverrideSeconds: 2.0).Normalize();
        var ovrTracker = new BuffCooldownTracker();
        var ovrEngine = new BuffQueueEngine();
        ovrEngine.RecordCastDispatched("ovr-1", 80.0, 2.2, ovrTracker, userOverrideDef, null, 0.0, 0.0);
        ovrEngine.Evaluate([userOverrideDef], [new ActiveBuffObservation(9903, 0x6A000003, "Custom Slow Cast", 300.0, 300.0, false, false)], zeroDelaySettings, ovrTracker, false, false, 80.5);
        Check(!ovrTracker.EvaluateGlobalCastGate(81.5).CanCastNow && ovrTracker.EvaluateGlobalCastGate(81.5).Reason.StartsWith("Animation", StringComparison.Ordinal),
            "Explicit CastAnimationOverrideSeconds = 2.0s holds _localAnimationUntil even after buff lands");
        Check(ovrTracker.EvaluateGlobalCastGate(82.05).CanCastNow, "Explicit CastAnimationOverrideSeconds opens at +2.05s");

        // 9. Moonsea_Warned_Panther.json real-world character profile 100% backwards-compatible round-trip
        string pantherTmpDir = Path.Combine(Path.GetTempPath(), "bb-v130-panther-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pantherStore = new SettingsStore(pantherTmpDir);
            string charPath = pantherStore.GetCharacterConfigPath("Moonsea_Warned_Panther");
            Directory.CreateDirectory(Path.GetDirectoryName(charPath)!);
            File.WriteAllText(charPath, """
            {
              "PluginEnabled": true,
              "HudStyle": "CompactPill",
              "FontSizePixels": 15,
              "GlobalCooldownFloorSeconds": 0,
              "CastAnimationDelaySeconds": 0,
              "CooldownTimingSchemaVersion": 2,
              "SingleButtonCastAll": true,
              "Buffs": [
                {
                  "Id": "greater-liquid-courage",
                  "DisplayName": "Greater Liquid Courage",
                  "Category": "Essential",
                  "Hotbar": 5,
                  "Slot": 6,
                  "ActionDid": 0,
                  "EffectDids": [],
                  "EarlyRefreshSeconds": 0,
                  "CooldownOverrideSeconds": 0,
                  "Enabled": true,
                  "CastAnimationOverrideSeconds": 0,
                  "ExtendMode": "Standard",
                  "IsHotbar": true,
                  "IsDirectAction": false,
                  "IsCastConfigured": true
                },
                {
                  "Id": "displacement-draught",
                  "DisplayName": "Displacement Draught",
                  "Category": "Essential",
                  "Hotbar": 8,
                  "Slot": 10,
                  "ActionDid": 0,
                  "EffectDids": [1879074082],
                  "EarlyRefreshSeconds": 0,
                  "CooldownOverrideSeconds": 0,
                  "Enabled": true,
                  "CastAnimationOverrideSeconds": 0,
                  "ExtendMode": "Standard",
                  "IsHotbar": true,
                  "IsDirectAction": false,
                  "IsCastConfigured": true
                }
              ]
            }
            """);

            Settings loadedPanther = pantherStore.LoadForCharacter("Moonsea_Warned_Panther")!;
            CheckEqual(loadedPanther.Buffs.Length, 2, "Moonsea_Warned_Panther profile loads both buffs");
            CheckEqual(loadedPanther.Buffs[0].Id, "greater-liquid-courage", "First buff ID preserved");
            CheckEqual(loadedPanther.Buffs[0].Hotbar, 5, "First buff Hotbar=5 preserved");
            CheckEqual(loadedPanther.Buffs[0].Slot, 6, "First buff Slot=6 preserved");
            CheckEqual(loadedPanther.Buffs[0].LearnedTimerPropIds!.Length, 0, "Legacy buff LearnedTimerPropIds defaults to empty");
            CheckEqual(loadedPanther.Buffs[0].LearnedCastWindupSeconds, 0.0, "Legacy buff LearnedCastWindupSeconds defaults to 0.0");
            CheckEqual(loadedPanther.Buffs[1].EffectDids![0], 1879074082, "Second buff EffectDid preserved");

            loadedPanther.Buffs[0] = loadedPanther.Buffs[0]
                .WithLearnedTimerPropIds([0x1000BEB8u])
                .WithLearnedCastWindup(1.12);
            pantherStore.SaveForCharacter("Moonsea_Warned_Panther", loadedPanther);

            Settings reloadedPanther = pantherStore.LoadForCharacter("Moonsea_Warned_Panther")!;
            CheckEqual(reloadedPanther.Buffs[0].LearnedTimerPropIds![0], 0x1000BEB8u, "Saved LearnedTimerPropIds round-trips cleanly");
            CheckEqual(reloadedPanther.Buffs[0].LearnedCastWindupSeconds, 1.12, "Saved LearnedCastWindupSeconds round-trips cleanly");
            CheckEqual(reloadedPanther.Buffs[1].EffectDids![0], 1879074082, "Sibling buff preserved untouched");
        }
        finally
        {
            try { Directory.Delete(pantherTmpDir, recursive: true); } catch { }
        }
    }
}
