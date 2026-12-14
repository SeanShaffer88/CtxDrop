param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'StagedRelease.ps1')

$root = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $root) { throw 'Test directory must be new.' }
$ready = Join-Path $root 'ready'
[void][IO.Directory]::CreateDirectory($ready)
$version = '1.2.3'
$revision = 'a' * 40
$runId = '456789'
$repo = 'SeanShaffer88/CtxDrop'
$packages = @(Get-CtxDropStagedPackageNames $version)
foreach ($name in $packages) { [IO.File]::WriteAllText((Join-Path $ready $name), "fixture $name") }
$notes = 'Release note with Unicode: café.'
[IO.File]::WriteAllText((Join-Path $ready 'release-notes.md'), $notes)
$checksums = @(foreach ($name in $packages) { (Get-CtxDropReleaseHash (Join-Path $ready $name)) + '  ' + $name })
[IO.File]::WriteAllLines((Join-Path $ready 'SHA256SUMS'), $checksums)
$setup = Write-CtxDropStagedReleaseReceipt $ready $version $revision $runId

function New-Archive([string]$Name) {
    $file = Join-Path $root $Name
    [IO.Compression.ZipFile]::CreateFromDirectory($ready,$file)
    $file
}
$archive = New-Archive 'approved.zip'
$digest = Get-CtxDropReleaseHash $archive
$received = Join-Path $root 'received'
Expand-CtxDropVerifiedRelease $archive $received $version $revision $runId $digest $setup
if ((Get-ChildItem -LiteralPath $received).Count -ne 7 -or (Get-Content -Raw -LiteralPath (Join-Path $received 'release-notes.md')) -cne $notes) {
    throw 'The exact staged output was not recovered.'
}

$run = @{ id = 456789; workflow_id = 441687372; path = '.github/workflows/release.yml'; event = 'workflow_dispatch'
    head_branch = 'main'; head_sha = $revision; repository = @{ full_name = $repo; id = 9 }
    head_repository = @{ full_name = $repo; id = 9 }; status = 'completed'; conclusion = 'success'; run_attempt = 1 }
$artifact = @{ id = 42; name = "verified-release-$version"; expired = $false; size_in_bytes = 1024; digest = "sha256:$digest"
    workflow_run = @{ id = 456789; head_sha = $revision; head_branch = 'main'; repository_id = 9; head_repository_id = 9 } }
$list = @{ total_count = 1; artifacts = @([pscustomobject]$artifact) }
if ((Find-CtxDropTrustedReleaseStage $run $list $runId $revision $version $digest).id -ne 42) { throw 'Correct stage metadata refused.' }

$script:passed = 2
function Must-Refuse([string]$Expected,[scriptblock]$Action) {
    $refused = $false
    try { & $Action } catch {
        if ($_.Exception.Message -notlike "*$Expected*") { throw }
        $refused = $true
    }
    if (!$refused) { throw "Bad input did not fail with $Expected" }
    $script:passed++
}
foreach ($change in @(
    @{ key = 'workflow_id'; value = 22 }, @{ key = 'path'; value = '.github/workflows/ci.yml' },
    @{ key = 'event'; value = 'pull_request' }, @{ key = 'head_branch'; value = 'topic' }, @{ key = 'head_sha'; value = ('b' * 40) },
    @{ key = 'head_repository'; value = @{ full_name = 'owner/fork' } }, @{ key = 'repository'; value = @{ full_name = 'owner/other' } },
    @{ key = 'status'; value = 'in_progress' }, @{ key = 'conclusion'; value = 'failure' }, @{ key = 'run_attempt'; value = 2 }
)) {
    $wrong = $run.Clone(); $wrong[$change.key] = $change.value
    Must-Refuse 'completed, successful' { Find-CtxDropTrustedReleaseStage $wrong $list $runId $revision $version $digest }
}
Must-Refuse 'exactly one' { Find-CtxDropTrustedReleaseStage $run @{total_count=2;artifacts=@($list.artifacts[0],$list.artifacts[0])} $runId $revision $version $digest }
Must-Refuse 'Ambiguous' { Find-CtxDropTrustedReleaseStage $run @{total_count=101;artifacts=$list.artifacts} $runId $revision $version $digest }
Must-Refuse 'metadata or manually entered digest' { Find-CtxDropTrustedReleaseStage $run $list $runId $revision $version ('0' * 64) }
$expired = $artifact.Clone(); $expired.expired = $true
Must-Refuse 'metadata or manually entered digest' { Find-CtxDropTrustedReleaseStage $run @{total_count=1;artifacts=@([pscustomobject]$expired)} $runId $revision $version $digest }
Must-Refuse 'approved digest' { Expand-CtxDropVerifiedRelease $archive (Join-Path $root 'wrong-zip-hash') $version $revision $runId ('0' * 64) $setup }
Must-Refuse 'exact Setup approved' { Expand-CtxDropVerifiedRelease $archive (Join-Path $root 'wrong-setup-hash') $version $revision $runId $digest ('0' * 64) }
Must-Refuse 'approved source/run/version' { Expand-CtxDropVerifiedRelease $archive (Join-Path $root 'wrong-stage-id') $version $revision '456788' $digest $setup }

$receiptPath = Join-Path $ready 'stage-receipt.json'
$receiptText = [IO.File]::ReadAllText($receiptPath)
[IO.File]::WriteAllText($receiptPath, $receiptText.Replace('ctxdrop.staged-release/2','ctxdrop.staged-release/1'))
$old = New-Archive 'old-receipt.zip'
Must-Refuse 'Stage receipt does not match' {
    Expand-CtxDropVerifiedRelease $old (Join-Path $root 'old-receipt') $version $revision $runId (Get-CtxDropReleaseHash $old) $setup
}
[IO.File]::WriteAllText($receiptPath, $receiptText)

# An earlier EXE proof and a renamed archive cannot qualify the new MSI.
$legacySetup = Join-Path $root "CtxDrop-v$version-x64-Setup.exe"
[IO.File]::WriteAllText($legacySetup, 'Synthetic legacy EXE asset, not executable.')
$legacyHash = Get-CtxDropReleaseHash $legacySetup
Must-Refuse 'exact Setup approved' {
    Expand-CtxDropVerifiedRelease $archive (Join-Path $root 'legacy-hash') $version $revision $runId $digest $legacyHash
}
$legacyZip = New-Archive 'legacy-setup-entry.zip'
$zip = [IO.Compression.ZipFile]::Open($legacyZip,[IO.Compression.ZipArchiveMode]::Update)
try {
    $zip.GetEntry("CtxDrop-v$version-x64-Setup.msi").Delete()
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$legacySetup,(Split-Path $legacySetup -Leaf))
} finally { $zip.Dispose() }
Must-Refuse 'unexpected, duplicate or oversized' {
    Expand-CtxDropVerifiedRelease $legacyZip (Join-Path $root 'legacy-entry') $version $revision $runId (Get-CtxDropReleaseHash $legacyZip) $setup
}

$notePath = Join-Path $ready 'release-notes.md'
[IO.File]::WriteAllText($notePath, $notes.Replace('Release','Changed'))
$badNotes = New-Archive 'changed-notes.zip'
Must-Refuse 'differs from the approved receipt' { Expand-CtxDropVerifiedRelease $badNotes (Join-Path $root 'wrong-notes') $version $revision $runId (Get-CtxDropReleaseHash $badNotes) $setup }
[IO.File]::WriteAllText($notePath,$notes)

$checksumsPath = Join-Path $ready 'SHA256SUMS'
[IO.File]::WriteAllLines($checksumsPath, $checksums[0..3] + (("0" * 64) + $checksums[4].Substring(64)))
$badChecksums = New-Archive 'changed-checksums.zip'
Must-Refuse 'SHA256SUMS differs' { Expand-CtxDropVerifiedRelease $badChecksums (Join-Path $root 'wrong-sums') $version $revision $runId (Get-CtxDropReleaseHash $badChecksums) $setup }
[IO.File]::WriteAllLines($checksumsPath,$checksums)
$pathZip = New-Archive 'unsafe-entry.zip'
$zip = [IO.Compression.ZipFile]::Open($pathZip,[IO.Compression.ZipArchiveMode]::Update)
try {
    $zip.GetEntry('release-notes.md').Delete()
    $bad = $zip.CreateEntry('../release-notes.md').Open()
    try { $bad.WriteByte(32) } finally { $bad.Dispose() }
} finally { $zip.Dispose() }
Must-Refuse 'unexpected, duplicate or oversized' { Expand-CtxDropVerifiedRelease $pathZip (Join-Path $root 'wrong-entry') $version $revision $runId (Get-CtxDropReleaseHash $pathZip) $setup }
if (Test-Path -LiteralPath (Join-Path $root 'release-notes.md')) { throw 'Unexpected extracted archive path.' }

Write-Output "Passed $script:passed staged-release checks. No GitHub state was changed."
