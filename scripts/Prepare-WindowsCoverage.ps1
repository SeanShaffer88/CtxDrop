param(
    [Parameter(Mandatory)][string]$ProjectRoot
)
$ErrorActionPreference = 'Stop'

# Coverlet/Cecil resolves Windows Desktop framework enum metadata from the
# instrumented assembly's directory, not the .NET shared framework.
# This writes only to the coverage test outputs, never the production app.
$root = (Get-Item -LiteralPath $ProjectRoot).FullName
$target = Join-Path $root 'tests/CtxDrop.Tests/bin/Release/net10.0-windows'
$binary = Join-Path $target 'CtxDrop.dll'
$pdb = Join-Path $target 'CtxDrop.pdb'
if (!(Test-Path -LiteralPath $binary -PathType Leaf) -or !(Test-Path -LiteralPath $pdb -PathType Leaf)) {
    throw 'Build the Windows test assembly with DebugType=portable before staging coverage dependencies.'
}

$dotnet = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$runtimes = & $dotnet --list-runtimes
if ($LASTEXITCODE -ne 0) { throw 'Could not list .NET runtimes' }
$candidates = @($runtimes | ForEach-Object {
    if ($_ -cmatch '^Microsoft\.WindowsDesktop\.App (10\.0\.[0-9]+) \[(.+)\]$') {
        [pscustomobject]@{ Version = [version]$Matches[1]; Path = Join-Path $Matches[2] $Matches[1] }
    }
})
$runtime = $candidates | Sort-Object Version -Descending | Select-Object -First 1
if (!$runtime) { throw 'The Windows Desktop .NET 10.0 shared framework is required for coverage.' }

foreach ($name in @('System.Windows.Forms.dll','System.Windows.Forms.Primitives.dll','System.Drawing.Common.dll','Accessibility.dll')) {
    $source = Join-Path $runtime.Path $name
    $destination = Join-Path $target $name
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing shared-framework assembly: $name" }
    if (Test-Path -LiteralPath $destination) {
        if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) {
            throw "Refusing to overwrite a different test output assembly: $name"
        }
    } else {
        [IO.File]::Copy($source, $destination, $false)
    }
}
