# Buff Bot Architecture

## Solution Layout

Buff Bot (`VoK.BuffBot`) shares a 100% portable, dependency-free core across both Dungeon Helper hosts and the behavioral test suite:

```
BuffBot.sln
├── src/                        # DH 4 plugin (net8.0-windows, AnyCPU, VoK.Sdk 4.2.1.0)
│   ├── Contracts.cs            # Shared: enums, HotkeyBinding/HotkeyMatcher, BuffDefinition, BuffCooldownTracker, snapshots
│   ├── BuffEffectMatcher.cs    # Shared: exact DID + normalized-name + ablative/permanent effect matching
│   ├── BuffQueueEngine.cs      # Shared: 3-tier priority queue, 2.2s pending-cast grace, pre-fight window, snooze
│   ├── HudPresentation.cs      # Shared: CompactPill / ChipStrip layout, zero-jitter TabularMetrics, pulse math
│   ├── UiThemePalette.cs       # Shared: EberronGold / CannithArcane / FeywildTwilight palettes
│   ├── Settings.cs             # Shared: Settings schema, validation, SettingsStore (per-character atomic JSON)
│   ├── BuffBotPlugin.cs        # DH 4 IDdoPlugin entry point
│   ├── Dh4BuffEngine.cs        # DH 4 polling, hotbar/action cast dispatch, active-buff importer, /bb parser
│   ├── BuffOverlayForm.cs      # DH 4 interactive GDI+ Form HUD (WDA_EXCLUDEFROMCAPTURE)
│   └── BuffConfigControl.cs    # DH 4 WinForms configuration UI
├── src-dh5/                    # DH 5 Beta plugin (net10.0, x64, VoK.Sdk 5.3.0.0)
│   ├── Dh5Plugin.cs            # IPlugin entry point ([PluginId], [PluginName], [PluginIcon], WindowVisible)
│   ├── Dh5BuffEngine.cs        # Non-blocking async ThreadPool polling, event subscriptions, cast dispatch, /bb commands
│   └── Dh5BuffBotUi.cs         # Lock-free, zero-disk-I/O ImGuiNET peripheral HUD + tabbed config window
└── tests/
    ├── BuffBot.Tests.csproj    # Portable behavioral & contract snapshot tests (net8.0)
    ├── WindowsSmoke/           # DH 4 ZIP + WinForms/DIB layout smoke harness
    └── Dh5Smoke/               # DH 5 ZIP + cryptographic trust-gate + PE/security scanner + mocked VoK.Sdk 5.3.0.0 runtime
```

## Core Engine Pipeline

1. **Observation**: Each host reads active player effects (`ActiveBuffObservation`), character/server identity, town/death state, SP, server cooldown timers, and charge properties (`0x10002253` / `0x100041BD`).
2. **Matching (`BuffEffectMatcher`)**: Matches tracked `BuffDefinition` entries against active observations by learned/configured `EffectDids` first, falling back to normalized display-name matching. When `AutoLearnEffectDids` is enabled, newly appearing effects right after a cast are recorded onto the matching buff definition.
3. **Readiness (`BuffCooldownTracker`)**: Evaluates each buff as `Snoozed`, `PendingCast`, `Unconfigured`, `OnCooldown`, `NoCharges`, `LowSpellPoints`, or `Ready`, combining server timer projection with local cast cooldowns and the `PendingCastGraceSeconds` (`2.2s` default) window.
4. **Prioritized Queue (`BuffQueueEngine`)**:
   - Orders actionable buffs by category priority: **Core (`Essential`)** > **Pre-Fight (`PreFight`, when armed)** > **Secondary (`Optional`)**.
   - Within a category, missing buffs precede expiring buffs, ordered by shortest remaining time and configured order.
   - Multi-buff spam protection: pressing the unified cast hotkey casts the top ready buff, immediately places it in `PendingCast` for `2.2s`, and advances the queue to the next ready buff without double-casting.
5. **Presentation (`HudPresentation` & `TabularMetrics`)**:
   - Produces a `BuffHudSnapshot` consumed lock-free by both the DH 4 GDI+ overlay and the DH 5 ImGui overlay.
   - Supports `CompactPill` and `ChipStrip` styles with `AutoHideWhenAllActive` and fixed-width tabular countdown slots (`0.000 px` horizontal jitter).

## DH 5 Safety & Threading Invariants

- `ClientFrameStep()` and `ImGui_Render()` never block on async tasks (no `.Result` or `.GetAwaiter().GetResult()`) and perform zero disk I/O.
- `Dh5BuffEngine` publishes immutable `BuffHudSnapshot` and `Settings` references via `Volatile.Write` / `Volatile.Read`.
- `IPlugin.WindowVisible` is explicitly overridden (`false` by default) and `ToolbarImage` returns `null` so DH 5 loads the embedded 36x36 RGBA PNG via `[PluginIcon("Icon.png")]`.
- Zero unsafe code (`AllowUnsafeBlocks=false`) and zero forbidden P/Invokes, TypeRefs, or MemberRefs under the DH 5 `PluginLoader` security scanner.
