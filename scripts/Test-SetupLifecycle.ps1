param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# This test uses real installed-state paths. Never run it on a developer PC.
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    $env:GITHUB_REPOSITORY -ne 'SeanShaffer88/CtxDrop') {
    throw 'Run the installer lifecycle only on an isolated GitHub-hosted CtxDrop runner.'
}
. (Join-Path $PSScriptRoot '../packaging/installer-patches/InstallerTool.ps1')
$tool = (Resolve-Path -LiteralPath $Executable).Path
$receipt = Read-CtxDropInstallerTool $tool
$root = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $root) { throw 'Lifecycle fixture directory must be new.' }
New-Item -ItemType Directory -Path $root | Out-Null
$manifest = (Resolve-Path (Join-Path $PSScriptRoot '../installer/installer.toml')).Path
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CtxDrop'
$machineReg = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CtxDrop'
$default = Join-Path $env:LOCALAPPDATA 'Programs\CtxDrop'
$localData = Join-Path $env:LOCALAPPDATA 'CtxDrop'
$configDir = Join-Path $env:APPDATA 'CtxDrop'
$config = Join-Path $configDir 'config.json'
foreach ($path in @($reg, $machineReg, $default, $configDir, $localData)) {
    if (Test-Path -LiteralPath $path) { throw 'The disposable runner already has CtxDrop state.' }
}

function Get-Sha([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Read-ReleaseSetup([string]$Tag, [string]$Sha) {
    $name = "CtxDrop-$Tag-x64-Setup.exe"
    $file = Join-Path $root $name
    Invoke-WebRequest -Uri "https://github.com/SeanShaffer88/CtxDrop/releases/download/$Tag/$name" -OutFile $file -TimeoutSec 180
    if ((Get-Sha $file) -cne $Sha) { throw "Published Setup hash differs: $Tag." }
    $file
}

function Invoke-Setup([string]$Path, [string[]]$Arguments, [switch]$Reject) {
    $start = [Diagnostics.ProcessStartInfo]::new($Path)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($arg in $Arguments) { $start.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $out = $process.StandardOutput.ReadToEndAsync()
        $err = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(180000)) {
            $process.Kill($true)
            $process.WaitForExit()
            throw "Setup timed out: $Path"
        }
        $stdout = $out.GetAwaiter().GetResult()
        $stderr = $err.GetAwaiter().GetResult()
        if ($Reject) {
            if (!$process.ExitCode -or "$stdout $stderr" -notmatch '(?i)downgrade|newer version') {
                throw "Expected a downgrade refusal: $stdout $stderr"
            }
        } elseif ($process.ExitCode) {
            throw "Setup failed ($($process.ExitCode)): $stdout $stderr"
        }
    } finally { $process.Dispose() }
}

function Assert-Hash([string]$Path, [string]$Sha) {
    if ((Get-Sha $Path) -cne $Sha) { throw "File contents changed: $Path." }
}

function Assert-Install([string]$Dir, [string]$Version) {
    $entry = Get-ItemProperty -LiteralPath $reg
    if ($entry.DisplayVersion -cne $Version -or $entry.InstallLocation -ine $Dir -or
        (Test-Path -LiteralPath $machineReg)) {
        throw "Installed Apps did not record the intended per-user version and folder: $Version."
    }
    if (!(Test-Path -LiteralPath (Join-Path $Dir 'CtxDrop.exe') -PathType Leaf)) {
        throw 'The installed program is missing.'
    }
    $entry
}

$stable = Read-ReleaseSetup 'v0.22.0' 'c5e7dae073e912b10f7ad0ee091e4a76071cce080197f82c0358cc3b0818b8af'
$beta = Read-ReleaseSetup 'v0.23.0-beta.1' 'a9a5e02b48f5dddb78f50c77852b0e14f2a8b362c5b4ac421366ce118ab817a1'
$payload = Join-Path $root 'beta payload'
Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('extract', $beta, '--to', $payload, '--json') | Out-Null
$expectedExe = Get-Sha (Join-Path $payload 'CtxDrop.exe')
$candidates = @{}
foreach ($version in @('0.23.0-beta.2', '0.23.0')) {
    $candidate = Join-Path $root "fixture-$version-x64-Setup.exe"
    Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @(
        'pack', '--manifest', $manifest, '--payload', $payload, '--stub', $tool, '--out', $candidate, '--version', $version, '--json'
    ) | Out-Null
    $inspection = Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('inspect', $candidate, '--json') | ConvertFrom-Json
    if (!$inspection.bundle -or !$inspection.crc_ok -or $inspection.program_name -cne 'CtxDrop' -or $inspection.version -cne $version) {
        throw 'Test candidate is not the intended CtxDrop package.'
    }
    $candidates[$version] = $candidate
}

$results = @()
foreach ($case in @(
    @{ original = $stable; before = '0.22.0'; versions = @('0.23.0-beta.2'); path = $default; custom = $false },
    @{ original = $beta; before = '0.23.0-beta.1'; versions = @('0.23.0-beta.2', '0.23.0'); path = (Join-Path $root 'custom app folder'); custom = $true }
)) {
    $dir = $case.path
    $installArgs = @('--install', '--silent', '--scope', 'user', '--no-desktop', '--no-start-menu', '--no-associate', '--optional', 'none', '--lang', 'de')
    if ($case.custom) { $installArgs += @('--dir', $dir) }
    # Install old Setup only. Never invoke its old uninstaller.
    Invoke-Setup $case.original $installArgs
    Assert-Install $dir $case.before | Out-Null
    $exe = Join-Path $dir 'CtxDrop.exe'
    $uninstall = Join-Path $dir 'Uninstall.exe'
    $oldUninstaller = Get-Sha $uninstall

    $markerDir = Join-Path $dir 'personal files'
    New-Item -ItemType Directory -Path $markerDir, $configDir, $localData -Force | Out-Null
    $markers = [ordered]@{}
    foreach ($file in @((Join-Path $dir 'personal-root.txt'), (Join-Path $markerDir 'personal-nested.txt'), (Join-Path $configDir 'personal-settings-marker.txt'), (Join-Path $localData 'personal-local-marker.txt'))) {
        [IO.File]::WriteAllText($file, [guid]::NewGuid().ToString())
        $markers[$file] = Get-Sha $file
    }
    [IO.File]::WriteAllText($config, '{"language":"de","jpegQuality":71,"subfolderName":"Lifecycle fixture"}')
    $updated = $null
    foreach ($version in $case.versions) {
        Invoke-Setup $candidates[$version] $installArgs
        $updated = Assert-Install $dir $version
        Assert-Hash $exe $expectedExe
        if ((Get-Sha $uninstall) -ceq $oldUninstaller) { throw 'The vulnerable uninstaller was not replaced.' }
        foreach ($file in $markers.Keys) { Assert-Hash $file $markers[$file] }
        $prefs = Get-Content -Raw -LiteralPath $config | ConvertFrom-Json
        if ($prefs.language -cne 'de' -or $prefs.jpegQuality -ne 71 -or $prefs.subfolderName -cne 'Lifecycle fixture') {
            throw 'The updated app settings did not preserve the selected preferences.'
        }
    }
    if ($case.versions[-1] -eq '0.23.0') {
        $beforeReject = Get-Sha $uninstall
        Invoke-Setup $candidates['0.23.0-beta.2'] $installArgs -Reject
        $updated = Assert-Install $dir '0.23.0'
        Assert-Hash $uninstall $beforeReject
        Assert-Hash $exe $expectedExe
        foreach ($file in $markers.Keys) { Assert-Hash $file $markers[$file] }
    }

    # Registered silent path is what package managers invoke. No Settings UI claim.
    $expectedCommand = '"' + $uninstall + '" --uninstall --silent'
    if ($updated.QuietUninstallString -ine $expectedCommand) {
        throw 'The installed registry command does not target the checked uninstaller.'
    }
    $newUninstaller = Get-Sha $uninstall
    if ($newUninstaller -ceq $oldUninstaller) { throw 'Refused to run the old uninstaller.' }
    $prefsHash = Get-Sha $config
    Invoke-Setup $uninstall @('--uninstall', '--silent', '--keep-data')
    foreach ($file in $markers.Keys) { Assert-Hash $file $markers[$file] }
    Assert-Hash $config $prefsHash
    if ((Test-Path -LiteralPath $reg) -or (Test-Path -LiteralPath $exe) -or
        (Test-Path -LiteralPath (Join-Path $dir 'install.json'))) {
        throw 'Uninstall did not remove the owned registration, app or receipt.'
    }
    $results += [ordered]@{
        predecessorVersion = $case.before; predecessorSetupSha256 = Get-Sha $case.original
        candidates = @($case.versions | ForEach-Object { [ordered]@{version=$_; sha256=(Get-Sha $candidates[$_])} })
        scope = 'user'; customFolder = $case.custom; registeredSilentUninstall = $true
        uninstallerSha256 = $newUninstaller; preservedMarkerCount = $markers.Count
        appSettingsKept = $true
    }
}
[ordered]@{
    schema = 'ctxdrop.setup-lifecycle/1'; source = $env:GITHUB_SHA; toolSha256 = $receipt.outputSha256
    fixturePayloadAppSha256 = $expectedExe; cases = $results; settingsUiTested = $false
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
'Packaged CtxDrop upgrades and registered per-user uninstall retained unrelated files and settings.'
