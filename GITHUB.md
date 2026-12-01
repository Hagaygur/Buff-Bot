# Automatic GitHub builds and releases

Developer entry points: [BuffBot.sln](BuffBot.sln), [ARCHITECTURE.md](docs/human/ARCHITECTURE.md), [OPERATIONS.md](docs/human/OPERATIONS.md), [CODE.md](docs/agents/CODE.md), and [AGENTS.md](AGENTS.md). Source release archives include the solution, both `src/` and `src-dh5/`, tests, CI scripts, and documentation.

Toolchain: .NET 10 SDK (`global.json`) builds both `.NET 8 Windows` (`src/`) against pinned `VoK.Sdk 4.2.1.0` and `.NET 10 x64` (`src-dh5/`) against pinned `VoK.Sdk 5.3.0.0`. CI also installs .NET 8 to run portable behavioral tests (`tests/BuffBot.Tests.csproj`).

## Set up once

1. Push repository contents to `Hagaygur/Buff-Bot`, including `.github/workflows/build.yml` and `ci/Buff Bot.pem`.
2. Configure the repository Actions secret **`DH_AUTHOR_KEY_B64`** (base64-encoded PKCS#8 author private key matching `ci/Buff Bot.pem` SPKI SHA-256 `38C3897AD429A949FE9CFE9B7064C3EC8DF4B6A0E93B261C79FEF27B2DA333AB`). Never commit `*.key` or `*.pfx` to the repository.
3. Once you obtain the Dungeon Helper 5 Community Entitlement pair (`Buff Bot.entitlement` and `Buff Bot.entitlement.sig`) from `https://beta.dungeonhelper.com`, commit those two public files to `ci/`. `ci/sign_dh5.py` and `.github/workflows/build.yml` automatically upgrade from Authenticode-signed 3-file bundles to full 8-file signed bundles (`--require-signed`) with zero workflow edits.
4. Push to the default branch. Open **Actions -> Build, test and release**.

Fork pull requests without `DH_AUTHOR_KEY_B64` still build and pass `Dh5Smoke` in `--allow-unsigned` mode, while publish/release builds require `DH_AUTHOR_KEY_B64` and fail if unsigned.

## Triggers and outputs

Every branch push and pull request runs checks and produces downloadable Actions artifacts. Successful default-branch pushes and manual runs publish a tagged release only when plugin C# source (`src/**/*.cs` or `src-dh5/**/*.cs`) differs from the last reachable released baseline. Documentation, tests, CI/build scripts, project configuration, and metadata alone do not trigger publication or a version bump.

Release assets:

- `BuffBot-X.Y.Z-dh4-plugin.zip`: DH 4 archive (`plugins/BuffBot/VoK.BuffBot.{dll,deps.json,metadata}`, DLL first).
- `BuffBot-X.Y.Z-dh5-plugin.zip`: DH 5 Beta archive (Authenticode-signed 3-file root bundle, or 8-file signed community-entitlement bundle once `ci/Buff Bot.entitlement` + `.sig` are added).
- `BuffBot-X.Y.Z-source.zip`: source, workflow, tests, and documentation (never install in DH).
- `contracts.json`: observed behavior used for the next SemVer comparison.
- `version.json`: chosen version, reason, baseline tag, tag floor, and source commit.
- `SHA256SUMS.txt`: SHA-256 hashes covering all 5 release artifacts.

## How versions are chosen

The workflow scans merged `vX.Y.Z` tags descending to find the latest tag that owns a published `contracts.json` release asset (`--base`), while passing the highest merged tag as `--tag-floor` so orphan tags cannot cause a version collision.

| Highest detected change | Result from `1.2.3` |
| --- | --- |
| Existing compatibility observation changed/removed, or feature removed | `2.0.0` |
| New compatibility/feature observation, or changed feature observation | `1.3.0` |
| All observations unchanged | `1.2.4` |
| Any test fails | No release |

Conventional commits (`feat:`, `type!:`, `BREAKING CHANGE:`) touching `src/**/*.cs` or `src-dh5/**/*.cs` can escalate, but never lower, the bump.

## Local commands

```powershell
py -3 -m unittest discover -s ci -p "test_*.py" -v
dotnet run --project tests/BuffBot.Tests.csproj -c Release -- --contracts dist/contracts.json
py -3 ci/version.py --contracts dist/contracts.json
./ci/Get-Sdk.ps1
./build.ps1 -Version 1.0.0 -AllowUnsigned
py -3 ci/package.py
```
