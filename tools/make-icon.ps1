# Run from an ordinary developer shell. Builds the app and PortableApps icons from DropGate.svg.
# Inkscape is required only to regenerate art, not to build, package, or run CtxDrop.
param([string] $Inkscape = 'inkscape')

$ErrorActionPreference = 'Stop'
$renderer = Get-Command $Inkscape -CommandType Application -ErrorAction Stop
$root = Split-Path $PSScriptRoot -Parent
$source = Join-Path $root 'src/CtxDrop/Assets/DropGate.svg'
$out = Join-Path $root 'src/CtxDrop/Assets/CtxDrop.ico'
$menuIcon = Join-Path $root 'packaging/paf/App/AppInfo/appicon_128.png'
$sizes = 16, 24, 32, 48, 64, 128, 256
$work = Join-Path ([IO.Path]::GetTempPath()) ('ctxdrop-icon-' + [guid]::NewGuid().ToString('N'))

try {
    $null = New-Item -ItemType Directory -Path $work
    $svg = Join-Path $work 'DropGate-App.svg'
    # Match the app icon's dark backing tile. The source SVG stays transparent for the banners.
    $art = (Get-Content -Raw -LiteralPath $source).Replace('</title>',
        '</title><rect x="2" y="2" width="92" height="92" rx="20" fill="#142333"/>')
    [IO.File]::WriteAllText($svg, $art)
    $pngs = foreach ($size in $sizes) {
        $png = Join-Path $work "drop-gate-$size.png"
        & $renderer.Source $svg "--export-width=$size" "--export-filename=$png" | Out-Host
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $png)) {
            throw "Inkscape did not render the $size px icon."
        }
        , [IO.File]::ReadAllBytes($png)
    }

    $tempIcon = Join-Path $work 'CtxDrop.ico'
    $bw = [IO.BinaryWriter]::new([IO.File]::Create($tempIcon))
    try {
        $bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
        $offset = 6 + 16 * $sizes.Count
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $d = if ($sizes[$i] -eq 256) { 0 } else { $sizes[$i] }
            $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0)
            $bw.Write([uint16]1); $bw.Write([uint16]32)
            $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
            $offset += $pngs[$i].Length
        }
        foreach ($frame in $pngs) { $bw.Write([byte[]]$frame) }
    } finally {
        $bw.Dispose()
    }
    Copy-Item -LiteralPath $tempIcon -Destination $out -Force
    Copy-Item -LiteralPath (Join-Path $work 'drop-gate-128.png') -Destination $menuIcon -Force
    Write-Output "Wrote $out and $menuIcon"
} finally {
    if (Test-Path -LiteralPath $work) {
        # The directory name is uniquely created above under the system temp directory.
        foreach ($name in @('DropGate-App.svg', 'CtxDrop.ico') + @($sizes | ForEach-Object { "drop-gate-$_.png" })) {
            $file = Join-Path $work $name
            if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
        }
        Remove-Item -LiteralPath $work
    }
}
