# Agent Code Map — Buff Bot (`VoK.BuffBot`)

Quick structural index for coding agents modifying Buff Bot.

## Identity & Pinning

- **PluginName**: `Buff Bot`
- **AssemblyName / Namespace**: `VoK.BuffBot`
- **PluginId**: `2b33003c-5e26-40b2-9097-b14c2e7c66ca`
- **DH 4 PluginKey**: `ddo-buff-bot`
- **Company / Author**: `Warned`
- **Author SPKI SHA-256**: `38C3897AD429A949FE9CFE9B7064C3EC8DF4B6A0E93B261C79FEF27B2DA333AB` (`ci/Buff Bot.pem`)
- **Pinned SDKs**: DH 4 `VoK.Sdk 4.2.1.0`, DH 5 `VoK.Sdk 5.3.0.0` (`ci/sdk-lock.json`)

## File Responsibilities

| Path | Role | Constraints |
| --- | --- | --- |
| `src/Contracts.cs` | Core enums (`BuffExtendMode`, `CastReadinessKind.CooldownUnreadable`, `ServerTimerObservation`), `MetamagicHelper`, `HotkeyBinding`, `HotkeyMatcher`, `BuffDefinition`, `ResolvedBuffActionMeta` (`GrantedEffectDids`, `IsToggleActiveOnEntity`), `BuffCooldownTracker`, runtime snapshots | 100% portable C#; no WinForms/ImGui/SDK refs |
| `src/BuffEffectMatcher.cs` | Layer A (`EffectDids` + `GrantedEffectDids` + `SpellDid`/`SourceDid`) + Layer B (exact & word-boundary normalized name) matching, guild/harmful filter | Portable C# |
| `src/BuffQueueEngine.cs` | Priority queue, active entity toggle protection (`0x10001D47`), pre-fight window, pending-cast grace, snooze, auto-hide, Single-Button Cast All (`respectUnifiedScopeSettings`), priority re-evaluation on retry & hard-stop | Portable C# |
| `src/HudPresentation.cs` | `CompactPill`/`ChipStrip`/`RadialRing` formatting, `"CD?"` badge, closest-to-refresh ambient timer, `TabularMetrics`, `DynamicTextFitter`, `RatchetWidthSmoother` (`0.000 px` jitter) | Portable C# |
| `src/UiThemePalette.cs` | `EberronGold`, `CannithArcane`, `FeywildTwilight` palettes | Portable C# |
| `src/Settings.cs` | `Settings` (43 public properties, `SingleButtonCastAll` default `true`, `AutoHideWhenAllActive` default `false`, `GlobalCooldownFloorSeconds`/`CastAnimationDelaySeconds` default `0.0`, `CooldownTimingSchemaVersion = 2`), `SettingsStore` (atomic per-character JSON + one-time schema v2 migration) | Every public `Settings` property MUST be documented in `README.md` (enforced by `ci/test_version.py`) |
| `src/BuffBotPlugin.cs` | DH 4 `IDdoPlugin` entry point | `net8.0-windows`, `VoK.Sdk 4.2.1.0` |
| `src/Dh4BuffEngine.cs` | DH 4 startup effect seed + pure event-driven active effects (relative `ApplicationTimestamp` + `0x10000A46` instantaneous guard), `.dat` recipe/SLA/feat/toggle graph, idle-safe movement check, 3-timer server cooldown reader, Extend feat/hotbar inspection, `/bb` commands | Thread-safe snapshot updates; zero steady-state `GetActiveEffects()` polling |
| `src/BuffOverlayForm.cs` | DH 4 interactive GDI+ `Form` HUD with `DynamicTextFitter` + `SetClip` | `WDA_EXCLUDEFROMCAPTURE` |
| `src/BuffConfigControl.cs` | DH 4 WinForms settings/buff-list UI with fitted status labels | No blocking network/file loops on UI thread |
| `src-dh5/Dh5Plugin.cs` | DH 5 `IPlugin` entry point | `WindowVisible` default `false`; `ToolbarImage => null!`; `[PluginIcon("Icon.png")]` |
| `src-dh5/Dh5BuffEngine.cs` | DH 5 async ThreadPool tick, startup effect seed + pure event-driven effects (`1024`-entry weenie cache, relative `ApplicationTimestamp`, `0x10000A46` guard), multi-source `.dat` recipe/SLA/feat/choice/toggle graph (`0x10001D47` hydration), `ICharacter.Properties` spellbook fallback, `OnHotbarChange` refresh, 3-timer server cooldown spec, `SetHotbarShortcut` Extend sync, `/bb` chat commands | Zero `.Result`/`.GetAwaiter().GetResult()` in frame callbacks; ZERO calls to `RunningForward..StrafeRight` or `IsHeldAttack()` |
| `src-dh5/Dh5BuffBotUi.cs` | DH 5 ImGuiNET HUD (`font.CalcTextSizeA` 1:1 + `DynamicTextFitter` + `RatchetWidthSmoother` + `PushClipRect`) + DPI-aware config window | Lock-free, zero disk I/O, zero `ImGui.PushFont` calls in `RenderFrame()` |
| `ci/sign_dh5.py` | Ephemeral Authenticode signer + 3-file or 8-file DH 5 packager | Never write private keys inside repo or `dist/` |
| `ci/package.py` | Validates DH 4 + DH 5 ZIPs, writes signed `plugin.metadata` + `plugin.metadata.sig` (monotonic `Sequence`), builds allowlisted source ZIP + `SHA256SUMS.txt` | Keep allowlist covering all tracked files |
| `ci/test_version.py` | Unit tests for SemVer, feed `Sequence` + RSA-SHA256 signing, allowlist, secret hygiene, `README.md` settings coverage, `sign_dh5.py` | Must pass before any commit/PR |

## Verification Gate

1. `py -3 -m unittest discover -s ci -p "test_*.py" -v`
2. `dotnet run --project tests/BuffBot.Tests.csproj -c Release -- --contracts dist/contracts.json`
3. `./build.ps1 -Version 1.1.0 -KeyFile <path>` (or `-AllowUnsigned`)
4. `py -3 ci/package.py --key-file <path> --require-signed`
5. `dotnet run --project tests/WindowsSmoke/WindowsSmoke.csproj -c Release -- dist/BuffBot-1.1.0-dh4-plugin.zip .sdk-cache/dh4`
6. `dotnet run --project tests/Dh5Smoke/Dh5Smoke.csproj -c Release -p:Platform=x64 -- src-dh5/bin/x64/Release/net10.0/VoK.BuffBot.dll .sdk-cache/dh5`
