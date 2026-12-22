<#
.SYNOPSIS
Qualifies the built Windows image.avif CLI with explicit installed FFmpeg/ffprobe and new owned fixtures.
Writes only OutputDirectory; never builds, downloads, installs, or changes host settings.
#>
param(
    [Parameter(Mandatory)][string]$FfmpegPath,
    [Parameter(Mandatory)][string]$FfprobePath,
    [Parameter(Mandatory)][string]$AppDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$script:counter = 0
$script:receipts = @()
if (Test-Path -LiteralPath $OutputDirectory) { throw 'OutputDirectory must be new.' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
function Invoke-OwnedTool([string]$Executable, [string[]]$Arguments, [string]$WorkingDirectory = $OutputDirectory) {
    $script:counter++
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute = $false; $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8; $start.StandardErrorEncoding = [Text.Encoding]::UTF8
    $start.WorkingDirectory = $WorkingDirectory
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $child = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $child.StandardOutput.ReadToEndAsync(); $stderr = $child.StandardError.ReadToEndAsync()
        if (!$child.WaitForExit(60000)) { $child.Kill($true); $child.WaitForExit(); throw 'Owned qualification process timed out.' }
        $out = $stdout.GetAwaiter().GetResult(); $err = $stderr.GetAwaiter().GetResult()
        $prefix = Join-Path $OutputDirectory ('command-' + $script:counter)
        [IO.File]::WriteAllText($prefix + '.stdout.log', $out)
        [IO.File]::WriteAllText($prefix + '.stderr.log', $err)
        $script:receipts += @{ executable=$Executable; arguments=$Arguments; exit=$child.ExitCode; stdout=$prefix+'.stdout.log'; stderr=$prefix+'.stderr.log' }
        if ($child.ExitCode -ne 0) { throw "Owned command failed: $Executable exit $($child.ExitCode). See $prefix.stderr.log" }
        return $out
    } finally { $child.Dispose() }
}
try {
    $app = Join-Path $OutputDirectory 'app'; [IO.Directory]::CreateDirectory($app) | Out-Null
    foreach ($file in Get-ChildItem -LiteralPath $AppDirectory -File) {
        if ($file.Extension -in '.dll','.exe' -or $file.Name.EndsWith('.runtimeconfig.json') -or $file.Name.EndsWith('.deps.json')) { Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $app $file.Name) }
    }
    [IO.File]::WriteAllText((Join-Path $app 'CtxDrop.portable'), '')
    @{ ffmpegPath=$FfmpegPath; maxParallelJobs=1; backupDirectory=(Join-Path $OutputDirectory 'backups') } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $app 'config.json')
    Invoke-OwnedTool $FfmpegPath @('-version') | Out-Null
    Invoke-OwnedTool $FfprobePath @('-version') | Out-Null
    $formats = @(@('png','png'),@('jpg','mjpeg'),@('bmp','bmp'),@('tiff','tiff'),@('webp','libwebp'),@('gif','gif'))
    $sourceHashes = @{}
    foreach ($format in $formats) {
        $extension=$format[0]; $seed=Join-Path $OutputDirectory ('seed.'+$extension)
        Invoke-OwnedTool $FfmpegPath @('-hide_banner','-nostdin','-y','-f','lavfi','-i','color=c=red:s=16x16','-frames:v','1','-threads','1','-c:v',$format[1],$seed) | Out-Null
        $name='图像%03d.'+$extension; $fixtureInput=Join-Path $OutputDirectory $name
        Copy-Item -LiteralPath $seed -Destination $fixtureInput
        $before=(Get-FileHash -LiteralPath $fixtureInput -Algorithm SHA256).Hash
        $sourceHashes[$fixtureInput] = $before
        $outDir=Join-Path $OutputDirectory $extension; [IO.Directory]::CreateDirectory($outDir) | Out-Null
        $occupied=Join-Path $outDir '图像%03d.avif'; [IO.File]::WriteAllText($occupied,'occupied fixture')
        $existing=(Get-FileHash -LiteralPath $occupied -Algorithm SHA256).Hash
        $json = Invoke-OwnedTool (Join-Path $app 'CtxDrop.exe') @('run','image.avif','--json','--out-dir',$outDir,$name)
        $result=$json | ConvertFrom-Json
        if (!$result.ok -or $result.outputs.Count -ne 1) { throw "CLI did not commit exactly one $extension output." }
        if ((Get-FileHash -LiteralPath $fixtureInput -Algorithm SHA256).Hash -ne $before) { throw 'Original changed.' }
        if ((Get-FileHash -LiteralPath $occupied -Algorithm SHA256).Hash -ne $existing) { throw 'Occupied output changed.' }
        $output=$result.outputs[0]
        $probe=Invoke-OwnedTool $FfprobePath @('-v','error','-show_entries','stream=codec_name,width,height','-of','json',$output) | ConvertFrom-Json
        if ($probe.streams[0].codec_name -ne 'av1' -or $probe.streams[0].width -ne 16 -or $probe.streams[0].height -ne 16) { throw 'AVIF stream check failed.' }
        Invoke-OwnedTool $FfmpegPath @('-v','error','-threads','1','-i',$output,'-frames:v','1','-f','null','-') | Out-Null
    }
    $batch = Join-Path $OutputDirectory 'batch'; [IO.Directory]::CreateDirectory($batch) | Out-Null
    $result = (Invoke-OwnedTool (Join-Path $app 'CtxDrop.exe') @('run','image.avif','--json','--out-dir',$batch,'图像%03d.png','图像%03d.jpg')) | ConvertFrom-Json
    if (!$result.ok -or $result.outputs.Count -ne 2) { throw 'Two-file per-item CLI batch failed.' }
    foreach ($path in $sourceHashes.Keys) {
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $sourceHashes[$path]) { throw 'Original changed after batch.' }
    }
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'result.json'), (@{ success=$true; formats=@('png','jpg','bmp','tiff','webp','gif'); batchOutputs=$result.outputs; commands=$script:receipts } | ConvertTo-Json -Depth 8))
    Write-Output "Passed six formats and two-file batch. Evidence: $OutputDirectory"
} catch {
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'result.json'), (@{ success=$false; error=$_.Exception.Message; commands=$script:receipts } | ConvertTo-Json -Depth 8))
    throw
}
