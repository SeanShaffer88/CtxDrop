# Builds the CtxDrop portable installer: CtxDropPortable_<version>.paf.exe.
#
# The build itself is the shared PortableApps.com build from
# SeanShaffer88/DevTools (portableapps/tools/build-paf.ps1). This script
# downloads build-paf.ps1, check-package.py and tools-manifest.json at
# the DevTools commit pinned in packaging/portableapps.json on every
# build and runs them as-is: no copy is kept in this repo, and no copy
# is edited. The shared build checks the installer tool against the
# pinned-tool manifest, runs the shared preflight in release mode
# before it builds, generates the launcher, brands the installer
# wizard's own slot, builds under a time cap, normalizes the output
# name, and runs the read-back check on the built file — the banner as
# the compiled-in $PLUGINSDIR\modern-wizard.bmp, the PE icon frames
# against appicon.ico, and the installer.ini Data rule. DevTools
# portableapps docs/24 records why the build is shared and how a
# project adopts it. The build machine needs Python 3 on PATH (the
# preflight is a Python script); CI sets it up.
#
# This script does only the CtxDrop parts around the shared build:
#
#   1. The PortableApps.com Installer and Launcher, pinned in
#      packaging/portableapps.json. Each is downloaded (or taken from
#      -Package / -LauncherPackage) and used only if its size and
#      SHA-256 are the ones written there. What is downloaded is an
#      NSIS package of the tool, not the tool: the tool folder is
#      taken out of it with 7-Zip and the package itself is never run.
#   2. The tree, staged from the checked-in PortableApps.com Format
#      source in packaging/paf into a folder named CtxDropPortable
#      (the shared preflight requires the folder name to equal the
#      AppID): the payload copied into App\CtxDrop, the app icon into
#      App\AppInfo\appicon.ico (copied from the app's icon at build
#      time, so it cannot drift), the icon's own 16px and 32px PNG
#      frames beside it as appicon_16.png and appicon_32.png, a
#      minimal help.html at the tree root, and the version stamped
#      into appinfo.ini (PackageVersion padded to four parts,
#      DisplayVersion as written). help.html and the two small PNGs
#      are not decoration: the installer logs an error for each
#      missing piece, and ANY logged error stops its unattended mode
#      from exiting — on a headless runner the wizard then sits on
#      its finish page until the timeout kills it (the v0.7.0 release
#      run). The staged tree is checked against that contract before
#      the shared build runs, so a gap fails fast, naming the piece;
#      the shared preflight in release mode checks the same tree
#      again inside the build. installer.ini already states the
#      upgrade rule: App and Other are replaced, Data is preserved
#      (RemoveAppDirectory=true, RemoveDataDirectory=false,
#      RemoveOtherDirectory=true). The app needs no marker file and
#      no launcher redirection: in this layout it resolves its
#      settings, log and downloaded tools to the package's Data
#      folder itself (AppPaths.PortableAppsDataDir).
#   3. The handoff: the shared build writes
#      CtxDropPortable_<version>.paf.exe beside the staged tree; this
#      script checks the file and moves it to -OutputDir.
#
# Example (release pipeline, from tools/package.ps1):
#   packaging/make-portable.ps1 -PayloadDir artifacts\package -Version 0.16.0 -OutputDir dist

[CmdletBinding()]
param(
    # Folder whose CONTENTS are the payload (the dotnet publish output,
    # with CtxDrop.exe at its root).
    [Parameter(Mandatory = $true)]
    [string]$PayloadDir,

    # Version to stamp. Defaults to the version in Directory.Build.props.
    [string]$Version,

    # Copies of the pinned PortableApps packages that are already on
    # this machine, to use instead of downloading. Held to the same
    # size and SHA-256.
    [string]$Package,
    [string]$LauncherPackage,

    # Where the built .paf.exe goes. Defaults to <repo>\dist.
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Sha256([string]$path) {
    return (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
}

# Read a BMP's size/format from its header (no decoder needed):
# BITMAPFILEHEADER (14 bytes, "BM") + BITMAPINFOHEADER (40 bytes).
function Get-BmpInfo([string]$path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    if ($bytes.Length -lt 54 -or $bytes[0] -ne 0x42 -or $bytes[1] -ne 0x4D) {
        throw "$path is not a BMP file."
    }
    if ([System.BitConverter]::ToInt32($bytes, 14) -ne 40) { throw "$path is not a 40-byte BITMAPINFOHEADER BMP." }
    return [pscustomobject]@{
        Width        = [System.BitConverter]::ToInt32($bytes, 18)
        Height       = [Math]::Abs([System.BitConverter]::ToInt32($bytes, 22))
        BitsPerPixel = [System.BitConverter]::ToInt16($bytes, 28)
        Compression  = [System.BitConverter]::ToInt32($bytes, 30)
    }
}

# The PNG frame of one exact size (16, 32, ...) out of an .ico file.
# The PortableApps.com Installer requires appicon_16.png and
# appicon_32.png in App\AppInfo; CtxDrop.ico carries real PNG frames
# at both sizes, so they are taken from the icon itself — the same
# "icons cannot drift from the app icon" rule as appicon.ico.
function Get-IcoPngFrameAt([string]$path, [int]$size) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    if ($bytes.Length -lt 6 -or $bytes[0] -ne 0 -or $bytes[1] -ne 0 -or $bytes[2] -ne 1 -or $bytes[3] -ne 0) {
        throw "$path is not an .ico file."
    }
    $count = [System.BitConverter]::ToUInt16($bytes, 4)
    for ($i = 0; $i -lt $count; $i++) {
        $off = 6 + ($i * 16)
        $width = $bytes[$off]
        $frameSize = [System.BitConverter]::ToInt32($bytes, $off + 8)
        $dataOff = [System.BitConverter]::ToInt32($bytes, $off + 12)
        if ($width -eq $size -and $frameSize -gt 8 -and $dataOff + $frameSize -le $bytes.Length -and
            $bytes[$dataOff] -eq 0x89 -and $bytes[$dataOff + 1] -eq 0x50 -and
            $bytes[$dataOff + 2] -eq 0x4E -and $bytes[$dataOff + 3] -eq 0x47) {
            return ,$bytes[$dataOff..($dataOff + $frameSize - 1)]
        }
    }
    throw "$path has no ${size}px PNG frame."
}

# Run a program to the end with its output captured and a timeout: a
# windowed program is not waited for by PowerShell unless it is made
# to, and the official builder waits forever on a prompt when a tree
# is incomplete.
function Invoke-Program([string]$file, [string[]]$arguments, [int]$seconds = 600) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $file
    foreach ($a in $arguments) { $psi.ArgumentList.Add($a) }
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $psi.CreateNoWindow = $true
    $process = [System.Diagnostics.Process]::Start($psi)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    $finished = $process.WaitForExit($seconds * 1000)
    if (-not $finished) {
        try { $process.Kill($true) } catch { }
        return [pscustomobject]@{ Code = -1; Out = ""; Err = "timed out after $seconds s" }
    }
    $process.WaitForExit()
    return [pscustomobject]@{ Code = $process.ExitCode; Out = $stdout.Result; Err = $stderr.Result }
}

# Download one file, with retries. Used for the shared build tools,
# which are pinned by commit in packaging/portableapps.json (the
# commit is the pin; the files are run as they arrive at that commit).
function Get-Download([string]$url, [string]$dest) {
    for ($attempt = 1; $attempt -le 4 -and -not (Test-Path -LiteralPath $dest); $attempt++) {
        try {
            Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -MaximumRedirection 5
        } catch {
            Write-Host "  attempt ${attempt}: $($_.Exception.Message)"
            Remove-Item -LiteralPath $dest -Force -ErrorAction SilentlyContinue
            Start-Sleep -Seconds (5 * $attempt)
        }
    }
    if (-not (Test-Path -LiteralPath $dest)) {
        throw "Could not download $url"
    }
}

# Download one pinned file, or take the copy that is already here, and
# hold it to the pin either way. A file that is not the pinned one is
# deleted and the script stops: it is somebody else's program, and it
# is not run.
function Get-Pinned([string]$name, [string]$url, [long]$size, [string]$sha256, [string]$dest, [string]$local) {
    if ($local) {
        Copy-Item -LiteralPath (Resolve-Path $local).Path -Destination $dest
        Write-Host "  taken from $local"
    } else {
        Get-Download $url $dest
        Write-Host "  downloaded from $url"
    }
    $gotSize = (Get-Item -LiteralPath $dest).Length
    $gotSum = Sha256 $dest
    Write-Host "  $gotSize bytes, sha256 $gotSum"
    if ($gotSize -ne $size -or $gotSum -ne $sha256) {
        Remove-Item -LiteralPath $dest -Force -ErrorAction SilentlyContinue
        throw "That is not the file packaging/portableapps.json names ($size bytes, sha256 $sha256). It was not run."
    }
}

function Find-SevenZip {
    foreach ($candidate in @("C:\Program Files\7-Zip\7z.exe", "C:\Program Files (x86)\7-Zip\7z.exe")) {
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    $found = Get-Command '7z.exe' -ErrorAction SilentlyContinue
    if ($found) { return $found.Source }
    $found = Get-Command '7z' -ErrorAction SilentlyContinue
    if ($found) { return $found.Source }
    throw '7-Zip is not on this machine, and the PortableApps packages are opened with nothing else. A windows-latest runner carries it.'
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $repoRoot 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "The version is '$Version', not three numbers" }
$padded = "$Version.0"
$pafName = "CtxDropPortable_$Version.paf.exe"
Write-Host "=== portable installer: CtxDrop $Version ==="

$PayloadDir = (Resolve-Path $PayloadDir).Path
if (-not (Test-Path (Join-Path $PayloadDir 'CtxDrop.exe'))) {
    throw "Payload $PayloadDir does not contain CtxDrop.exe — pass the dotnet publish folder."
}
if (-not $OutputDir) { $OutputDir = Join-Path $repoRoot 'dist' }
New-Item -ItemType Directory -Force $OutputDir | Out-Null
$OutputDir = (Resolve-Path $OutputDir).Path

$pins = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'portableapps.json') | ConvertFrom-Json
$appIcon = Join-Path $repoRoot 'src\CtxDrop\Assets\CtxDrop.ico'
$bannerSrc = Join-Path $PSScriptRoot 'paf-installer-banner.bmp'

$work = Join-Path ([IO.Path]::GetTempPath()) "ctxdrop-paf-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    $sevenZip = Find-SevenZip

    # ---- 1. the shared build tools, at the pinned DevTools commit -----
    $dt = $pins.devtools_paf_tools
    $sharedDir = Join-Path $work 'devtools-paf-tools'
    New-Item -ItemType Directory -Force $sharedDir | Out-Null
    Write-Host "--- shared PAF build tools: $($dt.repo)@$($dt.commit)"
    foreach ($rel in $dt.files) {
        Get-Download "https://raw.githubusercontent.com/$($dt.repo)/$($dt.commit)/$rel" (Join-Path $sharedDir (Split-Path $rel -Leaf))
        Write-Host "  $rel"
    }
    $sharedBuild = Join-Path $sharedDir 'build-paf.ps1'
    if (-not (Test-Path -LiteralPath $sharedBuild)) {
        throw "The pinned DevTools commit holds no portableapps/tools/build-paf.ps1 — the pin in packaging/portableapps.json moved; re-check it."
    }

    # ---- 2. the PortableApps.com Installer, out of its package --------
    $pin = $pins.portableapps_installer
    $pkgDir = Join-Path $work 'portableapps'
    New-Item -ItemType Directory -Force $pkgDir | Out-Null
    $pkg = Join-Path $pkgDir $pin.asset
    Write-Host "--- PortableApps.com Installer $($pin.version): $($pin.asset)"
    Get-Pinned $pin.asset $pin.url ([long]$pin.size) $pin.sha256 $pkg $Package
    $builderDir = Join-Path $pkgDir 'builder'
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$builderDir", $pkg) 120
    if ($r.Code -ne 0) { throw "7-Zip could not open the package (exit $($r.Code)): $($r.Out) $($r.Err)" }
    if (-not (Test-Path -LiteralPath (Join-Path $builderDir 'PortableApps.comInstaller.exe'))) {
        throw "The package holds no PortableApps.comInstaller.exe at its root."
    }
    Write-Host '  builder: PortableApps.comInstaller.exe'

    # ---- 3. the PortableApps.com Launcher, out of its package ---------
    $launcherPin = $pins.portableapps_launcher
    $launcherDir = Join-Path $work 'portableapps-launcher'
    New-Item -ItemType Directory -Force $launcherDir | Out-Null
    $launcherPkg = Join-Path $launcherDir $launcherPin.asset
    Write-Host "--- PortableApps.com Launcher $($launcherPin.version): $($launcherPin.asset)"
    Get-Pinned $launcherPin.asset $launcherPin.url ([long]$launcherPin.size) $launcherPin.sha256 $launcherPkg $LauncherPackage
    $launcherBuilderDir = Join-Path $launcherDir 'builder'
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$launcherBuilderDir", $launcherPkg) 120
    if ($r.Code -ne 0) { throw "7-Zip could not open the Launcher package (exit $($r.Code)): $($r.Out) $($r.Err)" }
    if (-not (Test-Path -LiteralPath (Join-Path $launcherBuilderDir 'PortableApps.comLauncherGenerator.exe'))) {
        throw "The Launcher package holds no PortableApps.comLauncherGenerator.exe at its root."
    }
    Write-Host '  generator: PortableApps.comLauncherGenerator.exe'

    # ---- 4. the tree ----------------------------------------------------
    # The banner goes to the shared build, which puts it in the builder
    # slot; check the file itself here, where the asset lives: it must
    # be the wizard slot's native 328x628, 24-bit, uncompressed form.
    $bannerInfo = Get-BmpInfo $bannerSrc
    if ($bannerInfo.Width -ne 328 -or $bannerInfo.Height -ne 628 -or
        $bannerInfo.BitsPerPixel -ne 24 -or $bannerInfo.Compression -ne 0) {
        throw "packaging/paf-installer-banner.bmp must be 328x628, 24-bit, uncompressed (got $($bannerInfo.Width)x$($bannerInfo.Height), $($bannerInfo.BitsPerPixel)-bit, compression $($bannerInfo.Compression))."
    }

    $tree = Join-Path $work 'CtxDropPortable'
    Write-Host '--- stage the tree from packaging/paf'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'paf') -Destination $tree -Recurse
    # Placeholder keep-files are version-control scaffolding, not payload.
    Get-ChildItem -LiteralPath $tree -Recurse -Force -Filter '.gitkeep' | Remove-Item -Force

    $appDir = Join-Path $tree 'App\CtxDrop'
    New-Item -ItemType Directory -Force $appDir | Out-Null
    Copy-Item -Path (Join-Path $PayloadDir '*') -Destination $appDir -Recurse -Force
    Write-Host "  payload: $(@(Get-ChildItem -LiteralPath $appDir -Recurse -File -Force).Count) files"

    # The launcher icon source is the app's own icon, copied at build
    # time so it cannot drift from CtxDrop.ico.
    Copy-Item -LiteralPath $appIcon -Destination (Join-Path $tree 'App\AppInfo\appicon.ico') -Force
    # The installer also requires the 16px and 32px PNG icons in
    # App\AppInfo; they are the icon's own frames at those sizes.
    foreach ($iconSize in @(16, 32)) {
        [System.IO.File]::WriteAllBytes((Join-Path $tree "App\AppInfo\appicon_$iconSize.png"), (Get-IcoPngFrameAt $appIcon $iconSize))
    }
    foreach ($art in @('App\AppInfo\appicon_128.png', 'App\AppInfo\installer.ini', 'App\AppInfo\Launcher\CtxDropPortable.ini')) {
        if (-not (Test-Path -LiteralPath (Join-Path $tree $art))) {
            throw "The package tree is missing $art — it is part of the PAF-only portable rule and must be in packaging/paf."
        }
    }
    if (-not (Select-String -LiteralPath (Join-Path $tree 'App\AppInfo\appinfo.ini') -Pattern 'ExtractIcon=App\\CtxDrop\\CtxDrop\.exe' -Quiet)) {
        throw "appinfo.ini has no ExtractIcon pointing at the payload exe — the installer icon would not match the app icon."
    }
    if (-not (Select-String -LiteralPath (Join-Path $tree 'App\AppInfo\installer.ini') -Pattern 'RemoveDataDirectory=false' -Quiet)) {
        throw "installer.ini does not preserve Data on upgrade (RemoveDataDirectory=false)."
    }

    # Stamp the version into appinfo.ini (PackageVersion is four-part).
    $appInfo = Join-Path $tree 'App\AppInfo\appinfo.ini'
    $text = Get-Content -Raw -LiteralPath $appInfo
    $text = $text -replace '(?m)^PackageVersion=.*$', "PackageVersion=$padded"
    $text = $text -replace '(?m)^DisplayVersion=.*$', "DisplayVersion=$Version"
    [IO.File]::WriteAllText($appInfo, $text, [Text.Encoding]::ASCII)

    # help.html at the tree root: the installer expects it (the same
    # minimal page CrimsonInstall's paf-tree writes, with this
    # release's version). Without it the installer logs an error and
    # its unattended mode never exits — see the header, step 2.
    $helpHtml = @"
<!DOCTYPE html>
<html>
<head>
<meta charset="utf-8">
<title>CtxDrop Portable Help</title>
</head>
<body>
<h1>CtxDrop Portable</h1>
<p>Drop files on it and get a menu of quick actions for exactly what you dropped.</p>
<p>Version $Version. Publisher: Sean Shaffer.</p>
</body>
</html>
"@
    [System.IO.File]::WriteAllText((Join-Path $tree 'help.html'), $helpHtml)
    Write-Host '  help: help.html at the tree root'

    # ---- verify the unattended contract before the build runs ---------
    # Every piece the installer checks for must be in the staged tree:
    # a missing piece is logged as an error by the wizard, and any
    # logged error stops its unattended mode from exiting, so on a
    # headless runner it waits forever (the v0.7.0 release run hit the
    # 900 s timeout because help.html and appicon_16/32.png were not
    # in the tree). Fail fast here, naming the gap. The shared
    # preflight in release mode checks the same tree again inside the
    # build; this pass names the CtxDrop pieces in CtxDrop's words.
    $missing = New-Object System.Collections.Generic.List[string]
    foreach ($need in @('help.html',
                        'App\AppInfo\appicon.ico', 'App\AppInfo\appicon_16.png',
                        'App\AppInfo\appicon_32.png', 'App\AppInfo\appinfo.ini')) {
        if (-not (Test-Path -LiteralPath (Join-Path $tree $need))) { $missing.Add($need) }
    }
    $stagedAppInfo = [System.IO.File]::ReadAllText((Join-Path $tree 'App\AppInfo\appinfo.ini'))
    foreach ($need in @('Type=PortableApps.comFormat', 'AppId=CtxDropPortable',
                        "PackageVersion=$padded", "DisplayVersion=$Version",
                        'Start=CtxDropPortable.exe')) {
        if (-not $stagedAppInfo.Contains($need)) { $missing.Add("appinfo.ini is missing '$need'") }
    }
    if ($missing.Count -gt 0) {
        throw "The staged tree is missing the pieces the PortableApps.com Installer needs for an unattended build: $($missing -join '; '). Fix the tree — a missing piece makes the installer wait forever, and no timeout fixes that."
    }

    # ---- 5. the shared build -------------------------------------------
    # Per-project config only: the staged tree, the two extracted tool
    # folders, the banner and the icon. The shared build runs the
    # release-mode preflight, generates the launcher, brands the
    # builder slot, builds, normalizes the output name and runs the
    # read-back check. It exits the process with a non-zero code on
    # any failure, so reaching the lines below means the build and
    # its read-back check passed.
    Write-Host '--- shared build: DevTools portableapps/tools/build-paf.ps1'
    & $sharedBuild -PackageDir $tree -InstallerDir $builderDir -LauncherGeneratorDir $launcherBuilderDir -Banner $bannerSrc -Icon $appIcon -SevenZip $sevenZip -Python 'python'

    $built = Join-Path $work $pafName
    if (-not (Test-Path -LiteralPath $built)) {
        throw "The shared build did not produce $pafName beside the staged tree."
    }
    $bytes = [System.IO.File]::ReadAllBytes($built)
    if ($bytes.Length -lt 2 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) {
        throw "$pafName does not start with MZ: it is not a Windows program."
    }
    $zips = @(Get-ChildItem -LiteralPath $work -Filter '*.zip' -File -Force -Recurse -ErrorAction SilentlyContinue)
    if ($zips.Count -gt 0) { throw "a portable .zip was produced ($($zips[0].Name)); the portable is a .paf.exe only" }

    Copy-Item -LiteralPath $built -Destination (Join-Path $OutputDir $pafName) -Force
    Write-Host "=== $pafName  $((Get-Item $built).Length) bytes -> $OutputDir"
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
