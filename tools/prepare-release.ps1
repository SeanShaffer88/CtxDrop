param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$ArtifactsDirectory,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$ExpectedRevision
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../packaging/installer-patches/InstallerTool.ps1')
. (Join-Path $PSScriptRoot 'ReleaseSource.ps1')
. (Join-Path $PSScriptRoot 'StagedRelease.ps1')
$repo = Split-Path $PSScriptRoot -Parent
$revision = (& git -C $repo rev-parse HEAD).Trim()
if ($LASTEXITCODE -or $revision -cne $ExpectedRevision) { throw 'Checkout HEAD differs from the requested stable revision.' }
& git -C $repo diff --quiet HEAD --
if ($LASTEXITCODE) { throw 'Tracked source changed after checkout.' }
$props = Get-CtxDropReleaseSourceText -Repository $repo -Revision $revision -Path 'Directory.Build.props'
if (([xml]$props).Project.PropertyGroup.Version -cne $Version) { throw 'Requested version differs from committed source.' }
$packages = @(Get-CtxDropStagedPackageNames $Version)
$inputNames = @($packages; 'legacy-artifacts.json'; 'release-notes.md')
$files = @(Get-ChildItem -LiteralPath $ArtifactsDirectory -Force)
if ($files.Count -ne $inputNames.Count -or @($files | Where-Object {
    $_.Name -cnotin $inputNames -or $_.PSIsContainer -or $_.Length -lt 1 -or $_.Length -gt 1GB -or
    ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
}).Count) { throw 'Expected the exact stable producer inventory.' }
$producer = Get-Item -LiteralPath (Join-Path $ArtifactsDirectory 'legacy-artifacts.json')
if ($producer.Length -gt 64KB) { throw 'Producer receipt is too large.' }
$records = @(Get-Content -Raw -LiteralPath $producer.FullName | ConvertFrom-Json -Depth 16)
if ($records.Count -ne $packages.Count) { throw 'Expected one producer record per stable package.' }
$setupName = "CtxDrop-v$Version-x64-Setup.exe"
$committedNotices = Get-Item -LiteralPath (Join-Path $repo 'THIRD-PARTY-NOTICES.txt')
$noticesHash = Get-CtxDropReleaseHash $committedNotices.FullName
foreach ($name in $packages) {
    $file = Get-Item -LiteralPath (Join-Path $ArtifactsDirectory $name)
    $matched = @($records | Where-Object name -CEQ $name)
    if ($matched.Count -ne 1) { throw "Missing or duplicate producer record: $name." }
    $record = $matched[0]
    if ($record.schema -cne 'ctxdrop.legacy-artifact/1' -or $record.revision -cne $revision -or
        $record.version -cne $Version -or $record.runtime -cne 'win-x64' -or $record.dirty -ne $false -or
        $record.payloadVerified -ne $true -or ($record.payloadVersion -split '\+',2)[0] -cne $Version -or
        $record.exeSha256 -cnotmatch '^[a-f0-9]{64}$' -or $record.bytes -ne $file.Length -or
        $record.sha256 -cne (Get-CtxDropReleaseHash $file.FullName)) { throw "Producer provenance differs for $name." }
    if ($name -ceq $setupName) {
        if (!$record.installerTool -or $record.noticesSha256 -cne $noticesHash) { throw 'Setup lacks its exact tool provenance or notices.' }
        Test-CtxDropInstallerToolRecord $record.installerTool
    } elseif ($record.installerTool -or $record.noticesSha256) {
        throw "Installer-only records do not belong on $name."
    }
}
if (@($records.exeSha256 | Select-Object -Unique).Count -ne 1) { throw 'Stable packages do not share one verified app payload.' }
$changelog = Get-CtxDropReleaseSourceText -Repository $repo -Revision $revision -Path 'CHANGELOG.md'
$section = [regex]::Match($changelog,"(?ms)^## \[$([regex]::Escape($Version))\][^\n]*\n(.*?)(?=^## \[|\z)").Groups[1].Value.Trim()
if (!$section) { throw 'Commit reviewed stable release notes first.' }
if (Test-Path -LiteralPath $Destination) { throw 'Release destination must be new.' }
[void][IO.Directory]::CreateDirectory($Destination)
foreach ($name in $packages) { Copy-Item -LiteralPath (Join-Path $ArtifactsDirectory $name) -Destination (Join-Path $Destination $name) }
$checksums = @($packages | Sort-Object | ForEach-Object { (Get-CtxDropReleaseHash (Join-Path $Destination $_)) + '  ' + $_ })
[IO.File]::WriteAllLines((Join-Path $Destination 'SHA256SUMS'), $checksums, [Text.UTF8Encoding]::new($false))
$notes = @"
$section

## Downloads

For Windows x64. Choose Setup to update an installed copy. The PortableApps package and MCP bundle contain the same app as Setup.

Source: $revision.

## SHA-256

``````text
$($checksums -join "`n")
``````
"@
[IO.File]::WriteAllText((Join-Path $Destination 'release-notes.md'), $notes, [Text.UTF8Encoding]::new($false))
"Verified all $($packages.Count) stable packages."
