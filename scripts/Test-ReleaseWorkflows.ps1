param([Parameter(Mandatory)][string]$YamlAssembly)
$ErrorActionPreference='Stop'
# Use the already pinned application dependency; this never restores a package.
[void][Reflection.Assembly]::LoadFrom([IO.Path]::GetFullPath($YamlAssembly))
function Read-Workflow([string]$Path){
    if((Get-Item -LiteralPath $Path).Length -gt 64KB){throw 'Workflow exceeds test input bound.'}
    $stream=[YamlDotNet.RepresentationModel.YamlStream]::new()
    $reader=[IO.StringReader]::new([IO.File]::ReadAllText($Path))
    try{$stream.Load($reader)}finally{$reader.Dispose()}
    if($stream.Documents.Count -ne 1){throw 'Expected one workflow document.'}
    return ,$stream.Documents[0].RootNode
}
function Field($Node,[string]$Name){
    foreach($entry in $Node.Children.GetEnumerator()){if($entry.Key.Value -ceq $Name){return ,$entry.Value}}
    throw "Required workflow field is absent: $Name"
}
$release=Read-Workflow (Join-Path $PSScriptRoot '../.github/workflows/release.yml')
$triggers=Field $release 'on'
if($triggers.Children.Count -ne 1 -or $triggers.Children.Keys.Value -cnotcontains 'workflow_dispatch'){throw 'Release must have exactly one explicit dispatch trigger; tags must not create a second producer.'}
$inputVersion=Field (Field (Field $triggers 'workflow_dispatch') 'inputs') 'version'
if((Field $inputVersion 'required').Value -cne 'true'){throw 'Release version input must remain required.'}
if((Field (Field $release 'permissions') 'contents').Value -cne 'read'){throw 'Release root permissions changed.'}
$jobs=Field $release 'jobs'
foreach($job in @('resolve_version','windows_packages','portable_packages','stage','publish')){[void](Field $jobs $job)}
$inputs=Field (Field $triggers 'workflow_dispatch') 'inputs'
if((Field (Field $inputs 'operation') 'default').Value -cne 'stage' -or
   (Field (Field $inputs 'windows_settings_verified') 'default').Value -cne 'false') {
    throw 'A dispatch must default to read-only stage with no Settings attestation.'
}
foreach($job in @('windows_packages','portable_packages','stage')){
    if((Field (Field $jobs $job) 'if').Value -cne "inputs.operation == 'stage'"){throw "$job must not run on promotion."}
}
$stage=Field $jobs 'stage'
$needs=(Field $stage 'needs').Children.Value
if(@($needs).Count -ne 3 -or @('resolve_version','windows_packages','portable_packages'|Where-Object{$_ -cnotin $needs}).Count){
    throw 'Stage must depend on version, Windows package and portable package gates.'
}
$stageSteps=(Field $stage 'steps').ToString()
if((Field (Field $stage 'permissions') 'contents').Value -cne 'read' -or
   !$stageSteps.Contains('prepare-release.ps1') -or !$stageSteps.Contains('Write-CtxDropStagedReleaseReceipt') -or
   $stageSteps.Contains('publish-release.ps1')){throw 'Stage must verify, receipt and upload, never publish.'}
$publish=Field $jobs 'publish'
if((Field $publish 'needs').Value -cne 'resolve_version' -or
   (Field $publish 'if').Value -cne "inputs.operation == 'promote' && inputs.windows_settings_verified && github.repository == 'SeanShaffer88/CtxDrop' && github.ref == 'refs/heads/main'"){
    throw 'Publishing must use an explicit main promotion and Settings attestation, with no build dependencies.'
}
$publishSteps=(Field $publish 'steps').ToString()
if((Field (Field $publish 'permissions') 'contents').Value -cne 'write' -or
   !$publishSteps.Contains('receive-staged-release.ps1') -or
   $publishSteps.IndexOf('publish-release.ps1') -le $publishSteps.IndexOf('receive-staged-release.ps1') -or
   $publishSteps.Contains('package.ps1')){
    throw 'Promotion must verify staged bytes before publication and must not rebuild.'
}
if(!$publishSteps.Contains('-ResumeOnly:($env:GITHUB_RUN_ATTEMPT -ne ''1'')')){
    throw 'A retried promotion must resume an existing release, not create a draft.'
}
$windowsSteps=(Field (Field $jobs 'windows_packages') 'steps').ToString()
if(!$windowsSteps.Contains('dotnet tool install wix --version 5.0.2') -or
   !$windowsSteps.Contains('-Wix $env:CTXDROP_WIX -RequireInstaller') -or
   !$windowsSteps.Contains('*-Setup.msi') -or
   $windowsSteps.Contains('CrimsonInstall') -or $windowsSteps.Contains('*-Setup.exe')){
    throw 'Release must build the pinned MSI, not the retired EXE installer.'
}
$ci=Read-Workflow (Join-Path $PSScriptRoot '../.github/workflows/ci.yml')
$ciJobs=Field $ci 'jobs'
[void](Field $ciJobs 'build-test')
$installerSteps=(Field (Field $ciJobs 'installer-tool') 'steps').ToString()
if(!$installerSteps.Contains('provision-installer-toolchain.ps1') -or !$installerSteps.Contains('build-installer-tool.ps1') -or !$installerSteps.Contains('Test-InstallerTool.ps1')){throw 'CI does not prove the shared verified installer pipeline.'}
$permissions=Field $ci 'permissions'
if((Field $permissions 'contents').Value -cne 'read' -or (Field $permissions 'checks').Value -cne 'write' -or (Field $permissions 'pull-requests').Value -cne 'write'){throw 'CI permissions changed.'}
Write-Output 'Parsed workflow trigger, required input, job dependency, installer pipeline and permission checks passed.'

$portable = Read-Workflow (Join-Path $PSScriptRoot '../.github/workflows/portable.yml')
$canary = Read-Workflow (Join-Path $PSScriptRoot '../.github/workflows/artifact-transport.yml')
$uploadRef = 'actions/upload-artifact@b7c566a772e6b6bfb58ed0dc250532a479d7789f'
$downloadRef = 'actions/download-artifact@37930b1c2abaa49bbe596cd826c3c89aef350131'
function Check-ArtifactPins($Workflow, [int]$Uploads, [int]$Downloads) {
    $refs = @(foreach ($jobEntry in (Field $Workflow 'jobs').Children.GetEnumerator()) {
        foreach ($fieldEntry in $jobEntry.Value.Children.GetEnumerator()) {
            if ($fieldEntry.Key.Value -cne 'steps') { continue }
            foreach ($step in $fieldEntry.Value.Children) {
                foreach ($pair in $step.Children.GetEnumerator()) {
                    if ($pair.Key.Value -ceq 'uses' -and $pair.Value.Value -match '^actions/(?:upload|download)-artifact@') {
                        $pair.Value.Value
                    }
                }
            }
        }
    })
    if (@($refs | Where-Object { $_ -ceq $uploadRef }).Count -ne $Uploads -or
        @($refs | Where-Object { $_ -ceq $downloadRef }).Count -ne $Downloads -or
        $refs.Count -ne ($Uploads + $Downloads)) { throw 'Unexpected release artifact transport pin.' }
}
Check-ArtifactPins $release 2 1
Check-ArtifactPins $portable 1 0
Check-ArtifactPins $canary 2 1
$canaryPermissions = Field $canary 'permissions'
if ($canaryPermissions.Children.Count -ne 2 -or
    (Field $canaryPermissions 'contents').Value -cne 'read' -or
    (Field $canaryPermissions 'actions').Value -cne 'read' -or
    ($canary.ToString() -match 'publish-release|contents: write')) {
    throw 'The synthetic canary must remain read-only and cannot publish a release.'
}
Write-Output 'Node 24 transport pins and canary permissions passed.'
