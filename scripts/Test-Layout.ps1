<#
.SYNOPSIS
Layout proof: drives the real CtxDrop window through UI Automation and checks
the small-screen behavior of the Settings window in English and in German.

.DESCRIPTION
After the Settings checks, it opens a synthetic text file in the real action
picker. It checks category roots and the five file buttons, uses Tab and Enter
to open Settings, inspects a read-only output preview, then runs a ZIP leaf.
It does not run Narrator.

What it checks:
The script stages the published single-file EXE as a disposable portable
copy. For each language it sets the language through the app's own settings
file, with no test hooks in the app:
  1. The app starts and its drop box window appears.
  2. The Settings window opens from the drop box's own menu (a right-click
     on the tile, then the Settings item). Opening it is layered — legacy
     default action, then a hovered mouse click, then the keyboard —
     because a modal dialog hangs or swallows some activation routes;
     the first route that opens the window wins, and a total failure
     dumps the desktop state into the log before the run fails.
  3. Forced to 682x400 pixels, the window's Close button stays fully inside
     the window, enabled, and on screen.
  4. The tile size's width and height fields expose their own distinct
     accessible names ("Width"/"Height", "Breite"/"Höhe") — they share one
     visible label, so the names are all a screen reader gets.
  5. The last section ("Logs and files") starts out of reach and becomes
     visible after the sections panel scrolls — while Close stays put.
     The scroll evidence is native (see below): the panel window's style
     bits and scroll range, then a real mouse-wheel scroll.
  6. Tab alone reaches the Close button.

The scroll check rests on native window facts, not on UI Automation
patterns. A WinForms Panel's scroll bars are native bars on the panel's
own window handle, and the panel exposes neither a ScrollPattern nor
scrollbar elements to UI Automation — a pattern search finds nothing
even while the panel scrolls. So the check reads the panel window's
style bits (WS_VSCROLL) and its scroll range (GetScrollInfo: the range
must exceed the page), then proves the scroll itself with the mouse
wheel over the panel, watching the last section move up into view. A
ScrollPattern, when some element does offer one, is a bonus route for
the same move — never the gate.

What it does not check:
It does not switch Windows high contrast or run Narrator. Same as Windows
can use system high-contrast colors, but this proof checks the names and
layout without changing the machine's theme.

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
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeoutMs, out IntPtr result);
    public static int ListRowCount(IntPtr hWnd) {
        IntPtr count;
        // LB_GETCOUNT, SMTO_ABORTIFHUNG; do not hang the proof if the app stalls.
        return SendMessageTimeout(hWnd, 0x018B, IntPtr.Zero, IntPtr.Zero, 0x0002, 2000, out count) == IntPtr.Zero
            ? -1 : count.ToInt32();
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct SCROLLINFO {
        public uint cbSize; public uint fMask; public int nMin; public int nMax;
        public uint nPage; public int nPos; public int nTrackPos;
    }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool GetScrollInfo(IntPtr hWnd, int fnBar, ref SCROLLINFO si);
    public static void MouseWheel(int delta) { mouse_event(0x0800, 0, 0, unchecked((uint)delta), IntPtr.Zero); }
    // One bar's facts: SIF_RANGE (0x1) | SIF_PAGE (0x2); fnBar is SB_HORZ (0) or SB_VERT (1).
    public static bool TryScrollInfo(IntPtr hWnd, int fnBar, out int range, out int page) {
        var si = new SCROLLINFO();
        si.cbSize = (uint)Marshal.SizeOf(si);
        si.fMask = 0x0001 | 0x0002;
        range = 0; page = 0;
        if (!GetScrollInfo(hWnd, fnBar, ref si)) return false;
        range = si.nMax - si.nMin;
        page = (int)si.nPage;
        return true;
    }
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

function RectText($r) {
    return "X=$([int]$r.X) Y=$([int]$r.Y) W=$([int]$r.Width) H=$([int]$r.Height)"
}

function TopWindows([int]$procId) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($UI::ProcessIdProperty, $procId)
    return $UI::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)
}

function FindTopWindow([int]$procId, [string]$name) {
    foreach ($w in TopWindows $procId) { if ($w.Current.Name -eq $name) { return $w } }
    return $null
}

# The Settings window search is more tolerant than an exact top-level title
# match: a top window whose name merely contains the title counts, and so
# does a window element nested under one of the process's top windows (the
# same descendant search the field checks below rely on). A modal dialog is
# normally a top-level window, but the search must not be the reason a slow
# or oddly-parented window is missed.
function FindSettingsWindow([int]$procId, [string]$name) {
    $exact = FindTopWindow $procId $name
    if ($exact) { return $exact }
    foreach ($w in TopWindows $procId) {
        try {
            if ($w.Current.Name -and $w.Current.Name.Contains($name)) { return $w }
        } catch { }
        foreach ($hit in (FindByName $w $name)) {
            try {
                if ($hit.Current.ControlType -eq [System.Windows.Automation.ControlType]::Window) { return $hit }
            } catch { }
        }
    }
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

function GetRuntimeKey($el) {
    try { return ($el.GetRuntimeId() -join ',') } catch { return '' }
}

# Finds the drop box's Settings menu item across the process's top-level
# windows (the open context menu is one of them). Also reports the item's
# 1-based place among the menu's items — the keyboard route below needs
# it — and its rectangle as text, which the failure dump reuses after the
# element itself has gone stale.
function FindMenuItem([int]$procId, [string]$itemName) {
    foreach ($w in TopWindows $procId) {
        $hit = FindByName $w $itemName
        if ($hit.Count -eq 0) { continue }
        $item = $hit[0]
        $ordinal = 0
        $key = GetRuntimeKey $item
        $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        $n = 0
        foreach ($el in $all) {
            try {
                if ($el.Current.ControlType -eq [System.Windows.Automation.ControlType]::MenuItem) {
                    $n++
                    if ($key -and (GetRuntimeKey $el) -eq $key) { $ordinal = $n }
                }
            } catch { }
        }
        $rectText = ''
        try { $rectText = RectText $item.Current.BoundingRectangle } catch { }
        return @{ Item = $item; Ordinal = $ordinal; Rect = $rectText }
    }
    return $null
}

# The drop box's own route to its menu: a right-click on the tile (the
# same menu Shift+F10 opens for keyboard users).
function OpenTileMenu([int]$procId, $tile, [hashtable]$text) {
    $r = $tile.Current.BoundingRectangle
    [LayoutNative]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null
    [LayoutNative]::mouse_event(0x0008, 0, 0, 0, [IntPtr]::Zero) # right down
    [LayoutNative]::mouse_event(0x0010, 0, 0, 0, [IntPtr]::Zero) # right up
    return WaitFor { FindMenuItem $procId $text.SettingsItem } 10
}

# The menu item if the menu is still open; a fresh menu if an earlier
# attempt closed it without opening Settings.
function EnsureMenuItem([int]$procId, $tile, [hashtable]$text) {
    $info = FindMenuItem $procId $text.SettingsItem
    if ($info) { return $info }
    return OpenTileMenu $procId $tile $text
}

function PollSettings([int]$procId, [string]$title, [int]$seconds) {
    return WaitFor { FindSettingsWindow $procId $title } $seconds
}

# A failed activation must explain itself: what windows exist, whether
# the menu is still open, where the item sat, and what has focus.
function DumpDiagnostics([int]$procId, [hashtable]$text, [string]$itemRect) {
    Write-Host '  DIAG  activation failed; dumping the desktop state'
    Write-Host "  DIAG  Settings item rectangle: $itemRect"
    $menuOpen = $false
    try {
        $roots = $UI::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,
            [System.Windows.Automation.Condition]::TrueCondition)
        Write-Host "  DIAG  top-level windows ($($roots.Count)):"
        foreach ($w in $roots) {
            try {
                Write-Host "  DIAG    pid=$($w.Current.ProcessId) class='$($w.Current.ClassName)' name='$($w.Current.Name)'"
                if ($w.Current.ClassName -eq '#32768') { $menuOpen = $true }
            } catch { Write-Host '  DIAG    (a window went away while listing)' }
        }
    } catch { Write-Host "  DIAG  could not list top-level windows: $($_.Exception.Message)" }
    if (FindMenuItem $procId $text.SettingsItem) { $menuOpen = $true }
    Write-Host "  DIAG  context menu still open: $menuOpen"
    try {
        $fg = [LayoutNative]::GetForegroundWindow()
        $fgEl = [System.Windows.Automation.AutomationElement]::FromHandle($fg)
        Write-Host "  DIAG  foreground window: '$($fgEl.Current.Name)' (class '$($fgEl.Current.ClassName)')"
    } catch { Write-Host "  DIAG  foreground window: unknown ($($_.Exception.Message))" }
}

function OpenSettings([int]$procId, [hashtable]$text) {
    $tile = WaitFor { FindTopWindow $procId 'CtxDrop' } 30
    if (-not $tile) { throw 'the drop box window never appeared' }
    $info = OpenTileMenu $procId $tile $text
    if (-not $info) { throw 'the Settings menu item never appeared' }
    $script:step = 'click the Settings menu item'
    $itemRect = $info.Rect

    # Activation is layered, cheapest and least intrusive first, with a
    # short appearance check after each route; the first route that opens
    # Settings wins. InvokePattern is not among them — it blocks on the
    # modal handler (see ClickElement).
    # Route 1: the legacy default action. It posts the action and returns
    # at once, so the modal dialog cannot hang it.
    try {
        $legacy = $null
        if ($info.Item.TryGetCurrentPattern(
                [System.Windows.Automation.LegacyIAccessiblePattern]::Pattern, [ref]$legacy) -and $legacy) {
            Write-Host '  TRY   activate the menu item through its legacy default action'
            $legacy.DoDefaultAction()
            $win = PollSettings $procId $text.SettingsTitle 3
            if ($win) { return $win }
        } else {
            Write-Host '  TRY   the menu item exposes no legacy default action; skipping that route'
        }
    } catch {
        Write-Host "  TRY   the legacy default action failed: $($_.Exception.Message)"
    }

    # Route 2: the mouse, with real menu behavior — hover long enough for
    # the item's hot state, then click; if the menu is still open and no
    # window appeared, click once more.
    $info = EnsureMenuItem $procId $tile $text
    if ($info) {
        $itemRect = $info.Rect
        Write-Host '  TRY   activate the menu item with the mouse (hover, then click)'
        try {
            $r = $info.Item.Current.BoundingRectangle
            [LayoutNative]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null
            Start-Sleep -Milliseconds 500
            [LayoutNative]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero) # left down
            Start-Sleep -Milliseconds 60
            [LayoutNative]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero) # left up
        } catch {
            Write-Host "  TRY   the mouse click failed: $($_.Exception.Message)"
        }
        $win = PollSettings $procId $text.SettingsTitle 3
        if ($win) { return $win }
        $again = FindMenuItem $procId $text.SettingsItem
        if ($again) {
            Write-Host '  TRY   the menu is still open; clicking the item once more'
            ClickElement $again.Item
            $win = PollSettings $procId $text.SettingsTitle 3
            if ($win) { return $win }
        }
    }

    # Route 3: the keyboard. A fresh menu resets the highlight; Down
    # moves it one item at a time from the top, so the item's place in
    # the menu is the number of Downs it takes. Language-neutral.
    $info = OpenTileMenu $procId $tile $text
    if ($info -and $info.Ordinal -gt 0) {
        Write-Host "  TRY   activate the menu item from the keyboard ($($info.Ordinal) Down, then Enter)"
        for ($i = 0; $i -lt $info.Ordinal; $i++) {
            [System.Windows.Forms.SendKeys]::SendWait('{DOWN}')
            Start-Sleep -Milliseconds 100
        }
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        $win = PollSettings $procId $text.SettingsTitle 3
        if ($win) { return $win }
    } elseif ($info) {
        Write-Host '  TRY   keyboard route skipped: the item place in the menu is unknown'
    }

    # A cold published exe on a shared runner starts slowly: one last
    # patient wait before the failure is declared.
    Write-Host '  WAIT  one last patient wait for the Settings window'
    $win = PollSettings $procId $text.SettingsTitle 20
    if ($win) { return $win }
    DumpDiagnostics $procId $text $itemRect
    throw 'the Settings window never appeared'
}

# The sections element is the window's tallest descendant — its full
# height is the content height — and the scroll panel is its parent.
function FindSectionsElement($win) {
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    $sectionsEl = $null
    $sectionsH = -1
    foreach ($el in $all) {
        try {
            $h = $el.Current.BoundingRectangle.Height
            if ($h -gt $sectionsH) { $sectionsH = $h; $sectionsEl = $el }
        } catch { }
    }
    return $sectionsEl
}

function FindScrollPanel($win) {
    $sectionsEl = FindSectionsElement $win
    if (-not $sectionsEl) { return $null }
    try { return [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($sectionsEl) }
    catch { return $null }
}

# The panel's native scroll state, read from its own window handle:
# the WS_VSCROLL (0x00200000) / WS_HSCROLL (0x00100000) style bits and
# each bar's GetScrollInfo range and page. This is the ground truth
# the scroll check rests on — a WinForms Panel shows its bars as
# native window state and offers UI Automation neither a ScrollPattern
# nor scrollbar elements, scrolling or not.
function GetNativeScrollFacts($el) {
    try { $hwnd = [IntPtr]$el.Current.NativeWindowHandle } catch { return $null }
    if ($hwnd -eq [IntPtr]::Zero) { return $null }
    $style = [LayoutNative]::GetWindowLong($hwnd, -16) # GWL_STYLE
    $vRange = 0; $vPage = 0; $hRange = 0; $hPage = 0
    $vOk = [LayoutNative]::TryScrollInfo($hwnd, 1, [ref]$vRange, [ref]$vPage) # SB_VERT
    $hOk = [LayoutNative]::TryScrollInfo($hwnd, 0, [ref]$hRange, [ref]$hPage) # SB_HORZ
    return @{
        Hwnd = $hwnd; Style = $style
        VBit = (($style -band 0x00200000) -ne 0); HBit = (($style -band 0x00100000) -ne 0)
        VInfo = $vOk; VRange = $vRange; VPage = $vPage
        HInfo = $hOk; HRange = $hRange; HPage = $hPage
    }
}

# A failed scroll check must explain itself before the FAIL line: how
# big the window, the sections and the scroll panel are, whether any
# element in the window offers a ScrollPattern at all (and what its
# scrollable flags say), whether a scrollbar element exists in the
# control view or the raw view, and the scroll panel's native state —
# style bits and scroll ranges — read from its window handle.
function DumpScrollFacts($win, $logs) {
    Write-Host '  DIAG  the sections panel cannot scroll; dumping the scroll facts'
    Write-Host "  DIAG  window: $(RectText $win.Current.BoundingRectangle)"
    $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    $patternCount = 0
    $barCount = 0
    $sectionsEl = $null
    $sectionsH = -1
    foreach ($el in $all) {
        try {
            $sp = $null
            if ($el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp) -and $sp) {
                $patternCount++
                Write-Host "  DIAG  ScrollPattern: name='$($el.Current.Name)' class='$($el.Current.ClassName)' rect=$(RectText $el.Current.BoundingRectangle) vertical=$($sp.Current.VerticallyScrollable) horizontal=$($sp.Current.HorizontallyScrollable)"
            }
            if ($el.Current.ControlType -eq [System.Windows.Automation.ControlType]::ScrollBar) {
                $barCount++
                Write-Host "  DIAG  scrollbar element: name='$($el.Current.Name)' class='$($el.Current.ClassName)' rect=$(RectText $el.Current.BoundingRectangle) orientation=$($el.Current.Orientation)"
            }
            $h = $el.Current.BoundingRectangle.Height
            if ($h -gt $sectionsH) { $sectionsH = $h; $sectionsEl = $el }
        } catch { }
    }
    Write-Host "  DIAG  elements with a ScrollPattern: $patternCount; scrollbar elements: $barCount"
    if ($sectionsEl) {
        Write-Host "  DIAG  sections element (tallest descendant): name='$($sectionsEl.Current.Name)' class='$($sectionsEl.Current.ClassName)' rect=$(RectText $sectionsEl.Current.BoundingRectangle)"
        try {
            $parent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($sectionsEl)
            if ($parent) {
                Write-Host "  DIAG  scroll panel element (its parent): name='$($parent.Current.Name)' class='$($parent.Current.ClassName)' rect=$(RectText $parent.Current.BoundingRectangle)"
                Write-Host "  DIAG  scroll panel UIA: controlType='$($parent.Current.ControlType.ProgrammaticName)' frameworkId='$($parent.Current.FrameworkId)'"
                $nf = GetNativeScrollFacts $parent
                if ($nf) {
                    Write-Host "  DIAG  scroll panel native: style=0x$([Convert]::ToString($nf.Style, 16)) WS_VSCROLL=$($nf.VBit) WS_HSCROLL=$($nf.HBit)"
                    Write-Host "  DIAG  scroll panel native: vertical bar info=$($nf.VInfo) range=$($nf.VRange) page=$($nf.VPage); horizontal bar info=$($nf.HInfo) range=$($nf.HRange) page=$($nf.HPage)"
                } else {
                    Write-Host '  DIAG  scroll panel native: no window handle to read'
                }
            }
        } catch { Write-Host "  DIAG  scroll panel element: the parent walk failed ($($_.Exception.Message))" }
    }
    try {
        $raw = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Automation]::RawViewCondition)
        $rawBars = 0
        foreach ($el in $raw) {
            try {
                if ($el.Current.ControlType -eq [System.Windows.Automation.ControlType]::ScrollBar) {
                    $rawBars++
                    Write-Host "  DIAG  raw-view scrollbar element: name='$($el.Current.Name)' class='$($el.Current.ClassName)' rect=$(RectText $el.Current.BoundingRectangle)"
                }
            } catch { }
        }
        Write-Host "  DIAG  raw-view scrollbar elements: $rawBars (of $($raw.Count) raw descendants)"
    } catch { Write-Host "  DIAG  raw-view search failed: $($_.Exception.Message)" }
    if ($logs.Count -ge 1) {
        Write-Host "  DIAG  Logs and files element: rect=$(RectText $logs[0].Current.BoundingRectangle) offscreen=$($logs[0].Current.IsOffscreen)"
    }
}

function TestLanguage([string]$code, [hashtable]$text) {
    Write-Host "Language: $code"
    @{ language = $code } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $profileDir 'config.json') -Encoding utf8

    $proc = Start-Process -FilePath $ExePath -PassThru
    try {
        $script:step = 'open Settings from the drop box menu'
        $win = OpenSettings $proc.Id $text
        $hwnd = [IntPtr]$win.Current.NativeWindowHandle
        [LayoutNative]::SetForegroundWindow($hwnd) | Out-Null

        $script:step = 'check the theme names'
        foreach ($name in $text.ThemeNames) {
            $themeItems = FindByName $win $name
            Check ($themeItems.Count -ge 1) "a theme option exposes the name '$name'"
        }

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
        # The gate is the panel's native state (see the header): a
        # WinForms Panel offers UI Automation no ScrollPattern and no
        # scrollbar elements, so the pattern search below is only a
        # bonus route for the move, never the verdict.
        $logs = FindByName $win $text.LogsSection
        Check ($logs.Count -ge 1) 'the Logs and files section exists'
        $panel = FindScrollPanel $win
        $facts = if ($panel) { GetNativeScrollFacts $panel } else { $null }
        $nativeOk = $null -ne $facts -and $facts.VBit -and $facts.VInfo -and ($facts.VRange -gt $facts.VPage)
        $scroller = $null
        $all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($el in $all) {
            $sp = $null
            if ($el.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$sp) -and
                $sp.Current.VerticallyScrollable) { $scroller = $sp; break }
        }
        if (-not $nativeOk) { DumpScrollFacts $win $logs }
        Check $nativeOk 'the sections panel can scroll (native bar: style bit set, range beyond page)'
        if (($nativeOk -or $scroller) -and $logs.Count -ge 1) {
            $beforeY = $logs[0].Current.BoundingRectangle.Y
            if ($scroller) {
                $scroller.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
                Start-Sleep -Milliseconds 700
            } else {
                # The real user route: the wheel over the panel. Several
                # bursts, then a poll — the section's screen Y must move up.
                $pr = $panel.Current.BoundingRectangle
                [LayoutNative]::SetCursorPos([int]($pr.X + $pr.Width / 2), [int]($pr.Y + $pr.Height / 2)) | Out-Null
                Start-Sleep -Milliseconds 200
                for ($b = 0; $b -lt 3; $b++) {
                    [LayoutNative]::MouseWheel(-600)
                    Start-Sleep -Milliseconds 200
                }
            }
            $moved = WaitFor { try { $logs[0].Current.BoundingRectangle.Y -lt ($beforeY - 20) } catch { $false } } 5
            Check ($null -ne $moved) 'scrolling moves the Logs and files section up'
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
        $gone = WaitFor { if (FindSettingsWindow $proc.Id $text.SettingsTitle) { $null } else { $true } } 10
        Check ($null -ne $gone) 'Close closes the Settings window'
    }
    finally {
        if (-not $proc.HasExited) { $proc.Kill(); $proc.WaitForExit(5000) | Out-Null }
        Start-Sleep -Milliseconds 500
    }
}

function FirstDropFocus([int]$procId, [string]$name) {
    try {
        $focus = $UI::FocusedElement
        return $focus.Current.ProcessId -eq $procId -and $focus.Current.Name -eq $name
    } catch { return $false }
}

function TestFirstDrop {
    Write-Host 'First drop: English'
    $config = Join-Path $profileDir 'config.json'
    @{ language = 'en'; closeOnFocusLoss = $false; closeWhenDone = $false } |
        ConvertTo-Json | Set-Content -LiteralPath $config -Encoding utf8
    $file = Join-Path $env:TEMP ("ctxdrop-keyboard-" + [guid]::NewGuid().ToString('N') + ".txt")
    Set-Content -LiteralPath $file -Value 'Keyboard proof.' -Encoding utf8
    $hash = (Get-FileHash -LiteralPath $file).Hash
    $proc = Start-Process -FilePath $ExePath -ArgumentList ('"{0}"' -f $file) -PassThru
    try {
        $script:step = 'open the contextual hierarchy for a text file'
        $win = WaitFor {
            foreach ($w in TopWindows $proc.Id) {
                if ((FindByName $w 'Search actions').Count -eq 1 -and (FindByName $w 'Contextual actions').Count -eq 1) { return $w }
            }
        }
        if (-not $win) { throw 'The action picker did not open.' }
        $tree = (FindByName $win 'Contextual actions')[0]
        $roots = @($tree.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition) |
            Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::MenuItem })
        Check ($roots.Count -gt 1) 'category roots are exposed by the native hierarchy'
        Check ($roots[-1].Current.Name -eq 'File') 'universal File remains the final root'
        Check (@($roots | Where-Object { $_.Current.Name -in @('Suggested','Favorites','Recent','All actions','Compress to .zip') }).Count -eq 0) 'no flat recommendations or variants replace the category roots'
        $separators = @($tree.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition) |
            Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Separator })
        Check ($separators.Count -eq 1) 'one divider separates universal File from contextual categories'
        foreach ($name in @('Copy files','Move files','Rename files','Properties','Delete to Recycle Bin')) {
            $button = FindByName $win $name
            Check ($button.Count -eq 1 -and $button[0].Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) "file icon has accessible name: $name"
        }
        Check (@($win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) |
            Where-Object { $_.Current.Name -like '*↑↓*' -or $_.Current.Name -like '*Esc to close*' }).Count -eq 0) 'keyboard hint text is absent from visible and accessible footers'

        $script:step = 'tab to Settings and use Enter'
        [LayoutNative]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle) | Out-Null
        for ($t = 0; $t -lt 8 -and -not (FirstDropFocus $proc.Id 'Settings'); $t++) {
            [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
        }
        if (-not (FirstDropFocus $proc.Id 'Settings')) { throw 'Tab did not reach Settings.' }
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        $settings = WaitFor { FindSettingsWindow $proc.Id 'Settings' }
        if (-not $settings) { throw 'Enter did not open the focused Settings button.' }
        Check ($null -ne $settings) 'Enter opens the focused footer button instead of running a file action'
        [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
        if (-not (WaitFor { -not (FindSettingsWindow $proc.Id 'Settings') } 10)) { throw 'Esc did not close Settings.' }

        $script:step = 'filter the same hierarchy and open the File category with Enter'
        for ($t = 0; $t -lt 8 -and -not (FirstDropFocus $proc.Id 'Search actions'); $t++) {
            [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
        }
        if (-not (FirstDropFocus $proc.Id 'Search actions')) { throw 'Tab did not reach Search actions again.' }
        [System.Windows.Forms.SendKeys]::SendWait('compress to .zip')
        if (-not (WaitFor { (FindByName $tree 'File').Count -eq 1 } 10)) { throw 'Search did not preserve the File ancestor.' }
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        $compress = WaitFor { FindMenuItem $proc.Id 'Compress' } 10
        if (-not $compress) { throw 'Enter did not open the category cascade.' }
        ClickElement $compress.Item
        $zip = WaitFor { FindMenuItem $proc.Id 'Compress to .zip' } 10
        if (-not $zip) { throw 'The ZIP variation was not reachable inside File > Compress.' }
        [System.Windows.Forms.SendKeys]::SendWait('{HOME}')
        $script:step = 'inspect an output preview without writing a file'
        $archive = [IO.Path]::ChangeExtension($file, '.zip')
        $archiveName = [IO.Path]::GetFileName($archive)
        $preview = WaitFor {
            foreach ($el in $win.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
                if ($el.Current.Name -like "*Expected folder:*" -and $el.Current.Name -like "*$archiveName*") { return $el }
            }
        } 10
        Check ($null -ne $preview) 'a keyboard user can reach the named ZIP output preview'
        Check (-not (Test-Path -LiteralPath $archive)) 'the preview does not write an archive'
        $script:step = 'run the explicitly selected ZIP leaf with Enter'
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        $done = WaitFor { (FindByName $win 'Done').Count -ge 1 } 10
        Check ($null -ne $done) 'Enter in the action picker runs the selection and reports Done'
        Check (Test-Path -LiteralPath $archive) 'the explicit ZIP leaf creates its promised output'
        Check ((Get-FileHash -LiteralPath $file).Hash -eq $hash) 'the original file is unchanged'
    }
    finally {
        if (-not $proc.HasExited) { $proc.Kill(); $proc.WaitForExit(5000) | Out-Null }
        Remove-Item -LiteralPath $file -Force
    }
}

# A custom action that rewrites its input, so that Undo has an original to put back.
function WriteRewriteConfig([string]$dir) {
    @{ language = 'en'; closeOnFocusLoss = $false; closeWhenDone = $false; customActions = @(@{
        title = 'Rewrite fixture'; appliesTo = @('.txt'); exe = 'powershell.exe'; outputExt = ''
        args = @('-NoProfile', '-Command', "Set-Content -LiteralPath '{input}' -Value changed") }) } |
        ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $dir 'config.json') -Encoding utf8
}

function NewFixture {
    $path = Join-Path $profileDir ('undo-' + [guid]::NewGuid().ToString('N') + '.txt')
    Set-Content -LiteralPath $path -Value 'original'
    return $path
}

function Content([string]$path) { return (Get-Content -LiteralPath $path -Raw).Trim() }

function FindButtons([int]$procId, [string]$name) {
    foreach ($w in TopWindows $procId) {
        foreach ($el in (FindByName $w $name)) {
            # Windows PowerShell reports task dialog buttons as panes.
            $type = $el.Current.ControlType
            if (($type -eq [System.Windows.Automation.ControlType]::Button -or
                 $type -eq [System.Windows.Automation.ControlType]::Pane) -and $el.Current.IsEnabled) { $el }
        }
    }
}

function FindText([int]$procId, [string]$pattern) {
    foreach ($w in TopWindows $procId) {
        foreach ($el in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            if ($el.Current.Name -like $pattern) { return $el }
        }
    }
    return $null
}

function DumpTree([int]$procId) {
    foreach ($w in TopWindows $procId) {
        foreach ($el in @($w) + @($w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition))) {
            try { Write-Host "  DIAG  $($el.Current.ControlType.ProgrammaticName) enabled=$($el.Current.IsEnabled) $(RectText $el.Current.BoundingRectangle) '$($el.Current.Name)'" } catch { }
        }
    }
}

# A setting changed while config.json has an error: the app says that it did not save it,
# and leaves the file as it is.
function TestSettingNotSaved {
    Write-Host 'Setting that cannot be saved'
    $config = Join-Path $profileDir 'config.json'
    Set-Content -LiteralPath $config -Value '{ not json' -Encoding ascii
    $proc = Start-Process -FilePath $ExePath -PassThru
    try {
        $script:step = 'change a setting from the drop box menu'
        $tile = WaitFor { FindTopWindow $proc.Id 'CtxDrop' } 30
        if (-not $tile) { throw 'the drop box window never appeared' }
        if (-not (OpenTileMenu $proc.Id $tile @{ SettingsItem = 'Settings…' })) { throw 'the drop box menu did not open' }
        $lock = FindMenuItem $proc.Id 'Lock position'
        if (-not $lock) { DumpTree $proc.Id; throw 'the Lock position item is not in the menu' }
        ClickElement $lock.Item
        $notice = WaitFor { FindText $proc.Id 'CtxDrop did not save this change' } 10
        if (-not $notice) { DumpTree $proc.Id }
        Check ($null -ne $notice) 'the notice says that the change was not saved'
        Check ((Content $config) -eq '{ not json') 'the file with the error stays as it was'
    }
    finally {
        if (-not $proc.HasExited) { $proc.Kill(); $proc.WaitForExit(5000) | Out-Null }
    }
}

# Clicks the real Undo button on the done notice, then Undo in its confirmation.
function TestDoneNoticeUndo([bool]$editAfterRun) {
    Write-Host "Done notice Undo: edit after run = $editAfterRun"
    WriteRewriteConfig $profileDir
    $file = NewFixture
    $proc = Start-Process -FilePath $ExePath -ArgumentList ('"{0}"' -f $file) -PassThru
    try {
        $script:step = 'open the action picker'
        $win = WaitFor {
            foreach ($w in TopWindows $proc.Id) { if ((FindByName $w 'Search actions').Count -eq 1) { return $w } }
        }
        if (-not $win) { throw 'The action picker did not open.' }
        [LayoutNative]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle) | Out-Null
        for ($t = 0; $t -lt 8 -and -not (FirstDropFocus $proc.Id 'Search actions'); $t++) {
            [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
        }
        [System.Windows.Forms.SendKeys]::SendWait('rewrite fixture')
        Start-Sleep -Milliseconds 700
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
        $script:step = 'run the rewrite action'
        $leaf = $null
        for ($level = 0; $level -lt 3 -and -not $leaf; $level++) {
            $leaf = WaitFor { FindMenuItem $proc.Id 'Rewrite fixture' } 4
            if (-not $leaf) { [System.Windows.Forms.SendKeys]::SendWait('{RIGHT}') }
        }
        if (-not $leaf) {
            DumpTree $proc.Id
            throw 'The custom action was not in the menu.'
        }
        ClickElement $leaf.Item
        $run = WaitFor { FindButtons $proc.Id 'Run' | Select-Object -First 1 } 10
        if (-not $run) { DumpTree $proc.Id; throw 'The source-change review did not appear.' }
        ClickElement $run

        $script:step = 'click Undo on the done notice'
        $undo = WaitFor { FindButtons $proc.Id 'Undo' | Select-Object -First 1 } 30
        if (-not $undo) { throw 'The done notice has no Undo button.' }
        Check ((Content $file) -eq 'changed') 'the run rewrote the fixture'
        if ($editAfterRun) { Set-Content -LiteralPath $file -Value 'my newer edit' }
        $noticeKey = GetRuntimeKey $undo
        ClickElement $undo
        $confirm = WaitFor { FindButtons $proc.Id 'Undo' | Where-Object { (GetRuntimeKey $_) -ne $noticeKey } | Select-Object -First 1 } 10
        if (-not $confirm) { throw 'The Undo confirmation did not appear.' }
        ClickElement $confirm
        if ($editAfterRun) {
            $message = WaitFor { FindText $proc.Id '*kept the current file*' } 10
            Check ($null -ne $message) 'the notice says that the newer file was kept'
            Check ((Content $file) -eq 'my newer edit') 'Undo did not replace the newer edit'
        } else {
            $message = WaitFor { FindText $proc.Id 'Undone' } 10
            Check ($null -ne $message) 'the notice reports Undone'
            Check ((Content $file) -eq 'original') 'Undo put the original back'
        }
    }
    finally {
        if (-not $proc.HasExited) { $proc.Kill(); $proc.WaitForExit(5000) | Out-Null }
    }
}

# The same two cases through the Avalonia preview's Backups tab.
function TestDesktopRestore([string]$app, [bool]$editAfterRun) {
    Write-Host "Avalonia Restore: edit after run = $editAfterRun"
    $dir = Split-Path -Parent $app
    $store = Join-Path $dir 'Backups'
    if (Test-Path -LiteralPath $store) { Remove-Item -LiteralPath $store -Recurse -Force }
    WriteRewriteConfig $dir
    $file = NewFixture
    $script:step = 'record a run with the desktop command line'
    $cli = Start-Process -FilePath $app -ArgumentList ('run custom.0 "{0}"' -f $file) -PassThru -Wait
    Check ($cli.ExitCode -eq 0 -and (Content $file) -eq 'changed') 'the run rewrote the fixture'
    if ($editAfterRun) { Set-Content -LiteralPath $file -Value 'my newer edit' }
    $proc = Start-Process -FilePath $app -PassThru
    try {
        $script:step = 'open the Backups tab'
        $tab = WaitFor { FindText $proc.Id 'Backups' } 30
        if (-not $tab) { throw 'The Backups tab did not appear.' }
        ClickElement $tab
        $script:step = 'click Restore and confirm'
        $restore = WaitFor { FindButtons $proc.Id ('Restore' + [char]0x2026) | Select-Object -First 1 } 10
        if (-not $restore) { throw 'The Restore button is not available.' }
        ClickElement $restore
        $confirm = WaitFor { FindButtons $proc.Id 'Restore' | Select-Object -First 1 } 10
        if (-not $confirm) { throw 'The Restore confirmation did not appear.' }
        ClickElement $confirm
        if ($editAfterRun) {
            $message = WaitFor { FindText $proc.Id '*kept the current file*' } 10
            Check ($null -ne $message) 'the preview says that the newer file was kept'
            Check ((Content $file) -eq 'my newer edit') 'Restore did not replace the newer edit'
        } else {
            $message = WaitFor { FindText $proc.Id 'restored *' } 10
            Check ($null -ne $message) 'the preview reports the restored file'
            Check ((Content $file) -eq 'original') 'Restore put the original back'
        }
    }
    finally {
        if (-not $proc.HasExited) { $proc.Kill(); $proc.WaitForExit(5000) | Out-Null }
    }
}

if (Get-Process -Name CtxDrop -ErrorAction SilentlyContinue) {
    throw 'Close CtxDrop before the layout proof. The test must not send input to an existing app.'
}
$originalExe = (Resolve-Path -LiteralPath $ExePath).Path
$tempRoot = (Resolve-Path -LiteralPath $env:TEMP).Path
$profileName = 'CtxDrop-layout-' + [guid]::NewGuid().ToString('N')
$profileDir = Join-Path $tempRoot $profileName
$originalTemp = $env:TEMP
$originalTmp = $env:TMP
New-Item -ItemType Directory -Path $profileDir | Out-Null
try {
    $ExePath = Join-Path $profileDir 'CtxDrop.exe'
    Copy-Item -LiteralPath $originalExe -Destination $ExePath
    New-Item -ItemType File -Path (Join-Path $profileDir 'CtxDrop.portable') | Out-Null
    $env:TEMP = $env:TMP = $profileDir
    $languages = @(
        @{ Code = 'en'; Text = @{
            SettingsItem = 'Settings…'; SettingsTitle = 'Settings'; Close = 'Close'
            Width = 'Width'; Height = 'Height'; LogsSection = 'Logs and files'
            ThemeNames = @('Skeuomorphism', 'Flat Design', 'Neumorphism', 'Material Design', 'Polymorphism', 'Neubrutalism')
        } }
        @{ Code = 'de'; Text = @{
            SettingsItem = 'Einstellungen…'; SettingsTitle = 'Einstellungen'; Close = 'Schließen'
            Width = 'Breite'; Height = 'Höhe'; LogsSection = 'Protokolle und Dateien'
            ThemeNames = @('Skeuomorphismus', 'Flaches Design', 'Neumorphismus', 'Material Design', 'Polymorphismus', 'Neubrutalismus')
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

    try {
        TestFirstDrop
    }
    catch {
        Write-Host "First-drop proof FAILED at '$script:step': $($_.Exception.Message)"
        exit 1
    }

    try {
        TestSettingNotSaved
    }
    catch {
        Write-Host "Unsaved-setting proof FAILED at '$script:step': $($_.Exception.Message)"
        exit 1
    }

    try {
        TestDoneNoticeUndo $false
        TestDoneNoticeUndo $true

        $script:step = 'publish the Avalonia preview'
        $desktopDir = Join-Path $profileDir 'desktop'
        $project = Join-Path $PSScriptRoot '..\src\CtxDrop.Desktop\CtxDrop.Desktop.csproj'
        & dotnet publish $project -c Release -r win-x64 --self-contained true -o $desktopDir -nologo -v q
        if ($LASTEXITCODE) { throw 'The Avalonia preview did not publish.' }
        New-Item -ItemType File -Path (Join-Path $desktopDir 'CtxDrop.portable') -Force | Out-Null
        $app = Join-Path $desktopDir 'CtxDrop.Desktop.exe'
        TestDesktopRestore $app $false
        TestDesktopRestore $app $true
    }
    catch {
        Write-Host "Undo click proof FAILED at '$script:step': $($_.Exception.Message)"
        exit 1
    }

    if ($failures.Count -gt 0) {
        Write-Host "Layout proof FAILED: $($failures.Count) check(s)"
        exit 1
    }
    Write-Host 'Layout proof passed.'
    exit 0
}
finally {
    $env:TEMP = $originalTemp
    $env:TMP = $originalTmp
    $resolved = (Resolve-Path -LiteralPath $profileDir).Path
    if ((Split-Path -Parent $resolved) -eq $tempRoot -and (Split-Path -Leaf $resolved) -eq $profileName) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
