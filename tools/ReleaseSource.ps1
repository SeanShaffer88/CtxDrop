# Read committed release text without PowerShell's native-command text decoding.
function Get-CtxDropReleaseSourceText {
    param(
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$Revision,
        [Parameter(Mandatory)][ValidateSet('Directory.Build.props','CHANGELOG.md')][string]$Path
    )
    $git=(Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $process=[Diagnostics.Process]::new()
    $process.StartInfo=[Diagnostics.ProcessStartInfo]::new($git)
    $process.StartInfo.UseShellExecute=$false
    $process.StartInfo.CreateNoWindow=$true
    $process.StartInfo.RedirectStandardOutput=$true
    $process.StartInfo.RedirectStandardError=$true
    foreach($argument in @('-C',[IO.Path]::GetFullPath($Repository),'show',"${Revision}:$Path")){
        $process.StartInfo.ArgumentList.Add($argument)
    }
    $deadline=[Threading.CancellationTokenSource]::new(30000)
    $output=[IO.MemoryStream]::new()
    $errorOutput=[IO.MemoryStream]::new()
    $started=$false
    $reads=@()
    $streams=@()
    try {
        if(!$process.Start()){throw 'Committed source reader could not start Git.'}
        $started=$true
        $streams=@($process.StandardOutput.BaseStream,$process.StandardError.BaseStream)
        $buffers=@([byte[]]::new(8192),[byte[]]::new(8192))
        $captures=@($output,$errorOutput)
        $limits=@(4MB,64KB)
        $reads=@($null,$null)
        $done=@($false,$false)
        while(!$done[0] -or !$done[1]){
            $deadline.Token.ThrowIfCancellationRequested()
            $progress=$false
            foreach($index in 0..1){
                if($done[$index]){continue}
                if($null -eq $reads[$index]){
                    $reads[$index]=$streams[$index].ReadAsync([Memory[byte]]$buffers[$index],$deadline.Token).AsTask()
                }
                if(!$reads[$index].IsCompleted){continue}
                $progress=$true
                $count=$reads[$index].GetAwaiter().GetResult()
                $reads[$index]=$null
                if($count -eq 0){$done[$index]=$true;continue}
                if($captures[$index].Length+$count -gt $limits[$index]){throw 'Committed source reader exceeded its output limit.'}
                $captures[$index].Write($buffers[$index],0,$count)
            }
            if(!$progress -and (!$done[0] -or !$done[1])){
                $pending=@($reads | Where-Object {$null -ne $_})
                if($pending.Count){[void][Threading.Tasks.Task]::WhenAny([Threading.Tasks.Task[]]$pending).Wait(100)}
            }
        }
        [void]$process.WaitForExitAsync($deadline.Token).GetAwaiter().GetResult()
        if($process.ExitCode -ne 0){throw "Committed source cannot be read: $Path (Git exit $($process.ExitCode))."}
        return [Text.UTF8Encoding]::new($false,$true).GetString($output.ToArray())
    } finally {
        $deadline.Cancel()
        if($started -and !$process.HasExited){
            try{$process.Kill($true)}catch{}
            [void]$process.WaitForExit(2000)
        }
        foreach($stream in $streams){$stream.Dispose()}
        $pending=@($reads | Where-Object {$null -ne $_})
        if($pending.Count){
            try{[void][Threading.Tasks.Task]::WhenAll([Threading.Tasks.Task[]]$pending).Wait(2000)}catch{}
        }
        $process.Dispose()
        $output.Dispose()
        $errorOutput.Dispose()
        $deadline.Dispose()
    }
}
