param([Parameter(Mandatory)][string]$Executable,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../packaging/installer-patches/InstallerTool.ps1')
$record=Read-CtxDropInstallerTool $Executable
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Installer smoke destination must be new.'}
$payload=Join-Path $root 'payload';New-Item -ItemType Directory $payload|Out-Null
$source=Join-Path $payload 'fixture.bin';[IO.File]::WriteAllBytes($source,[byte[]](0..255))
$manifest=Join-Path $root 'fixture.toml'
@'
program_name = "CtxDrop Owned Fixture"
version = "0.23.0-beta.1"
exe_name = "fixture.bin"
publisher = "CtxDrop Tests"
license_file = "license.txt"
default_scope = "user"
default_desktop = false
default_start_menu = false
default_autostart = false
'@|Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
[IO.File]::WriteAllText((Join-Path $root 'license.txt'),'Owned inert test fixture.',[Text.UTF8Encoding]::new($false))
$setup=Join-Path $root 'owned-beta-setup.exe'
function Invoke-Checked([string[]]$Arguments){
    Invoke-CtxDropInstallerCommand -Executable $Executable -Arguments $Arguments
}
Invoke-Checked @('--help')|Set-Content -LiteralPath (Join-Path $root 'help.txt') -Encoding utf8NoBOM
Invoke-Checked @('pack','--manifest',$manifest,'--payload',$payload,'--stub',$Executable,'--out',$setup,'--version','0.23.0-beta.1','--json')|Set-Content -LiteralPath (Join-Path $root 'pack.json') -Encoding utf8NoBOM
$inspection=Invoke-Checked @('inspect',$setup,'--json')|ConvertFrom-Json
if(!$inspection.bundle -or !$inspection.crc_ok -or $inspection.version -cne '0.23.0-beta.1' -or
    $inspection.program_name -cne 'CtxDrop Owned Fixture' -or @($inspection.payload).Count -ne 1 -or
    $inspection.payload[0].path -cne 'fixture.bin' -or $inspection.payload[0].size -ne 256){throw 'Owned packed installer identity/readback failed.'}
foreach($size in @('16x16','24x24','32x32','48x48','64x64','128x128','256x256')){
    if($size -cnotin $inspection.icon.sizes){throw "Packed installer icon readback lacks $size."}
}
$resourceVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($setup).ProductVersion
if($resourceVersion -cne '0.23.0-beta.1'){throw 'Full semantic PE resource version was not preserved.'}
$audit=Get-CtxDropInstallerImports $setup
foreach($required in @(3,14,16,24)){if($required -notin $audit.resourceTypes){throw 'Packed installer lost icon, manifest or version resources.'}}
$extracted=Join-Path $root 'extracted'
Invoke-Checked @('extract',$setup,'--to',$extracted,'--json')|Set-Content -LiteralPath (Join-Path $root 'extract.json') -Encoding utf8NoBOM
$hash=(Get-FileHash -LiteralPath $source).Hash
if((Get-FileHash -LiteralPath (Join-Path $extracted 'fixture.bin')).Hash -ne $hash){throw 'Owned packed payload hash changed.'}
[ordered]@{schema='ctxdrop.installer-smoke/1';toolSha256=$record.outputSha256;setupSha256=(Get-FileHash -LiteralPath $setup).Hash.ToLowerInvariant();payloadSha256=$hash.ToLowerInvariant();version=$inspection.version;resourceVersion=$resourceVersion;importAudit=$audit;hostInstallationRun=$false}|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
Write-Output "Patched installer help/pack/inspect/extract checks passed: $root"
