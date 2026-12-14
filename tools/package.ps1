# Builds the standard MSI, PortableApps package, and MCP bundle.
#   ./tools/package.ps1 -Wix C:\tools\wix.exe -RequireInstaller
# Payload read-back does not replace the native Windows lifecycle tests.
param(
    [string]$Version,
    [ValidateSet('win-x64')][string]$Runtime = 'win-x64',
    [switch]$SkipTests,
    [string]$Wix,
    [switch]$RequireInstaller,
    # Skip the PortableApps portable installer (it needs 7-Zip and downloads the pinned
    # PortableApps tools unless they are already on this machine).
    [switch]$SkipPortable
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$proj = Join-Path $root 'src\CtxDrop\CtxDrop.csproj'
$dist = Join-Path $root 'dist'
$stage = Join-Path $root 'artifacts\package'
$revision = (& git -C $root rev-parse HEAD).Trim()
if ($LASTEXITCODE) { throw 'Cannot determine package source revision.' }
$sourceDirty = [bool]@(& git -C $root status --porcelain --untracked-files=all | Where-Object { $_ -notmatch '^\?\? _crimsoninstall/' })
if ($LASTEXITCODE) { throw 'Cannot determine package source state.' }
# Cleanup is restricted to the two fixed, resolved repository output directories.
$repositoryRoot = [IO.Path]::GetFullPath($root.Path).TrimEnd('\','/') + [IO.Path]::DirectorySeparatorChar
foreach ($candidate in @($stage, $dist)) {
    $absolute = [IO.Path]::GetFullPath($candidate)
    if (!$absolute.StartsWith($repositoryRoot, [StringComparison]::OrdinalIgnoreCase) -or
        (Test-Path -LiteralPath $absolute) -and ((Get-Item -LiteralPath $absolute).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unsafe package cleanup target: $absolute"
    }
    $ancestor = $absolute
    while ($ancestor.StartsWith($repositoryRoot, [StringComparison]::OrdinalIgnoreCase)) {
        if ((Test-Path -LiteralPath $ancestor) -and ((Get-Item -LiteralPath $ancestor).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Package cleanup traverses a reparse point: $ancestor"
        }
        $ancestor = [IO.Path]::GetDirectoryName($ancestor)
    }
}

if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Version '$Version' isn't semantic (e.g. 1.2.3 or 1.2.3-beta.1)." }

. (Join-Path $PSScriptRoot 'MsiVersion.ps1')
if ($RequireInstaller -and !$Wix) { throw 'Pass -Wix with the pinned wix.exe to build the MSI.' }
if ($Wix) { Assert-CtxDropMsiVersion $Version }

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
if (($fileVersion -split '\+',2)[0] -ne $Version) { throw "Built exe reports version '$fileVersion', expected '$Version'." }

New-Item -ItemType Directory $dist | Out-Null
$expected = (Get-FileHash $exe -Algorithm SHA256).Hash
$notices = Join-Path $stage 'THIRD-PARTY-NOTICES.txt'
$noticesHash = (Get-FileHash -LiteralPath $notices -Algorithm SHA256).Hash
Add-Type -AssemblyName System.IO.Compression.FileSystem

# Portable: a real PortableApps.com .paf.exe (packaging/make-portable.ps1, which stages
# the tree and runs the shared DevTools build) - never a zip.
# The publish output folder is the payload; the staging copies it into App\CtxDrop.
$paf = $null
if (-not $SkipPortable) {
    & (Join-Path $root 'packaging\make-portable.ps1') -PayloadDir $stage -Version $Version -OutputDir $dist
    $paf = Join-Path $dist "CtxDropPortable_$Version.paf.exe"
    if (-not (Test-Path $paf)) { throw "make-portable.ps1 did not produce $paf." }
    $sevenZip = @('C:\Program Files\7-Zip\7z.exe', (Get-Command 7z -ErrorAction SilentlyContinue).Source) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
    if (!$sevenZip) { throw '7-Zip is required for PortableApps payload read-back.' }
    $pafCheck = Join-Path $stage 'verify-paf'
    & $sevenZip e $paf '-r' 'CtxDrop.exe' 'THIRD-PARTY-NOTICES.txt' 'appinfo.ini' "-o$pafCheck" '-y' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'PortableApps payload read-back failed.' }
    if ((Get-FileHash -LiteralPath (Join-Path $pafCheck 'CtxDrop.exe')).Hash -ne $expected -or
        (Get-FileHash -LiteralPath (Join-Path $pafCheck 'THIRD-PARTY-NOTICES.txt')).Hash -ne $noticesHash -or
        !(Select-String -LiteralPath (Join-Path $pafCheck 'appinfo.ini') -Pattern "^DisplayVersion=$([regex]::Escape($Version))$" -Quiet)) { throw 'PortableApps payload/version round-trip mismatch.' }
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
$mcpCheck = [IO.Compression.ZipFile]::OpenRead($mcpb)
try {
    foreach ($proof in @(@('server/CtxDrop.exe',$expected),@('server/THIRD-PARTY-NOTICES.txt',$noticesHash))) {
        $entries = @($mcpCheck.Entries | Where-Object FullName -EQ $proof[0])
        if ($entries.Count -ne 1) { throw 'MCP bundle payload is missing or duplicated.' }
        $stream = $entries[0].Open()
        try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) } finally { $stream.Dispose() }
        if ($hash -ne $proof[1]) { throw 'MCP bundle payload round-trip mismatch.' }
    }
    $entry = $mcpCheck.GetEntry('manifest.json')
    if (!$entry -or $entry.Length -gt 65536) { throw 'MCP manifest is missing or too large.' }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { if (($reader.ReadToEnd() | ConvertFrom-Json).version -ne $Version) { throw 'MCP bundle version mismatch.' } } finally { $reader.Dispose() }
} finally { $mcpCheck.Dispose() }

# Keep the same read-back payload for all three package types.
$setup = $null
if ($Wix) {
    $built = & (Join-Path $PSScriptRoot 'build-msi.ps1') -Version $Version -PayloadDir $stage -Wix $Wix -OutputDir (Join-Path $stage 'msi')
    $setup = Join-Path $dist "CtxDrop-v$Version-x64-Setup.msi"
    Copy-Item -LiteralPath $built -Destination $setup
    if ((Get-FileHash -LiteralPath $built).Hash -cne (Get-FileHash -LiteralPath $setup).Hash) { throw 'MSI copy differs.' }
} else {
    Write-Warning 'No WiX path supplied. Skipping the standard MSI.'
}
$producer = @($paf,$setup,$mcpb | Where-Object { $_ } | ForEach-Object {
    $artifact = Get-Item -LiteralPath $_
    [ordered]@{ schema='ctxdrop.windows-artifact/2'; name=$artifact.Name; revision=$revision; version=$Version; runtime=$Runtime; dirty=$sourceDirty;
        bytes=$artifact.Length; sha256=(Get-FileHash -LiteralPath $artifact.FullName).Hash.ToLowerInvariant();
        payloadVerified=$true; payloadVersion=$fileVersion; exeSha256=$expected.ToLowerInvariant(); noticesSha256=$noticesHash.ToLowerInvariant();
        format=$(switch -Wildcard ($artifact.Name) {'*.msi' {'windows-installer'} '*.paf.exe' {'portableapps'} '*.mcpb' {'mcpb'}}) }
})
$producer | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $dist 'windows-artifacts.json') -Encoding utf8NoBOM
# Release notes: this version's CHANGELOG section plus checksums.
$changelog = Get-Content (Join-Path $root 'CHANGELOG.md') -Raw
$section = [regex]::Match($changelog, "(?ms)^## \[$([regex]::Escape($Version))\][^\n]*\n(.*?)(?=^## \[|\z)").Groups[1].Value.Trim()
if (-not $section) { Write-Warning "CHANGELOG.md has no section for $Version."; $section = '_No changelog entry._' }
$sums = foreach ($f in @($paf, $setup, $mcpb) | Where-Object { $_ }) { '{0}  {1}' -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf) }
@"
$section

### Download

**Installer** (``CtxDrop-v$Version-x64-Setup.msi``): for your account on Windows 11 x64. Open CtxDrop from Start.
Before you remove an older EXE install, see [the migration steps](https://github.com/SeanShaffer88/CtxDrop#install).
**Portable** (``CtxDropPortable_$Version.paf.exe``): a PortableApps.com package. Run it and pick a folder;
CtxDrop unpacks there and keeps its settings in the package's ``Data`` folder, which upgrades preserve.
Self-contained, Windows 11 x64. Video/audio actions also need FFmpeg; CtxDrop offers to download it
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
