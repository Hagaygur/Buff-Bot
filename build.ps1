param(
    [string]$DungeonHelperDir = '',
    [string]$Dh5SdkDir = '',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.0.0',
    [string]$KeyFile = '',
    [switch]$AllowUnsigned
)
$ErrorActionPreference = 'Stop'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'Install the .NET 10 SDK to rebuild (and .NET 8 runtime for tests). The prebuilt plugin does not need the SDK.'
}
$sdkVersion = dotnet --version
if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^10\.') {
    throw 'This source tree requires a stable .NET 10 SDK selected by global.json.'
}

if ([string]::IsNullOrWhiteSpace($DungeonHelperDir)) {
    if (-not [string]::IsNullOrWhiteSpace($env:DH_SDK_DIR)) {
        $DungeonHelperDir = $env:DH_SDK_DIR
    } elseif (Test-Path (Join-Path $PSScriptRoot '.sdk-cache\dh4\VoK.Sdk.dll')) {
        $DungeonHelperDir = Join-Path $PSScriptRoot '.sdk-cache\dh4'
    } else {
        $DungeonHelperDir = Join-Path $env:APPDATA 'Dungeon Helper'
    }
}

if ([string]::IsNullOrWhiteSpace($Dh5SdkDir)) {
    if (-not [string]::IsNullOrWhiteSpace($env:DH5_SDK_DIR)) {
        $Dh5SdkDir = $env:DH5_SDK_DIR
    } else {
        $Dh5SdkDir = Join-Path $PSScriptRoot '.sdk-cache\dh5'
    }
}

if (-not (Test-Path (Join-Path $DungeonHelperDir 'VoK.Sdk.dll'))) {
    throw "DH 4 VoK.Sdk.dll was not found at '$DungeonHelperDir'. Pass -DungeonHelperDir, set DH_SDK_DIR, or run ./ci/Get-Sdk.ps1."
}
if (-not (Test-Path (Join-Path $Dh5SdkDir 'VoK.Sdk.dll'))) {
    throw "DH 5 VoK.Sdk.dll was not found at '$Dh5SdkDir'. Pass -Dh5SdkDir, set DH5_SDK_DIR, or run ./ci/Get-Sdk.ps1."
}

$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
function Write-Utf8NoBom([string]$Path, [string]$Text) {
    [System.IO.File]::WriteAllText($Path, $Text, $utf8NoBom)
}

$assemblyInfo = Join-Path $PSScriptRoot 'src/AssemblyInfo.cs'
$metadataPath = Join-Path $PSScriptRoot 'src/VoK.BuffBot.metadata'
$dh4Csproj = Join-Path $PSScriptRoot 'src/BuffBot.csproj'
$dh5Csproj = Join-Path $PSScriptRoot 'src-dh5/BuffBot.Dh5.csproj'

# Capture original contents so the working tree is always restored to 1.0.0 in finally.
$originals = @{
    $assemblyInfo = [System.IO.File]::ReadAllText($assemblyInfo)
    $metadataPath = [System.IO.File]::ReadAllText($metadataPath)
    $dh4Csproj    = [System.IO.File]::ReadAllText($dh4Csproj)
    $dh5Csproj    = [System.IO.File]::ReadAllText($dh5Csproj)
}

try {
    # Stamp temporary build version across all version-bearing files together.
    $content = $originals[$assemblyInfo]
    $content = $content -replace 'AssemblyVersion\("[^"]+"\)', "AssemblyVersion(`"$Version.0`")"
    $content = $content -replace 'AssemblyFileVersion\("[^"]+"\)', "AssemblyFileVersion(`"$Version.0`")"
    Write-Utf8NoBom $assemblyInfo $content

    $metadata = $originals[$metadataPath] | ConvertFrom-Json
    $metadata.Version = "$Version.0"
    Write-Utf8NoBom $metadataPath (($metadata | ConvertTo-Json) + "`n")

    foreach ($csprojPath in @($dh4Csproj, $dh5Csproj)) {
        $projText = $originals[$csprojPath]
        $projText = $projText -replace '<Version>[^<]+</Version>', "<Version>$Version</Version>"
        Write-Utf8NoBom $csprojPath $projText
    }

    dotnet build $dh4Csproj -c Release -warnaserror "-p:DungeonHelperDir=$DungeonHelperDir" "-p:Version=$Version"
    if ($LASTEXITCODE -ne 0) { throw 'DH 4 plugin build failed.' }

    dotnet build $dh5Csproj -c Release -warnaserror "-p:Dh5SdkDir=$Dh5SdkDir" "-p:Version=$Version"
    if ($LASTEXITCODE -ne 0) { throw 'DH 5 plugin build failed.' }

    dotnet run --project (Join-Path $PSScriptRoot 'tests\BuffBot.Tests.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'BuffBot unit tests failed.' }

    $dh4Out = Join-Path $PSScriptRoot 'src/bin/Release/net8.0-windows'
    $dist = Join-Path $PSScriptRoot 'dist'
    New-Item -ItemType Directory -Force $dist | Out-Null
    $dh4Zip = Join-Path $dist "BuffBot-$Version-dh4-plugin.zip"
    Copy-Item (Join-Path $dh4Out "BuffBot-$Version-dh4-plugin.zip") $dh4Zip -Force

    $dh5Out = Join-Path $PSScriptRoot 'src-dh5/bin/x64/Release/net10.0'
    $dh5Zip = Join-Path $dist "BuffBot-$Version-dh5-plugin.zip"
    $signArgs = @(
        (Join-Path $PSScriptRoot 'ci/sign_dh5.py'),
        '--version', $Version,
        '--input-dir', $dh5Out,
        '--output', $dh5Zip
    )
    if (-not [string]::IsNullOrWhiteSpace($KeyFile)) {
        $signArgs += @('--key-file', $KeyFile)
    }
    if ($AllowUnsigned) {
        $signArgs += '--allow-unsigned'
    }

    if (Get-Command python -ErrorAction SilentlyContinue) {
        python @signArgs
    } elseif (Get-Command py -ErrorAction SilentlyContinue) {
        py -3 @signArgs
    } else {
        throw 'Python 3 is required to run ci/sign_dh5.py.'
    }
    if ($LASTEXITCODE -ne 0) { throw 'DH 5 signing/packaging failed.' }

    Write-Host "Built and tested DH 4: $dh4Zip"
    Write-Host "Built and packaged DH 5: $dh5Zip"
    Write-Host 'DH 4: Settings -> Add plugin from zip file | DH 5 Beta: Plugins -> Install from zip.'
}
finally {
    # Always restore working-tree version stamps back to 1.0.0.
    foreach ($entry in $originals.GetEnumerator()) {
        $restored = $entry.Value
        if ($entry.Key -eq $assemblyInfo) {
            $restored = $restored -replace 'AssemblyVersion\("[^"]+"\)', 'AssemblyVersion("1.0.0.0")'
            $restored = $restored -replace 'AssemblyFileVersion\("[^"]+"\)', 'AssemblyFileVersion("1.0.0.0")'
        } elseif ($entry.Key -eq $metadataPath) {
            $restored = $restored -replace '"Version"\s*:\s*"[^"]+"', '"Version": "1.0.0.0"'
        } else {
            $restored = $restored -replace '<Version>[^<]+</Version>', '<Version>1.0.0</Version>'
        }
        Write-Utf8NoBom $entry.Key $restored
    }
}
