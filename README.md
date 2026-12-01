# Buff Bot (`VoK.BuffBot`)

A calm, prioritized self-buff tracker and single-button recast queue plugin for **Dungeons & Dragons Online (DDO)**, built for both **Dungeon Helper 4 (`4.2.1.0`)** and **Dungeon Helper 5 Beta (`5.3.0.0`, x64)**.

---

## Highlights

### 3 Buff Categories
Organize your tracked buffs by how urgently they matter:
1. **`Core (Always On)`** (`Essential`): Always prioritized first. Missing or expiring Core buffs surface immediately on the HUD and at the front of the recast queue.
2. **`Secondary (Nice to Have)`** (`Optional`): Queued after Core buffs; optionally hidden from the HUD or excluded from the unified hotkey.
3. **`Pre-Fight (Combat Prep)`** (`PreFight`): Short-duration combat prep buffs that stay quiet during normal exploration and only enter the queue when you arm the pre-fight window (via hotkey or `/bb prep`).

### Multi-Buff Queue & `2.2s` Pending-Cast Grace
Press your unified recast hotkey (`Ctrl+Shift+B` by default) repeatedly to step cleanly through every missing or expiring buff:
- Evaluates live cooldown timers, remaining charges, spell points, snoozes, and cast readiness before selecting the next buff.
- Casting a buff immediately places it into a **`2.2s` pending-cast grace** window (`PendingCastGraceSeconds`) so rapid presses advance smoothly to the next ready buff instead of double-casting the same spell while the server updates your effect bar.

### Subtle Peripheral Micro-HUD (`CompactPill` / `ChipStrip`)
- **`CompactPill`**: Minimal single-pill peripheral indicator showing the next actionable buff, zero-jitter tabular countdown (`0.000 px` width drift), and queue badge.
- **`ChipStrip`**: Compact horizontal strip of missing/expiring buff chips for at-a-glance status.
- **`AutoHideWhenAllActive`**: Automatically fades out completely when all tracked buffs are active, in town (`SuppressInTown`), or while dead (`SuppressWhileDead`).
- Three built-in palettes: **`EberronGold`**, **`CannithArcane`**, and **`FeywildTwilight`** (shared across characters).

### 1-Click Active Buffs & Searchable Build Picker
- **1-Click Active Buffs**: Scan your currently active buff bar and add any buff to your tracked list with a single click (guild airship buffs are filtered out by default via `HideGuildShipBuffsInPicker`).
- **Searchable Build Picker**: Scan your character's spells, feats, enhancements, epic destinies, and reaper trees to bind direct actions or hotbar slots without manual ID lookups.
- **Auto-Learn Effect DIDs**: When `AutoLearnEffectDids` is enabled, Buff Bot automatically records newly appearing effect DIDs right after you cast a tracked buff for exact future matching.

---

## Hotkeys & Chat Commands

### Hotkeys (6 Bindings)
| Setting | Default | Action |
| --- | --- | --- |
| `CastNextUnifiedHotkey` | `Ctrl+Shift+B` | Cast the highest-priority ready buff in the unified queue |
| `CastNextEssentialHotkey` | `None` | Cast the next ready `Core (Always On)` buff |
| `CastNextOptionalHotkey` | `None` | Cast the next ready `Secondary (Nice to Have)` buff |
| `CastNextPreFightHotkey` | `None` | Arm pre-fight window and cast the next ready `Pre-Fight (Combat Prep)` buff |
| `SnoozeCurrentHotkey` | `None` | Temporarily snooze the current primary queued buff |
| `TogglePluginHotkey` | `None` | Enable or pause Buff Bot |

### Chat Commands (`/bb` or `/buffbot`)
| Command | Action |
| --- | --- |
| `/bb status` | Print current queue summary, HUD mode, town suppression, and active theme |
| `/bb cast` | Cast the next ready buff from the unified queue |
| `/bb core` | Cast the next ready `Core (Always On)` buff |
| `/bb opt` (or `/bb optional`) | Cast the next ready `Secondary (Nice to Have)` buff |
| `/bb prep` (or `/bb prefight`) | Arm the pre-fight window (`PreFightWindowSeconds`) |
| `/bb prep cast` | Arm the pre-fight window and immediately cast the next ready Pre-Fight buff |
| `/bb prep off` | Cancel the active pre-fight window |
| `/bb snooze` | Snooze the current primary queued buff (`SnoozeSeconds`) |
| `/bb snooze clear` | Clear all active snoozes |
| `/bb town` | Toggle `SuppressInTown` on/off |
| `/bb hud [pill\|strip\|reset]` | Toggle HUD visibility, switch to `CompactPill` / `ChipStrip`, or reset position |
| `/bb theme <eberron\|cannith\|feywild>` | Switch UI theme (`EberronGold`, `CannithArcane`, `FeywildTwilight`) |
| `/bb help` | Show available `/bb` commands |

---

## Settings Reference

Per-character settings are saved atomically under `characters/<server>_<character>.json` alongside shared defaults in `buff-bot.json` (with `Theme` synchronized across characters).

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `PluginEnabled` | `bool` | `true` | Master toggle for tracking, HUD, and hotkeys |
| `HudEnabled` | `bool` | `true` | Show or hide the peripheral HUD overlay |
| `HudStyle` | `HudDisplayStyle` | `CompactPill` | HUD layout style: `CompactPill` or `ChipStrip` |
| `AutoHideWhenAllActive` | `bool` | `true` | Hide the HUD when no buffs need attention |
| `HudX` | `double` | `0.82` | Normalized horizontal HUD anchor (`0.0`–`1.0`) |
| `HudY` | `double` | `0.16` | Normalized vertical HUD anchor (`0.0`–`1.0`) |
| `HudOpacity` | `int` | `210` | HUD opacity (`20`–`255`) |
| `FontSizePixels` | `int` | `14` | HUD font size in pixels (`10`–`36`) |
| `ExcludeFromCapture` | `bool` | `true` | Apply `WDA_EXCLUDEFROMCAPTURE` on DH 4 overlay (Lossless Scaling friendly) |
| `Theme` | `UiTheme` | `EberronGold` | Color palette: `EberronGold`, `CannithArcane`, or `FeywildTwilight` |
| `SuppressInTown` | `bool` | `true` | Suppress alerts and HUD while in public/town areas |
| `SuppressWhileDead` | `bool` | `true` | Suppress alerts and HUD while dead or in soulstone state |
| `HideGuildShipBuffsInPicker` | `bool` | `true` | Filter out guild airship buffs in the 1-click active buffs picker |
| `EarlyRefreshSeconds` | `double` | `12.0` | Lead time (seconds, `0`–`300`) before expiry to queue standard buffs |
| `LongBuffEarlyRefreshSeconds` | `double` | `25.0` | Lead time (seconds, `0`–`600`) before expiry to queue long-duration buffs |
| `PendingCastGraceSeconds` | `double` | `2.2` | Grace window (seconds, `0.3`–`10.0`) after casting before re-queuing the same buff |
| `PreFightWindowSeconds` | `double` | `30.0` | Duration (seconds, `5`–`180`) that `Pre-Fight (Combat Prep)` stays armed |
| `SnoozeSeconds` | `double` | `60.0` | Duration (seconds, `5`–`600`) to suppress a snoozed buff |
| `ShowOptionalOnHud` | `bool` | `true` | Display `Secondary (Nice to Have)` buffs on the HUD |
| `UnifiedHotkeyIncludesOptional` | `bool` | `true` | Allow `CastNextUnifiedHotkey` to cast `Secondary (Nice to Have)` buffs |
| `UnifiedHotkeyIncludesPreFightWhenArmed` | `bool` | `true` | Allow `CastNextUnifiedHotkey` to cast `Pre-Fight (Combat Prep)` buffs while armed |
| `SoundOnEssentialExpire` | `bool` | `false` | Play a subtle audio cue when a `Core (Always On)` buff expires |
| `AutoLearnEffectDids` | `bool` | `true` | Automatically learn new effect DIDs observed right after casting a tracked buff |
| `CastNextUnifiedHotkey` | `HotkeyBinding` | `Ctrl+Shift+B` | Unified single-button recast hotkey |
| `CastNextEssentialHotkey` | `HotkeyBinding` | `None` | Dedicated hotkey for `Core (Always On)` buffs |
| `CastNextOptionalHotkey` | `HotkeyBinding` | `None` | Dedicated hotkey for `Secondary (Nice to Have)` buffs |
| `CastNextPreFightHotkey` | `HotkeyBinding` | `None` | Dedicated hotkey to arm & cast `Pre-Fight (Combat Prep)` buffs |
| `SnoozeCurrentHotkey` | `HotkeyBinding` | `None` | Hotkey to snooze the current primary queued buff |
| `TogglePluginHotkey` | `HotkeyBinding` | `None` | Hotkey to enable/pause Buff Bot |
| `Buffs` | `BuffDefinition[]` | `[]` | Configured list of tracked buffs (up to 64 per character) |

---

## Installation & Compatibility

Download the archive matching your Dungeon Helper version from **Releases** (never install `*-source.zip` into Dungeon Helper):

- **Dungeon Helper 4 (`4.2.1.0`, Windows .NET 8):** `BuffBot-<version>-dh4-plugin.zip`
  - Install via **Settings -> Add plugin from zip file**, then fully exit and restart Dungeon Helper before launching DDO.
- **Dungeon Helper 5 Beta (`5.3.0.0`, x64 DX10/11):** `BuffBot-<version>-dh5-plugin.zip`
  - Get Dungeon Helper 5 Beta at [https://beta.dungeonhelper.com](https://beta.dungeonhelper.com).
  - Install via **Plugins -> Install from zip**, then launch DDO in DX10 or DX11 (x64).
  - Supports DH 5 in-app auto-updates via `UpdateSource` pointing to the latest release `plugin.metadata` feed (`SHA-512` verified).

---

## DH 5 Community Entitlement Setup

To upgrade DH 5 releases from Authenticode-signed 3-file bundles to full 8-file signed Community Entitlement bundles:

1. Request a Community Plugin Entitlement at [https://beta.dungeonhelper.com](https://beta.dungeonhelper.com) with these exact values:
   - **`PluginId`**: `7b64d8f2-9c31-4e7a-a8b5-1f42c8903d61`
   - **`PluginName`**: `Buff Bot`
   - **`authorKeyFingerprint`**: `38C3897AD429A949FE9CFE9B7064C3EC8DF4B6A0E93B261C79FEF27B2DA333AB` (derived from [`ci/Buff Bot.pem`](ci/Buff%20Bot.pem))
2. Drop the issued `Buff Bot.entitlement` and `Buff Bot.entitlement.sig` into `ci/` and commit them (both are public files; never commit private `.key` or `.pfx` files).
3. Configure the `DH_AUTHOR_KEY_B64` repository Actions secret. `ci/sign_dh5.py` and `.github/workflows/build.yml` automatically detect the entitlement pair, verify the fingerprint, emit the 8-file signed bundle, and enforce `Dh5Smoke --require-signed`.

---

## Verification

All checks below are automated offline/harness verifications (no untested live-DDO claims are made):

- **Portable behavioral suite (`tests/BuffBot.Tests.csproj`)**: 216 behavioral assertions passing (`dist/contracts.json`).
- **Python CI/packaging/security/docs suite (`ci/test_version.py`)**: 25 tests passing (SemVer classification, orphan tag-floor handling, source allowlist coverage, zero secret leakage, `--allow-unsigned` gating, and 100% `Settings` documentation coverage).
- **DH 4 smoke (`tests/WindowsSmoke`)**: 14/14 checks passing (3-file ZIP layout, metadata version, plugin load, queue/hotkey/chat/overlay lifecycle, character-swap/logout isolation, guild-buff `0x1000B046`, server cooldowns, and STA `Terminate()`).
- **DH 5 smoke (`tests/Dh5Smoke`)**: 17/17 packaged-ZIP checks passing (root ZIP validation, PE/security scanner with 0 unsafe and 0 forbidden P/Invokes/TypeRefs/MemberRefs, isolated ALC token resolution across 182 TypeRefs + 845 MemberRefs, ephemeral 8-file signed round-trip + tamper rejection, and mocked `VoK.Sdk 5.3.0.0` runtime lifecycle).
- **Real DH `5.0.858.0` binary TrustProbe**: `AuthenticodeVerifier.IsSignatureValid == True`, `DungeonHelper.dll` security validator `== True` across all 3 validator overloads, and `HasUnverifiableCode == False` on `VoK.BuffBot.dll`.

See [INSTALL.txt](INSTALL.txt), [GITHUB.md](GITHUB.md), [docs/human/ARCHITECTURE.md](docs/human/ARCHITECTURE.md), and [docs/human/OPERATIONS.md](docs/human/OPERATIONS.md) for full details.
