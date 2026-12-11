# Builds the release: the PortableApps portable installer (packaging/make-portable.ps1,
# on the shared DevTools build), an MCP
# bundle, and a CrimsonInstall installer (installer/installer.toml) when a CrimsonInstall
# exe is available.
#
#   ./tools/package.ps1                  # version from Directory.Build.props
#   ./tools/package.ps1 -Version 0.2.0   # what the release workflow runs
#   ./tools/package.ps1 -CrimsonInstall C:\path\crimsoninstall.exe -RequireInstaller
#
# Output (dist/):
#   CtxDropPortable_<version>.paf.exe   # PortableApps portable installer (payload in App\CtxDrop)
#   CtxDrop-<version>-mcp.mcpb          # MCP bundle (manifest.json + server/CtxDrop.exe)
#   CtxDrop-v<version>-x64-Setup.exe    # installer (CrimsonInstall v0.10.0+)
#   release-notes.md                    # changelog section + SHA-256 checksums
#
# The CrimsonInstall exe is both the pack tool and the installer stub. Looked up in order:
# -CrimsonInstall, $env:CRIMSONINSTALL_EXE, then a sibling ..\CrimsonInstall checkout's build output.
param(
    [string]$Version,
    [string]$Runtime = 'win-x64',
    [switch]$SkipTests,
    [string]$CrimsonInstall,
    [switch]$RequireInstaller,
    # Skip stamping the installer's icon/version (for local CrimsonInstall builds made without windres).
    [switch]$NoStamp,
    # Skip the PortableApps portable installer (it needs 7-Zip and downloads the pinned
    # PortableApps tools unless they are already on this machine).
    [switch]$SkipPortable
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$proj = Join-Path $root 'src\CtxDrop\CtxDrop.csproj'
$dist = Join-Path $root 'dist'
$stage = Join-Path $root 'artifacts\package'

if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Version '$Version' isn't semantic (e.g. 1.2.3 or 1.2.3-beta.1)." }

if (-not $SkipTests) {
    dotnet test (Join-Path $root 'CtxDrop.slnx') -c Release -nologo
    if ($LASTEXITCODE) { throw 'Tests failed.' }
}

Remove-Item $stage, $dist -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $proj -c Release -r $Runtime --self-contained true `
    -p:EnableCompressionInSingleFile=true -p:Version=$Version -o $stage -nologo
if ($LASTEXITCODE) { throw 'Publish failed.' }

$exe = Join-Path $stage 'CtxDrop.exe'
if (-not (Test-Path (Join-Path $stage 'THIRD-PARTY-NOTICES.txt'))) { throw 'Publish did not copy THIRD-PARTY-NOTICES.txt beside the exe.' }
$fileVersion = (Get-Item $exe).VersionInfo.ProductVersion
if (-not $fileVersion.StartsWith($Version)) { throw "Built exe reports version '$fileVersion', expected '$Version'." }

New-Item -ItemType Directory $dist | Out-Null
$expected = (Get-FileHash $exe -Algorithm SHA256).Hash
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Portable: a real PortableApps.com .paf.exe (packaging/make-portable.ps1, which stages
# the tree and runs the shared DevTools build) - never a zip.
# The publish output folder is the payload; the staging copies it into App\CtxDrop.
$paf = $null
if (-not $SkipPortable) {
    & (Join-Path $root 'packaging\make-portable.ps1') -PayloadDir $stage -Version $Version -OutputDir $dist
    $paf = Join-Path $dist "CtxDropPortable_$Version.paf.exe"
    if (-not (Test-Path $paf)) { throw "make-portable.ps1 did not produce $paf." }
}

# MCP bundle (.mcpb: a zip with manifest.json + server/CtxDrop.exe) for MCP clients that install bundles.
$mcpbStage = Join-Path $stage 'mcpb'
New-Item -ItemType Directory (Join-Path $mcpbStage 'server') -Force | Out-Null
Copy-Item $exe (Join-Path $mcpbStage 'server\CtxDrop.exe')
Copy-Item (Join-Path $stage 'THIRD-PARTY-NOTICES.txt') (Join-Path $mcpbStage 'server')
$manifest = Get-Content (Join-Path $root 'packaging\mcpb\manifest.json') -Raw | ConvertFrom-Json
$manifest.version = $Version
$manifest | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $mcpbStage 'manifest.json') -Encoding utf8NoBOM
$mcpb = Join-Path $dist "CtxDrop-$Version-mcp.mcpb"
$mcpbZip = [IO.Path]::ChangeExtension($mcpb, '.zip')
Compress-Archive -Path (Join-Path $mcpbStage '*') -DestinationPath $mcpbZip -CompressionLevel Optimal
Move-Item $mcpbZip $mcpb

# Installer: pack CtxDrop.exe with CrimsonInstall, then verify the result.
# crimsoninstall.exe is a GUI-subsystem exe, so PowerShell's & neither waits for it reliably nor sets
# $LASTEXITCODE; run it through Process instead.
function Invoke-Tool([string]$Exe, [string[]]$ArgList) {
    $psi = [Diagnostics.ProcessStartInfo]::new($Exe)
    foreach ($a in $ArgList) { $psi.ArgumentList.Add($a) }
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = [Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    [pscustomobject]@{ Code = $p.ExitCode; Out = $out.Result; Err = $err.Trim() }
}
$ci = @(
    $CrimsonInstall,
    $env:CRIMSONINSTALL_EXE,
    (Join-Path $root '..\CrimsonInstall\target\x86_64-pc-windows-gnu\release\crimsoninstall.exe'),
    (Join-Path $root '..\CrimsonInstall\target\release\crimsoninstall.exe')
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
$setup = $null
if (-not $ci) {
    if ($RequireInstaller) { throw 'CrimsonInstall not found: pass -CrimsonInstall or set CRIMSONINSTALL_EXE.' }
    Write-Warning 'CrimsonInstall not found; skipping the installer.'
} else {
    $ci = (Resolve-Path $ci).Path
    $r = Invoke-Tool $ci @('inspect', $ci, '--json')
    if ($r.Code -or ($r.Out | ConvertFrom-Json).bundle) { throw "$ci can't be used as a stub: $($r.Err)$($r.Out)" }
    $payload = Join-Path $stage 'payload'
    New-Item -ItemType Directory $payload | Out-Null
    Copy-Item $exe $payload
    Copy-Item (Join-Path $stage 'THIRD-PARTY-NOTICES.txt') $payload
    $setup = Join-Path $dist "CtxDrop-v$Version-x64-Setup.exe"
    $packArgs = @('pack', '--manifest', (Join-Path $root 'installer\installer.toml'), '--payload', $payload,
        '--stub', $ci, '--out', $setup, '--version', $Version, '--json')
    if ($NoStamp) { $packArgs += '--no-stamp' }
    $r = Invoke-Tool $ci $packArgs
    if ($r.Code) { throw "CrimsonInstall pack failed ($($r.Code)): $($r.Err)" }
    $r = Invoke-Tool $ci @('inspect', $setup, '--json')
    if ($r.Code) { throw "CrimsonInstall inspect failed: $($r.Err)" }
    $info = $r.Out | ConvertFrom-Json
    $files = @($info.payload)
    if (-not $info.bundle -or -not $info.crc_ok) { throw 'Installer bundle is missing or corrupt.' }
    if ($info.program_name -ne 'CtxDrop' -or $info.version -ne $Version -or $info.exe_name -ne 'CtxDrop.exe') {
        throw "Installer config is wrong: $($r.Out)"
    }
    # The notice is a payload file, not just a publish-side document.
    $installerFiles = 'CtxDrop.exe', 'THIRD-PARTY-NOTICES.txt'
    if ($files.Count -ne $installerFiles.Count) { throw 'Installer payload file count is wrong.' }
    foreach ($name in $installerFiles) {
        $entries = @($files | Where-Object { $_.path -ceq $name })
        $source = Join-Path $payload $name
        if ($entries.Count -ne 1 -or $entries[0].size -ne (Get-Item -LiteralPath $source).Length) {
            throw "Installer payload is missing or has the wrong size: $name"
        }
    }
    $check = Join-Path $stage 'verify-setup'
    $r = Invoke-Tool $ci @('extract', $setup, '--to', $check, '--json')
    if ($r.Code) { throw "Installer extraction failed ($($r.Code)): $($r.Err)" }
    foreach ($name in $installerFiles) {
        $source = (Get-FileHash -LiteralPath (Join-Path $payload $name) -Algorithm SHA256).Hash
        $extracted = (Get-FileHash -LiteralPath (Join-Path $check $name) -Algorithm SHA256).Hash
        if ($extracted -ne $source) { throw "Installer payload round-trip mismatch: $name" }
    }
}

# Release notes: this version's CHANGELOG section plus checksums.
$changelog = Get-Content (Join-Path $root 'CHANGELOG.md') -Raw
$section = [regex]::Match($changelog, "(?ms)^## \[$([regex]::Escape($Version))\][^\n]*\n(.*?)(?=^## \[|\z)").Groups[1].Value.Trim()
if (-not $section) { Write-Warning "CHANGELOG.md has no section for $Version."; $section = '_No changelog entry._' }
$sums = foreach ($f in @($paf, $setup, $mcpb) | Where-Object { $_ }) { '{0}  {1}' -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf) }
@"
$section

### Download

**Installer** (``CtxDrop-v$Version-x64-Setup.exe``): installs for your account (no admin needed), asks for your
language (10 languages) and offers to set up FFmpeg for video and audio. It downloads the tools only if needed.

**Portable** (``CtxDropPortable_$Version.paf.exe``): a PortableApps.com package. Run it and pick a folder;
CtxDrop unpacks there and keeps its settings in the package's ``Data`` folder, which upgrades preserve.
Self-contained, Windows 10/11 x64. Video/audio actions also need FFmpeg; CtxDrop offers to download it
the first time.

**AI tools**: ``CtxDrop.exe mcp`` is an MCP server for Claude Code, Claude Desktop, Codex and others; see
[docs/AI.md](https://github.com/SeanShaffer88/CtxDrop/blob/main/docs/AI.md).
``CtxDrop-$Version-mcp.mcpb`` is the same server as an MCP bundle for clients that install ``.mcpb`` files.

### SHA-256

``````
$($sums -join "`n")
$($expected.ToLowerInvariant())  CtxDrop.exe (the payload inside the portable package and the installer)
``````
"@ | Set-Content (Join-Path $dist 'release-notes.md') -Encoding utf8

Get-ChildItem $dist -Filter 'CtxDrop*' | ForEach-Object { '{0,-30} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
