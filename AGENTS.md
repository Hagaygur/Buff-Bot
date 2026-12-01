# Repository instructions for coding agents

This file applies to the entire repository. Explicit user instructions take precedence over these project guidelines.

## Objective and dual-target baseline

Build and maintain **Buff Bot** (`VoK.BuffBot`) for Dungeons & Dragons Online (DDO) across both Dungeon Helper hosts:
- **DH 4 (`src/`, `net8.0-windows`, `AnyCPU`)**: Out-of-process WinForms + interactive GDI+ `Form` HUD targeting pinned **VoK.Sdk 4.2.1.0**, plugin ID `7b64d8f2-9c31-4e7a-a8b5-1f42c8903d61`, plugin key `ddo-buff-bot`, Company `Warned`.
- **DH 5 Beta (`src-dh5/`, `net10.0`, `x64`)**: In-process DX10/11 `ImGuiNET` plugin targeting pinned **VoK.Sdk 5.3.0.0**, `[PluginId("7b64d8f2-9c31-4e7a-a8b5-1f42c8903d61")]`, `[PluginName("Buff Bot")]`, `[AssemblyCompany("Warned")]`, `[PluginIcon("Icon.png")]` (36x36 embedded RGBA PNG).
- **Shared Core (`src/*.cs` linked into `src-dh5/` and `tests/BuffBot.Tests.csproj`)**: `Contracts.cs`, `BuffEffectMatcher.cs`, `BuffQueueEngine.cs`, `HudPresentation.cs`, `UiThemePalette.cs`, and `Settings.cs` must stay 100% portable C# with zero WinForms, `System.Media`, `ImGuiNET`, or `VoK.Sdk` dependencies.

Build with the .NET 10 SDK (`global.json`); do not merge `src/` and `src-dh5/` into one ZIP.

## Essential constraints

- **Zero-secret hygiene**: NEVER commit, print, or package `*.key`, `*.pfx`, `signing.*`, `.sdk-cache/`, PDBs, or `VoK.Sdk.dll` inside plugin or source archives.
- **Portable core isolation**: Keep all immutable data records and enums in `src/Contracts.cs` (and `UiThemePalette.cs`), keeping `Settings.cs` clean and additive.
- **Non-blocking SDK usage**: Never call `.Result` or `.GetAwaiter().GetResult()` inside frame-marshaled DH 5 callbacks (`ClientFrameStep()`, `ImGui_Render()`, or under `lock`). Keep `RenderFrame()` lock-free and zero-disk-I/O, and explicitly override `IPlugin.WindowVisible` (`false` by default).
- **Per-character settings**: `SettingsStore` stores `buff-bot.json` plus `characters/<server>_<char>.json`, sharing `Theme`, writing atomically via PID+GUID `.tmp`, and quarantining corrupt JSON to `.corrupt`.

## Commands from repository root

```powershell
dotnet run --project tests/BuffBot.Tests.csproj -c Release -- --contracts dist/contracts.json
dotnet build BuffBot.sln -c Release -warnaserror
.\ci\Get-Sdk.ps1
```
