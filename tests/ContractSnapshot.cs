using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using VoK.BuffBot;

// Observations of the implementation, emitted only after all behavioral assertions pass.
// Removing/changing compatibility observations requests major; adding them minor.
internal static class ContractSnapshot
{
    public static void Write(string path)
    {
        var compatibility = new SortedDictionary<string, object>();
        foreach (var property in typeof(Settings).GetProperties())
            compatibility["settings." + property.Name] = property.PropertyType.ToString();
        foreach (var category in Enum.GetValues<BuffCategory>())
            compatibility["category." + category] = (int)category;
        foreach (var style in Enum.GetValues<HudDisplayStyle>())
            compatibility["hud-style." + style] = (int)style;
        foreach (var theme in Enum.GetValues<UiTheme>())
            compatibility["theme." + theme] = (int)theme;
        foreach (var state in Enum.GetValues<BuffStateKind>())
            compatibility["buff-state." + state] = (int)state;
        foreach (var readiness in Enum.GetValues<CastReadinessKind>())
            compatibility["cast-readiness." + readiness] = (int)readiness;
        foreach (var extendMode in Enum.GetValues<BuffExtendMode>())
            compatibility["extend-mode." + extendMode] = (int)extendMode;
        compatibility["buff-definition.LearnedTimerPropIds"] = typeof(BuffDefinition).GetProperty(nameof(BuffDefinition.LearnedTimerPropIds))!.PropertyType.ToString();
        compatibility["buff-definition.LearnedCastWindupSeconds"] = typeof(BuffDefinition).GetProperty(nameof(BuffDefinition.LearnedCastWindupSeconds))!.PropertyType.ToString();

        var settings = new Settings();
        var engine = new BuffQueueEngine();
        var cooldowns = new BuffCooldownTracker();
        var buffs = new[]
        {
            new BuffDefinition("death-ward", "Death Ward", BuffCategory.Essential, Hotbar: 1, Slot: 1),
            new BuffDefinition("haste", "Haste", BuffCategory.Optional, Hotbar: 1, Slot: 2),
            new BuffDefinition("tensers", "Tenser's Transformation", BuffCategory.PreFight, Hotbar: 1, Slot: 3)
        };

        var snap = engine.Evaluate(buffs, Array.Empty<ActiveBuffObservation>(), settings, cooldowns, false, false, 10.0);
        var next = engine.SelectNextCastable(null, settings, 10.0);
        var frame = HudPresentation.Compute(snap, settings);

        compatibility["queue.primary-essential-first"] = next.Item?.Status.Definition.Id ?? "";
        compatibility["queue.prefight-silent-unarmed"] = snap.PreFightMissingCount == 0 && snap.Queue.Length == 2;
        compatibility["matcher.mass-death-ward-normalized"] = BuffEffectMatcher.NormalizeBuffName("Mass Death Ward");
        compatibility["tabular.compact-59-59"] = TabularMetrics.FormatRemainingCompact(3599.0);
        compatibility["tabular.compact-zero"] = TabularMetrics.FormatRemainingCompact(0.0);

        var features = new SortedDictionary<string, object>
        {
            ["settings.plugin-enabled-default"] = settings.PluginEnabled,
            ["settings.hud-enabled-default"] = settings.HudEnabled,
            ["settings.hud-style-default"] = settings.HudStyle.ToString(),
            ["settings.auto-hide-default"] = settings.AutoHideWhenAllActive,
            ["settings.hud-x-default"] = settings.HudX,
            ["settings.hud-y-default"] = settings.HudY,
            ["settings.hud-opacity-default"] = settings.HudOpacity,
            ["settings.font-default"] = settings.FontSizePixels,
            ["settings.exclude-capture-default"] = settings.ExcludeFromCapture,
            ["settings.theme-default"] = settings.Theme.ToString(),
            ["settings.suppress-in-town-default"] = settings.SuppressInTown,
            ["settings.suppress-while-dead-default"] = settings.SuppressWhileDead,
            ["settings.hide-guild-buffs-default"] = settings.HideGuildShipBuffsInPicker,
            ["settings.early-refresh-default"] = settings.EarlyRefreshSeconds,
            ["settings.long-buff-early-refresh-default"] = settings.LongBuffEarlyRefreshSeconds,
            ["settings.pending-cast-grace-default"] = settings.PendingCastGraceSeconds,
            ["settings.prefight-window-default"] = settings.PreFightWindowSeconds,
            ["settings.snooze-default"] = settings.SnoozeSeconds,
            ["settings.show-optional-default"] = settings.ShowOptionalOnHud,
            ["settings.unified-includes-optional-default"] = settings.UnifiedHotkeyIncludesOptional,
            ["settings.unified-includes-prefight-default"] = settings.UnifiedHotkeyIncludesPreFightWhenArmed,
            ["settings.sound-on-essential-expire-default"] = settings.SoundOnEssentialExpire,
            ["settings.auto-learn-dids-default"] = settings.AutoLearnEffectDids,
            ["settings.global-cooldown-floor-default"] = settings.GlobalCooldownFloorSeconds,
            ["settings.cast-animation-delay-default"] = settings.CastAnimationDelaySeconds,
            ["settings.cast-retry-interval-default"] = settings.CastRetryIntervalSeconds,
            ["settings.max-retries-per-buff-default"] = settings.MaxRetriesPerBuff,
            ["settings.respect-gcd-on-single-cast-default"] = settings.RespectGlobalCooldownOnSingleCast,
            ["settings.stop-cast-all-on-user-action-default"] = settings.StopCastAllOnUserAction,
            ["settings.single-button-cast-all-default"] = settings.SingleButtonCastAll,
            ["settings.max-buffs"] = Settings.MaxBuffCount,
            ["hotkey.unified-default"] = settings.CastNextUnifiedHotkey.Format(),
            ["global-gate.progress-bar-safety-cap-seconds"] = BuffCooldownTracker.ProgressBarSafetyCapSeconds,
            ["global-gate.default-cast-windup-bridge-seconds"] = BuffCooldownTracker.DefaultCastWindupBridgeSeconds,
            ["global-gate.min-cast-windup-bridge-seconds"] = BuffCooldownTracker.MinCastWindupBridgeSeconds,
            ["global-gate.max-cast-windup-bridge-seconds"] = BuffCooldownTracker.MaxCastWindupBridgeSeconds,
            ["buff-definition.max-learned-timers"] = BuffDefinition.MaxLearnedTimerPropIds,
            ["cast-windup.default-effective-seconds"] = BuffQueueEngine.ResolveEffectiveCastWindup(buffs[0], settings),
            ["cast-sequence.stall-timeout-seconds"] = BuffQueueEngine.CastSequenceStallTimeoutSeconds,
            ["theme.palette-count"] = UiThemePalette.All.Length,
            ["category.essential-label"] = BuffCategory.Essential.DisplayName(),
            ["category.optional-label"] = BuffCategory.Optional.DisplayName(),
            ["category.prefight-label"] = BuffCategory.PreFight.DisplayName(),
            ["hud.pulse-duration-seconds"] = BuffQueueEngine.PulseDurationSeconds,
            ["hud.pulse-cycle-seconds"] = BuffQueueEngine.PulseCycleSeconds,
            ["hud.primary-visible-when-missing"] = frame.Visible && frame.PrimaryTitle == "Death Ward",
            ["metamagic.extend-mask"] = (int)MetamagicHelper.MetamagicExtendMask,
            ["metamagic.extend-default-mode"] = BuffExtendMode.Standard.ToString()
        };

        string fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(
            fullPath,
            JsonSerializer.Serialize(new { schema = 1, compatibility, features }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
