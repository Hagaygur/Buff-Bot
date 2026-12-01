# Buff Bot Operations & Release Guide

## Prerequisites

- **.NET 10 SDK** (selected by `global.json`) + **.NET 8 runtime** (for `tests/BuffBot.Tests.csproj`).
- **Python 3.12+** (or Windows `py -3`).
- **OpenSSL** (for public PEM derivation, ephemeral self-signed X.509 cert generation, and manifest signing).
- **Authenticode signer**: `signtool.exe` (Windows Kits 10) on Windows, or `osslsigncode` on Linux.
- **SDK cache**: Run `./ci/Get-Sdk.ps1` (Windows) or `python ci/get_sdk_linux.py` (Linux) to download and SHA-256-verify pinned `VoK.Sdk 4.2.1.0` (DH 4) and `VoK.Sdk 5.3.0.0` (DH 5) into `.sdk-cache/`.

## Local Build & Packaging

```powershell
# 1. Run Python CI/packaging/docs/security unit tests
py -3 -m unittest discover -s ci -p "test_*.py" -v

# 2. Run C# behavioral tests and emit dist/contracts.json
dotnet run --project tests/BuffBot.Tests.csproj -c Release -- --contracts dist/contracts.json

# 3. Compute SemVer release decision (dist/version.json)
py -3 ci/version.py --contracts dist/contracts.json

# 4. Build DH 4 + DH 5 (-warnaserror), run tests, sign/package both ZIPs
#    (always restores working-tree version stamps back to 1.0.0 in finally)
./build.ps1 -Version 1.1.0 -KeyFile "C:\path\to\author.key"
# Or unsigned for local dev without a key:
./build.ps1 -Version 1.1.0 -AllowUnsigned

# 5. Validate both plugin ZIPs, build BuffBot-<ver>-source.zip, write signed dist/plugin.metadata + plugin.metadata.sig & dist/SHA256SUMS.txt
py -3 ci/package.py --key-file "C:\path\to\author.key" --require-signed

# 6. Run DH 4 and DH 5 smoke tests
dotnet run --project tests/WindowsSmoke/WindowsSmoke.csproj -c Release -- dist/BuffBot-1.1.0-dh4-plugin.zip .sdk-cache/dh4
dotnet run --project tests/Dh5Smoke/Dh5Smoke.csproj -c Release -p:Platform=x64 -- src-dh5/bin/x64/Release/net10.0/VoK.BuffBot.dll .sdk-cache/dh5
```

## DH 5 Signing, Signed Update Feed, & Community Entitlement Lifecycle

1. **Author public key**: `ci/Buff Bot.pem` is committed in the repo (DER SPKI SHA-256: `38C3897AD429A949FE9CFE9B7064C3EC8DF4B6A0E93B261C79FEF27B2DA333AB`). The matching private key is **never** committed and is supplied only via `--key-file`, `DH_AUTHOR_KEY_FILE`, or GitHub Actions secret `DH_AUTHOR_KEY_B64`.
2. **Signed DH 5 update feed (`plugin.metadata` + `plugin.metadata.sig`)**: `ci/package.py` computes a strictly monotonic `Sequence` (`major * 1_000_000 + minor * 1_000 + patch`, e.g., `1.1.0 -> 1001000`), records the `SHA-512` of the DH 5 ZIP, and generates an RSA-SHA256 detached signature `dist/plugin.metadata.sig` verified immediately against the derived public key (compatible with `DungeonHelper.Common.Trust.DetachedSignature.Verify`). Both `plugin.metadata` and `plugin.metadata.sig` are uploaded as release assets by `ci/release.py` and hashed in `dist/SHA256SUMS.txt`.
3. **Pre-entitlement mode (3-file Authenticode-signed ZIP)**: When `ci/Buff Bot.entitlement` is not yet present, `ci/sign_dh5.py` Authenticode-signs `VoK.BuffBot.dll` with an ephemeral self-signed code-signing certificate derived from the author key and packages the canonical 3-file root ZIP (`VoK.BuffBot.dll`, `VoK.BuffBot.deps.json`, `plugin.metadata`).
4. **Full Community Entitlement mode (8-file signed ZIP)**: Request an entitlement at `https://beta.dungeonhelper.com` using:
   - `PluginId`: `7b64d8f2-9c31-4e7a-a8b5-1f42c8903d61`
   - `PluginName`: `Buff Bot`
   - `authorKeyFingerprint`: `38C3897AD429A949FE9CFE9B7064C3EC8DF4B6A0E93B261C79FEF27B2DA333AB`
   Commit the issued `Buff Bot.entitlement` and `Buff Bot.entitlement.sig` into `ci/`. On the next build, `ci/sign_dh5.py` automatically verifies the fingerprint match and emits the full 8-file signed bundle (`VoK.BuffBot.dll`, `VoK.BuffBot.deps.json`, `plugin.metadata`, `Buff Bot.entitlement`, `Buff Bot.entitlement.sig`, `Buff Bot.pem`, `Buff Bot.manifest`, `Buff Bot.manifest.sig`), and CI automatically enforces `Dh5Smoke --require-signed`.

## Security & Secret Hygiene

- Never commit `*.key`, `*.pfx`, `signing.*`, `.sdk-cache/`, or `dist/`.
- `ci/test_version.py` fails CI if any tracked or packaged file has a `.key`/`.pfx` extension, private key PEM header, or is missing from `ci/package.py`'s explicit source allowlist.
