# Buff Bot Architecture

## Solution Layout

Buff Bot (`VoK.BuffBot`) shares a 100% portable, dependency-free core across both Dungeon Helper hosts and the behavioral test suite:

```
BuffBot.sln
├── src/                        # DH 4 plugin (net8.0-windows, AnyCPU, VoK.Sdk 4.2.1.0)
│   ├── Contracts.cs            # Shared: enums, HotkeyBinding/HotkeyMatcher, BuffDefinition, BuffCooldownTracker, snapshots
│   ├── BuffEffectMatcher.cs    # Shared: exact DID + normalized-name + ablative/permanent effect matching
│   ├── BuffQueueEngine.cs      # Shared: 3-tier priority queue, 2.2s pending-cast grace, pre-fight window, snooze
│   ├── HudPresentation.cs      # Shared: CompactPill / ChipStrip / RadialRing layout, closest-to-refresh timer, zero-jitter TabularMetrics, pulse math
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

1. **Event-Driven Observation & Multi-Source `.dat` Resolution**:
   - **Active Effects (Zero Steady-State Polling)**: Both `Dh5BuffEngine` and `Dh4BuffEngine` seed `GetActiveEffects()` on character login/attach (with up to 3 startup checks spaced `>= 1.0s` only while `_liveEffectsById` is empty), then maintain `_liveEffectsById` purely from `OnEffectExpress`, `OnEffectUpdateDuration`, `OnEffectAblativeUse`, `OnEffectDialog`, and `OnEffectSuppress` using DDO's relative `ApplicationTimestamp` (`<= 0` elapsed on zone-in, never subtracting `GetServerTimestamp()`), negative-duration permanent detection, and `0x10000A46` (`Effect_IsInstantaneous`) one-shot filtering. Static effect weenie metadata (`Name`, `0x100018AA` `Name_Qualified`, `0x10000A49` harmful, `0x1000B046` guild, `0x10000A46` instantaneous, base duration) is cached once per `EffectDid` (bounded to `1024` entries, with no negative-cache poisoning).
   - **Hotbar, SLA/Feat/Toggle `.dat` Graph, & Cooldown Hydration**: DH 5 refreshes hotbars only on `OnHotbarChange` / attach (including `ShortcutType == 2` item clickies and `0x100011AF` Alchemist recipes), and falls back to `ICharacter.Properties` (`0x100012E8`, `0x100025BD`, `0x10001891`, `0x10001529`) when `GetSpellbooks()` is empty mid-session. Action metadata follows `0x10001AE9` / `0x100011AF` -> `0x100011CB` (`Spell_Master`), `0x100011AD` (`Spell_Array`), `0x10002CB2` (`Spell_Choice_Array`), `0x10005CFD`/`0x10005CFB`/`0x10001801` -> `0x10001809` (`Feat_BaseFeat`), and `0x1000354D`/`0x100087D6` (`GrantedSpell` / `GrantedSpells_Array`), preserving active SLA outer `ResolvedActionDid`, `SpCost`, and primary `Timer1` while harvesting `GrantedEffectDids` (`0x10000A8D`, `0x10001D75`, `0x10000A1C`), non-metamagic `TogglePropertyId` (`0x10001D47`), and 3 cooldown timer property IDs (`0x10001DCA`, `0x10001DC6`, `0x10001DC7`) hydrated in a single batched `UpdateProperties` pass alongside character/server identity, town/death state, SP, charge counters (`0x10002253` / `0x100041BD`), live Spell/Action GCD timers (`0x10001DCE` / `0x10001DCF`), casting/effect stages (`0x10000B7B` / `0x10001A79`), progress bar events (`OnProgressStart` / `OnProgressStop`), Extend Spell feat gating (`0x1000203D` / `0x70002EDE` / `0x7000D0F3` / `0x1000204D`), and spell metamagic compatibility (`0x1000204C`).
2. **Matching & Active Toggle Protection (`BuffEffectMatcher` & `BuffQueueEngine`)**: Matches tracked `BuffDefinition` entries against active observations via Layer A (`EffectDids`, `.dat`-resolved `GrantedEffectDids`, and `SpellDid`/`SourceDid` against `ActionDid`/`ResolvedActionDid`) first, falling back to Layer B normalized exact and word-boundary display-name matching (e.g., `"Displacement Draught"` -> `"Displacement"`). Active non-metamagic entity toggles (`0x10001D47` != 0 on `selfEntity`) are treated as `Active` (`IsPermanent = true`) so Mantles, Stances, Imbues, and Shrouds are never accidentally recast OFF.
3. **3-Way Cooldown Readiness & Global Cast Gate (`BuffCooldownTracker`)**: Evaluates each buff as `Snoozed`, `PendingCast`, `Unconfigured`, `OnCooldown`, `CooldownUnreadable` (`"CD?"`), `NoCharges`, `LowSpellPoints`, or `Ready`. Reads character timer properties as `double`, `float`, or `int`/`uint`/`long` in server time (`endsAt - GetServerTimestamp()`, `0.05s` epsilon) using explicit 3-way `ServerTimerObservation` (`NotOnCharacter` / `Present` / `ReadFailed`) so failed/unhydrated reads never appear ready and `0x10001DCB..D` (`KnownCooldownSeconds`) never creates speculative lockouts. Default `GlobalCooldownFloorSeconds` and `CastAnimationDelaySeconds` are `0.0` (with one-time `CooldownTimingSchemaVersion = 2` migration preserving custom values).
4. **Prioritized Queue & Single-Button Sequential Cast-All (`BuffQueueEngine`)**:
   - Orders actionable buffs by category priority: **Core (`Essential`)** > **Pre-Fight (`PreFight`, when armed)** > **Secondary (`Optional`)**.
   - Within a category, missing buffs precede expiring buffs, ordered by shortest remaining time and configured order.
   - Single-Button Sequential Default (`SingleButtonCastAll = true`): `Ctrl+Shift+B` (`CastNextUnifiedHotkey`) and Micro-HUD pill clicks call `StartOrToggleCastAll(category: null, respectUnifiedScopeSettings: true)`, honoring `UnifiedHotkeyIncludesOptional` and `UnifiedHotkeyIncludesPreFightWhenArmed`. Dedicated `CastAllHotkey` / `/bb castall` / `[Cast All]` always casts Core + Secondary (+ armed Pre-Fight). Setting `SingleButtonCastAll = false` (`/bb single off`) switches primary hotkeys and Micro-HUD clicks to 1-buff-per-tap (`RespectGlobalCooldownOnSingleCast`).
   - Auto-paced `Cast All` / `Cast Category`: re-evaluates the highest-priority urgent ready buff on every tick (applying per-buff `CastRetryIntervalSeconds` `0.5s` spacing and `MaxRetriesPerBuff` `10` cap) until DH confirms execution (`OnHotbarUsage`, `OnRunScript`, `OnProgressStart`, cast stage/GCD/cooldown update, or active effect landing), and hard-stops immediately on any user action (`StopCastAllOnUserAction`) via managed DH input events (`OnUserInput`, `OnUserInputState(InputState.Pressed)`, `KeyDown`, unsolicited `OnHotbarUsage`), town entry, or death.
   - Per-Buff Extend Spell (`MetamagicHelper` / `BuffExtendMode`): gated strictly on `CharacterHasExtend` and `SupportsExtend` (`0x1000204C`); DH 5 syncs non-item (`ItemIid == 0`) hotbar bit `0x0001` via `SetHotbarShortcut` while preserving Quicken and other metamagics (`(on & off) == 0`), and DH 4 surfaces live `IHotbarSlot.MetamagicsOn`/`MetamagicsOff` status read-only.
5. **Presentation (`HudPresentation`, `TabularMetrics`, `DynamicTextFitter`, & `RatchetWidthSmoother`)**:
   - Produces a `BuffHudSnapshot` and `HudRenderFrame` (including `ProgressFraction`, `IsAmbientHealthy`, and `NextRefreshHint`) consumed lock-free by both the DH 4 GDI+ overlay and the DH 5 ImGui overlay.
   - Supports `CompactPill` (with reserved 16px micro-radial arc), `ChipStrip`, and `RadialRing` styles with calm dimmed ambient closest-to-refresh countdown (`AutoHideWhenAllActive = false` default, hiding when `Buffs = []` or `AutoHideWhenAllActive = true`), canonical `'8'`-digit dynamic text fitting (`2.5%` quantized steps + `5%` upward hysteresis + `font.CalcTextSizeA` / GDI+ clipping), and `>= 1.2s` ratchet width smoothing (`0.000 px` horizontal jitter, zero overflow).

## DH 5 Safety & Threading Invariants

- **Zero Native Movement/Attack Polling**: `src-dh5/` NEVER calls `RunningForward..StrafeRight` or `IsHeldAttack()` (which dereference native client memory in `DungeonHelper.dll`); user-action hard-stops are 100% managed event-driven (`OnUserInput`, `OnUserInputState(InputState.Pressed)`, `KeyDown`, unsolicited `OnHotbarUsage`).
- `ClientFrameStep()` and `ImGui_Render()` never block on async tasks (no `.Result` or `.GetAwaiter().GetResult()`) and perform zero disk I/O.
- `Dh5BuffEngine` publishes immutable `BuffHudSnapshot` and `Settings` references via `Volatile.Write` / `Volatile.Read`.
- `IPlugin.WindowVisible` is explicitly overridden (`false` by default) and `ToolbarImage` returns `null` so DH 5 loads the embedded 36x36 RGBA PNG via `[PluginIcon("Icon.png")]`.
- Zero unsafe code (`AllowUnsafeBlocks=false`) and zero forbidden P/Invokes, TypeRefs, or MemberRefs under the DH 5 `PluginLoader` security scanner.
