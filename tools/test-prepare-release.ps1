# Run the official staging entry point with synthetic files. No package is executed.
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'StagedRelease.ps1')
$repo = Split-Path $PSScriptRoot -Parent
$revision = (& git -C $repo rev-parse HEAD).Trim()
if ($LASTEXITCODE -or $revision -cnotmatch '^[a-f0-9]{40}$') { throw 'Expected a source checkout.' }
$version = ([xml]((& git -C $repo show "$($revision):Directory.Build.props") -join [Environment]::NewLine)).Project.PropertyGroup.Version
$root = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $root) { throw 'Test directory must be new.' }
$inputs = Join-Path $root 'inputs'
[void][IO.Directory]::CreateDirectory($inputs)

$windows = @()
$portable = @()
foreach ($name in Get-CtxDropStagedPackageNames $version) {
    $path = Join-Path $inputs $name
    if ($name.EndsWith('.zip')) {
        $wrapper = Join-Path $root ('source-'+$name)
        $folder = Join-Path $wrapper ([IO.Path]::GetFileNameWithoutExtension($name))
        [void][IO.Directory]::CreateDirectory($folder)
        $kind = if ($name.Contains('BackgroundRemoval')) { 'background-removal' } else { 'desktop' }
        $manifest = @{schema='ctxdrop.package/1'; version=$version; revision=$revision; dirty=$false; runtime='win-x64'; kind=$kind}
        $manifest | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $folder 'BUILD-MANIFEST.json')
        [IO.File]::WriteAllText((Join-Path $folder 'fixture.txt'), 'Stage verification fixture. No executable.')
        $members = @(Get-ChildItem -LiteralPath $folder -File | ForEach-Object {
            @{path=$_.Name; bytes=$_.Length; sha256=Get-CtxDropReleaseHash $_.FullName}
        })
        ConvertTo-Json -InputObject $members | Set-Content -LiteralPath (Join-Path $folder 'FILE-HASHES.json')
        [IO.Compression.ZipFile]::CreateFromDirectory($wrapper,$path)
        $portable += @{path=$name; bytes=(Get-Item -LiteralPath $path).Length; sha256=Get-CtxDropReleaseHash $path}
    } else {
        [IO.File]::WriteAllText($path, "Stage verification fixture: $name (not executable).")
        $format = switch -Wildcard ($name) { '*.msi' {'windows-installer'} '*.paf.exe' {'portableapps'} '*.mcpb' {'mcpb'} }
        $windows += @{
            schema='ctxdrop.windows-artifact/2'; name=$name; revision=$revision; version=$version; runtime='win-x64'; dirty=$false
            bytes=(Get-Item -LiteralPath $path).Length; sha256=Get-CtxDropReleaseHash $path; payloadVerified=$true
            payloadVersion=$version; exeSha256=('a'*64); noticesSha256=('b'*64); format=$format
        }
    }
}
$winReceipt = Join-Path $inputs 'windows-artifacts.json'
ConvertTo-Json -InputObject $windows | Set-Content -LiteralPath $winReceipt
ConvertTo-Json -InputObject $portable | Set-Content -LiteralPath (Join-Path $inputs 'package-artifacts.json')
$entry = Join-Path $PSScriptRoot 'prepare-release.ps1'
$ready = Join-Path $root 'ready'
& $entry -Version $version -ExpectedRevision $revision -ArtifactsDirectory $inputs -Destination $ready
if (@(Get-CtxDropReleaseInventory $ready $version).Count -ne 7) { throw 'Expected all five packages and release metadata.' }

function Refuses([string]$Version, [string]$Revision, [string]$Expected, [string]$Label) {
    $out = Join-Path $root $Label
    try {
        & $entry -Version $Version -ExpectedRevision $Revision -ArtifactsDirectory $inputs -Destination $out
        throw 'Unexpected acceptance.'
    } catch {
        if ($_.Exception.Message -notlike "*$Expected*" -or (Test-Path -LiteralPath $out)) { throw }
    }
}
Refuses "$version-beta.1" $revision 'needs a stable version' 'beta-refused'
Refuses $version ('0'*40) 'Checkout HEAD differs' 'source-refused'
($windows | Where-Object format -CEQ 'windows-installer').sha256 = '0'*64
ConvertTo-Json -InputObject $windows | Set-Content -LiteralPath $winReceipt
Refuses $version $revision 'Windows producer provenance mismatch' 'producer-refused'
Write-Output 'Passed four staging entry-point checks. No package was executed or published.'

