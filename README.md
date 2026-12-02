# Buff Bot (`VoK.BuffBot`) — `v1.2.1`

**Set up your buffs once. Stay buffed without babysitting your buff bar.**

Buff Bot is a calm, prioritized self-buff tracker, peripheral Micro-HUD, and GCD-aware recast queue for **Dungeons & Dragons Online (DDO)**, built natively for both **Dungeon Helper 4 (`4.2.1.0`, .NET 8)** and **Dungeon Helper 5 Beta (`5.3.0.0`, x64 DirectX 10/11)**.

Instead of cluttering your screen with permanent bars, Buff Bot displays a calm, dimmed **Closest-to-Refresh Buff Timer** while all buffs are active (or hides completely when you enable `AutoHideWhenAllActive` / `/bb hud autohide on`), suppresses itself in town and while dead, pulses gently for 4 seconds only when a critical **Core** buff drops, and gives you **Single-Button Sequential Buffing** out of the box: press **`Ctrl+Shift+B`** or **left-click the Micro-HUD pill once** to cast every missing or expiring buff in your queue one after another at natural human speed while at the keyboard (with live GCD/animation pacing, `0.5s` retry-until-DH-confirms, per-buff Extend Spell control, and instant hard-stop on any movement or keypress — or switch `SingleButtonCastAll` off for 1-buff-per-tap mode).

---

## Why Buff Bot?

- **Peripheral Micro-HUD (`CompactPill`, `ChipStrip`, or `RadialRing`)**:
  - **`CompactPill`**: Minimal single-pill peripheral indicator showing your #1 actionable buff (or, when all buffs are healthy, the **closest-to-refresh active buff** at calm dimmed opacity), a fixed-width micro-radial progress arc, zero-jitter fixed-width tabular countdown (`0.000 px` width drift), active GCD/casting/Cast All status, and `+N more` / `Next: <buff>` hint.
  - **`ChipStrip`**: Compact horizontal strip of up to 6 missing or expiring buff chips for at-a-glance status.
  - **`RadialRing`**: Compact peripheral radial arc widget (`~54px` ring diameter) with centered zero-jitter tabular countdown, clockwise progress arc (or full warning ring when `MISS`), clipped buff name right beside the ring, and compact `[Prep]`/`[Stop]` button (`0.000 px` width jitter; toggle via `/bb hud radial` or the HUD Style dropdown).
  - **Calm Ambient Closest-to-Refresh Timer**: By default (`AutoHideWhenAllActive = false`), while all tracked buffs are active, the HUD calmly dims to ~62% opacity and shows whichever active buff is closest to its early-refresh threshold (`RemainingSeconds - EarlyRefreshSeconds`), stepping smoothly up to full opacity and category accent the moment a buff enters its refresh window. Prefer a completely hidden HUD when healthy? Toggle `AutoHideWhenAllActive = true` or run `/bb hud autohide on`. Always hides automatically when no buffs are configured (`Buffs = []`), in public/town areas (`SuppressInTown`), or while dead (`SuppressWhileDead`), and only pulses its border gently for `4.0s` when a **Core (Always On)** buff newly expires.
  - **Three Built-In Palettes**: **`EberronGold`**, **`CannithArcane`**, and **`FeywildTwilight`** (shared across all your characters).
  - **Lossless Scaling Friendly**: DH 4 overlay defaults to `ExcludeFromCapture = true` (`WDA_EXCLUDEFROMCAPTURE`); DH 5 renders directly inside DDO's DX10/11 frame via `ImGuiNET`.
- **1-Click Setup & Per-Character Profiles**:
  - **1-Click Active Buffs Capture**: Scan your live buff bar and add any active buff with one click (guild airship buffs are filtered out automatically via `HideGuildShipBuffsInPicker`).
  - **Searchable Build / Hotbar / Spellbook / Tree / Feat Picker**: Search across your character's hotbars, spellbook, feats, enhancements, epic destinies, and reaper trees to bind casts directly — no manual ID lookups.
  - **Auto-Learn Effect DIDs**: With `AutoLearnEffectDids` enabled, Buff Bot automatically records newly appearing effect DIDs right after you cast a tracked buff for exact future matching.
  - **Per-Character Saved Profiles**: Each character gets an atomic JSON profile under `characters/<server>_<character>.json`, with `Theme` synced across characters via `buff-bot.json`.

---

## Three Buff Categories

Organize your tracked buffs by how urgently they matter:

| Category | Internal Name | Behavior |
| --- | --- | --- |
| **Core (Always On)** | `Essential` | Critical survival and build buffs (e.g., *Death Ward*, *Displacement*, *True Seeing*). Always prioritized at the top of the queue and triggers the gentle 4-second border pulse when newly expired. |
| **Secondary (Nice to Have)** | `Optional` | Convenient buffs queued after Core buffs. Included in unified `Ctrl+Shift+B` / Micro-HUD casts when `UnifiedHotkeyIncludesOptional` is `true` (dedicated `CastAllHotkey` / `/bb castall` always includes Secondary buffs), castable via their own hotkey, or hideable from the HUD (`ShowOptionalOnHud`). |
| **Pre-Fight (Combat Prep)** | `PreFight` | Short-duration combat prep buffs (e.g., *Tenser's*, *Haste Boost*, *Divine Might*) that stay completely hidden during normal exploration and only enter the queue when you arm the pre-fight window via hotkey or `/bb prep` (`PreFightWindowSeconds`). |

---

## Single-Button Sequential Buffing (`Ctrl+Shift+B` or 1 Micro-HUD Click)

Buff Bot continuously evaluates every tracked buff in priority order (**Core** → armed **Pre-Fight** → **Secondary**), putting **missing** buffs ahead of **expiring** buffs sorted by shortest remaining time:

- **Default Single-Button Cast-All (`SingleButtonCastAll = true`)**: Press **`Ctrl+Shift+B`** (`CastNextUnifiedHotkey`) or **left-click the Micro-HUD pill once** to walk through every missing or expiring ready buff in your unified scope one after another at natural human speed while at the keyboard. Press `Ctrl+Shift+B` or click the pill again to stop cleanly (or move/press any key for instant hard-stop). Category primary hotkeys (`CastNextEssentialHotkey`, `CastNextOptionalHotkey`, `CastNextPreFightHotkey`) likewise run sequential Cast All for their category (auto-arming Pre-Fight for `PreFight`).
- **Optional 1-Buff-Per-Tap Mode (`SingleButtonCastAll = false` / `/bb single off`)**: Uncheck *"Single-button casts full queue one after another"* in **Micro-HUD & Behavior** (or run `/bb single off`) if you prefer `Ctrl+Shift+B` and Micro-HUD clicks to cast 1 single buff per tap (respecting `RespectGlobalCooldownOnSingleCast`), while dedicated `CastAll*` hotkeys, `[Cast All]` UI buttons, and `/bb castall` continue to cast sequentially.
- **Unified Scope vs Dedicated Cast All**: Primary unified casts (`Ctrl+Shift+B` / Micro-HUD click) respect `UnifiedHotkeyIncludesOptional` (`true` default) and `UnifiedHotkeyIncludesPreFightWhenArmed` (`true` default). Dedicated `CastAllHotkey` / `/bb castall` / UI **`Cast All`** always casts **Core** + **Secondary** (+ **Pre-Fight** when armed).
- **Live Readiness Filtering**: Automatically skips buffs that are on personal cooldown, out of charges (`0x10002253` / `0x100041BD`), lack enough Spell Points, or are snoozed.
- **Overlapping Expirations & `PendingCastGraceSeconds` (`2.2s` default)**: Once a buff cast is confirmed, Buff Bot places it into a `2.2s` pending-cast grace window so it advances cleanly to the next ready buff instead of double-casting while the server updates your effect bar.

---

## Per-Buff Extend Spell Metamagic

If your character has the **Extend Spell** feat, you can control Extend per tracked buff (`Standard`, `AlwaysOn`, or `AlwaysOff`) directly from the Watched Buffs editor or via `/bb extend <buff|index> <on|off|std>`:

- **Strict Character Feat Gating (`CharacterHasExtend`)**: Per-buff Extend controls are automatically enabled only when the current character actually has Extend Spell, detected from DDO's live entity/build/hotbar properties (`0x1000203D` `Feat_MetamagicExtend`, `0x70002EDE` Extend Spell feat DID, `0x7000D0F3` Improved Extend Spell feat DID, and `0x1000204D` `Feat_MetamagicFlags`). Characters without Extend Spell have per-buff Extend cleanly disabled and never issue metamagic hotbar writes.
- **Spell Compatibility Validation (`0x1000204C`)**: Buff Bot inspects DDO's `Spell_MetamagicFlags` (`0x1000204C`, Extend bit `0x0001`) so abilities that cannot accept Extend Spell reject `AlwaysOn` cleanly.
- **DH 5 Automatic Hotbar Override**: On Dungeon Helper 5 Beta, Buff Bot automatically syncs the bound hotbar slot via `SetHotbarShortcut` before casting (and immediately on change), toggling only the Extend bit (`0x0001`) while **preserving Quicken (`0x0010`), Maximize, Empower, and all other metamagics** with disjoint `(MetamagicsOn & MetamagicsOff) == 0`. `Standard` leaves your manual hotbar setting untouched.
- **DH 4 Live Hotbar Verification**: On Dungeon Helper 4, Buff Bot reads live `IHotbarSlot.MetamagicsOn` / `MetamagicsOff` state and displays `(Live: On/Off/Std)` right in the Watched Buffs list so you can verify your slot's Extend setting at a glance.

---

## Event-Driven Buff Tracking, Per-Spell Server Cooldowns, & Instant Hard-Stop

DDO's actual cast pacing varies widely between Quickened spells, unquickened spells, scrolls/wands, clickies, and server latency. Buff Bot `v1.2.0` pairs zero-polling event-driven effect tracking with official DH 5 per-spell server cooldown telemetry, confirmation-driven priority retries, and managed player-control hard-stops:

### 1. Zero-Polling Event-Driven Active Effects, `.dat` SLA/Feat/Toggle Resolution, & Dynamic Text Fit
- **Resilient Character-Attach Seed (Zero Steady-State Polling)**: Calls `GetActiveEffects()` on character login/attach (with up to 3 startup checks spaced `>= 1.0s` only while the effect table is still empty) and **never polls `GetActiveEffects()`** on subsequent `200ms`/`100ms` ticks.
- **Exact Relative `ApplicationTimestamp` & Instantaneous-Effect Semantics**: Maintains active buff state strictly from `OnEffectExpress`, `OnEffectUpdateDuration` (including pause/unpause), `OnEffectAblativeUse`, `OnEffectDialog`, and `OnEffectSuppress` using DDO's relative `ApplicationTimestamp` (`<= 0` elapsed offset on zone-in, never subtracting `GetServerTimestamp()`), negative-duration permanent detection, and `0x10000A46` (`Effect_IsInstantaneous`) one-shot filtering.
- **Multi-Source `.dat` Recipe, SLA, Wrapper, Multi-Choice, & Toggle Tracking**: Follows `0x10001AE9` (`Usage_Usable_m_didAction`), `0x100011AF` (`Spell`), `0x100011CB` (`Spell_Master`), `0x100011AD` (`Spell_Array`), `0x10002CB2` (`Spell_Choice_Array`), `0x10005CFD`/`0x10005CFB`/`0x10001801` (Enhancement/Feat), `0x10001809` (`Feat_BaseFeat`), and `0x1000354D`/`0x100087D6` (`GrantedSpell` / `GrantedSpells_Array`) — preserving active SLA outer `ResolvedActionDid`, `SpCost`, and primary `Timer1` while harvesting `GrantedEffectDids` (`0x10000A8D`, `0x10001D75`, `0x10000A1C`), hydrating non-metamagic `0x10001D47` (`TogglePropertyId`) on `selfEntity` so active Mantles/Stances/Imbues/Shrouds are never toggled OFF, and falling back to `ICharacter.Properties` (`0x100012E8`, `0x100025BD`, `0x10001891`, `0x10001529`) when `GetSpellbooks()` is empty mid-session.
- **Jitter-Free Dynamic Text Fit (`DynamicTextFitter` & `RatchetWidthSmoother`)**: Uses canonical `'8'`-digit width measurement (`0.000 px` countdown jitter), `2.5%` quantized scale steps, `5%` upward hysteresis deadband, 1:1 `font.CalcTextSizeA` + `PushClipRect` in DH 5 ImGui and GDI+ clipping in DH 4, `>= 1.2s` ratchet width smoothing, and DPI-aware 2-digit `Bar`/`Slot` steppers.
- **Bounded Static Effect Weenie Cache & Event-Driven Hotbars**: Caches effect static info (`Name`, `0x100018AA` `Name_Qualified`, `0x10000A49` harmful, `0x1000B046` guild, `0x10000A46` instantaneous, base duration) up to `1024` entries without negative-cache poisoning, and refreshes DH 5 hotbars strictly on `OnHotbarChange` / attach.

### 2. Official DH 5 Per-Spell Server Cooldowns & Cast Telemetry
Buff Bot resolves each action's 3 cooldown timer property IDs (`0x10001DCA`, `0x10001DC6`, `0x10001DC7`) once per DID (with strict **Item `0x10001AE9` -> Item's `Spell_Master` -> `Spell_Master` `0x100011CB` -> Base -> Feat** precedence, including item hotbar shortcuts `ShortcutType == 2`), hydrates them in a single `UpdateProperties` call alongside live cast telemetry, and computes `max(t1, t2, t3)` directly in **server time** (`endsAt - GetServerTimestamp()`, `<= 0.05s` epsilon):
- **3-Way Cooldown Distinction (`NotOnCharacter` / `Present` / `ReadFailed`)**: Distinguishes an absent/expired timer (`Ready`) from a failed or unhydrated read (`CooldownUnreadable` / `"CD?"`), never treating unreadable cooldowns as ready.
- **Spell & Action Global Cooldown timers**: `0x10001DCE` (`SpellGlobalCooldownTimerPropId`) and `0x10001DCF` (`ActionGlobalCooldownTimerPropId`).
- **Casting & Action Stages**: `Spell_CastStage` (`0x10000B7B`) and `Action_CurrentEffectStage` (`0x10001A79`).
- **Progress Bars**: `OnProgressStart` and `OnProgressStop` events (with a 10-second safety cap).
- **Optional Local Pacing Floors**: Driven directly by DDO's live server cooldown timers (`Timer1`/`Timer2`/`Timer3`), casting stages, and progress bars with `GlobalCooldownFloorSeconds` (`0.0s` default) and `CastAnimationDelaySeconds` (`0.0s` default; tune manually if desired, plus optional per-buff overrides).

### 3. Priority Re-Evaluation & `0.5s` Retry-Until-Dungeon-Helper-Confirms
During `Cast All` / `Cast Category`, Buff Bot never assumes a hotbar click succeeded on the first try if your previous animation was still finishing:
- It always re-checks the **most urgent ready buff** in priority order (`Core` > armed `Pre-Fight` > `Secondary`) on every tick, so if a Core buff expires while an Optional buff is retrying, the Core buff fires immediately without waiting on the Optional buff's retry timer.
- For the top urgent buff, it retries every **`0.5s`** (`CastRetryIntervalSeconds`, configurable `0.25s`–`2.0s`) until **Dungeon Helper confirms genuine server/engine cast acceptance** via any of:
  - `OnRunScript` (on self)
  - `OnProgressStart` or live cast stage (`0x10000B7B` / `0x10001A79`)
  - Post-attempt hydrated server GCD (`0x10001DCE` / `0x10001DCF`) jump or personal/learned cooldown timer becoming active
  - Target active effect appearing/refreshing on your buff bar
- Once confirmed before landing, a smart **Post-Confirm Cast-Windup Bridge** holds the cast gate until the buff lands, a post-confirm hydrated tick observes server GCD / personal cooldown active (zero extra floor on instant skills!), or the windup cap expires (preventing mid-throw interrupts on delayed-timer abilities such as Alchemist bottles).
- **Hybrid Cast-Learning & "Record My Buffs" (`/bb record [on|off]` / `/bb learn [on|off]`)**: Passively diffs `me.UpdateAsync()` cooldown timers (`LearnedTimerPropIds`) and cast windups (`LearnedCastWindupSeconds`) after casts so even custom/item/multi-selector timers hydrate reliably, and offers a one-click **`[Record My Buffs]`** mode that watches manual hotbar casts, auto-adds `Core` vs `Pre-Fight` (`<= 60s`) buffs without duplicates, and resolves hotbar items/scrolls/potions/clickies (`0x10001AE9`, `0x10000026`, `0x100018E4`, `0x100018EC`) plus multi-selector spells (`0x10002CB1` / `0x10002CB2`).
- **Bounded Retry Cap (`MaxRetriesPerBuff = 10`)**: If a buff is uncastable (e.g., missing spell components, silenced, or blocked), it skips cleanly after 10 attempts (`5.0s` at `0.5s`) and continues to the rest of your queue instead of hanging.

### 4. Instant Hard-Stop on User Action (`StopCastAllOnUserAction = true`)
You are always in immediate control. On DH 5, all movement/combat detection is **100% managed event-driven** (`OnUserInput`, `OnUserInputState(InputState.Pressed)`, `KeyDown`, and unsolicited `OnHotbarUsage` — zero native movement memory polling). Any running `Cast All` / `Cast Category` sequence stops **instantly** the moment you:
- Move (`W`/`A`/`S`/`D`, strafing, or turning) or hold attack
- Click any other hotbar button
- Press `Escape` or any other non-Buff-Bot key
- Press `CancelCastAllHotkey` or toggle the active `CastAll*` hotkey again
- Click **`[Stop]`** on the overlay or config panel, or run `/bb stop`
- Enter town (`SuppressInTown`) or die (`SuppressWhileDead`)

---

## Hotkeys & Chat Commands

### Hotkeys (11 Bindings)

| Setting | Default | Action |
| --- | --- | --- |
| `CastNextUnifiedHotkey` | `Ctrl+Shift+B` | **Primary single-button key**: starts/toggles sequential Cast All across the unified queue when `SingleButtonCastAll` is `true` (default), or casts 1 ready buff when `false` |
| `CastNextEssentialHotkey` | `None` | Starts/toggles sequential **Core** Cast All (`SingleButtonCastAll = true`), or casts 1 ready **Core** buff (`false`) |
| `CastNextOptionalHotkey` | `None` | Starts/toggles sequential **Secondary** Cast All (`SingleButtonCastAll = true`), or casts 1 ready **Secondary** buff (`false`) |
| `CastNextPreFightHotkey` | `None` | Arms Pre-Fight and starts/toggles **Pre-Fight** Cast All (`SingleButtonCastAll = true`), or casts 1 ready **Pre-Fight** buff (`false`) |
| `CastAllHotkey` | `None` | Always start or toggle auto-paced **Cast All** across **Core** + **Secondary** (+ armed **Pre-Fight**) |
| `CastAllEssentialHotkey` | `None` | Always start or toggle auto-paced **Cast All** for **Core (Always On)** buffs |
| `CastAllOptionalHotkey` | `None` | Always start or toggle auto-paced **Cast All** for **Secondary (Nice to Have)** buffs |
| `CastAllPreFightHotkey` | `None` | Arm Pre-Fight and always start/toggle **Cast All** for **Pre-Fight (Combat Prep)** buffs |
| `CancelCastAllHotkey` | `None` | Immediately hard-stop an active **Cast All** sequence |
| `SnoozeCurrentHotkey` | `None` | Temporarily snooze the current primary queued buff |
| `TogglePluginHotkey` | `None` | Enable or pause Buff Bot |

### Chat Commands (`/bb` or `/buffbot`)

| Command | Action |
| --- | --- |
| `/bb status` | Print active/missing buff counts, queue summary, HUD mode, town suppression, and active theme |
| `/bb cast` | Cast the #1 single ready buff from the unified queue |
| `/bb castall [core\|opt\|prep]` | Start or toggle auto-paced **Cast All** (unified queue, or restricted to `core`, `opt`, or `prep`) |
| `/bb single [on\|off]` | Toggle or set `SingleButtonCastAll` (default `on`: `Ctrl+Shift+B` & Micro-HUD click cast full queue sequentially) |
| `/bb stop` | Immediately stop any active **Cast All** sequence |
| `/bb record [on\|off]` | Toggle or set **Record My Buffs** learning mode (alias: `/bb learn [on\|off]`) — cast buffs normally on your hotbars to auto-add them (`Core` vs `Pre-Fight` `<= 60s`) and learn effect DIDs, cooldown timers, and cast windups |
| `/bb extend <buff\|index> <on\|off\|std>` | Set per-buff Extend Spell metamagic (`AlwaysOn`, `AlwaysOff`, or `Standard`; requires Extend Spell feat) |
| `/bb retry <0.25-2.0>` | Set `CastRetryIntervalSeconds` (Cast All retry cadence in seconds) |
| `/bb delay <0.0-4.0>` | Set `CastAnimationDelaySeconds` (global cast animation pacing delay in seconds) |
| `/bb gcd <0.0-3.0>` | Set `GlobalCooldownFloorSeconds` (minimum local GCD floor in seconds) |
| `/bb core` | Cast the #1 ready **Core (Always On)** buff |
| `/bb opt` (or `/bb optional`) | Cast the #1 ready **Secondary (Nice to Have)** buff |
| `/bb prep` (or `/bb prefight`) | Arm the pre-fight window (`PreFightWindowSeconds`) |
| `/bb prep cast` | Arm the pre-fight window and immediately cast the #1 ready Pre-Fight buff |
| `/bb prep off` | Cancel the active pre-fight window |
| `/bb snooze` | Snooze the current primary queued buff (`SnoozeSeconds`) |
| `/bb snooze clear` | Clear all active snoozes |
| `/bb town [on\|off]` | Toggle or set `SuppressInTown` |
| `/bb hud [on\|off\|pill\|strip\|radial\|autohide [on\|off]\|reset]` | Toggle HUD visibility, switch between `CompactPill`, `ChipStrip`, and `RadialRing`, toggle `AutoHideWhenAllActive`, or reset HUD position |
| `/bb theme <eberron\|cannith\|feywild>` | Switch UI palette (`EberronGold`, `CannithArcane`, `FeywildTwilight`) |
| `/bb help` | Print the `/bb` command summary in chat |

---

## Complete Settings Reference (All 42 Properties)

Per-character settings are saved atomically under `characters/<server>_<character>.json` alongside shared defaults in `buff-bot.json` (with `Theme` synchronized across characters).

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `PluginEnabled` | `bool` | `true` | Master toggle for buff tracking, HUD rendering, and hotkeys |
| `HudEnabled` | `bool` | `true` | Show or hide the peripheral HUD overlay |
| `HudStyle` | `HudDisplayStyle` | `CompactPill` | HUD layout style: `CompactPill`, `ChipStrip`, or `RadialRing` |
| `AutoHideWhenAllActive` | `bool` | `false` | When `false` (default), calmly dims HUD to show the closest-to-refresh active buff; set `true` (`/bb hud autohide on`) to hide completely when all tracked buffs are active |
| `HudX` | `double` | `0.82` | Normalized horizontal HUD anchor (`0.0`–`1.0`) |
| `HudY` | `double` | `0.16` | Normalized vertical HUD anchor (`0.0`–`1.0`) |
| `HudOpacity` | `int` | `210` | HUD opacity (`20`–`255`) |
| `FontSizePixels` | `int` | `14` | HUD font size in pixels (`10`–`36`) |
| `ExcludeFromCapture` | `bool` | `true` | Apply `WDA_EXCLUDEFROMCAPTURE` on DH 4 overlay (Lossless Scaling friendly) |
| `Theme` | `UiTheme` | `EberronGold` | Color palette: `EberronGold`, `CannithArcane`, or `FeywildTwilight` |
| `SuppressInTown` | `bool` | `true` | Suppress alerts, HUD, and Cast All while in public/town areas |
| `SuppressWhileDead` | `bool` | `true` | Suppress alerts, HUD, and Cast All while dead or in soulstone state |
| `HideGuildShipBuffsInPicker` | `bool` | `true` | Filter out guild airship buffs in the 1-click active buffs picker |
| `EarlyRefreshSeconds` | `double` | `12.0` | Lead time (seconds, `0`–`300`) before expiry to queue standard buffs |
| `LongBuffEarlyRefreshSeconds` | `double` | `25.0` | Lead time (seconds, `0`–`600`) before expiry to queue long-duration buffs |
| `PendingCastGraceSeconds` | `double` | `2.2` | Grace window (seconds, `0.3`–`10.0`) after casting before re-queuing the same buff |
| `PreFightWindowSeconds` | `double` | `30.0` | Duration (seconds, `5`–`180`) that **Pre-Fight (Combat Prep)** remains armed |
| `SnoozeSeconds` | `double` | `60.0` | Duration (seconds, `5`–`600`) to suppress a snoozed buff |
| `ShowOptionalOnHud` | `bool` | `true` | Display **Secondary (Nice to Have)** buffs on the HUD |
| `UnifiedHotkeyIncludesOptional` | `bool` | `true` | Include **Secondary (Nice to Have)** buffs in `CastNextUnifiedHotkey` and Micro-HUD clicks (dedicated `CastAllHotkey` / `/bb castall` always includes **Secondary** buffs) |
| `UnifiedHotkeyIncludesPreFightWhenArmed` | `bool` | `true` | Include **Pre-Fight (Combat Prep)** buffs in unified casts while the Pre-Fight window is armed |
| `SoundOnEssentialExpire` | `bool` | `false` | Play a subtle audio cue when a **Core (Always On)** buff newly expires |
| `AutoLearnEffectDids` | `bool` | `true` | Automatically record new effect DIDs observed right after casting a tracked buff |
| `CastNextUnifiedHotkey` | `HotkeyBinding` | `Ctrl+Shift+B` | Primary unified hotkey (sequential Cast All when `SingleButtonCastAll` is `true`, or 1 buff per tap when `false`) |
| `CastNextEssentialHotkey` | `HotkeyBinding` | `None` | Primary **Core (Always On)** hotkey (sequential when `SingleButtonCastAll` is `true`, or 1 buff when `false`) |
| `CastNextOptionalHotkey` | `HotkeyBinding` | `None` | Primary **Secondary (Nice to Have)** hotkey (sequential when `SingleButtonCastAll` is `true`, or 1 buff when `false`) |
| `CastNextPreFightHotkey` | `HotkeyBinding` | `None` | Primary **Pre-Fight (Combat Prep)** hotkey (arms Pre-Fight; sequential when `SingleButtonCastAll` is `true`, or 1 buff when `false`) |
| `SnoozeCurrentHotkey` | `HotkeyBinding` | `None` | Hotkey to snooze the current primary queued buff |
| `TogglePluginHotkey` | `HotkeyBinding` | `None` | Hotkey to enable or pause Buff Bot |
| `GlobalCooldownFloorSeconds` | `double` | `0.0` | Optional local GCD floor (seconds, `0.0`–`3.0`) combined with live server GCD timers (`0.0` lets DDO's server timers govern readiness directly) |
| `CastAnimationDelaySeconds` | `double` | `0.0` | Optional global cast animation pacing delay (seconds, `0.0`–`4.0`; `0.0` relies on DDO's server cast stages & timers, plus optional per-buff overrides) |
| `CooldownTimingSchemaVersion` | `int` | `2` | Internal one-time settings migration version (migrates legacy `1.0`/`1.25` default pacing floors to `0.0` while preserving custom user values) |
| `CastRetryIntervalSeconds` | `double` | `0.5` | Retry cadence (seconds, `0.25`–`2.0`) for **Cast All** until DH confirms the buff was clicked/started/landed |
| `MaxRetriesPerBuff` | `int` | `10` | Maximum retry attempts (`2`–`30`; default `10` = `5.0s` cap at `0.5s`) before skipping an unresponsive buff in **Cast All** |
| `RespectGlobalCooldownOnSingleCast` | `bool` | `true` | Block single-tap `Cast Next` presses while DDO's GCD or casting animation is active |
| `StopCastAllOnUserAction` | `bool` | `true` | Immediately hard-stop an active **Cast All** sequence on movement, attack, unsolicited hotbar click, keypress, or cancel |
| `SingleButtonCastAll` | `bool` | `true` | Default `true`: one press of `Ctrl+Shift+B` / primary hotkeys or 1 Micro-HUD click casts the full queue sequentially one after another (press/click again to stop); set `false` for 1 buff per tap |
| `CastAllHotkey` | `HotkeyBinding` | `None` | Always start/toggle paced **Cast All** across **Core** + **Secondary** (+ armed **Pre-Fight**) |
| `CastAllEssentialHotkey` | `HotkeyBinding` | `None` | Start/toggle paced **Cast All** for **Core (Always On)** buffs |
| `CastAllOptionalHotkey` | `HotkeyBinding` | `None` | Start/toggle paced **Cast All** for **Secondary (Nice to Have)** buffs |
| `CastAllPreFightHotkey` | `HotkeyBinding` | `None` | Arm Pre-Fight and start/toggle paced **Cast All** for **Pre-Fight (Combat Prep)** buffs |
| `CancelCastAllHotkey` | `HotkeyBinding` | `None` | Immediately hard-stop an active **Cast All** sequence |
| `Buffs` | `BuffDefinition[]` | `[]` | Configured list of tracked buffs (up to 64 per character) |

---

## Installation & Auto-Updates

Download the archive matching your Dungeon Helper version from **GitHub Releases** (never install `BuffBot-<version>-source.zip` into Dungeon Helper):

### Dungeon Helper 4 (`4.2.1.0`, Windows .NET 8)
1. Download `BuffBot-<version>-dh4-plugin.zip`.
2. Close DDO, open Dungeon Helper, and go to **Settings -> Add plugin from zip file**.
3. Select `BuffBot-<version>-dh4-plugin.zip` (overwrite existing `BuffBot` folder if prompted).
4. Fully exit Dungeon Helper from the system tray, restart it, and launch DDO.

### Dungeon Helper 5 Beta (`5.3.0.0`, x64 DirectX 10/11)
1. Get Dungeon Helper 5 Beta at [https://beta.dungeonhelper.com](https://beta.dungeonhelper.com).
2. Download `BuffBot-<version>-dh5-plugin.zip`.
3. Close DDO, open Dungeon Helper 5 Beta, and go to **Plugins -> Install from zip**.
4. Select `BuffBot-<version>-dh5-plugin.zip` and launch DDO in DX10 or DX11 (x64).
5. **Signed Built-In Automatic Updates**: Buff Bot includes `UpdateSource` pointing to:
   `https://github.com/Hagaygur/Buff-Bot/releases/latest/download/plugin.metadata`
   paired with an **RSA-SHA256 detached signature (`plugin.metadata.sig`)**, a monotonic feed **`Sequence`** (`major * 1_000_000 + minor * 1_000 + patch`, e.g., `1.1.0` → `1001000`), and `SHA-512` archive verification, so Dungeon Helper 5 Beta can cryptographically verify and apply updates in-app.

### DH 5 Community Entitlement (Bundled)
DH 5 releases ship as full 8-file signed Community Entitlement bundles out of the box (serial `DH-COMMUNITY-BUFF BOT-20261201`):
- **`PluginId`**: `2b33003c-5e26-40b2-9097-b14c2e7c66ca`
- **`PluginName`**: `Buff Bot`
- **`authorKeyFingerprint`**: `38C3897AD429A949FE9CFE9B7064C3EC8DF4B6A0E93B261C79FEF27B2DA333AB` (derived from [`ci/Buff Bot.pem`](ci/Buff%20Bot.pem))
- **`ci/Buff Bot.entitlement`** and **`ci/Buff Bot.entitlement.sig`** are bundled in `ci/` (public signed entitlement files; never commit private `.key` or `.pfx` files). With `DH_AUTHOR_KEY_B64` configured in Actions secrets, `ci/sign_dh5.py`, `ci/package.py --require-signed`, and `.github/workflows/build.yml` verify the entitlement pair, emit the 8-file signed bundle, and enforce `Dh5Smoke --require-signed`.

---

## Building from Source

Prerequisites: **.NET 10 SDK** (`global.json`), **.NET 8 runtime** (for `tests/BuffBot.Tests.csproj`), **Python 3.12+** (`py -3`), **OpenSSL**, and **`signtool.exe`** (Windows) or **`osslsigncode`** (Linux).

```powershell
# 1. Fetch pinned DH 4 (4.2.1.0) and DH 5 (5.3.0.0) SDKs
./ci/Get-Sdk.ps1

# 2. Run portable C# behavioral suite and emit dist/contracts.json
dotnet run --project tests/BuffBot.Tests.csproj -c Release -- --contracts dist/contracts.json

# 3. Compute SemVer release decision
py -3 ci/version.py --contracts dist/contracts.json

# 4. Build DH 4 + DH 5 (-warnaserror), sign, and package both ZIPs
./build.ps1 -Version 1.1.0 -KeyFile "C:\path\to\author.key"
# Or unsigned for local development without a signing key:
./build.ps1 -Version 1.1.0 -AllowUnsigned

# 5. Validate ZIPs, build allowlisted source archive, emit signed dist/plugin.metadata + plugin.metadata.sig & SHA256SUMS.txt
py -3 ci/package.py --key-file "C:\path\to\author.key" --require-signed

# 6. Run DH 4 smoke, DH 5 smoke, and Python CI/docs/security tests
dotnet run --project tests/WindowsSmoke/WindowsSmoke.csproj -c Release -- dist/BuffBot-1.1.0-dh4-plugin.zip .sdk-cache/dh4
dotnet run --project tests/Dh5Smoke/Dh5Smoke.csproj -c Release -p:Platform=x64 -- src-dh5/bin/x64/Release/net10.0/VoK.BuffBot.dll .sdk-cache/dh5
py -3 -m unittest discover -s ci -p "test_*.py" -v
```

---

## Release History

- **`v1.2.1`** — **Active-Buff Duration Math Fix, Multi-Source `.dat` SLA/Feat/Toggle Tracking, & Jitter-Free Dynamic Text Fit**:
  - Fixed active-buff remaining-time math across DH 5 and DH 4 (`BuildObservationFromExpress`, `BuildObservationFromDialog`, `ReadActiveEffectsFromSdk`) so relative/zone-in `ApplicationTimestamp` values never subtract `GetServerTimestamp()`, negative durations mark permanent buffs cleanly, `0x10000A46` (`Effect_IsInstantaneous`) one-shot sub-effects never latch as permanent buffs, and empty startup attach retries up to 3 times (`>= 1.0s` apart).
  - Added multi-source `.dat` metadata resolution across Alchemist recipes (`0x100011AF`), `Spell_Array` (`0x100011AD`) & `Spell_Choice_Array` (`0x10002CB2`), active SLAs & feat wrappers (`0x1000354D`, `0x100087D6`, `0x10001809`), `OnSpell`/`OnExecution`/`OnUse` granted effects (`0x10000A8D`, `0x10001D75`, `0x10000A1C`), active non-metamagic Toggle/Stance/Imbue/Shroud/Mantle entity protection (`0x10001D47`), `0x100018AA` (`Name_Qualified`) text resolution, and `ICharacter.Properties` spellbook fallback (`0x100012E8`, `0x100025BD`, `0x10001891`, `0x10001529`).
  - Added `DynamicTextFitter` + `RatchetWidthSmoother` across DH 5 ImGui (`font.CalcTextSizeA` 1:1 with `dl.AddText` + `PushClipRect`, zero `ImGui.PushFont` calls, DPI-aware 2-digit `Bar`/`Slot` steppers) and DH 4 WinForms/GDI+ overlays (`0.000 px` countdown jitter, zero bounding-box overflow).
- **`v1.2.0`** — **DH 5 Native Movement Crash Fix, Zero-Polling Event-Driven Active Effects, & Official DH 5 Per-Spell Cooldown Spec**:
  - Eliminated all native movement/attack memory getters (`RunningForward..StrafeRight`, `IsHeldAttack`) in DH 5 in favor of 100% managed input events (`OnUserInput`, `OnUserInputState`, `KeyDown`, `OnHotbarUsage`), replaced per-tick `GetActiveEffects()` / `GetHotbarMap()` polling with event-driven maintenance + bounded `1024`-entry static weenie cache, and implemented the 3-timer DH 5 server cooldown spec (`ServerTimerObservation`, `CooldownUnreadable` / `"CD?"`, priority re-evaluation on retry, schema v2 `0.0s` default pacing floors).
- **`v1.1.1`** — **Official DH 5 Community Entitlement & Signed 8-File Bundle**:
  - Bundled official Dungeon Helper 5 Community Entitlement (`DH-COMMUNITY-BUFF BOT-20261201`) and detached signature (`Buff Bot.entitlement` + `Buff Bot.entitlement.sig`) into the 8-file signed DH 5 plugin archive verified by `PluginTrustGate`.
  - Updated `PluginId` to the official assigned GUID `2b33003c-5e26-40b2-9097-b14c2e7c66ca` across DH 4, DH 5, smoke tests, and documentation.
  - Enforced 8-file signed DH 5 archive validation when `ci/package.py --require-signed` is enabled.
- **`v1.1.0`** — **Calm Closest-to-Refresh Timer & `RadialRing` HUD, Single-Button Sequential Buffing (Default), Per-Buff Extend Spell Metamagic, GCD + Animation Pacing, `0.5s` Retry-Until-DH-Confirms, Instant Hard-Stop, & Signed DH 5 Update Feed**:
  - Added **Calm Closest-to-Refresh Buff Timer**, **`CompactPill` micro-radial progress arc**, and **`HudDisplayStyle.RadialRing`** (`/bb hud radial`, `/bb hud autohide [on|off]`, `AutoHideWhenAllActive` default `false`): when all buffs are healthy, the HUD dims calmly to ~62% opacity showing whichever active buff is closest to early-refresh (`Remaining - EarlyRefresh`), stepping up to full opacity + category accent when refresh is due (and staying hidden whenever `Buffs = []` or `AutoHideWhenAllActive = true`).
  - Made **Single-Button Sequential Cast-All** the default UX (`SingleButtonCastAll = true`, `/bb single [on|off]`): one press of `Ctrl+Shift+B` or one Micro-HUD click casts every missing/expiring buff in order at natural human speed while at the keyboard (with optional 1-buff-per-tap mode).
  - Added **Per-Buff Extend Spell Metamagic** (`BuffExtendMode`: `Standard`, `AlwaysOn`, `AlwaysOff`, `/bb extend <buff|index> <on|off|std>`), strictly gated on `CharacterHasExtend` (`0x1000203D` / `0x70002EDE` / `0x7000D0F3` / `0x1000204D`) and spell compatibility (`0x1000204C`), with automatic DH 5 `SetHotbarShortcut` sync preserving Quicken/other metamagics and DH 4 live hotbar verification.
  - Added live DDO Spell/Action GCD (`0x10001DCE` / `0x10001DCF`), `Spell_CastStage` (`0x10000B7B`), `Action_CurrentEffectStage` (`0x10001A79`), and `OnProgressStart`/`OnProgressStop` tracking.
  - Added auto-paced **Cast All** / **Cast Category** (`CastAllHotkey`, `CastAllEssentialHotkey`, `CastAllOptionalHotkey`, `CastAllPreFightHotkey`, `CancelCastAllHotkey`, `/bb castall [core|opt|prep]`, `/bb stop`) with `0.5s` retry-until-DH-confirms (`CastRetryIntervalSeconds`, `MaxRetriesPerBuff`) and instant hard-stop on any player movement, attack, hotbar click, or keypress (`StopCastAllOnUserAction`).
  - Added RSA-SHA256 signed DH 5 update feed (`plugin.metadata.sig` + monotonic `Sequence` = `major * 1_000_000 + minor * 1_000 + patch`).
  - Added `/bb retry`, `/bb delay`, `/bb gcd` commands, single-cast GCD guard (`RespectGlobalCooldownOnSingleCast`), and HUD status cues for active casting / GCD / Cast All progress.
- **`v1.0.1`** — Added `UpdateSource` and release `plugin.metadata` (`SHA-512` verified) for Dungeon Helper 5 Beta in-app auto-updates, plus DH 5 logout poll-race hardening.
- **`v1.0.0`** — Initial release for Dungeon Helper 4 & 5 Beta: 3 buff categories, prioritized recast queue with `2.2s` pending-cast grace, `CompactPill` / `ChipStrip` peripheral Micro-HUD with 3 palettes, 1-click active buffs capture, searchable build picker, and per-character saved profiles.

---

See [INSTALL.txt](INSTALL.txt), [GITHUB.md](GITHUB.md), [docs/human/ARCHITECTURE.md](docs/human/ARCHITECTURE.md), and [docs/human/OPERATIONS.md](docs/human/OPERATIONS.md) for full details.
