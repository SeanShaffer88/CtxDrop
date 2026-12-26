# This only reads an independently approved stage and verifies its bytes.
# It does not install, publish, promote, change main, or certify Windows Settings.
param([Parameter(Mandatory)][string]$Manifest)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$repo='SeanShaffer88/CtxDrop'
if ($env:OS -cne 'Windows_NT' -or $env:GITHUB_ACTIONS -cne 'true' -or
    $env:RUNNER_ENVIRONMENT -cne 'github-hosted' -or $env:GITHUB_REPOSITORY -cne $repo -or
    $env:GITHUB_EVENT_NAME -cne 'push' -or $env:GITHUB_REF -cnotmatch '^refs/heads/evidence/ctxdrop-stage-[a-z0-9-]+$' -or
    (git rev-parse HEAD).Trim() -cne $env:GITHUB_SHA -or !(Test-Path Env:GH_TOKEN)) {
    throw 'This proof is restricted to an official disposable hosted Windows runner and a reviewed evidence branch.'
}
$manifestPath=(Resolve-Path -LiteralPath $Manifest).Path
if ((Get-Item -LiteralPath $manifestPath).Length -gt 4KB){throw 'Manifest oversized'}
$pins=Get-Content -LiteralPath $manifestPath -Raw|ConvertFrom-Json
$version=[string]$pins.version
$rev=[string]$pins.revision
$stage=[string]$pins.stageRunId
$digest=[string]$pins.archiveSha256
$setup=[string]$pins.expectedSetupSha256
$exe=[string]$pins.expectedExeSha256
if($pins.schema -cne 'ctxdrop.hosted-stage-proof/1' -or $version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$' -or
    $rev -cnotmatch '^[0-9a-f]{40}$' -or $stage -cnotmatch '^[1-9][0-9]{0,18}$' -or
    $digest -cnotmatch '^[a-f0-9]{64}$' -or $setup -cnotmatch '^[a-f0-9]{64}$' -or $exe -cnotmatch '^[a-f0-9]{64}$' -or
    $stage -ceq $env:GITHUB_RUN_ID){throw 'Manifest is not strictly pinned'}
if ((gh api "repos/$repo/git/ref/heads/main" --jq .object.sha) -cne $rev) { throw 'Main differs from approved stage' }
$root=[IO.Path]::GetFullPath((Join-Path $env:RUNNER_TEMP 'ctxdrop-exact-stage-proof'))
if(Test-Path -LiteralPath $root){throw 'Evidence scratch already exists'}
[void][IO.Directory]::CreateDirectory($root)
# Read exact stage commit's existing verification helpers, not a modified evidence-branch copy.
git fetch --no-tags --depth=1 "https://github.com/$repo.git" $rev
if((git rev-parse FETCH_HEAD).Trim() -cne $rev){throw 'Stage revision not fetched exactly'}
foreach($name in @('StagedRelease.ps1','NativeUtf8.ps1','MsiVersion.ps1')){
    $value=(git show "${rev}:tools/$name") -join "`n"
    if(!$value){throw 'Trusted stage helper missing'}
    [IO.File]::WriteAllText((Join-Path $root $name),$value,[Text.UTF8Encoding]::new($false))
}
# Original deterministic test fixture, byte-identical to the previously
# qualified source; preserve the exact stage blob and run only in tokenless step.
$fixtureSource='tools/new-background-test-fixture.ps1'
if((git rev-parse "${rev}:$fixtureSource").Trim() -cne 'a6634a5a218f974f52edbdf47970993dfa842dfc' -or
   (git rev-parse "${rev}:src/CtxDrop/Core/FfmpegInstaller.cs").Trim() -cne '666e90699cf013d064ad4b6baf75d279067f4ce9'){
    throw 'Original fixture or FFmpeg pin differs from reviewed source'
}
$fixtureText=(git show "${rev}:$fixtureSource")-join "`n"
[IO.File]::WriteAllText((Join-Path $root 'new-background-test-fixture.ps1'),$fixtureText,[Text.UTF8Encoding]::new($false))
. (Join-Path $root 'StagedRelease.ps1')
. (Join-Path $root 'NativeUtf8.ps1')
. (Join-Path $root 'MsiVersion.ps1')
Assert-CtxDropMsiVersion $version
if(([xml]((git show "${rev}:Directory.Build.props")-join "`n")).Project.PropertyGroup.Version -cne $version){throw 'Stage source version mismatch'}
$gh=(Get-Command gh -CommandType Application|Select-Object -First 1).Source
function Read-Api([string]$route){
    (Get-CtxDropNativeUtf8Text -Executable $gh -ArgumentList @('api',$route) -TimeoutSeconds 60 -MaxOutputBytes 2MB -MaxErrorBytes 64KB)|ConvertFrom-Json
}
$route="repos/$repo/actions/runs/$stage"
$artifact=Find-CtxDropTrustedReleaseStage (Read-Api $route) (Read-Api "$route/artifacts?per_page=100") $stage $rev $version $digest
$archive=Join-Path $root 'stage.zip'
& $gh api "repos/$repo/actions/artifacts/$($artifact.id)/zip" > $archive
if((Get-Item -LiteralPath $archive).Length -ne $artifact.size_in_bytes){throw 'Stage archive length differs'}
$verified=Join-Path $root 'verified'
# The last argument is only the independently pinned expected MSI digest.
# No actual Settings check has been made and no promotion code is invoked.
Expand-CtxDropVerifiedRelease $archive $verified $version $rev $stage $digest $setup
$record=[ordered]@{source=$rev;version=$version;stageRun=$stage;artifactId=$artifact.id;
    archiveSha256=$digest;expectedSetupSha256=$setup;exeSha256=$exe;
    files=@(Get-CtxDropReleaseInventory $verified $version);nativeSettingsVerified=$false}
$record|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $root 'download-proof.json') -Encoding utf8NoBOM
Write-Output "Verified exact stage $stage revision $rev; no bytes rebuilt, native Settings unverified."
