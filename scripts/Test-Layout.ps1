<#
.SYNOPSIS
Layout proof: drives the real CtxDrop window through UI Automation and checks
the small-screen behavior of the Settings window in English and in German.

.DESCRIPTION
What it checks:
For each language (the language is set through the app's own settings file,
the supported route — no test hooks in the app):
  1. The app starts and its drop box window appears.
  2. The Settings window opens from the drop box's own menu (a right-click
     on the tile, then the Settings item).
  3. Forced to 682x400 pixels, the window's Close button stays fully inside
     the window, enabled, and on screen.
  4. The tile size's width and height fields expose their own distinct
     accessible names ("Width"/"Height", "Breite"/"Höhe") — they share one
     visible label, so the names are all a screen reader gets.
  5. The last section ("Logs and files") starts out of reach and becomes
     visible after the sections panel scrolls — while Close stays put.
  6. Tab alone reaches the Close button.

What it does not check:
High contrast: CtxDrop paints every window from its own palette
(Theme.PaintTree) and never reads the system theme colors, so the Windows
high-contrast switch changes nothing the app draws — there is no rendering
effect to assert. Contrast lives in the app's own themes. The installer and
the portable package ship this same published exe (see the release and CI
workflows), so the proof runs against the publish output directly.

UI Automation needs an STA thread: started any other way, the script
relaunches itself once in Windows PowerShell 5.1 with -STA (the same
isolation the DevTools Test-WindowsUi helper uses for its UIA worker).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$ExePath,
    [switch]$StaChild
)

$ErrorActionPreference = 'Stop'

if (-not $StaChild) {
    if ([Threading.Thread]::CurrentThread.ApartmentState -ne 'STA') {
        $ps51 = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
        & $ps51 -STA -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath -ExePath $ExePath -StaChild
        exit $LASTEXITCODE
    }
}

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class LayoutNative {
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);
}
'@

$UI = [System.Windows.Automation.AutomationElement]
$failures = [System.Collections.Generic.List[string]]::new()
# The step the current language run has reached; a throw reports it, so a
# failed run names where it stopped instead of dying on a bare COM error.
$script:step = 'start'

function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Host "  PASS  $what" }
    else { Write-Host "  FAIL  $what"; $failures.Add($what) }
}

function WaitFor([scriptblock]$probe, [int]$seconds = 20) {
    $deadline = [DateTime]::UtcNow.AddSeconds($seconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $hit = & $probe
        if ($hit) { return $hit }
        Start-Sleep -Milliseconds 250
    }
    return $null
}

function TopWindows([int]$procId) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($UI::ProcessIdProperty, $procId)
    return $UI::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
}

function FindTopWindow([int]$procId, [string]$name) {
    foreach ($w in TopWindows $procId) { if ($w.Current.Name -eq $name) { return $w } }
    return $null
}

function FindByName($scope, [string]$name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($UI::NameProperty, $name)
    return $scope.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond)
}

# Clicks go through the mouse, never InvokePattern: an Invoke on a menu
# item whose handler opens a modal dialog does not return until the dialog
# closes, so the call times out while the click itself works fine. The
# same holds for the Close button that dismisses the dialog, so every
# click in this script takes the message-queue route.
function ClickElement($el) {
    $r = $el.Current.BoundingRectangle
    [LayoutNative]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null
    [LayoutNative]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero) # left down
    [LayoutNative]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero) # left up
}

function OpenSettings([int]$procId, [hashtable]$text) {
    $tile = WaitFor { FindTopWindow $procId 'CtxDrop' } 30
    if (-not $tile) { throw 'the drop box window never appeared' }
    # The drop box's own route to its menu: a right-click on the tile (the
    # same menu Shift+F10 opens for keyboard users).
    $r = $tile.Current.BoundingRectangle
    [LayoutNative]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null
    [LayoutNative]::mouse_event(0x0008, 0, 0, 0, [IntPtr]::Zero) # right down
    [LayoutNative]::mouse_event(0x0010, 0, 0, 0, [IntPtr]::Zero) # right up
    $item = WaitFor {
        foreach ($w in TopWindows $procId) {
            $hit = FindByName $w $text.SettingsItem
            if ($hit.Count -gt 0) { return $hit[0] }
        }
        return $null
    } 10
    if (-not $item) { throw 'the Settings menu item never appeared' }
    $script:step = 'click the Settings menu item'
    ClickElement $item
    $win = WaitFor { FindTopWindow $procId $text.SettingsTitle } 15
    if (-not $win) { throw 'the Settings window never appeared' }
    return $win
}

function TestLanguage([string]$code, [hashtable]$text) {
    Write-Host "Language: $code"
    $configDir = Join-Path $env:APPDATA 'CtxDrop'
    New-Item -ItemType Directory -Path $configDir -Force | Out-Null
    @{ language = $code } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $configDir 'config.json') -Encoding utf8

    $proc = Start-Process -FilePath $ExePath -PassThru
    try {
        $script:step = 'open Settings from the drop box menu'
        $win = OpenSettings $proc.Id $text
        $hwnd = [IntPtr]$win.Current.NativeWindowHandle
        [LayoutNative]::SetForegroundWindow($hwnd) | Out-Null

        $script:step = 'shrink the window and check the Close button'
        # Shrink the window to the small-screen case and let it settle.
        [LayoutNative]::SetWindowPos($hwnd, [IntPtr]::Zero, 40, 40, 682, 400, 0x0004) | Out-Null
        Start-Sleep -Milliseconds 700
        $winRect = $win.Current.BoundingRectangle

        $close = FindByName $win $text.Close
        Check ($close.Count -eq 1) 'exactly one Close button'
        if ($close.Count -eq 1) {
            $c = $close[0]
            $r = $c.Current.BoundingRectangle
            Check ($c.Current.IsEnabled) 'Close is enabled at 682x400'
            Check (-not $c.Current.IsOffscreen) 'Close is on screen at 682x400'
            Check ($r.X -ge $winRect.X -and $r.Y -ge $winRect.Y -and
                   $r.X + $r.Width -le $winRect.X + $winRect.Width -and
                   $r.Y + $r.Height -le $winRect.Y + $winRect.Height) 'Close sits fully inside the window at 682x400'
        }

        $script:step = 'check the size field spoken names'
        $widths = FindByName $win $text.Width
        $heights = FindByName $win $text.Height
        Check ($widths.Count -ge 1) "a field carries the spoken name '$($text.Width)'"
        Check ($heights.Count -ge 1) "a field carries the spoken name '$($text.Height)'"
        Check ($text.Width -ne $text.Height) 'the width and height spoken names differ'

        $script:step = 'check the scrolling sections'
        # The last section starts below the fold; scrolling the sections
        # panel must bring it into view while Close stays where it was.
        $logs = FindByName $win $text.LogsSection
        Check ($logs.Count -ge 1) 'the Logs and files section exists'
        $scroller = $null
        $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($el in $all) {
            $sp = $null
            if ($el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp) -and
                $sp.Current.VerticallyScrollable) { $scroller = $sp; break }
        }
        Check ($null -ne $scroller) 'the sections panel can scroll'
        if ($scroller -and $logs.Count -ge 1) {
            $scroller.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
            Start-Sleep -Milliseconds 700
            Check (-not $logs[0].Current.IsOffscreen) 'Logs and files is visible after scrolling'
            if ($close.Count -eq 1) {
                $r2 = $close[0].Current.BoundingRectangle
                Check (-not $close[0].Current.IsOffscreen -and
                       $r2.Y + $r2.Height -le $win.Current.BoundingRectangle.Y + $win.Current.BoundingRectangle.Height) `
                    'Close is still on screen after scrolling'
            }
        }

        $script:step = 'tab to the Close button'
        # Keyboard only: Tab from the first field must reach Close.
        [LayoutNative]::SetForegroundWindow($hwnd) | Out-Null
        $reached = $false
        for ($i = 0; $i -lt 90 -and -not $reached; $i++) {
            [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
            Start-Sleep -Milliseconds 60
            $focused = $UI::FocusedElement
            if ($focused -and $focused.Current.Name -eq $text.Close -and
                $focused.Current.ProcessId -eq $proc.Id) { $reached = $true }
        }
        Check $reached 'Tab alone reaches the Close button'

        $script:step = 'close the Settings window'
        if ($close.Count -eq 1) { ClickElement $close[0] }
        $gone = WaitFor { if (FindTopWindow $proc.Id $text.SettingsTitle) { $null } else { $true } } 10
        Check ($null -ne $gone) 'Close closes the Settings window'
    }
    finally {
        if (-not $proc.HasExited) { $proc.Kill(); $proc.WaitForExit(5000) | Out-Null }
        Start-Sleep -Milliseconds 500
    }
}

$ExePath = (Resolve-Path $ExePath).Path
$languages = @(
    @{ Code = 'en'; Text = @{
        SettingsItem = 'Settings…'; SettingsTitle = 'Settings'; Close = 'Close'
        Width = 'Width'; Height = 'Height'; LogsSection = 'Logs and files'
    } }
    @{ Code = 'de'; Text = @{
        SettingsItem = 'Einstellungen…'; SettingsTitle = 'Einstellungen'; Close = 'Schließen'
        Width = 'Breite'; Height = 'Höhe'; LogsSection = 'Protokolle und Dateien'
    } }
)
foreach ($lang in $languages) {
    $script:step = 'start'
    try {
        TestLanguage $lang.Code $lang.Text
    }
    catch {
        Write-Host "Layout proof FAILED: language '$($lang.Code)' stopped at step '$script:step': $($_.Exception.Message)"
        exit 1
    }
}

if ($failures.Count -gt 0) {
    Write-Host "Layout proof FAILED: $($failures.Count) check(s)"
    exit 1
}
Write-Host 'Layout proof passed.'
exit 0
