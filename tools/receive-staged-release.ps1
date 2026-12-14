param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$ExpectedRevision,
    [Parameter(Mandatory)][ValidatePattern('^[1-9][0-9]{0,18}$')][string]$StageRunId,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$ArchiveSha256,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$TestedSetupSha256,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. (Join-Path $PSScriptRoot 'NativeUtf8.ps1')
. (Join-Path $PSScriptRoot 'StagedRelease.ps1')
. (Join-Path $PSScriptRoot 'MsiVersion.ps1')
Assert-CtxDropMsiVersion $Version
$repo = 'SeanShaffer88/CtxDrop'
if ($env:GITHUB_ACTIONS -cne 'true' -or $env:GITHUB_REPOSITORY -cne $repo -or
    $env:GITHUB_REF -cne 'refs/heads/main' -or $env:GITHUB_SHA -cne $ExpectedRevision -or
    $env:GITHUB_EVENT_NAME -cne 'workflow_dispatch' -or $StageRunId -ceq $env:GITHUB_RUN_ID -or
    (git rev-parse HEAD).Trim() -cne $ExpectedRevision) {
    throw 'Promotion is allowed only from the exact main revision of the official repository.'
}
$gh = (Get-Command gh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
function Read-GitHub([string]$Route) {
    (Get-CtxDropNativeUtf8Text -Executable $gh -ArgumentList @('api',$Route) -TimeoutSeconds 60 -MaxOutputBytes 2MB -MaxErrorBytes 64KB) |
        ConvertFrom-Json
}
$main = Read-GitHub "repos/$repo/git/ref/heads/main"
if ($main.ref -cne 'refs/heads/main' -or $main.object.type -cne 'commit' -or $main.object.sha -cne $ExpectedRevision) {
    throw 'Main moved. Stage and certify a complete release set from the current main revision.'
}
$route = "repos/$repo/actions/runs/$StageRunId"
$run = Read-GitHub $route
$artifacts = Read-GitHub "$route/artifacts?per_page=100"
$artifact = Find-CtxDropTrustedReleaseStage $run $artifacts $StageRunId $ExpectedRevision $Version $ArchiveSha256
$archive = Join-Path $env:RUNNER_TEMP ("ctxdrop-stage-" + [guid]::NewGuid().ToString('N') + '.zip')
try {
    & $gh api "repos/$repo/actions/artifacts/$($artifact.id)/zip" > $archive
    if ((Get-Item -LiteralPath $archive).Length -ne $artifact.size_in_bytes) { throw 'Downloaded staged archive length differs.' }
    Expand-CtxDropVerifiedRelease $archive $Destination $Version $ExpectedRevision $StageRunId $ArchiveSha256 $TestedSetupSha256
} finally {
    if (Test-Path -LiteralPath $archive -PathType Leaf) { Remove-Item -LiteralPath $archive -Force }
}
Write-Output "Verified exact staged release $Version from run $StageRunId; no bytes were rebuilt."
