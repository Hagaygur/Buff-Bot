# Agent Code Map — Buff Bot (`VoK.BuffBot`)

Quick structural index for coding agents modifying Buff Bot.

## Identity & Pinning

- **PluginName**: `Buff Bot`
- **AssemblyName / Namespace**: `VoK.BuffBot`
- **PluginId**: `7b64d8f2-9c31-4e7a-a8b5-1f42c8903d61`
- **DH 4 PluginKey**: `ddo-buff-bot`
- **Company / Author**: `Warned`
- **Author SPKI SHA-256**: `38C3897AD429A949FE9CFE9B7064C3EC8DF4B6A0E93B261C79FEF27B2DA333AB` (`ci/Buff Bot.pem`)
- **Pinned SDKs**: DH 4 `VoK.Sdk 4.2.1.0`, DH 5 `VoK.Sdk 5.3.0.0` (`ci/sdk-lock.json`)

## File Responsibilities

| Path | Role | Constraints |
| --- | --- | --- |
| `src/Contracts.cs` | Core enums, `HotkeyBinding`, `HotkeyMatcher`, `BuffDefinition`, `BuffCooldownTracker`, runtime snapshots | 100% portable C#; no WinForms/ImGui/SDK refs |
| `src/BuffEffectMatcher.cs` | Effect DID + name matching, guild ship buff filter | Portable C# |
| `src/BuffQueueEngine.cs` | Priority queue, pre-fight window, pending-cast grace, snooze, auto-hide | Portable C# |
| `src/HudPresentation.cs` | `CompactPill`/`ChipStrip` formatting, `TabularMetrics` (0.000 px jitter) | Portable C# |
| `src/UiThemePalette.cs` | `EberronGold`, `CannithArcane`, `FeywildTwilight` palettes | Portable C# |
| `src/Settings.cs` | `Settings` (30 public properties), `SettingsStore` (atomic per-character JSON) | Every public `Settings` property MUST be documented in `README.md` (enforced by `ci/test_version.py`) |
| `src/BuffBotPlugin.cs` | DH 4 `IDdoPlugin` entry point | `net8.0-windows`, `VoK.Sdk 4.2.1.0` |
| `src/Dh4BuffEngine.cs` | DH 4 world poll, cast dispatch, active-buff importer, `/bb` commands | Thread-safe snapshot updates |
| `src/BuffOverlayForm.cs` | DH 4 interactive GDI+ `Form` HUD | `WDA_EXCLUDEFROMCAPTURE` |
| `src/BuffConfigControl.cs` | DH 4 WinForms settings/buff-list UI | No blocking network/file loops on UI thread |
| `src-dh5/Dh5Plugin.cs` | DH 5 `IPlugin` entry point | `WindowVisible` default `false`; `ToolbarImage => null!`; `[PluginIcon("Icon.png")]` |
| `src-dh5/Dh5BuffEngine.cs` | DH 5 async ThreadPool poll, events, pickers, `/bb` chat commands | Zero `.Result`/`.GetAwaiter().GetResult()` in frame callbacks |
| `src-dh5/Dh5BuffBotUi.cs` | DH 5 ImGuiNET HUD + config window | Lock-free, zero disk I/O in `RenderFrame()` |
| `ci/sign_dh5.py` | Ephemeral Authenticode signer + 3-file or 8-file DH 5 packager | Never write private keys inside repo or `dist/` |
| `ci/package.py` | Validates DH 4 + DH 5 ZIPs, builds allowlisted source ZIP + `SHA256SUMS.txt` | Keep allowlist covering all tracked files |
| `ci/test_version.py` | Unit tests for SemVer, allowlist, secret hygiene, `README.md` settings coverage, `sign_dh5.py` | Must pass before any commit/PR |

## Verification Gate

1. `py -3 -m unittest discover -s ci -p "test_*.py" -v`
2. `dotnet run --project tests/BuffBot.Tests.csproj -c Release -- --contracts dist/contracts.json`
3. `./build.ps1 -Version 1.0.0 -AllowUnsigned` (or `-KeyFile <path>`)
4. `py -3 ci/package.py`
5. `dotnet run --project tests/WindowsSmoke/WindowsSmoke.csproj -c Release -- dist/BuffBot-1.0.0-dh4-plugin.zip .sdk-cache/dh4`
6. `dotnet run --project tests/Dh5Smoke/Dh5Smoke.csproj -c Release -- dist/BuffBot-1.0.0-dh5-plugin.zip .sdk-cache/dh5`
