param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$Setup,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$SetupSha256,
    [Parameter(Mandatory)][ValidatePattern('^[a-f0-9]{64}$')][string]$AppSha256
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# This test uses real installed-state paths. Never run it on a developer PC.
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    $env:GITHUB_REPOSITORY -ne 'SeanShaffer88/CtxDrop' -or $env:GITHUB_REF -cne 'refs/heads/release/0.22.1') {
    throw 'Run the installer lifecycle only on an isolated GitHub-hosted CtxDrop runner.'
}
. (Join-Path $PSScriptRoot '../packaging/installer-patches/InstallerTool.ps1')
$tool = (Resolve-Path -LiteralPath $Executable).Path
$receipt = Read-CtxDropInstallerTool $tool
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
    if (Test-Path -LiteralPath $path) { throw "The disposable runner already has CtxDrop state: $path" }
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
function Invoke-Setup([string]$Path, [string[]]$Arguments, [string]$Answer = '') {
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
        if ($process.ExitCode) {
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

$version = '0.22.1'
$candidate = (Resolve-Path -LiteralPath $Setup).Path
Assert-Hash $candidate $SetupSha256
$inspection = Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('inspect', $candidate, '--json') | ConvertFrom-Json
if (!$inspection.bundle -or !$inspection.crc_ok -or $inspection.program_name -cne 'CtxDrop' -or
    $inspection.version -cne $version -or $inspection.sha256 -cne $SetupSha256) {
    throw 'The candidate is not the exact staged stable Setup.'
}
$payload = Join-Path $root 'exact staged payload'
Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('extract', $candidate, '--to', $payload, '--json') | Out-Null
Assert-Hash (Join-Path $payload 'CtxDrop.exe') $AppSha256
$noticesHash = Get-Sha (Join-Path $payload 'THIRD-PARTY-NOTICES.txt')
$stub = Join-Path $root 'staged-stamped-stub.exe'
Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('strip', $candidate, '--out', $stub, '--json') | Out-Null
$stampedStub = Get-Sha $stub

$stable = Read-ReleaseSetup 'v0.22.0' 'c5e7dae073e912b10f7ad0ee091e4a76071cce080197f82c0358cc3b0818b8af'
$results = @()
foreach ($case in @(
    @{ path = $default; custom = $false; answer = 'Enter'; mode = 'enter' },
    @{ path = (Join-Path $root 'quiet removal fixture'); custom = $true; answer = ''; mode = 'quiet' },
    @{ path = (Join-Path $root 'explicit removal fixture'); custom = $true; answer = 'Yes'; mode = 'yes' }
)) {
    $dir = $case.path
    $installArgs = @('--install', '--silent', '--scope', 'user', '--no-desktop', '--no-start-menu', '--no-associate', '--optional', 'none', '--lang', 'en')
    if ($case.custom) { $installArgs += @('--dir', $dir) }
    # Install old Setup only. Never invoke its old uninstaller.
    Invoke-Setup $stable $installArgs
    Assert-Install $dir '0.22.0' | Out-Null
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
    # The historical Setup always runs "language en" and saves a full config.
    # Seed two preferences in that real canonical JSON, without altering its
    # key order, whitespace or other fields. The same-language upgrade must
    # preserve the full contents, not merely the two selected preferences.
    $existing = [IO.File]::ReadAllText($config)
    $quality = [regex]'(?m)(^  "jpegQuality": )[0-9]+(?=,?\r?$)'
    $folder = [regex]'(?m)(^  "subfolderName": )"(?:[^"\\\r\n]|\\.)*"(?=,?\r?$)'
    if ($quality.Matches($existing).Count -ne 1 -or $folder.Matches($existing).Count -ne 1) {
        throw 'The stable predecessor did not write the expected canonical preference fields.'
    }
    $configured = $quality.Replace($existing, '${1}71')
    $configured = $folder.Replace($configured, '${1}"Lifecycle fixture"')
    $prefs = $configured | ConvertFrom-Json
    if ($prefs.language -cne 'en' -or $prefs.jpegQuality -ne 71 -or $prefs.subfolderName -cne 'Lifecycle fixture') {
        throw 'Canonical predecessor fixture does not contain the selected preferences.'
    }
    [IO.File]::WriteAllText($config, $configured, [Text.UTF8Encoding]::new($false))
    $beforePrefs = Get-Sha $config
    Invoke-Setup $candidate $installArgs
    $updated = Assert-Install $dir $version
    Assert-Hash $exe $AppSha256
    Assert-Hash (Join-Path $dir 'THIRD-PARTY-NOTICES.txt') $noticesHash
    if ((Get-Sha $uninstall) -ceq $oldUninstaller) { throw 'The vulnerable uninstaller was not replaced.' }
    foreach ($file in $markers.Keys) { Assert-Hash $file $markers[$file] }
    Assert-Hash $config $beforePrefs

    # Verify the exact stamped PE and config-only bundle from the new Setup
    # before using either command. The historical uninstaller never runs.
    $prefix = '"' + $uninstall + '" '
    if ($updated.UninstallString -cne ($prefix + '--uninstall') -or
        $updated.QuietUninstallString -cne ($prefix + '--uninstall --silent')) {
        throw 'The registered commands do not target the checked uninstaller.'
    }
    $newUninstaller = Get-Sha $uninstall
    if ($newUninstaller -ceq $oldUninstaller) { throw 'Refused to run the old uninstaller.' }

    $bundle = Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('inspect', $uninstall, '--json') | ConvertFrom-Json
    if (!$bundle.bundle -or !$bundle.crc_ok -or $bundle.program_name -cne 'CtxDrop' -or
        $bundle.version -cne $version -or $bundle.sha256 -cne $newUninstaller -or @($bundle.payload).Count -ne 0) {
        throw 'The installed uninstaller is not a verified candidate config-only bundle.'
    }
    $stub = Join-Path $root ("installed-stub-" + $case.mode + ".exe")
    Invoke-CtxDropInstallerCommand -Executable $tool -Arguments @('strip', $uninstall, '--out', $stub, '--json') | Out-Null
    Assert-Hash $stub $stampedStub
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
        (Test-Path -LiteralPath (Join-Path $dir 'THIRD-PARTY-NOTICES.txt')) -or
        (Test-Path -LiteralPath (Join-Path $dir 'install.json'))) {
        throw 'Uninstall did not remove the owned registration, app or receipt.'
    }
    $results += [ordered]@{
        predecessorVersion = '0.22.0'; predecessorSetupSha256 = Get-Sha $stable
        candidateVersion = $version; candidateSetupSha256 = $SetupSha256
        scope = 'user'; customFolder = $case.custom; registeredArguments = $arguments; mode = $case.mode
        uninstallerSha256 = $newUninstaller
        nativeDefaultButton = if ($script:dataPrompt) { 'No' } else { $null }
        nativeInitialFocus = if ($case.mode -ceq 'enter') { 'No' } else { $null }
        preservedMarkerCount = if ($expectKeepData) { $markers.Count } else { 2 }
        appSettingsKept = $expectKeepData
        canonicalConfigPreservedOnUpgrade = $true
        unregisteredHelperRemains = Test-Path -LiteralPath $uninstall
    }
}
[ordered]@{
    schema = 'ctxdrop.setup-lifecycle/2'; source = $env:GITHUB_SHA; toolSha256 = $receipt.outputSha256
    stagedAppSha256 = $AppSha256; stagedSetupSha256 = $SetupSha256; cases = $results; settingsUiTested = $false
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
'Registered uninstall: quiet and untouched Enter kept settings. Explicit Yes removed only app data.'
