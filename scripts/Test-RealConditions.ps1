<#
.SYNOPSIS
Checks, on Windows, two behaviors that unit tests cover only with generated or shortened inputs:
photo details from real camera and phone photos, and the real LibreOffice time limit.

.DESCRIPTION
Photos come from github.com/ianare/exif-samples at a fixed commit. They are downloaded, not stored in this
repository. Each one is resized by the published app, and the source and result are read with the Windows
property system (what File Explorer shows).

The LibreOffice part uses a stand-in soffice.exe that never ends, so it proves CtxDrop's own limit
(5 minutes), not LibreOffice. It takes a little more than 5 minutes.

Run it with Windows PowerShell (Add-Type builds the stand-in).
#>
param([Parameter(Mandatory = $true)][string]$ExePath)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$root = Join-Path ([IO.Path]::GetTempPath()) ('ctxdrop-real-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $root 'app'
New-Item -ItemType Directory -Path $app | Out-Null
Copy-Item -LiteralPath $ExePath -Destination (Join-Path $app 'CtxDrop.exe')
New-Item -ItemType File -Path (Join-Path $app 'CtxDrop.portable') | Out-Null
$exe = Join-Path $app 'CtxDrop.exe'
$failures = New-Object System.Collections.Generic.List[string]

function Check([bool]$ok, [string]$what) {
    if ($ok) { Write-Host "  PASS  $what" } else { Write-Host "  FAIL  $what"; $failures.Add($what) }
}

function RunApp([string[]]$arguments) {
    $out = Join-Path $root 'out.txt'; $err = Join-Path $root 'err.txt'
    $quoted = $arguments | ForEach-Object { '"{0}"' -f $_ }
    $p = Start-Process -FilePath $exe -ArgumentList $quoted -PassThru -Wait -NoNewWindow -RedirectStandardOutput $out -RedirectStandardError $err
    return @{ Code = $p.ExitCode; Text = ((Get-Content -LiteralPath $out, $err -Raw) -join "`n") }
}

$shell = New-Object -ComObject Shell.Application
function Property([string]$path, [string]$name) {
    $item = $shell.Namespace((Split-Path -Parent $path)).ParseName((Split-Path -Leaf $path))
    return [string]$item.ExtendedProperty($name)
}

try {
    $commit = '5332a9cf0220e9c6c93f88a187daa90808051e10'
    $samples = 'heic/IMG_5250.jpeg', 'jpg/Canon_40D.jpg', 'jpg/Pentax_K10D.jpg', 'jpg/gps/DSCN0010.jpg',
        'jpg/hdr/iphone_hdr_NO.jpg', 'jpg/mobile/HMD_Nokia_8.3_5G.jpg'
    $names = 'System.Photo.CameraManufacturer', 'System.Photo.CameraModel', 'System.Photo.DateTaken',
        'System.Photo.FNumber', 'System.Photo.ExposureTime', 'System.Photo.ISOSpeed', 'System.Photo.LensModel'
    $n = 0
    foreach ($sample in $samples) {
        Write-Host "Photo: $sample"
        $dir = Join-Path $root ('photo' + (++$n))
        New-Item -ItemType Directory -Path $dir | Out-Null
        $source = Join-Path $dir 'photo.jpg'
        Invoke-WebRequest -UseBasicParsing -Uri "https://raw.githubusercontent.com/ianare/exif-samples/$commit/$sample" -OutFile $source
        $run = RunApp @('run', 'image.half', $source)
        $result = @(Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.FullName -ne $source })
        Check ($run.Code -eq 0 -and $result.Count -eq 1) 'the app made one resized copy'
        if ($result.Count -ne 1) { Write-Host $run.Text; continue }
        Check ((Property $source 'System.Photo.CameraModel') -ne '') 'the source has camera details'
        foreach ($name in $names) {
            $before = Property $source $name
            if ($before -eq '') { continue }
            $after = Property $result[0].FullName $name
            Check ($after -eq $before) "$name is kept ('$before' -> '$after')"
        }
        Check ((Property $result[0].FullName 'System.GPS.Latitude') -eq '') 'the result has no location'
    }

    Write-Host 'LibreOffice time limit'
    $office = Join-Path $root 'office'
    New-Item -ItemType Directory -Path $office | Out-Null
    Add-Type -OutputType ConsoleApplication -OutputAssembly (Join-Path $office 'soffice.exe') -TypeDefinition @'
public static class Stuck { public static void Main() { System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite); } }
'@
    @{ officePath = $office } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $app 'config.json') -Encoding ascii
    $doc = Join-Path $root 'slow.rtf'
    Set-Content -LiteralPath $doc -Value '{\rtf1 slow}' -Encoding ascii
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $run = RunApp @('run', 'doc.pdf', $doc)
    $minutes = $watch.Elapsed.TotalMinutes
    Write-Host $run.Text
    Check ($run.Code -ne 0) 'the run reports a failure'
    Check ($run.Text -like '*LibreOffice did not complete in 6 minutes*' -or $run.Text -like '*LibreOffice did not complete in 5 minutes*') 'the message names the time limit'
    Check ($minutes -ge 4.9 -and $minutes -lt 8) ("it stopped after {0:N1} minutes" -f $minutes)
    Check (@(Get-Process soffice -ErrorAction SilentlyContinue).Count -eq 0) 'the stuck process is gone'
    Check (-not (Test-Path -LiteralPath (Join-Path $root 'slow.pdf'))) 'no partial result is left'
}
finally {
    Get-Process soffice -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root*" } | Stop-Process -Force
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
if ($failures.Count) { Write-Host "Real-condition checks FAILED: $($failures.Count)"; exit 1 }
Write-Host 'Real-condition checks passed.'
