<#
.SYNOPSIS
Qualifies only video.subs.embed using explicit installed tools and new owned fixtures. Never builds or installs software.
#>
param(
    [Parameter(Mandatory)][string]$FfmpegPath,
    [Parameter(Mandatory)][string]$FfprobePath,
    [Parameter(Mandatory)][string]$AppDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$script:counter=0; $script:receipts=@()
if (Test-Path -LiteralPath $OutputDirectory) { throw 'OutputDirectory must be new.' }
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
function Invoke-OwnedTool([string]$Executable,[string[]]$Arguments,[int]$ExpectedExit=0) {
    $script:counter++
    $start=[Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute=$false; $start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true; $start.RedirectStandardError=$true
    $start.StandardOutputEncoding=[Text.Encoding]::UTF8; $start.StandardErrorEncoding=[Text.Encoding]::UTF8
    $start.WorkingDirectory=$OutputDirectory
    foreach($argument in $Arguments){$start.ArgumentList.Add($argument)}
    $child=[Diagnostics.Process]::Start($start)
    try {
        $stdout=$child.StandardOutput.ReadToEndAsync(); $stderr=$child.StandardError.ReadToEndAsync()
        if(!$child.WaitForExit(60000)){$child.Kill($true);$child.WaitForExit();throw 'Owned qualification process timed out.'}
        $out=$stdout.GetAwaiter().GetResult();$err=$stderr.GetAwaiter().GetResult()
        $prefix=Join-Path $OutputDirectory ('command-'+$script:counter)
        [IO.File]::WriteAllText($prefix+'.stdout.log',$out);[IO.File]::WriteAllText($prefix+'.stderr.log',$err)
        $script:receipts+=@{executable=$Executable;arguments=$Arguments;exit=$child.ExitCode;expectedExit=$ExpectedExit;stdout=$prefix+'.stdout.log';stderr=$prefix+'.stderr.log'}
        if($child.ExitCode -ne $ExpectedExit){throw "Unexpected owned exit $($child.ExitCode), expected $ExpectedExit. See $prefix.stderr.log"}
        return $out
    } finally {$child.Dispose()}
}
function Packet-Hashes([string]$Path,[string]$Stream) {
    $json=Invoke-OwnedTool $FfprobePath @('-v','error','-select_streams',$Stream,'-show_packets','-show_entries','packet=data_hash','-show_data_hash','sha256','-of','json',$Path) | ConvertFrom-Json
    if($json.packets.Count -eq 0){throw 'Expected source packets.'}
    foreach($packet in $json.packets){if($packet.data_hash -notmatch '^SHA256:[0-9a-fA-F]{64}$'){throw 'Missing or invalid packet SHA256 evidence.'}}
    return @($json.packets | ForEach-Object {$_.data_hash})
}
try {
    $app=Join-Path $OutputDirectory 'app';[IO.Directory]::CreateDirectory($app)|Out-Null
    foreach($file in Get-ChildItem -LiteralPath $AppDirectory -File){
        if($file.Extension -in '.dll','.exe' -or $file.Name.EndsWith('.deps.json') -or $file.Name.EndsWith('.runtimeconfig.json')){
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $app $file.Name)
        }
    }
    [IO.File]::WriteAllText((Join-Path $app 'CtxDrop.portable'),'')
    @{ffmpegPath=$FfmpegPath;maxParallelJobs=1;backupDirectory=(Join-Path $OutputDirectory 'backups')}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $app 'config.json')
    Invoke-OwnedTool $FfmpegPath @('-version')|Out-Null
    Invoke-OwnedTool $FfprobePath @('-version')|Out-Null
    $videoName='视频%03d.mp4';$video=Join-Path $OutputDirectory $videoName
    Invoke-OwnedTool $FfmpegPath @('-hide_banner','-nostdin','-y','-f','lavfi','-i','testsrc2=size=32x32:rate=10','-f','lavfi','-i','sine=frequency=440:sample_rate=44100','-t','2','-c:v','libx264','-threads','1','-pix_fmt','yuv420p','-c:a','aac','-b:a','64k','-movflags','+faststart',$video)|Out-Null
    $videoHash=(Get-FileHash -LiteralPath $video -Algorithm SHA256).Hash
    $videoPackets=Packet-Hashes $video 'v:0';$audioPackets=Packet-Hashes $video 'a:0'
    $qualified=@()
    foreach($extension in @('srt','vtt')){
        $subtitleName='字幕.'+$extension;$subtitle=Join-Path $OutputDirectory $subtitleName
        $cue=if($extension -eq 'srt'){"1`n00:00:00,100 --> 00:00:01,000`nOwned café cue`n"}else{"WEBVTT`n`n00:00.100 --> 00:01.000`nOwned café cue`n"}
        [IO.File]::WriteAllText($subtitle,$cue,[Text.UTF8Encoding]::new($true));$subtitleHash=(Get-FileHash -LiteralPath $subtitle -Algorithm SHA256).Hash
        $outDir=Join-Path $OutputDirectory $extension;[IO.Directory]::CreateDirectory($outDir)|Out-Null
        $occupied=Join-Path $outDir '视频%03d_subbed.mp4';[IO.File]::WriteAllText($occupied,'occupied fixture');$occupiedHash=(Get-FileHash -LiteralPath $occupied -Algorithm SHA256).Hash
        $plan=Invoke-OwnedTool (Join-Path $app 'CtxDrop.exe') @('plan','video.subs.embed','--json','--out-dir',$outDir,$videoName,$subtitleName)|ConvertFrom-Json
        $result=Invoke-OwnedTool (Join-Path $app 'CtxDrop.exe') @('run','video.subs.embed','--json','--out-dir',$outDir,$videoName,$subtitleName)|ConvertFrom-Json
        if(!$result.ok -or $result.outputs.Count -ne 1){throw 'Expected one committed MP4.'}
        $output=$result.outputs[0]
        foreach($pair in @(@($video,$videoHash),@($subtitle,$subtitleHash),@($occupied,$occupiedHash))){if((Get-FileHash -LiteralPath $pair[0] -Algorithm SHA256).Hash -ne $pair[1]){throw 'A selected source or occupied destination changed.'}}
        $probe=Invoke-OwnedTool $FfprobePath @('-v','error','-show_entries','stream=codec_name,codec_type,width,height','-of','json',$output)|ConvertFrom-Json
        if(@($probe.streams|Where-Object {$_.codec_type -eq 'video' -and $_.width -eq 32 -and $_.height -eq 32}).Count -ne 1){throw 'Expected actual video stream.'}
        if(@($probe.streams|Where-Object {$_.codec_type -eq 'subtitle' -and $_.codec_name -eq 'mov_text'}).Count -ne 1){throw 'Expected mov_text subtitle stream.'}
        if(((Packet-Hashes $output 'v:0') -join ',') -cne ($videoPackets -join ',')){throw 'Video packet bytes changed.'}
        if(((Packet-Hashes $output 'a:0') -join ',') -cne ($audioPackets -join ',')){throw 'Audio packet bytes changed.'}
        Invoke-OwnedTool $FfmpegPath @('-v','error','-threads','1','-i',$output,'-map','0:v:0','-map','0:a:0','-f','null','-')|Out-Null
        $text=Invoke-OwnedTool $FfmpegPath @('-v','error','-i',$output,'-map','0:s:0','-f','srt','-')
        if(!$text.Contains('Owned café cue') -or !$text.Contains('00:00:00,100 --> 00:00:01,000')){throw 'Actual subtitle text or timing changed.'}
        $qualified+=@{format=$extension;output=$output;videoPacketCount=$videoPackets.Count;audioPacketCount=$audioPackets.Count;textVerified=$true;timingVerified=$true}
    }
    $extra=Join-Path $OutputDirectory 'extra.ass';[IO.File]::WriteAllText($extra,'[Script Info]')
    foreach($command in @('plan','run')){
        foreach($selected in @(@($videoName,'字幕.srt','extra.ass'),@($videoName,'extra.ass'))){
            $refusal=Invoke-OwnedTool (Join-Path $app 'CtxDrop.exe') (@($command,'video.subs.embed','--json')+$selected) 2|ConvertFrom-Json
            if($refusal.error.code -ne 'not_applicable' -or $refusal.error.message -notlike '*extra or unsupported selections are refused*'){throw 'Unexpected plan/run refusal reason.'}
        }
    }
    if((Get-FileHash -LiteralPath $video -Algorithm SHA256).Hash -ne $videoHash){throw 'Video changed after refusal checks.'}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'result.json'),(@{success=$true;qualified=$qualified;commands=$script:receipts}|ConvertTo-Json -Depth 8))
    Write-Output "Passed MP4 with SRT/VTT, copied video/audio packets, decoded media and extracted timed text. Evidence: $OutputDirectory"
} catch {
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'result.json'),(@{success=$false;error=$_.Exception.Message;commands=$script:receipts}|ConvertTo-Json -Depth 8))
    throw
}
