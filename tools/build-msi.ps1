# Build and read back a standard per-user MSI. Do not install it on the build host.
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$PayloadDir,
    [Parameter(Mandatory)][string]$Wix,
    [Parameter(Mandatory)][string]$OutputDir
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'MsiVersion.ps1')
Assert-CtxDropMsiVersion $Version
if (!$IsWindows) { throw 'Build the Windows package on Windows.' }
$wixExe = (Resolve-Path -LiteralPath $Wix).Path
if ((Split-Path $wixExe -Leaf) -cne 'wix.exe') { throw 'Select the pinned wix.exe.' }
$toolVersion = (& $wixExe --version | Select-Object -Last 1)
if ($LASTEXITCODE -or $toolVersion -cne '5.0.2+aa65968c') { throw 'Use the pinned WiX 5.0.2 tool.' }
$payload = (Resolve-Path -LiteralPath $PayloadDir).Path
$out = [IO.Path]::GetFullPath($OutputDir)
if (Test-Path -LiteralPath $out) { throw 'MSI output directory must be new.' }
$files = @('CtxDrop.exe', 'THIRD-PARTY-NOTICES.txt')
foreach ($name in $files) {
    $file = Get-Item -LiteralPath (Join-Path $payload $name)
    if ($file.PSIsContainer -or $file.Length -le 0 -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Invalid MSI payload input: $name"
    }
}
$exe = Get-Item -LiteralPath (Join-Path $payload 'CtxDrop.exe')
if (($exe.VersionInfo.ProductVersion -split '\+', 2)[0] -cne $Version) {
    throw "MSI payload version differs from $Version."
}
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
[void][IO.Directory]::CreateDirectory($out)
$msi = Join-Path $out "CtxDrop-v$Version-x64-Setup.msi"
# Fixed namespace plus stable numeric version. Rebuilding the same version is not a major upgrade.
$bytes = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("CtxDrop-MSI-Product-v1:$Version"))
$productCode = [guid]::new([byte[]]($bytes[0..15])).ToString('B').ToUpperInvariant()
& $wixExe build -arch x64 (Join-Path $root 'installer/CtxDrop.wxs') `
    -d "Version=$Version" -d "ProductCode=$productCode" -d "PayloadDir=$payload" `
    -d "AppIcon=$(Join-Path $root 'src/CtxDrop/Assets/CtxDrop.ico')" -o $msi | Out-Host
if ($LASTEXITCODE) { throw 'WiX failed to build the MSI.' }

$installer = New-Object -ComObject WindowsInstaller.Installer
try {
    $db = $installer.OpenDatabase($msi, 0)
    try {
        function Read-MsiValues([string]$Query) {
            $view = $db.OpenView($Query)
            try {
                [void]$view.Execute()
                while ($row = $view.Fetch()) {
                    try { $row.StringData(1) }
                    finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($row) }
                }
            } finally { [void]$view.Close(); [void][Runtime.InteropServices.Marshal]::ReleaseComObject($view) }
        }
        $summary = $db.SummaryInformation(0)
        try {
            if ($summary.Property(7) -cnotmatch '^x64;' -or ($summary.Property(15) -band 8) -eq 0) {
                throw 'MSI does not declare x64 and a per-user package.'
            }
        } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($summary) }
        $tables = @(Read-MsiValues 'SELECT `Name` FROM `_Tables`')
        if ('CustomAction' -in $tables -or 'ServiceInstall' -in $tables) { throw 'Unexpected MSI execution table.' }
        $msiVersion = Read-MsiValues 'SELECT `Value` FROM `Property` WHERE `Property` = ''ProductVersion'''
        $msiProduct = Read-MsiValues 'SELECT `Value` FROM `Property` WHERE `Property` = ''ProductCode'''
        if ($msiVersion -cne $Version -or $msiProduct -cne $productCode) { throw 'MSI product identity mismatch.' }
        $names = @(Read-MsiValues 'SELECT `FileName` FROM `File`' | ForEach-Object { ($_ -split '\|')[-1] })
        if ($names.Count -ne $files.Count -or @($names | Where-Object { $_ -cnotin $files }).Count) {
            throw 'Unexpected MSI file inventory.'
        }
    } finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($db) }
} finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($installer) }

$readback = Join-Path $out 'readback'
& $wixExe msi decompile $msi -x $readback -o (Join-Path $out 'readback.wxs') | Out-Host
if ($LASTEXITCODE) { throw 'MSI read-back failed.' }
foreach ($pair in @(@('CtxDrop.exe', 'CtxDropExe'), @('THIRD-PARTY-NOTICES.txt', 'CtxDropNotices'))) {
    $matched = @(Get-ChildItem -LiteralPath $readback -Recurse -File | Where-Object { $_.Name -ceq $pair[0] -or $_.Name -ceq $pair[1] })
    if ($matched.Count -ne 1 -or (Get-FileHash -LiteralPath $matched[0].FullName).Hash -cne
          (Get-FileHash -LiteralPath (Join-Path $payload $pair[0])).Hash) { throw "MSI read-back differs for $($pair[0])." }
}
Write-Host "Verified x64 MSI $Version. ProductCode: $productCode"
$msi