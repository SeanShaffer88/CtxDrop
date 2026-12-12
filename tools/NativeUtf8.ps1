# Bounded raw-byte capture for release-source and publication commands.
function Get-CtxDropNativeUtf8Text {
    param(
        [Parameter(Mandatory)][string]$Executable,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$ArgumentList,
        [ValidateRange(1,600)][int]$TimeoutSeconds=30,
        [ValidateRange(1,4194304)][int]$MaxOutputBytes=4MB,
        [ValidateRange(1,65536)][int]$MaxErrorBytes=64KB
    )
    if(![IO.Path]::IsPathFullyQualified($Executable)){throw 'Native UTF8 executable must be an absolute verified application path.'}
    $application=Get-Item -LiteralPath $Executable -ErrorAction Stop
    if($application.PSIsContainer -or $application.Extension -ine '.exe'){throw 'Native UTF8 capture requires an executable application.'}
    $executablePath=$application.FullName
    $process=[Diagnostics.Process]::new()
    $process.StartInfo=[Diagnostics.ProcessStartInfo]::new($executablePath)
    $process.StartInfo.UseShellExecute=$false
    $process.StartInfo.CreateNoWindow=$true
    $process.StartInfo.RedirectStandardOutput=$true
    $process.StartInfo.RedirectStandardError=$true
    foreach($argument in $ArgumentList){
        $process.StartInfo.ArgumentList.Add($argument)
    }
    $deadline=[Threading.CancellationTokenSource]::new($TimeoutSeconds*1000)
    $output=[IO.MemoryStream]::new()
    $errorOutput=[IO.MemoryStream]::new()
    $started=$false
    $reads=@()
    $streams=@()
    try {
        if(!$process.Start()){throw 'Native UTF8 command could not start.'}
        $started=$true
        $streams=@($process.StandardOutput.BaseStream,$process.StandardError.BaseStream)
        $buffers=@([byte[]]::new(8192),[byte[]]::new(8192))
        $captures=@($output,$errorOutput)
        $limits=@($MaxOutputBytes,$MaxErrorBytes)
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
                if($captures[$index].Length+$count -gt $limits[$index]){throw 'Native UTF8 command exceeded its output limit.'}
                $captures[$index].Write($buffers[$index],0,$count)
            }
            if(!$progress -and (!$done[0] -or !$done[1])){
                $pending=@($reads | Where-Object {$null -ne $_})
                if($pending.Count){[void][Threading.Tasks.Task]::WhenAny([Threading.Tasks.Task[]]$pending).Wait(100)}
            }
        }
        [void]$process.WaitForExitAsync($deadline.Token).GetAwaiter().GetResult()
        if($process.ExitCode -ne 0){throw "Native UTF8 command failed (exit $($process.ExitCode))."}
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
