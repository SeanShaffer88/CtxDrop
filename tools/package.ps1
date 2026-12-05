# Builds the release: one .zip and one .7z, each containing the self-contained CtxDrop.exe,
# plus a CrimsonInstall installer (installer/installer.toml) when a CrimsonInstall exe is available.
#
#   ./tools/package.ps1                  # version from Directory.Build.props
#   ./tools/package.ps1 -Version 0.2.0   # what the release workflow runs
#   ./tools/package.ps1 -CrimsonInstall C:\path\crimsoninstall.exe -RequireInstaller
#
# Output (dist/):
#   CtxDrop-<version>-win-x64.zip
#   CtxDrop-<version>-win-x64.7z
#   CtxDrop-<version>-mcp.mcpb          # MCP bundle (manifest.json + server/CtxDrop.exe)
#   server.json                         # MCP Registry entry for that bundle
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
    [switch]$NoStamp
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

$sevenZip = @(
    (Get-Command 7z -ErrorAction SilentlyContinue).Source,
    (Get-Command 7za -ErrorAction SilentlyContinue).Source,
    "$env:ProgramFiles\7-Zip\7z.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $sevenZip) { throw '7-Zip not found. Install it (winget install 7zip.7zip) or add 7z.exe to PATH.' }

if (-not $SkipTests) {
    dotnet test (Join-Path $root 'CtxDrop.slnx') -c Release -nologo
    if ($LASTEXITCODE) { throw 'Tests failed.' }
}

Remove-Item $stage, $dist -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $proj -c Release -r $Runtime --self-contained true `
    -p:EnableCompressionInSingleFile=true -p:Version=$Version -o $stage -nologo
if ($LASTEXITCODE) { throw 'Publish failed.' }

$exe = Join-Path $stage 'CtxDrop.exe'
$fileVersion = (Get-Item $exe).VersionInfo.ProductVersion
if (-not $fileVersion.StartsWith($Version)) { throw "Built exe reports version '$fileVersion', expected '$Version'." }

New-Item -ItemType Directory $dist | Out-Null
$base = "CtxDrop-$Version-$Runtime"
$zip = Join-Path $dist "$base.zip"
$7z = Join-Path $dist "$base.7z"

Compress-Archive -Path $exe -DestinationPath $zip -CompressionLevel Optimal
& $sevenZip a -t7z -mx=9 -bso0 -bsp0 $7z $exe
if ($LASTEXITCODE) { throw '7-Zip failed.' }

# Both archives must hold exactly CtxDrop.exe, byte-identical to what was built.
$expected = (Get-FileHash $exe -Algorithm SHA256).Hash
Add-Type -AssemblyName System.IO.Compression.FileSystem
$entries = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    if ($entries.Entries.Count -ne 1 -or $entries.Entries[0].FullName -ne 'CtxDrop.exe') { throw 'Zip contents are wrong.' }
} finally { $entries.Dispose() }
$listing = & $sevenZip l -slt $7z | Select-String '^Path = ' | Select-Object -Skip 1
if (@($listing).Count -ne 1 -or $listing[0].Line -ne 'Path = CtxDrop.exe') { throw '7z contents are wrong.' }
$check = Join-Path $stage 'verify'
& $sevenZip e -bso0 -bsp0 "-o$check" $7z | Out-Null
if ((Get-FileHash (Join-Path $check 'CtxDrop.exe') -Algorithm SHA256).Hash -ne $expected) { throw '7z round-trip mismatch.' }

# MCP bundle (.mcpb: a zip with manifest.json + server/CtxDrop.exe) for MCP clients and the MCP
# Registry, plus the registry's server.json pointing at the release asset. "mcp" must appear in the URL.
$mcpbStage = Join-Path $stage 'mcpb'
New-Item -ItemType Directory (Join-Path $mcpbStage 'server') -Force | Out-Null
Copy-Item $exe (Join-Path $mcpbStage 'server\CtxDrop.exe')
$manifest = Get-Content (Join-Path $root 'packaging\mcpb\manifest.json') -Raw | ConvertFrom-Json
$manifest.version = $Version
$manifest | ConvertTo-Json -Depth 10 | Set-Content (Join-Path $mcpbStage 'manifest.json') -Encoding utf8NoBOM
$mcpb = Join-Path $dist "CtxDrop-$Version-mcp.mcpb"
$mcpbZip = [IO.Path]::ChangeExtension($mcpb, '.zip')
Compress-Archive -Path (Join-Path $mcpbStage '*') -DestinationPath $mcpbZip -CompressionLevel Optimal
Move-Item $mcpbZip $mcpb
$mcpbHash = (Get-FileHash $mcpb -Algorithm SHA256).Hash.ToLowerInvariant()
(Get-Content (Join-Path $root 'packaging\mcpb\server.template.json') -Raw).
    Replace('@VERSION@', $Version).Replace('@SHA256@', $mcpbHash) |
    Set-Content (Join-Path $dist 'server.json') -Encoding utf8NoBOM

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
    if ($files.Count -ne 1 -or $files[0].path -ne 'CtxDrop.exe' -or $files[0].size -ne (Get-Item $exe).Length) {
        throw "Installer payload is wrong: $($files | ConvertTo-Json -Compress)"
    }
    $check = Join-Path $stage 'verify-setup'
    $r = Invoke-Tool $ci @('extract', $setup, '--to', $check, '--json')
    if ($r.Code -or (Get-FileHash (Join-Path $check 'CtxDrop.exe') -Algorithm SHA256).Hash -ne $expected) {
        throw 'Installer payload round-trip mismatch.'
    }
}

# Release notes: this version's CHANGELOG section plus checksums.
$changelog = Get-Content (Join-Path $root 'CHANGELOG.md') -Raw
$section = [regex]::Match($changelog, "(?ms)^## \[$([regex]::Escape($Version))\][^\n]*\n(.*?)(?=^## \[|\z)").Groups[1].Value.Trim()
if (-not $section) { Write-Warning "CHANGELOG.md has no section for $Version."; $section = '_No changelog entry._' }
$sums = foreach ($f in @($zip, $7z, $setup, $mcpb) | Where-Object { $_ }) { '{0}  {1}' -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf) }
@"
$section

### Download

**Installer** (``CtxDrop-v$Version-x64-Setup.exe``): installs for your account (no admin needed), asks for your
language (10 languages) and offers to download FFmpeg for video and audio when it isn't already on the PC.

**Portable**: both archives contain the same single file, ``CtxDrop.exe``: self-contained, nothing to install,
Windows 10/11 x64. Video/audio actions also need FFmpeg; CtxDrop offers to download it the first time.

**AI tools**: ``CtxDrop.exe mcp`` is an MCP server for Claude Code, Claude Desktop, Codex and others; see
[docs/AI.md](https://github.com/SeanShaffer88/CtxDrop/blob/main/docs/AI.md).
``CtxDrop-$Version-mcp.mcpb`` is the same server as an MCP bundle for clients that install ``.mcpb`` files.

### SHA-256

``````
$($sums -join "`n")
$($expected.ToLowerInvariant())  CtxDrop.exe (inside both)
``````
"@ | Set-Content (Join-Path $dist 'release-notes.md') -Encoding utf8

Get-ChildItem $dist -Filter 'CtxDrop-*' | ForEach-Object { '{0,-30} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
