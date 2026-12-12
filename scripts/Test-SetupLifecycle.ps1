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

# Native proof checks and acts only on windows belonging to the exact candidate.
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class CtxDropDataPrompt {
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
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);
    [DllImport("user32.dll", EntryPoint="SendMessageTimeoutW")] static extern IntPtr SendMessageTimeoutNumber(
        IntPtr window, uint msg, IntPtr wp, IntPtr lp, uint flags, uint wait, out IntPtr result);

    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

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

    public static string VerifyAndAct(uint pid, string roaming, string local, string choice) {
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
        IntPtr result;
        if (SendMessageTimeoutNumber(chosen, 0x0400, IntPtr.Zero, IntPtr.Zero, 2, 1000, out result) == IntPtr.Zero ||
            ((result.ToInt64() >> 16) & 0xffff) != 0x534b || (result.ToInt64() & 0xffff) != 7)
            throw new InvalidOperationException("The native default button is not No.");

        if (choice == "Enter") {
            // Hosted disposable runner only. Activate the exact dialog if
            // needed, but do not move focus or synthesize a button click.
            if (GetForegroundWindow() != chosen) {
                SetForegroundWindow(chosen);
                if (GetForegroundWindow() != chosen) return null;
            }
            uint owner;
            var thread = GetWindowThreadProcessId(chosen, out owner);
            var info = new GuiThreadInfo { Size=(uint)Marshal.SizeOf<GuiThreadInfo>() };
            if (owner != pid || thread == 0 || !GetGUIThreadInfo(thread, ref info) || info.Focus != button)
                throw new InvalidOperationException("The native initial keyboard focus is not on No.");
            if (GetForegroundWindow() != chosen)
                throw new InvalidOperationException("The verified dialog lost foreground before Enter.");
            keybd_event(0x0d, 0, 0, IntPtr.Zero);
            keybd_event(0x0d, 0, 2, IntPtr.Zero);
        } else if (choice == "Yes") {
            var yes = GetDlgItem(chosen, 6); // IDYES
            if (!OwnedVisible(yes, pid) || !IsWindowEnabled(yes) || Class(yes) != "Button" ||
                Text(yes).Replace("&","") != "Yes" || !PostMessage(chosen, 0x0111, new IntPtr(6), yes))
                throw new InvalidOperationException("Expected native Yes button not found.");
        } else {
            throw new InvalidOperationException("Unexpected qualification method.");
        }
        return prompt;
    }
}
'@

$script:dataPrompt = $null
function Invoke-Setup([string]$Path, [string[]]$Arguments, [switch]$Reject, [string]$Answer = '') {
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
        if ($Answer) {
            $expires = [DateTime]::UtcNow.AddSeconds(40)
            while (!$process.HasExited -and [DateTime]::UtcNow -lt $expires) {
                $script:dataPrompt = [CtxDropDataPrompt]::VerifyAndAct($process.Id, $configDir, $localData, $Answer)
                if ($script:dataPrompt) { break }
                Start-Sleep -Milliseconds 250
            }
            if (!$script:dataPrompt) { throw 'The registered uninstaller did not show the expected data prompt.' }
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
$payload = Join-Path $root 'beta payload'
Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('extract', $beta, '--to', $payload, '--json') | Out-Null
$expectedExe = Get-Sha (Join-Path $payload 'CtxDrop.exe')
$candidates = @{}; $stampedStubs = @{}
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
    $stub = Join-Path $root "fixture-$version-stamped-stub.exe"
    Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('strip', $candidate, '--out', $stub, '--json') | Out-Null
    $stampedStubs[$version] = Get-Sha $stub
}

$results = @()
foreach ($case in @(
    @{ original = $stable; before = '0.22.0'; versions = @('0.23.0-beta.2'); path = $default; custom = $false; answer = ''; mode = 'quiet' },
    @{ original = $beta; before = '0.23.0-beta.1'; versions = @('0.23.0-beta.2', '0.23.0'); path = (Join-Path $root 'custom app folder'); custom = $true; answer = 'Enter'; mode = 'enter' },
    @{ original = $beta; before = '0.23.0-beta.1'; versions = @('0.23.0-beta.2'); path = (Join-Path $root 'explicit removal fixture'); custom = $true; answer = 'Yes'; mode = 'yes' }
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
    $updated = $null
    foreach ($version in $case.versions) {
        Invoke-Setup $candidates[$version] $installArgs
        $updated = Assert-Install $dir $version
        Assert-Hash $exe $expectedExe
        if ((Get-Sha $uninstall) -ceq $oldUninstaller) { throw 'The vulnerable uninstaller was not replaced.' }
        foreach ($file in $markers.Keys) { Assert-Hash $file $markers[$file] }
        $prefs = Get-Content -Raw -LiteralPath $config | ConvertFrom-Json
        if ($prefs.language -cne 'en' -or $prefs.jpegQuality -ne 71 -or $prefs.subfolderName -cne 'Lifecycle fixture') {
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

    # Verify the exact stamped PE and config-only bundle from the new Setup
    # before using either command. The historical uninstaller never runs.
    $prefix = '"' + $uninstall + '" '
    if ($updated.UninstallString -cne ($prefix + '--uninstall') -or
        $updated.QuietUninstallString -cne ($prefix + '--uninstall --silent')) {
        throw 'The registered commands do not target the checked uninstaller.'
    }
    $newUninstaller = Get-Sha $uninstall
    if ($newUninstaller -ceq $oldUninstaller) { throw 'Refused to run the old uninstaller.' }
    $candidateVersion = $case.versions[-1]
    $bundle = Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('inspect', $uninstall, '--json') | ConvertFrom-Json
    if (!$bundle.bundle -or !$bundle.crc_ok -or $bundle.program_name -cne 'CtxDrop' -or
        $bundle.version -cne $candidateVersion -or $bundle.sha256 -cne $newUninstaller -or @($bundle.payload).Count -ne 0) {
        throw 'The installed uninstaller is not a verified candidate config-only bundle.'
    }
    $stub = Join-Path $root ("installed-stub-" + $case.mode + ".exe")
    Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('strip', $uninstall, '--out', $stub, '--json') | Out-Null
    Assert-Hash $stub $stampedStubs[$candidateVersion]
    $prefsHash = Get-Sha $config
    $script:dataPrompt = $null
    $command = if ($case.answer) { $updated.UninstallString } else { $updated.QuietUninstallString }
    $arguments = $command.Substring($prefix.Length).Split(' ')
    Write-Host "Verify registered uninstall ($($case.mode))"
    Invoke-Setup $uninstall $arguments -Answer $case.answer
    $expectKeepData = $case.answer -cne 'Yes'
    foreach ($file in $markers.Keys) {
        if ($expectKeepData -or $file.StartsWith($dir + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            Assert-Hash $file $markers[$file]
        } elseif (Test-Path -LiteralPath $file) { throw 'Explicit Yes did not remove the app data marker.' }
    }
    if ($expectKeepData) { Assert-Hash $config $prefsHash }
    elseif ((Test-Path -LiteralPath $configDir) -or (Test-Path -LiteralPath $localData)) {
        throw 'Explicit Yes must remove both app data directories.'
    }
    if ((Test-Path -LiteralPath $reg) -or (Test-Path -LiteralPath $exe) -or
        (Test-Path -LiteralPath (Join-Path $dir 'install.json'))) {
        throw 'Uninstall did not remove the owned registration, app or receipt.'
    }
    $results += [ordered]@{
        predecessorVersion = $case.before; predecessorSetupSha256 = Get-Sha $case.original
        candidates = @($case.versions | ForEach-Object { [ordered]@{version=$_; sha256=(Get-Sha $candidates[$_])} })
        scope = 'user'; customFolder = $case.custom; registeredArguments = $arguments; mode = $case.mode
        uninstallerSha256 = $newUninstaller
        nativeDefaultButton = if ($script:dataPrompt) { 'No' } else { $null }
        nativeInitialFocus = if ($case.mode -ceq 'enter') { 'No' } else { $null }
        preservedMarkerCount = if ($expectKeepData) { $markers.Count } else { 2 }
        appSettingsKept = $expectKeepData
    }
}
[ordered]@{
    schema = 'ctxdrop.setup-lifecycle/2'; source = $env:GITHUB_SHA; toolSha256 = $receipt.outputSha256
    fixturePayloadAppSha256 = $expectedExe; cases = $results; settingsUiTested = $false
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
'Registered uninstall: quiet and untouched Enter kept settings. Explicit Yes removed only app data.'
