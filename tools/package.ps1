# Builds the release: one .zip and one .7z, each containing the self-contained CtxDrop.exe.
#
#   ./tools/package.ps1                  # version from Directory.Build.props
#   ./tools/package.ps1 -Version 0.2.0   # what the release workflow runs
#
# Output (dist/):
#   CtxDrop-<version>-win-x64.zip
#   CtxDrop-<version>-win-x64.7z
#   release-notes.md                    # changelog section + SHA-256 checksums
param(
    [string]$Version,
    [string]$Runtime = 'win-x64',
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$proj = Join-Path $root 'src\CtxDrop\CtxDrop.csproj'
$dist = Join-Path $root 'dist'
$stage = Join-Path $root 'artifacts\package'

if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "Version '$Version' isn't semantic (e.g. 1.2.3 or 1.2.3-beta.1)." }

$sevenZip = @(
    (Get-Command 7z -ErrorAction SilentlyContinue).Source,
    (Get-Command 7za -ErrorAction SilentlyContinue).Source,
    "$env:ProgramFiles\7-Zip\7z.exe"
) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if (-not $sevenZip) { throw '7-Zip not found. Install it (winget install 7zip.7zip) or add 7z.exe to PATH.' }

if (-not $SkipTests) {
    dotnet test (Join-Path $root 'CtxDrop.slnx') -c Release -nologo
    if ($LASTEXITCODE) { throw 'Tests failed.' }
}

Remove-Item $stage, $dist -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $proj -c Release -r $Runtime --self-contained true `
    -p:EnableCompressionInSingleFile=true -p:Version=$Version -o $stage -nologo
if ($LASTEXITCODE) { throw 'Publish failed.' }

$exe = Join-Path $stage 'CtxDrop.exe'
$fileVersion = (Get-Item $exe).VersionInfo.ProductVersion
if (-not $fileVersion.StartsWith($Version)) { throw "Built exe reports version '$fileVersion', expected '$Version'." }

New-Item -ItemType Directory $dist | Out-Null
$base = "CtxDrop-$Version-$Runtime"
$zip = Join-Path $dist "$base.zip"
$7z = Join-Path $dist "$base.7z"

Compress-Archive -Path $exe -DestinationPath $zip -CompressionLevel Optimal
& $sevenZip a -t7z -mx=9 -bso0 -bsp0 $7z $exe
if ($LASTEXITCODE) { throw '7-Zip failed.' }

# Both archives must hold exactly CtxDrop.exe, byte-identical to what was built.
$expected = (Get-FileHash $exe -Algorithm SHA256).Hash
Add-Type -AssemblyName System.IO.Compression.FileSystem
$entries = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    if ($entries.Entries.Count -ne 1 -or $entries.Entries[0].FullName -ne 'CtxDrop.exe') { throw 'Zip contents are wrong.' }
} finally { $entries.Dispose() }
$listing = & $sevenZip l -slt $7z | Select-String '^Path = ' | Select-Object -Skip 1
if (@($listing).Count -ne 1 -or $listing[0].Line -ne 'Path = CtxDrop.exe') { throw '7z contents are wrong.' }
$check = Join-Path $stage 'verify'
& $sevenZip e -bso0 -bsp0 "-o$check" $7z | Out-Null
if ((Get-FileHash (Join-Path $check 'CtxDrop.exe') -Algorithm SHA256).Hash -ne $expected) { throw '7z round-trip mismatch.' }

# Release notes: this version's CHANGELOG section plus checksums.
$changelog = Get-Content (Join-Path $root 'CHANGELOG.md') -Raw
$section = [regex]::Match($changelog, "(?ms)^## \[$([regex]::Escape($Version))\][^\n]*\n(.*?)(?=^## \[|\z)").Groups[1].Value.Trim()
if (-not $section) { Write-Warning "CHANGELOG.md has no section for $Version."; $section = '_No changelog entry._' }
$sums = foreach ($f in $zip, $7z) { '{0}  {1}' -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $f -Leaf) }
@"
$section

### Download

Both archives contain the same single file, ``CtxDrop.exe``: self-contained, nothing to install, Windows 10/11 x64.
Video/audio actions also need FFmpeg (``winget install Gyan.FFmpeg``).

### SHA-256

``````
$($sums -join "`n")
$($expected.ToLowerInvariant())  CtxDrop.exe (inside both)
``````
"@ | Set-Content (Join-Path $dist 'release-notes.md') -Encoding utf8

Get-ChildItem $dist -Filter "$base.*" | ForEach-Object { '{0,-30} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
