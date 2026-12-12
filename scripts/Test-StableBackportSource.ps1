param(
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$ExpectedRevision
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$base = '28d360f265c52f018b7ae2f5053539ec26dea2d3'
$tag = (& git -C $repo rev-parse 'v0.22.0^{}').Trim()
if ($LASTEXITCODE -or $tag -cne $base) { throw 'The baseline tag does not resolve to the exact v0.22.0 source.' }
$revision = (& git -C $repo rev-parse HEAD).Trim()
if ($LASTEXITCODE -or $revision -cne $ExpectedRevision) { throw 'The stable checkout differs from the expected SHA.' }
& git -C $repo merge-base --is-ancestor $base $revision
if ($LASTEXITCODE) { throw 'The stable revision must descend from v0.22.0.' }

# Exclude all application, test, installer manifest, and PortableApps input changes.
$allowed = @(
    '.gitattributes', '.github/workflows/release.yml', 'CHANGELOG.md', 'Directory.Build.props',
    'THIRD-PARTY-NOTICES.txt', 'docs/STABLE-SAFETY-0221.md',
    'scripts/Test-InstallerTool.ps1', 'scripts/Test-InstallerToolGuards.ps1', 'scripts/Test-InstallerToolchain.ps1',
    'scripts/Test-SetupLifecycle.ps1', 'scripts/Test-StableBackportSource.ps1', 'scripts/Test-ToolchainArchive.ps1',
    'tools/NativeUtf8.ps1', 'tools/ReleaseSource.ps1', 'tools/StagedRelease.ps1', 'tools/build-installer-tool.ps1',
    'tools/package.ps1', 'tools/prepare-release.ps1', 'tools/provision-installer-toolchain.ps1',
    'tools/publish-release.ps1', 'tools/test-native-utf8.ps1', 'tools/test-release-publication.ps1',
    'tools/test-release-source.ps1', 'tools/test-release-staging.ps1'
)
$changed = @(& git -C $repo -c core.quotePath=false diff --name-only --no-renames $base $revision)
if ($LASTEXITCODE) { throw 'Cannot compare the stable source against its baseline.' }
foreach ($path in $changed) {
    if ($path -cnotin $allowed -and !$path.StartsWith('packaging/installer-patches/', [StringComparison]::Ordinal)) {
        throw "This installer-only backport cannot change $path."
    }
}
. (Join-Path $PSScriptRoot '../tools/ReleaseSource.ps1')
$before = Get-CtxDropReleaseSourceText -Repository $repo -Revision $base -Path 'Directory.Build.props'
$after = Get-CtxDropReleaseSourceText -Repository $repo -Revision $revision -Path 'Directory.Build.props'
$expected = $before.Replace('<Version>0.22.0</Version>','<Version>0.22.1</Version>').Replace(
    '<!-- Shared metadata for every project. The release workflow overrides Version from the git tag. -->',
    '<!-- Shared metadata for every project. Stable staging requires this exact version. -->')
if ($after -cne $expected) { throw 'Only the stable version and staging comment may change in build metadata.' }
$workflow = Get-CtxDropReleaseSourceText -Repository $repo -Revision $revision -Path '.github/workflows/release.yml'
if ($workflow -match '(?im)^\s*(push|pull_request|workflow_call)\s*:|contents:\s*write|publish-release\.ps1|\bgh\s+release\b' -or
    $workflow -cnotmatch 'refs/heads/release/0\.22\.1' -or $workflow -cnotmatch '(?m)^\s*workflow_dispatch:') {
    throw 'Stable qualification must be read-only and use only the exact maintenance branch.'
}
"Stable application and packaging templates match $base; only the 0.22.1 packaging backport changed."
