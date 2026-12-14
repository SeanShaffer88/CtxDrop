$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../tools/MsiVersion.ps1')
foreach($version in @('0.0.0','1.0.0','255.255.65535')){
    Assert-CtxDropMsiVersion $version
}
foreach($version in @('1.0.0-beta.1','1.0.0-rc.1','1.0.0.1','01.0.0','256.0.0','0.256.0','0.0.65536','1.0.0+build')){
    $rejected=$false
    try { Assert-CtxDropMsiVersion $version } catch { $rejected=$true }
    if(!$rejected){throw "MSI accepted an invalid version: $version"}
}
Write-Output 'Passed 11 Windows Installer version checks.'