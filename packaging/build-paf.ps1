# Builds the CtxDrop portable installer: CtxDropPortable_<version>.paf.exe.
#
# What a release hands out is the CrimsonInstall setup program
# (tools/package.ps1), the MCP bundle, and this one: a PortableApps.com
# Format installer of the same payload. It replaces the portable zip
# and 7z the releases carried up to v0.6.0. The steps:
#
#   1. The PortableApps.com Installer and Launcher, pinned in
#      packaging/portableapps.json. Each is downloaded (or taken from
#      -Package / -LauncherPackage) and used only if its size and
#      SHA-256 are the ones written there. What is downloaded is an
#      NSIS package of the tool, not the tool: the inner exe is taken
#      out of it with 7-Zip and the package itself is never run.
#   2. Branding through the slot the installer wizard actually keeps:
#      the wizard DELETES any Other\Source\PortableApps.comInstaller.bmp
#      placed in the tree and copies its own default in, so the custom
#      banner (packaging/paf-installer-banner.bmp, 328x628, 24-bit)
#      and the program icon (src/CtxDrop/Assets/CtxDrop.ico) replace
#      the files in the extracted builder's own App\installer folder
#      before the builder runs. No loose banner ships in the tree.
#   3. The tree is staged from the checked-in PortableApps.com Format
#      source in packaging/paf, with the payload copied into
#      App\CtxDrop, the app icon into App\AppInfo\appicon.ico (copied
#      from the app's icon at build time, so it cannot drift), the
#      icon's own 16px and 32px PNG frames beside it as appicon_16.png
#      and appicon_32.png, a minimal help.html at the tree root, and
#      the version stamped into appinfo.ini (PackageVersion padded to
#      four parts, DisplayVersion as written). help.html and the two
#      small PNGs are not decoration: the installer logs an error for
#      each missing piece, and ANY logged error stops its unattended
#      mode from exiting — on a headless runner the wizard then sits
#      on its finish page until the timeout kills it (the v0.7.0
#      release run). The staged tree is checked against that contract
#      before the builder runs, so a gap fails fast, naming the piece.
#      installer.ini already states the upgrade rule: App and Other
#      are replaced, Data is preserved
#      (RemoveAppDirectory=true, RemoveDataDirectory=false,
#      RemoveOtherDirectory=true). The app needs no marker file and no
#      launcher redirection: in this layout it resolves its settings,
#      log and downloaded tools to the package's Data folder itself
#      (AppPaths.PortableAppsDataDir).
#   4. The launcher: CtxDropPortable.exe at the package root is
#      generated from App\AppInfo\Launcher\CtxDropPortable.ini by the
#      pinned Launcher Generator at build time — no generated exe is
#      committed. CtxDrop writes no registry keys, so the launcher INI
#      carries no registry sections; the preflight still checks it is
#      in the built package, pointing at the payload.
#   5. The builder runs on the tree under a timeout (an incomplete
#      tree makes it wait forever on a prompt; the timeout turns that
#      into an error). The produced file is found on disk, not taken
#      from any report: exactly one CtxDropPortable_*.paf.exe must sit
#      beside the tree. The builder names it with the version as
#      written (three parts); a four-part padded name is renamed to
#      the three-part release name.
#   6. Preflight: the branding and cleanup configuration are read back
#      out of the BUILT .paf.exe (7-Zip extract) and compared — the
#      banner as the compiled-in NSIS reserved file 7-Zip surfaces as
#      $PLUGINSDIR\modern-wizard.bmp (the generated installer never
#      ships Other\Source in its payload, so no Other\Source file can
#      be read back out of a built .paf.exe), the installer icon as
#      the .paf.exe's own PE icon frame, the launcher carrying the
#      same frame, the launcher INI present, appinfo starting at the
#      launcher, and installer.ini preserving Data. Checking the
#      pre-build tree alone would not catch the wizard stripping the
#      banner.
#
# Example (release pipeline, from tools/package.ps1):
#   packaging/build-paf.ps1 -PayloadDir artifacts\package -Version 0.7.0 -OutputDir dist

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

# The largest PNG frame of an .ico file (the 256px frame, width byte 0),
# returned as raw bytes — the same bytes a compiled exe carries in its
# icon resources, so a byte search proves an exe was built from this icon.
function Get-IcoPngFrame([string]$path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    if ($bytes.Length -lt 6 -or $bytes[0] -ne 0 -or $bytes[1] -ne 0 -or $bytes[2] -ne 1 -or $bytes[3] -ne 0) {
        throw "$path is not an .ico file."
    }
    $count = [System.BitConverter]::ToUInt16($bytes, 4)
    for ($i = 0; $i -lt $count; $i++) {
        $off = 6 + ($i * 16)
        $width = $bytes[$off]
        $size = [System.BitConverter]::ToInt32($bytes, $off + 8)
        $dataOff = [System.BitConverter]::ToInt32($bytes, $off + 12)
        if ($width -eq 0 -and $size -gt 8 -and $dataOff + $size -le $bytes.Length -and
            $bytes[$dataOff] -eq 0x89 -and $bytes[$dataOff + 1] -eq 0x50 -and
            $bytes[$dataOff + 2] -eq 0x4E -and $bytes[$dataOff + 3] -eq 0x47) {
            return ,$bytes[$dataOff..($dataOff + $size - 1)]
        }
    }
    throw "$path has no 256px PNG frame."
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

# True when $needle's bytes occur verbatim inside $haystack's bytes.
function Test-BytesContain([byte[]]$haystack, [byte[]]$needle) {
    if ($needle.Length -eq 0 -or $needle.Length -gt $haystack.Length) { return $false }
    for ($i = 0; $i -le $haystack.Length - $needle.Length; $i++) {
        if ($haystack[$i] -ne $needle[0]) { continue }
        $found = $true
        for ($j = 1; $j -lt $needle.Length; $j++) {
            if ($haystack[$i + $j] -ne $needle[$j]) { $found = $false; break }
        }
        if ($found) { return $true }
    }
    return $false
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

# Download one pinned file, or take the copy that is already here, and
# hold it to the pin either way. A file that is not the pinned one is
# deleted and the script stops: it is somebody else's program, and it
# is not run.
function Get-Pinned([string]$name, [string]$url, [long]$size, [string]$sha256, [string]$dest, [string]$local) {
    if ($local) {
        Copy-Item -LiteralPath (Resolve-Path $local).Path -Destination $dest
        Write-Host "  taken from $local"
    } else {
        for ($attempt = 1; $attempt -le 4 -and -not (Test-Path -LiteralPath $dest); $attempt++) {
            try {
                Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -MaximumRedirection 5
                Write-Host "  downloaded from $url"
            } catch {
                Write-Host "  attempt ${attempt}: $($_.Exception.Message)"
                Remove-Item -LiteralPath $dest -Force -ErrorAction SilentlyContinue
                Start-Sleep -Seconds (5 * $attempt)
            }
        }
    }
    if (-not (Test-Path -LiteralPath $dest)) {
        throw "$name could not be downloaded from $url"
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
$iconHash = Sha256 $appIcon
$iconFrame = Get-IcoPngFrame $appIcon

$work = Join-Path ([IO.Path]::GetTempPath()) "ctxdrop-paf-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    $sevenZip = Find-SevenZip

    # ---- 1. the PortableApps.com Installer, out of its package --------
    $pin = $pins.portableapps_installer
    $pkgDir = Join-Path $work 'portableapps'
    New-Item -ItemType Directory -Force $pkgDir | Out-Null
    $pkg = Join-Path $pkgDir $pin.asset
    Write-Host "--- PortableApps.com Installer $($pin.version): $($pin.asset)"
    Get-Pinned $pin.asset $pin.url ([long]$pin.size) $pin.sha256 $pkg $Package
    $builderDir = Join-Path $pkgDir 'builder'
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$builderDir", $pkg) 120
    if ($r.Code -ne 0) { throw "7-Zip could not open the package (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $builder = Join-Path $builderDir 'PortableApps.comInstaller.exe'
    if (-not (Test-Path -LiteralPath $builder)) {
        throw "The package holds no PortableApps.comInstaller.exe at its root."
    }
    Write-Host "  builder: $((Get-Item -LiteralPath $builder).Length) bytes"

    # ---- 2. branding into the wizard's own slot ------------------------
    # The wizard copies $EXEDIR\App\installer\*.* into the tree's
    # Other\Source and compiles PortableApps.comInstaller.bmp/.ico into
    # the .paf.exe — and deletes any bitmap of that name placed in the
    # tree first. So the custom banner and the program icon go HERE, in
    # the extracted builder package, never in the tree.
    $bannerSrc = Join-Path $PSScriptRoot 'paf-installer-banner.bmp'
    $bannerInfo = Get-BmpInfo $bannerSrc
    if ($bannerInfo.Width -ne 328 -or $bannerInfo.Height -ne 628 -or
        $bannerInfo.BitsPerPixel -ne 24 -or $bannerInfo.Compression -ne 0) {
        throw "packaging/paf-installer-banner.bmp must be 328x628, 24-bit, uncompressed (got $($bannerInfo.Width)x$($bannerInfo.Height), $($bannerInfo.BitsPerPixel)-bit, compression $($bannerInfo.Compression))."
    }
    $wizardBmp = Join-Path $builderDir 'App\installer\PortableApps.comInstaller.bmp'
    $wizardIco = Join-Path $builderDir 'App\installer\PortableApps.comInstaller.ico'
    if (-not (Test-Path -LiteralPath $wizardBmp)) { throw "The builder package holds no App\installer\PortableApps.comInstaller.bmp — the pin moved; re-check the branding slot." }
    if (-not (Test-Path -LiteralPath $wizardIco)) { throw "The builder package holds no App\installer\PortableApps.comInstaller.ico — the pin moved; re-check the branding slot." }
    $bannerHash = Sha256 $bannerSrc
    Copy-Item -LiteralPath $bannerSrc -Destination $wizardBmp -Force
    Copy-Item -LiteralPath $appIcon -Destination $wizardIco -Force
    if ((Sha256 $wizardBmp) -ne $bannerHash) { throw "The custom banner did not land in the builder package." }
    if ((Sha256 $wizardIco) -ne $iconHash) { throw "The program icon did not land in the builder package." }
    Write-Host "  branding: custom banner + CtxDrop.ico in the builder's App\installer slot"

    # ---- 3. the tree ----------------------------------------------------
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
    # its unattended mode never exits — see the header, step 3.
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

    # ---- 4. the launcher, generated from the checked-in INI -------------
    $launcherPin = $pins.portableapps_launcher
    $launcherDir = Join-Path $work 'portableapps-launcher'
    New-Item -ItemType Directory -Force $launcherDir | Out-Null
    $launcherPkg = Join-Path $launcherDir $launcherPin.asset
    Write-Host "--- PortableApps.com Launcher $($launcherPin.version): $($launcherPin.asset)"
    Get-Pinned $launcherPin.asset $launcherPin.url ([long]$launcherPin.size) $launcherPin.sha256 $launcherPkg $LauncherPackage
    $launcherBuilderDir = Join-Path $launcherDir 'builder'
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$launcherBuilderDir", $launcherPkg) 120
    if ($r.Code -ne 0) { throw "7-Zip could not open the Launcher package (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $generator = Join-Path $launcherBuilderDir 'PortableApps.comLauncherGenerator.exe'
    if (-not (Test-Path -LiteralPath $generator)) {
        throw "The Launcher package holds no PortableApps.comLauncherGenerator.exe at its root."
    }
    Write-Host '--- PortableApps.com Launcher generator'
    $r = Invoke-Program $generator @($tree) 600
    if ($r.Code -ne 0) { throw "The Launcher generator failed (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $rootLauncher = Join-Path $tree 'CtxDropPortable.exe'
    if (-not (Test-Path -LiteralPath $rootLauncher)) {
        throw "The generator left no CtxDropPortable.exe at the tree root."
    }
    $launcherBytes = [System.IO.File]::ReadAllBytes($rootLauncher)
    if ($launcherBytes.Length -lt 2 -or $launcherBytes[0] -ne 0x4D -or $launcherBytes[1] -ne 0x5A) {
        throw "CtxDropPortable.exe does not start with MZ: it is not a Windows program."
    }
    if (-not (Test-BytesContain $launcherBytes $iconFrame)) {
        throw "CtxDropPortable.exe does not carry the program icon's 256px frame — the launcher icon does not match CtxDrop.ico."
    }
    Write-Host "  launcher: CtxDropPortable.exe generated, program icon embedded"

    # ---- verify the unattended contract before the builder runs -------
    # Every piece the installer checks for must be in the staged tree:
    # a missing piece is logged as an error by the wizard, and any
    # logged error stops its unattended mode from exiting, so on a
    # headless runner it waits forever (the v0.7.0 release run hit the
    # 900 s timeout because help.html and appicon_16/32.png were not
    # in the tree). Fail fast here, naming the gap.
    $missing = New-Object System.Collections.Generic.List[string]
    foreach ($need in @('CtxDropPortable.exe', 'help.html',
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

    # ---- 5. build --------------------------------------------------------
    Write-Host '--- PortableApps.com Installer'
    $r = Invoke-Program $builder @($tree) 900
    if ($r.Code -ne 0) { throw "The PortableApps.com Installer failed (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $onDisk = @(Get-ChildItem -LiteralPath $work -Filter 'CtxDropPortable_*.paf.exe' -File -Force)
    if ($onDisk.Count -ne 1) {
        throw "The builder produced $($onDisk.Count) CtxDropPortable_*.paf.exe files beside the tree; exactly one was expected."
    }
    $paf = $onDisk[0].FullName
    if ($onDisk[0].Name -cne $pafName) {
        if ($onDisk[0].Name -ceq "CtxDropPortable_$padded.paf.exe") {
            Write-Host "  NOTE: the builder made '$($onDisk[0].Name)'; the release name is '$pafName' — renaming."
            Move-Item -LiteralPath $paf -Destination (Join-Path $work $pafName)
            $paf = Join-Path $work $pafName
        } else {
            throw "The builder made '$($onDisk[0].Name)'; '$pafName' was expected."
        }
    }
    $bytes = [System.IO.File]::ReadAllBytes($paf)
    if ($bytes.Length -lt 2 -or $bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) {
        throw "$pafName does not start with MZ: it is not a Windows program."
    }

    # ---- 6. preflight: read it back out of the BUILT .paf.exe ------------
    $verifyDir = Join-Path $work 'verify'
    $r = Invoke-Program $sevenZip @('x', '-y', "-o$verifyDir", $paf) 120
    if ($r.Code -ne 0) { throw "7-Zip could not open the built $pafName (exit $($r.Code)): $($r.Out) $($r.Err)" }
    $preflight = New-Object System.Collections.Generic.List[string]
    # The banner is compiled INTO the generated installer, not shipped
    # as a file: the wizard copies its App\installer branding into the
    # tree's Other\Source and compiles that .nsi, and the generated
    # installer never includes Other\Source in its payload — so no
    # Other\Source file can be read back here. The banner survives as
    # an NSIS reserved file, which 7-Zip surfaces as
    # $PLUGINSDIR\modern-wizard.bmp (byte-identical to the source
    # banner in the official 3.9.26 package), and the installer icon
    # as the .paf.exe's own PE icon, checked just below.
    $builtBmp = Join-Path $verifyDir '$PLUGINSDIR\modern-wizard.bmp'
    if (-not (Test-Path -LiteralPath $builtBmp)) { $preflight.Add('built .paf.exe holds no $PLUGINSDIR\modern-wizard.bmp (the compiled-in installer banner is missing)') }
    elseif ((Sha256 $builtBmp) -ne $bannerHash) { $preflight.Add('built .paf.exe banner is not packaging/paf-installer-banner.bmp') }
    else {
        $builtBmpInfo = Get-BmpInfo $builtBmp
        if ($builtBmpInfo.Width -ne 328 -or $builtBmpInfo.Height -ne 628) { $preflight.Add("built .paf.exe banner is $($builtBmpInfo.Width)x$($builtBmpInfo.Height), not 328x628") }
    }
    if (-not (Test-BytesContain $bytes $iconFrame)) { $preflight.Add('built .paf.exe does not carry the program icon frame (its file icon is not CtxDrop.ico)') }
    $builtLauncherIni = Join-Path $verifyDir 'App\AppInfo\Launcher\CtxDropPortable.ini'
    if (-not (Test-Path -LiteralPath $builtLauncherIni)) { $preflight.Add('built .paf.exe holds no App\AppInfo\Launcher\CtxDropPortable.ini') }
    elseif (-not ([System.IO.File]::ReadAllText($builtLauncherIni)).Contains('ProgramExecutable=CtxDrop\CtxDrop.exe')) {
        $preflight.Add('launcher.ini in the built .paf.exe does not point at the payload exe')
    }
    $builtInstallerIni = Join-Path $verifyDir 'App\AppInfo\installer.ini'
    if (-not (Test-Path -LiteralPath $builtInstallerIni) -or
        -not ([System.IO.File]::ReadAllText($builtInstallerIni)).Contains('RemoveDataDirectory=false')) {
        $preflight.Add('built .paf.exe installer.ini does not preserve Data on upgrade')
    }
    $builtAppInfo = Join-Path $verifyDir 'App\AppInfo\appinfo.ini'
    if (-not (Test-Path -LiteralPath $builtAppInfo) -or
        -not ([System.IO.File]::ReadAllText($builtAppInfo)).Contains('Start=CtxDropPortable.exe')) {
        $preflight.Add('built .paf.exe appinfo.ini does not start at the launcher (Start=CtxDropPortable.exe)')
    }
    if (-not (Test-Path -LiteralPath (Join-Path $verifyDir 'CtxDropPortable.exe'))) {
        $preflight.Add('built .paf.exe holds no CtxDropPortable.exe launcher at its root')
    }
    $zips = @(Get-ChildItem -LiteralPath $work -Filter '*.zip' -File -Force -Recurse -ErrorAction SilentlyContinue)
    if ($zips.Count -gt 0) { $preflight.Add("a portable .zip was produced ($($zips[0].Name)); the portable is a .paf.exe only") }
    if ($preflight.Count -gt 0) { throw "PAF preflight failed: $($preflight -join '; ')." }
    Write-Host '  preflight: .paf.exe only, banner + icons match, Data preserved, launcher present in the built artifact'

    Copy-Item -LiteralPath $paf -Destination (Join-Path $OutputDir $pafName) -Force
    Write-Host "=== $pafName  $((Get-Item $paf).Length) bytes -> $OutputDir"
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
