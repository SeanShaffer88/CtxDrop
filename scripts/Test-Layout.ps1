<#
.SYNOPSIS
Proves the real Settings sidebar and contextual action menu in an owned,
disposable portable application. English and German use 784x500 and 784x430.

.DESCRIPTION
Settings checks select all six native sidebar pages and every actual visible
subpage selector. They retain theme names, distinct Width/Height accessibility,
Files log/no-log state, contained controls, no active scrolling, pinned Close,
Tab access and real dismissal. No Windows theme or display setting is changed.

The remaining proof retains contextual roots, file buttons, footer Enter,
read-only ZIP output preview, explicit ZIP execution, original-file hashing,
unsaved-setting notice and Undo/Restore behavior. It does not run Narrator.

Known transient UIA reads after window transitions may reacquire the owned
process root at most three times, with a two-second recovery scheduling budget.
This cannot cancel a blocked COM call; the outer CI deadline remains in force.
Actions, assertions and other errors are not retried by this read recovery.

UIA requires STA. A non-STA invocation retains the existing Windows PowerShell
5.1 -STA child route. Do not run this interactive proof on the user's desktop.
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

# Read recovery is limited to known transient provider failures after a window
# transition. Every attempt reacquires the owned root. No action or assertion
# is executed by this helper; a blocked COM call remains under the CI deadline.
function ReadOwnedTransition([int]$procId, [scriptblock]$read, [string]$context) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $lastFailure = $null
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        if ($attempt -gt 1 -and $clock.ElapsedMilliseconds -ge 2000) { throw $lastFailure }
        $owned = [Diagnostics.Process]::GetProcessById($procId)
        try {
            if ($owned.HasExited -or $owned.MainModule.FileName -ne $ExePath) { throw 'The owned process exited or its executable changed.' }
        }
        finally { $owned.Dispose() }
        if ($attempt -gt 1 -and $clock.ElapsedMilliseconds -ge 2000) { throw $lastFailure }
        try { return (& $read) }
        catch {
            $lastFailure = $_
            $cause = $_.Exception.GetBaseException()
            $transient = $cause -is [System.Windows.Automation.ElementNotAvailableException] -or
                ($cause -is [Runtime.InteropServices.COMException] -and
                    ($cause.HResult -eq -2147220991 -or $cause.HResult -eq -2147467259))
            if (-not $transient -or $attempt -ge 3 -or $clock.ElapsedMilliseconds -ge 2000) { throw }
            Write-Host ("  READ  {0}: fresh-root retry {1}/3, HRESULT=0x{2:X8}" -f $context, ($attempt + 1), $cause.HResult)
            Start-Sleep -Milliseconds 100
        }
    }
}

function GetSettingsState([int]$procId, [hashtable]$text) {
    return ReadOwnedTransition $procId {
        $window = FindSettingsWindow $procId $text.SettingsTitle
        if (-not $window) { throw 'The owned Settings window is absent.' }
        if ($window.Current.ProcessId -ne $procId) { throw 'Settings belongs to another process.' }
        return @{ Window = $window; All = @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)) }
    } 'Settings transition'
}

function GetActionState([int]$procId, [string]$requiredTreeItem = '') {
    return ReadOwnedTransition $procId {
        foreach ($window in TopWindows $procId) {
            if ($window.Current.ProcessId -ne $procId) { throw 'Action window ownership changed.' }
            $search = FindByName $window 'Search actions'
            $trees = FindByName $window 'Contextual actions'
            if ($search.Count -eq 1 -and $trees.Count -eq 1) {
                if ($requiredTreeItem -and (FindByName $trees[0] $requiredTreeItem).Count -ne 1) { return $null }
                return @{ Window = $window; Tree = $trees[0] }
            }
        }
        return $null
    } 'action-picker transition'
}

function VisibleNamed($state, [string]$name) {
    return @($state.All | Where-Object {
        $_.Current.Name -eq $name -and -not $_.Current.IsOffscreen -and
        $_.Current.BoundingRectangle.Width -gt 0 -and $_.Current.BoundingRectangle.Height -gt 0
    })
}

function Inside($inner, $outer) {
    return $inner.X -ge $outer.X -and $inner.Y -ge $outer.Y -and
        $inner.X + $inner.Width -le $outer.X + $outer.Width + 1 -and
        $inner.Y + $inner.Height -le $outer.Y + $outer.Height + 1
}

function SettingsNavigation($state, [hashtable]$text) {
    $lists = @(VisibleNamed $state $text.Pages | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::List })
    if ($lists.Count -ne 1) { throw 'The named Settings sidebar is missing or ambiguous.' }
    $items = @($lists[0].FindAll([System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
            $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem })
    if ($items.Count -ne 6) { throw 'The Settings sidebar does not expose exactly six pages.' }
    for ($index = 0; $index -lt 6; $index++) {
        if ($items[$index].Current.Name -ne $text.PageNames[$index]) { throw 'Settings page order or localization differs.' }
        if ($items[$index].Current.IsOffscreen -or -not (Inside $items[$index].Current.BoundingRectangle $lists[0].Current.BoundingRectangle)) {
            throw 'A Settings sidebar page is clipped or off screen.'
        }
    }
    return $items
}

function SelectSettingsPage([int]$procId, [hashtable]$text, [int]$index) {
    $state = GetSettingsState $procId $text
    $items = @(SettingsNavigation $state $text)
    $selection = $null
    if (-not $items[$index].TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selection)) {
        throw 'A sidebar page lacks native selection semantics.'
    }
    $selection.Select() # one action, outside read recovery
    Start-Sleep -Milliseconds 100 # allow the posted WinForms layout to settle
    $state = GetSettingsState $procId $text
    $items = @(SettingsNavigation $state $text)
    $selected = $null
    if (-not $items[$index].TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selected) -or -not $selected.Current.IsSelected) {
        throw 'The requested Settings page was not selected.'
    }
    return $state
}

function SettingsSlices($state) {
    $items = @($state.All | Where-Object {
        $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::RadioButton -and
        -not $_.Current.IsOffscreen -and $_.Current.BoundingRectangle.Width -gt 0 -and
        $_.Current.Name -match '\((\d+)/(\d+)\)$'
    })
    if ($items.Count -eq 0) { return @() }
    $ordered = @($items | Sort-Object { [int]([regex]::Match($_.Current.Name, '\((\d+)/(\d+)\)$').Groups[1].Value) })
    $parentKey = ''
    for ($index = 0; $index -lt $ordered.Count; $index++) {
        $match = [regex]::Match($ordered[$index].Current.Name, '\((\d+)/(\d+)\)$')
        if ([int]$match.Groups[1].Value -ne $index + 1 -or [int]$match.Groups[2].Value -ne $ordered.Count) {
            throw 'The visible subpage selector is incomplete or ambiguous.'
        }
        $key = GetRuntimeKey ([System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($ordered[$index]))
        if (-not $key -or ($parentKey -and $key -ne $parentKey)) { throw 'Subpage selector parent is ambiguous.' }
        $parentKey = $key
    }
    return $ordered
}

function CheckSettingsSurface($state, [int]$procId, [hashtable]$text, [string]$context) {
    $windowRect = $state.Window.Current.BoundingRectangle
    $close = @(VisibleNamed $state $text.Close | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button })
    Check ($close.Count -eq 1) "$context has exactly one visible Close button"
    if ($close.Count -eq 1) { Check ($close[0].Current.IsEnabled -and (Inside $close[0].Current.BoundingRectangle $windowRect)) "$context keeps Close enabled and contained" }
    $scrolling = @(); $clipped = @(); $nativePanels = 0
    foreach ($element in $state.All) {
        if ($element.Current.ProcessId -ne $procId) { throw 'A Settings descendant belongs to another process.' }
        $rect = $element.Current.BoundingRectangle
        if ($element.Current.IsOffscreen -or $rect.Width -le 0 -or $rect.Height -le 0) { continue }
        $type = $element.Current.ControlType
        if ($type -eq [System.Windows.Automation.ControlType]::ScrollBar) { $scrolling += $element.Current.Name }
        # Native WinForms panels, not closed combo/edit/spinner internals.
        if ($element.Current.ClassName -like 'WindowsForms10.Window*') {
            $facts = GetNativeScrollFacts $element
            if ($facts) { $nativePanels++ }
            if ($facts -and ($facts.VBit -or $facts.HBit -or
                ($facts.VInfo -and $facts.VPage -gt 0 -and $facts.VRange -gt $facts.VPage) -or
                ($facts.HInfo -and $facts.HPage -gt 0 -and $facts.HRange -gt $facts.HPage))) { $scrolling += $element.Current.Name }
        }
        if ($type -in @([System.Windows.Automation.ControlType]::Button, [System.Windows.Automation.ControlType]::RadioButton,
            [System.Windows.Automation.ControlType]::CheckBox, [System.Windows.Automation.ControlType]::ComboBox,
            [System.Windows.Automation.ControlType]::Edit, [System.Windows.Automation.ControlType]::Spinner,
            [System.Windows.Automation.ControlType]::Text)) {
            if (-not (Inside $rect $windowRect)) { $clipped += $element.Current.Name }
            $parent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($element)
            if ($parent -and $parent.Current.ClassName -like 'WindowsForms10.Window*' -and
                -not (Inside $rect $parent.Current.BoundingRectangle)) { $clipped += $element.Current.Name }
        }
    }
    Check ($scrolling.Count -eq 0) "$context has no active horizontal or vertical scroll range"
    Check ($nativePanels -gt 0) "$context reads native panel scroll facts"
    Check ($clipped.Count -eq 0) "$context keeps visible controls contained ($($clipped -join ', '))"
}

function TestLanguage([string]$code, [hashtable]$text) {
    Write-Host "Language: $code"
    @{ language = $code } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $profileDir 'config.json') -Encoding utf8
    $proc = Start-Process -FilePath $ExePath -PassThru
    try {
        $script:step = 'open Settings from the drop box menu'
        $window = OpenSettings $proc.Id $text
        $hwnd = [IntPtr]$window.Current.NativeWindowHandle
        [LayoutNative]::SetForegroundWindow($hwnd) | Out-Null
        foreach ($size in @(@(784, 500), @(784, 430))) {
            $script:step = "check six Settings pages at $($size[0])x$($size[1])"
            $positioned = [LayoutNative]::SetWindowPos($hwnd, [IntPtr]::Zero, 40, 40, $size[0], $size[1], 0x0004)
            Check $positioned 'the owned Settings window accepts the supported test size'
            Start-Sleep -Milliseconds 300
            $resized = GetSettingsState $proc.Id $text
            $bounds = $resized.Window.Current.BoundingRectangle
            Check ([Math]::Abs($bounds.Width - $size[0]) -le 1 -and [Math]::Abs($bounds.Height - $size[1]) -le 1) "actual Settings bounds are $($size[0])x$($size[1])"
            $widthSeen = $false; $heightSeen = $false; $filesSeen = $false; $themesSeen = @{}
            for ($page = 0; $page -lt 6; $page++) {
                $state = SelectSettingsPage $proc.Id $text $page
                $sliceNames = @((SettingsSlices $state) | ForEach-Object { $_.Current.Name })
                if ($sliceNames.Count -eq 0) { $sliceNames = @('') }
                foreach ($sliceName in $sliceNames) {
                    if ($sliceName) {
                        $state = GetSettingsState $proc.Id $text
                        $matches = @((SettingsSlices $state) | Where-Object { $_.Current.Name -eq $sliceName })
                        if ($matches.Count -ne 1) { throw 'A requested subpage is missing or ambiguous.' }
                        ClickElement $matches[0] # once; do not replay actions on a read failure
                        Start-Sleep -Milliseconds 100
                    }
                    $state = GetSettingsState $proc.Id $text
                    if ($sliceName) {
                        $current = @((SettingsSlices $state) | Where-Object { $_.Current.Name -eq $sliceName })
                        $selected = $null
                        if ($current.Count -ne 1 -or -not $current[0].TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$selected) -or -not $selected.Current.IsSelected) {
                            throw 'The requested native subpage was not selected.'
                        }
                    }
                    CheckSettingsSurface $state $proc.Id $text "$($text.PageNames[$page]) $sliceName at $($size[0])x$($size[1])"
                    if ($page -eq 0) {
                        foreach ($name in $text.ThemeNames) { if (@(VisibleNamed $state $name).Count -ge 1) { $themesSeen[$name] = $true } }
                    }
                    if ($page -eq 1) {
                        foreach ($field in @(@{ Name = $text.Width; Kind = 'width' }, @{ Name = $text.Height; Kind = 'height' })) {
                            $hits = @(VisibleNamed $state $field.Name | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Spinner })
                            if ($hits.Count -gt 1) { throw 'A spoken size field is ambiguous.' }
                            if ($hits.Count -eq 1) {
                                Check ($hits[0].Current.IsEnabled -and (Inside $hits[0].Current.BoundingRectangle $state.Window.Current.BoundingRectangle)) "the $($field.Kind) field is visible, enabled and contained"
                                if ($field.Kind -eq 'width') { $widthSeen = $true } else { $heightSeen = $true }
                            }
                        }
                    }
                    if ($page -eq 4) {
                        $open = @(VisibleNamed $state $text.OpenSettingsFile | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $_.Current.IsEnabled })
                        $log = @(VisibleNamed $state $text.OpenLog | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button })
                        $noLog = @(VisibleNamed $state $text.NoLog | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text })
                        if ($open.Count -eq 1 -and (($log.Count -eq 1 -and $noLog.Count -eq 0) -or ($log.Count -eq 0 -and $noLog.Count -eq 1))) { $filesSeen = $true }
                    }
                }
            }
            foreach ($name in $text.ThemeNames) { Check ($themesSeen.ContainsKey($name)) "Appearance exposes the theme '$name'" }
            Check ($widthSeen -and $heightSeen -and $text.Width -ne $text.Height) 'Drop Box exposes distinct width and height spoken names on reachable subpages'
            Check $filesSeen 'Files exposes log/no-log state and Open Settings File without scrolling'
        }
        $script:step = 'tab to the Close button'
        $state = GetSettingsState $proc.Id $text
        [LayoutNative]::SetForegroundWindow([IntPtr]$state.Window.Current.NativeWindowHandle) | Out-Null
        $reached = $false
        for ($index = 0; $index -lt 90 -and -not $reached; $index++) {
            [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
            Start-Sleep -Milliseconds 60
            $focused = $UI::FocusedElement
            if ($focused -and $focused.Current.Name -eq $text.Close -and $focused.Current.ProcessId -eq $proc.Id) { $reached = $true }
        }
        Check $reached 'Tab alone reaches the Close button'
        $script:step = 'close the Settings window'
        $state = GetSettingsState $proc.Id $text
        $close = @(VisibleNamed $state $text.Close | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button })
        if ($close.Count -ne 1) { throw 'Close is missing or ambiguous.' }
        ClickElement $close[0]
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
        $actionState = WaitFor { GetActionState $proc.Id }
        if (-not $actionState) { throw 'The action picker did not open.' }
        $win = $actionState.Window
        $tree = $actionState.Tree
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

        $script:step = 'open and close optional keyboard help without disturbing the picker'
        [LayoutNative]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle) | Out-Null
        [System.Windows.Forms.SendKeys]::SendWait('{F1}')
        $findHelp = {
            $dialogs = @($UI::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition) |
                Where-Object { $_.Current.ProcessId -eq $proc.Id })
            foreach ($window in $dialogs) {
                $heading = @(FindByName $window 'Keyboard shortcuts')
                if ($heading.Count -gt 0) { return $window }
            }
        }
        $help = WaitFor $findHelp 10
        Check ($null -ne $help) 'F1 opens the native Keyboard shortcuts dialog'
        [System.Windows.Forms.SendKeys]::SendWait('{ESC}')
        $closed = WaitFor { if (-not (& $findHelp)) { $true } } 10
        Check ($null -ne $closed) 'Esc closes the Keyboard shortcuts dialog'
        $actionState = WaitFor { GetActionState $proc.Id } 10
        Check ($null -ne $actionState) 'The picker is still available after keyboard help closes'
        $win = $actionState.Window
        $tree = $actionState.Tree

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

        # Settings dismissal may recreate accessibility providers. Never reuse
        # the pre-modal window/tree across this expected transition.
        $actionState = WaitFor { GetActionState $proc.Id }
        if (-not $actionState) { throw 'The action picker did not return after Settings closed.' }
        $win = $actionState.Window
        $tree = $actionState.Tree

        $script:step = 'filter the same hierarchy and open the File category with Enter'
        for ($t = 0; $t -lt 8 -and -not (FirstDropFocus $proc.Id 'Search actions'); $t++) {
            [System.Windows.Forms.SendKeys]::SendWait('{TAB}')
        }
        if (-not (FirstDropFocus $proc.Id 'Search actions')) { throw 'Tab did not reach Search actions again.' }
        [System.Windows.Forms.SendKeys]::SendWait('compress to .zip')
        $actionState = WaitFor { GetActionState $proc.Id 'File' } 10
        if (-not $actionState) { throw 'Search did not preserve the File ancestor.' }
        $win = $actionState.Window
        $tree = $actionState.Tree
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

# Only the Avalonia buttons use semantic invocation. These handlers are asynchronous:
# showing their modal window yields instead of blocking the invoking UIA call.
# Keep the native WinForms clicks on the mouse route described above.
function FindDesktopRestoreButton([int]$procId, [string]$id, [string]$windowTitle) {
    $condition = New-Object System.Windows.Automation.PropertyCondition($UI::AutomationIdProperty, $id)
    foreach ($window in TopWindows $procId) {
        $scopes = if (!$windowTitle -or $window.Current.Name -ceq $windowTitle) { $window } else {
            # Avalonia's owned modal can be surfaced below its owner in the UIA tree
            # instead of as a separate child of RootElement.
            FindByName $window $windowTitle | Where-Object { $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Window }
        }
        foreach ($scope in $scopes) {
            foreach ($button in $scope.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
                if ($button.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
                    $button.Current.IsEnabled -and -not $button.Current.IsOffscreen) { $button }
            }
        }
    }
}

function InvokeDesktopRestoreButton($button) {
    $invoke = $null
    if (-not $button.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$invoke)) {
        throw 'The Avalonia Restore button does not expose a keyboard-accessible invocation.'
    }
    ([System.Windows.Automation.InvokePattern]$invoke).Invoke()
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
        $script:step = 'invoke the accessible Restore action'
        $restore = WaitFor { FindDesktopRestoreButton $proc.Id 'RestoreSelectedBackup' '' | Select-Object -First 1 } 10
        if (-not $restore) { DumpTree $proc.Id; throw 'The Restore button is not available.' }
        InvokeDesktopRestoreButton $restore
        $script:step = 'wait for Restore Backup and confirm'
        $confirm = WaitFor { FindDesktopRestoreButton $proc.Id 'ConfirmRestoreBackup' 'Restore Backup' | Select-Object -First 1 } 10
        if (-not $confirm) { DumpTree $proc.Id; throw 'The Restore confirmation did not appear.' }
        $beforeConfirm = if ($editAfterRun) { 'my newer edit' } else { 'changed' }
        Check ((Content $file) -eq $beforeConfirm) 'Restore does not change the file before confirmation'
        InvokeDesktopRestoreButton $confirm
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
            Width = 'Width'; Height = 'Height'; Pages = 'Settings Pages'
            PageNames = @('Appearance', 'Drop Box', 'Shortcuts', 'Tools', 'Files', 'Updates')
            NoLog = 'There is no log file'; OpenLog = 'Open log file'; OpenSettingsFile = 'Open settings file'
            ThemeNames = @('Same as Windows', 'Glass (Windows)', 'Skeuomorphism', 'Flat Design', 'Neumorphism', 'Material Design', 'Polymorphism', 'Neubrutalism')
        } }
        @{ Code = 'de'; Text = @{
            SettingsItem = 'Einstellungen…'; SettingsTitle = 'Einstellungen'; Close = 'Schließen'
            Width = 'Breite'; Height = 'Höhe'; Pages = 'Einstellungsseiten'
            PageNames = @('Darstellung', 'Ablagebox', 'Tastenkürzel', 'Werkzeuge', 'Dateien', 'Updates')
            NoLog = 'Noch keine Logdatei'; OpenLog = 'Protokolldatei öffnen'; OpenSettingsFile = 'Einstellungsdatei öffnen'
            ThemeNames = @('Wie Windows', 'Glas (Windows)', 'Skeuomorphismus', 'Flaches Design', 'Neumorphismus', 'Material Design', 'Polymorphismus', 'Neubrutalismus')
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
