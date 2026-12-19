<#
.SYNOPSIS
Plans or inspects an explicitly selected VirtualBox mixed-DPI guest without changing it.
#>
[CmdletBinding()]
param(
    [ValidateSet('Plan','Inspect','Capture','Evaluate')][string]$Mode='Plan',
    [string]$VBoxManage='C:/Program Files/Oracle/VirtualBox/VBoxManage.exe',
    [guid]$VmId,
    [string]$Helper,
    [string]$InputFile,
    [string]$SourceSha256,
    [string]$HelperSha256
)
$ErrorActionPreference='Stop'
if ($Mode -in @('Capture','Evaluate')) {
    foreach($path in @($Helper,$InputFile)) {
        if($path -notmatch '^[A-Za-z]:[\\/]' -or $path.Substring(2).Contains(':')) { throw 'Explicit local drive paths required.' }
    }
    if (-not (Test-Path -LiteralPath $Helper -PathType Leaf) -or
        $HelperSha256 -notmatch '^[a-f0-9]{64}$' -or
        (Get-FileHash -LiteralPath $Helper).Hash -ine $HelperSha256) { throw 'Explicit helper hash mismatch.' }
    if (-not (Test-Path -LiteralPath $InputFile -PathType Leaf)) { throw 'Explicit request file required.' }
    if ($Mode -eq 'Capture' -and $SourceSha256 -notmatch '^[a-f0-9]{64}$') { throw 'Explicit source SHA256 required.' }
    $start=[Diagnostics.ProcessStartInfo]::new()
    $start.FileName=(Resolve-Path -LiteralPath $Helper).Path
    $start.UseShellExecute=$false; $start.CreateNoWindow=$true
    $start.ArgumentList.Add('--'+$Mode.ToLowerInvariant())
    $start.ArgumentList.Add((Resolve-Path -LiteralPath $InputFile).Path)
    if ($Mode -eq 'Capture') { $start.ArgumentList.Add($SourceSha256) }
    $child=[Diagnostics.Process]::new()
    try {
        $child.StartInfo=$start
        if (-not $child.Start()) { throw 'Helper did not start.' }
        if (-not $child.WaitForExit(50000)) { $child.Kill(); throw 'Owned helper exceeded50seconds.' }
        exit $child.ExitCode
    } finally { $child.Dispose() }
}
if ($VmId -eq [guid]::Empty) { throw 'Explicit VM UUID required for Plan/Inspect.' }
if ($Mode -eq 'Plan') {
    [pscustomobject]@{
        State='Blocked'; VmId=$VmId.ToString(); Mode=$Mode
        Required='Reviewed preservation snapshot, isolated Windows 11 x64 VirtualBox guest, two extended guest displays, unequal actual guest DPI, pinned PMv2 probe execution and root visual checkpoints.'
        Limit='Virtual evidence does not qualify physical mixed-DPI hardware. No VM changes are automatic.'
    } | ConvertTo-Json
    exit 3
}
if (-not (Test-Path -LiteralPath $VBoxManage -PathType Leaf)) { throw 'Explicit VBoxManage executable not found.' }
$start=[Diagnostics.ProcessStartInfo]::new()
$start.FileName=$VBoxManage
$start.UseShellExecute=$false
$start.CreateNoWindow=$true
$start.RedirectStandardOutput=$true
$start.RedirectStandardError=$true
foreach($arg in @('showvminfo',$VmId.ToString(),'--machinereadable')) { $start.ArgumentList.Add($arg) }
$process=[Diagnostics.Process]::new()
try {
    $process.StartInfo=$start
    if(-not $process.Start()) { throw 'VBoxManage did not start.' }
    $readers=@($process.StandardOutput,$process.StandardError)
    $buffers=@([char[]]::new(2048),[char[]]::new(2048))
    $builders=@([Text.StringBuilder]::new(),[Text.StringBuilder]::new())
    $pending=@($readers[0].ReadAsync($buffers[0],0,2048),$readers[1].ReadAsync($buffers[1],0,2048))
    $complete=@($false,$false)
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $total=0
    while(-not ($complete[0] -and $complete[1])) {
        if($clock.ElapsedMilliseconds -ge 15000) { $process.Kill(); throw 'VBoxManage inspection exceeded 15 seconds.' }
        for($stream=0;$stream -lt 2;$stream++) {
            if($complete[$stream] -or -not $pending[$stream].IsCompleted) { continue }
            $count=$pending[$stream].GetAwaiter().GetResult()
            if($count -eq 0) { $complete[$stream]=$true; continue }
            $total+=$count
            if($total -gt 1MB) { $process.Kill(); throw 'Inspection exceeds one million UTF-16 characters (at most 4 MiB UTF-8).' }
            [void]$builders[$stream].Append($buffers[$stream],0,$count)
            $pending[$stream]=$readers[$stream].ReadAsync($buffers[$stream],0,2048)
        }
        $active=@(0..1 | Where-Object {-not $complete[$_]} | ForEach-Object {$pending[$_]})
        if($active.Count) { [void][Threading.Tasks.Task]::WaitAny([Threading.Tasks.Task[]]$active, [int][Math]::Max(1,15000-$clock.ElapsedMilliseconds)) }
    }
    if(-not $process.WaitForExit([int][Math]::Max(1,15000-$clock.ElapsedMilliseconds))) { $process.Kill(); throw 'VBoxManage exit exceeded deadline.' }
    $text=$builders[0].ToString()
    $errorText=$builders[1].ToString()
    if($process.ExitCode -ne 0) { throw ('VBoxManage failed: '+$errorText) }
    if([Text.Encoding]::UTF8.GetByteCount($text) -gt 4MB) { throw 'Inspection output exceeds 4 MiB.' }
    $fields=[ordered]@{}
    foreach($line in ($text -split '\r?\n')) {
        if($line -match '^(UUID|ostype|VMState|monitorcount|graphicscontroller|nic[1-8]|clipboard|clipboard_file_transfers|draganddrop|vrde|audio_in|GuestAdditionsRunLevel)=(.*)$') {
            $fields[$Matches[1]]=$Matches[2].Trim('"')
        }
    }
    [pscustomobject]@{State='Blocked';Mode=$Mode;VmId=$VmId.ToString();Configuration=$fields;Reason='Configuration only; actual guest topology and effective DPI remain unverified.'} | ConvertTo-Json -Depth 4
    exit 3
} finally { $process.Dispose() }
