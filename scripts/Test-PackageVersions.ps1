$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../packaging/PackageVersion.ps1')
$checks=0
foreach($case in @(
    @('0.23.0-beta','0.23.0.0'),@('0.23.0-beta.1','0.23.0.1'),
    @('0.23.0-beta.32767','0.23.0.32767'),@('0.23.0-rc','0.23.0.32768'),
    @('0.23.0-rc.1','0.23.0.32769'),@('0.23.0-rc.32766','0.23.0.65534'),
    @('0.23.0','0.23.0.65535'),@('65535.65535.65535','65535.65535.65535.65535')
)){
    $actual=Get-CtxDropPackageVersion $case[0]
    if($actual.PackageVersion -cne $case[1] -or $actual.DisplayVersion -cne $case[0] -or
        $actual.FileName -cne "CtxDropPortable_$($case[0]).paf.exe"){throw "Version identity mismatch: $($case[0])"}
    $checks++
}
foreach($invalid in @('0.23.0-beta.0','0.23.0-rc.0','0.23.0-beta.32768','0.23.0-rc.32767',
    '0.23.0-alpha.1','0.23.0+build','00.23.0','0.023.0','0.23.00','0.23.0-beta.01',
    '65536.0.0','0.65536.0','0.0.65536','0.23.0-beta.999999999999999999999','0.23','0.23.0.1',' 0.23.0',
    "0.23.0`n","0.23.0`r`n",'0.23.0 ')){
    $refused=$false
    try{Get-CtxDropPackageVersion $invalid|Out-Null}catch{$refused=$true}
    if(!$refused){throw "Invalid version accepted: $invalid"};$checks++
}
$prior=[version]'0.22.0.0'
foreach($value in @('0.23.0-beta','0.23.0-beta.1','0.23.0-beta.2','0.23.0-rc','0.23.0-rc.1','0.23.0')){
    $current=[version](Get-CtxDropPackageVersion $value).PackageVersion
    if($current -le $prior){throw "Package ordering failed: $value"};$prior=$current;$checks++
}
Write-Output "$checks package-version checks passed."

. (Join-Path $PSScriptRoot '../packaging/PortableLauncherPolicy.ps1')
$launcher = Join-Path $PSScriptRoot '../packaging/paf/App/AppInfo/Launcher/CtxDropPortable.ini'
Assert-CtxDropPortableLauncherPolicy (Get-Content -LiteralPath $launcher)
Assert-CtxDropPortableLauncherPolicy @('[Launch]', ';MinOS=10', 'SupportsUNC=warn', '[RunLocally]', 'MinOS=10')
foreach ($invalidGate in @('MinOS=10', 'mInOs = 11', 'MaxOS=Win10', 'RunAsAdmin=false', 'RunAsAdmin=force', 'SupportsUNC=true')) {
    $refused = $false
    try {
        Assert-CtxDropPortableLauncherPolicy @('[Launch]', $invalidGate)
    } catch { $refused = $true }
    if (!$refused) { throw "OS gate was accepted in launcher configuration: $invalidGate" }
}
Write-Output '8 PortableApps launcher policy checks passed.'
