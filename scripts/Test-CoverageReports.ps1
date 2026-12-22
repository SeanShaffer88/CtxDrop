$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ('CtxDrop-coverage-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
$valid = '<coverage lines-valid="1"><packages><package name="fixture"><classes><class name="Fixture"><lines><line number="1" hits="1" /></lines></class></classes></package></packages></coverage>'
function Reject([string]$Case) {
    $rejected = $false
    try { & "$PSScriptRoot/Get-CoverageReports.ps1" -ResultsDirectory $root | Out-Null } catch { $rejected = $true }
    if (!$rejected) { throw "Coverage guard accepted $Case." }
}
try {
    Reject 'missing reports'
    $paths = @(0..3 | ForEach-Object {
        $directory = Join-Path $root "run-$_"
        [void][IO.Directory]::CreateDirectory($directory)
        $path = Join-Path $directory 'coverage.cobertura.xml'
        [IO.File]::WriteAllText($path, $valid.Replace('fixture', "fixture-$_"))
        $path
    })
    $reports = @(& "$PSScriptRoot/Get-CoverageReports.ps1" -ResultsDirectory $root)
    if ($reports.Count -ne 4) { throw 'Valid reports were not returned.' }
    $extra = Join-Path $root 'coverage.cobertura.xml'
    [IO.File]::Copy($paths[0], $extra)
    $reports = @(& "$PSScriptRoot/Get-CoverageReports.ps1" -ResultsDirectory $root)
    if ($reports.Count -ne 4) { throw 'Byte-identical duplicate changed distinct report count.' }
    [IO.File]::WriteAllText($extra, $valid.Replace('fixture', 'fixture-fifth'))
    Reject 'fifth distinct report'
    $nativeReports = @(& "$PSScriptRoot/Get-CoverageReports.ps1" -ResultsDirectory $root -ExpectedCount 5)
    if ($nativeReports.Count -ne 5) { throw 'Expected native report was not accepted.' }
    [IO.File]::Delete($extra)
    $missingNative = $false
    try { & "$PSScriptRoot/Get-CoverageReports.ps1" -ResultsDirectory $root -ExpectedCount 5 | Out-Null } catch { $missingNative = $true }
    if (!$missingNative) { throw 'Missing native report was accepted.' }
    $copies = @(0..12 | ForEach-Object {
        $directory = Join-Path $root "duplicate-$_"
        [void][IO.Directory]::CreateDirectory($directory)
        $path = Join-Path $directory 'coverage.cobertura.xml'
        [IO.File]::Copy($paths[0], $path)
        $path
    })
    Reject 'seventeen candidates with only four distinct contents'
    foreach ($copy in $copies) { [IO.File]::Delete($copy) }
    [IO.File]::WriteAllText($paths[0], '')
    Reject 'empty report'
    [IO.File]::WriteAllText($paths[0], '<coverage>')
    Reject 'malformed XML'
    [IO.File]::WriteAllText($paths[0], '<coverage lines-valid="0"><packages /></coverage>')
    Reject 'unmeasured report'
    [IO.File]::WriteAllText($paths[0], '<!DOCTYPE coverage [<!ENTITY fixture "value">]>' + $valid)
    Reject 'DTD report'
    [IO.File]::WriteAllText($paths[0], $valid.Replace('fixture', 'fixture-0'))
    [IO.File]::Copy($paths[0], $paths[3], $true)
    Reject 'four files with only three distinct contents'
    [IO.File]::Delete($paths[3])
    Reject 'missing project report'
    Write-Output 'Coverage guards passed: four distinct contents, exact duplicates, missing group, fifth distinct, empty, malformed, unmeasured and DTD reports.'
} finally {
    # Remove only the original, uniquely named test directory.
    $resolved = [IO.Path]::GetFullPath($root)
    $temporary = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (!$resolved.StartsWith($temporary, [StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($resolved) -notmatch '^CtxDrop-coverage-[0-9a-f]{32}$') { throw 'Unexpected coverage fixture cleanup path.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
