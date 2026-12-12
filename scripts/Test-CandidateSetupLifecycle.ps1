param(
    [Parameter(Mandatory)][string]$StageDirectory,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{40}$')][string]$ExpectedRevision
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# This test uses real installed-state paths. Never run it on a developer PC.
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    $env:GITHUB_REPOSITORY -ne 'SeanShaffer88/CtxDrop' -or
    $env:GITHUB_REF -ne 'refs/heads/audit/beta2-setup-qualification') {
    throw 'Run the installer lifecycle only on an isolated GitHub-hosted CtxDrop runner.'
}
. (Join-Path $PSScriptRoot '../packaging/installer-patches/InstallerTool.ps1')
$stage = (Resolve-Path -LiteralPath $StageDirectory).Path
$tool = (Resolve-Path -LiteralPath (Join-Path $stage 'tool/crimsoninstall.exe')).Path
$receipt = Read-CtxDropInstallerTool $tool
if ($receipt.outputSha256 -cne 'be5e4bf7c9901c5788c4ca1a2589ae916740f86b5419c909b496f3e51814b1a7') {
    throw 'The artifact contains the wrong previously verified tool.'
}
$root = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $root) { throw 'Lifecycle fixture directory must be new.' }
New-Item -ItemType Directory -Path $root | Out-Null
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

# Native proof checks and acts only on windows belonging to the exact candidate.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class CtxDropAuditDialog {
    delegate bool Visitor(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor visitor, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Visitor visitor, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(
        IntPtr window, uint msg, IntPtr wp, StringBuilder text, uint flags, uint wait, out IntPtr result);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint msg, IntPtr wp, IntPtr lp);

    static bool OwnedVisible(IntPtr window, uint pid) {
        uint owner;
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out owner) != 0 && pid == owner && IsWindowVisible(window);
    }

    static string Class(IntPtr window) {
        var text = new StringBuilder(64);
        GetClassName(window, text, text.Capacity);
        return text.ToString();
    }

    static string Text(IntPtr window) {
        var text = new StringBuilder(2048);
        IntPtr result;
        return SendMessageTimeout(window, 0x000d, new IntPtr(text.Capacity), text, 2, 1000, out result) == IntPtr.Zero ? "" : text.ToString();
    }

    public static string VerifyAndDecline(uint pid, string roaming, string local) {
        string prompt = null;
        IntPtr chosen = IntPtr.Zero;
        EnumWindows((window, data) => {
            if (!OwnedVisible(window, pid) || Class(window) != "#32770" ||
                Text(window) != "Uninstall CtxDrop") return true;
            EnumChildWindows(window, (child, childData) => {
                if (OwnedVisible(child, pid) && Class(child) == "Static") {
                    var text = Text(child);
                    if (text.StartsWith("Also delete CtxDrop's settings and downloaded files", StringComparison.Ordinal)) {
                        prompt = text;
                        chosen = window;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);
            return chosen == IntPtr.Zero;
        }, IntPtr.Zero);
        if (chosen == IntPtr.Zero) return null;
        if (prompt.IndexOf(roaming, StringComparison.OrdinalIgnoreCase) < 0 ||
            prompt.IndexOf(local, StringComparison.OrdinalIgnoreCase) < 0)
            throw new InvalidOperationException("Keep-data prompt must name both data folders.");
        var button = GetDlgItem(chosen, 7); // IDNO
        if (!OwnedVisible(chosen, pid) || !OwnedVisible(button, pid) || !IsWindowEnabled(button) ||
            Class(button) != "Button" || Text(button).Replace("&","") != "No")
            throw new InvalidOperationException("Expected native No button not found.");
        if (!PostMessage(chosen, 0x0111, new IntPtr(7), button)) // WM_COMMAND / BN_CLICKED
            throw new InvalidOperationException("The verified No button did not accept the command.");
        return prompt;
    }
}
'@

$script:dataPrompt = $null
function Invoke-Setup([string]$Path, [string[]]$Arguments, [switch]$Reject, [switch]$KeepDataPrompt) {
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
        if ($KeepDataPrompt) {
            $expires = [DateTime]::UtcNow.AddSeconds(40)
            while (!$process.HasExited -and [DateTime]::UtcNow -lt $expires) {
                $script:dataPrompt = [CtxDropAuditDialog]::VerifyAndDecline($process.Id, $configDir, $localData)
                if ($script:dataPrompt) { break }
                Start-Sleep -Milliseconds 250
            }
            if (!$script:dataPrompt) { throw 'The exact registered uninstaller did not show its expected data-removal prompt.' }
        }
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
    } finally {
        if (!$process.HasExited) {
            $process.Kill($true)
            [void]$process.WaitForExit(5000)
        }
        $process.Dispose()
    }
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
$version = '0.23.0-beta.2'
$name = "CtxDrop-v$version-x64-Setup.exe"
$candidate = Get-Item -LiteralPath (Join-Path $stage $name)
$records = @(Get-Content -LiteralPath (Join-Path $stage 'legacy-artifacts.json') -Raw |
    ConvertFrom-Json | Where-Object { $_.name -ceq $name })
if ($records.Count -ne 1) { throw 'Expected one candidate Setup producer record.' }
$record = $records[0]
if ($record.schema -cne 'ctxdrop.legacy-artifact/1' -or $record.revision -cne $ExpectedRevision -or
    $record.dirty -ne $false -or $record.version -cne $version -or $record.runtime -cne 'win-x64' -or
    $record.payloadVerified -ne $true -or ($record.payloadVersion -split '\+',2)[0] -cne $version -or
    $record.bytes -ne $candidate.Length -or $record.sha256 -cne (Get-Sha $candidate.FullName) -or
    $record.installerTool.outputSha256 -cne $receipt.outputSha256) {
    throw 'The downloaded candidate does not match its clean source and producer record.'
}
Test-CtxDropInstallerToolRecord $record.installerTool
$inspection = Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('inspect',$candidate.FullName,'--json') | ConvertFrom-Json
if (!$inspection.bundle -or !$inspection.crc_ok -or $inspection.version -cne $version -or $inspection.program_name -cne 'CtxDrop') {
    throw 'Candidate bundle identity/CRC does not match.'
}
$recheck = Join-Path $root 'read-back payload'
Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('extract',$candidate.FullName,'--to',$recheck,'--json') | Out-Null
$expectedExe = Get-Sha (Join-Path $recheck 'CtxDrop.exe')
$previousFixtureAppSha = 'e5dbfe502812255d3b99a17d23b6e5675a07e719307a233db1d96000701900b3'
if ($expectedExe -cne $record.exeSha256 -or $expectedExe -ceq $previousFixtureAppSha -or
    (Get-Sha (Join-Path $recheck 'THIRD-PARTY-NOTICES.txt')) -cne $record.noticesSha256 -or
    ((Get-Item -LiteralPath (Join-Path $recheck 'CtxDrop.exe')).VersionInfo.ProductVersion -split '\+',2)[0] -cne $version) {
    throw 'Candidate must contain the verified beta.2 binary and notices, not a beta.1 rebuild fixture.'
}
# OriginalFilename is stamped in the PE, so a differently named prior fixture
# cannot have the same uninstaller hash. Compare the exact production stub,
# including resources, with the one inherited by the installed uninstaller.
$candidateStub = Join-Path $root 'candidate-stamped-stub.exe'
Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @(
    'strip', $candidate.FullName, '--out', $candidateStub, '--json'
) | Out-Null
$candidateStubSha = Get-Sha $candidateStub
$verifiedUninstallerSha = $null

$results = @()
foreach ($case in @(
    @{ original = $stable; before = '0.22.0'; path = $default; custom = $false },
    @{ original = $beta; before = '0.23.0-beta.1'; path = (Join-Path $root 'custom app folder'); custom = $true }
)) {
    $dir = $case.path
    $installArgs = @('--install', '--silent', '--scope', 'user', '--no-desktop', '--no-start-menu', '--no-associate', '--optional', 'none', '--lang', 'en')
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
    [IO.File]::WriteAllText($config, '{"language":"en","jpegQuality":71,"subfolderName":"Lifecycle fixture"}')
    Write-Host "Checking $($case.before) to the staged $version candidate"
    Assert-Hash $candidate.FullName $record.sha256
    Invoke-Setup $candidate.FullName $installArgs
    $updated = Assert-Install $dir $version
    Assert-Hash $exe $expectedExe
    foreach ($file in $markers.Keys) { Assert-Hash $file $markers[$file] }
    $prefs = Get-Content -Raw -LiteralPath $config | ConvertFrom-Json
    if ($prefs.language -cne 'en' -or $prefs.jpegQuality -ne 71 -or $prefs.subfolderName -cne 'Lifecycle fixture') {
        throw 'The updated app did not preserve the selected preferences.'
    }

    # Check and run the actual registered arguments. Do not add --keep-data.
    $prefix = '"' + $uninstall + '" '
    if ($updated.UninstallString -cne ($prefix + '--uninstall') -or
        $updated.QuietUninstallString -cne ($prefix + '--uninstall --silent')) {
        throw 'A registered command does not target the verified uninstaller.'
    }
    $newUninstaller = Get-Sha $uninstall
    if ($newUninstaller -ceq $oldUninstaller) {
        throw 'Refused to run the old uninstaller.'
    }
    $uninstallInfo = Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('inspect', $uninstall, '--json') | ConvertFrom-Json
    if (!$uninstallInfo.bundle -or !$uninstallInfo.crc_ok -or $uninstallInfo.program_name -cne 'CtxDrop' -or
        $uninstallInfo.version -cne $version -or $uninstallInfo.sha256 -cne $newUninstaller -or
        @($uninstallInfo.payload).Count -ne 0) {
        throw 'The registered uninstaller is not a verified beta.2 config-only bundle.'
    }
    $uninstallStub = Join-Path $root ("installed-stub-" + $case.before + ".exe")
    Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @(
        'strip', $uninstall, '--out', $uninstallStub, '--json'
    ) | Out-Null
    Assert-Hash $uninstallStub $candidateStubSha
    if ($verifiedUninstallerSha -and $verifiedUninstallerSha -cne $newUninstaller) {
        throw 'The exact same candidate generated different uninstallers.'
    }
    $verifiedUninstallerSha = $newUninstaller
    $prefsHash = Get-Sha $config
    $script:dataPrompt = $null
    $registered = if ($case.custom) { $updated.UninstallString } else { $updated.QuietUninstallString }
    $arguments = $registered.Substring($prefix.Length).Split(' ')
    Invoke-Setup $uninstall $arguments -KeepDataPrompt:$case.custom
    foreach ($file in $markers.Keys) { Assert-Hash $file $markers[$file] }
    Assert-Hash $config $prefsHash
    if ((Test-Path -LiteralPath $reg) -or (Test-Path -LiteralPath $exe) -or
        (Test-Path -LiteralPath (Join-Path $dir 'install.json'))) {
        throw 'Uninstall did not remove the owned registration, app or receipt.'
    }
    $results += [ordered]@{
        predecessorVersion = $case.before; predecessorSetupSha256 = Get-Sha $case.original
        scope = 'user'; customFolder = $case.custom; registeredArguments = $arguments
        verifiedKeepDataPrompt = [bool]$script:dataPrompt
        selectedButton = if ($script:dataPrompt) { 'No' } else { $null }
        uninstallerSha256 = $newUninstaller; preservedMarkerCount = $markers.Count
        appSettingsKept = $true
    }
}
[ordered]@{
    schema = 'ctxdrop.staged-setup-proof/1'; harnessSource = $env:GITHUB_SHA; toolSha256 = $receipt.outputSha256
    packagingSource = $record.revision; packageVersion = $version; packageSha256 = $record.sha256
    packageBytes = $record.bytes; packageName = $name
    originalStagingRunId = '49007837114'; originalSetupArtifactId = '16631506050'
    originalSetupArtifactSha256 = '47720b1cba67f0b805c4fbb94883eb091d137e25138708cea36fe4a8b9cf485b'
    verificationRunId = $env:GITHUB_RUN_ID; candidateStampedPeSha256 = $candidateStubSha
    verifiedReleasePath = 'tools/package.ps1 -Version 0.23.0-beta.2 -RequireInstaller'
    manifestSha256 = Get-Sha (Join-Path $PSScriptRoot '../installer/installer.toml')
    greenInstallerHead = '0aef7be2cf1ae4c8bb2a05069a389909028095a6'
    windowsProduct = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion').ProductName
    windowsBuild = [Environment]::OSVersion.Version.ToString()
    releaseAssetTested = $false
    stagedPayloadAppSha256 = $expectedExe; cases = $results; settingsUiTested = $false
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
'Packaged CtxDrop upgrades and registered per-user uninstall retained unrelated files and settings.'
