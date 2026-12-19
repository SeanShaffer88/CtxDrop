param(
    [Parameter(Mandatory)][string]$ResultsDirectory,
    [ValidateRange(1,16)][int]$ExpectedCount = 4
)
$ErrorActionPreference = 'Stop'
$root = Get-Item -LiteralPath $ResultsDirectory -ErrorAction Stop
if (!$root.PSIsContainer -or ($root.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Coverage results must be an ordinary directory.' }
# XPlat writes one report in each test run directory. Bound traversal and refuse links.
$pending = [Collections.Generic.Stack[string]]::new()
$pending.Push($root.FullName)
$found = [Collections.Generic.List[IO.FileInfo]]::new()
$directoryCount = 0
$entryCount = 0
while ($pending.Count -gt 0) {
    if (++$directoryCount -gt 256) { throw 'Coverage directory limit exceeded.' }
    $directory = $pending.Pop()
    foreach ($entry in [IO.Directory]::EnumerateFileSystemEntries($directory)) {
        if (++$entryCount -gt 4096) { throw 'Coverage entry limit exceeded.' }
        $attributes = [IO.File]::GetAttributes($entry)
        if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Coverage results contain a link.' }
        if ($attributes -band [IO.FileAttributes]::Directory) { $pending.Push($entry) }
        elseif ([IO.Path]::GetFileName($entry) -ceq 'coverage.cobertura.xml') { $found.Add([IO.FileInfo]::new($entry)) }
    }
}
$reports = @($found | Sort-Object FullName)
if ($reports.Count -ne $ExpectedCount) {
    # Metadata only: bounded diagnostics preserve the strict report-count gate.
    foreach ($report in ($reports | Select-Object -First 16)) {
        $relative = [IO.Path]::GetRelativePath($root.FullName, $report.FullName)
        if ($relative.Length -gt 256) { $relative = $relative.Substring(0, 256) }
        $hash = if ($report.Length -le 32MB) { (Get-FileHash -LiteralPath $report.FullName -Algorithm SHA256).Hash } else { 'SkippedOversized' }
        $metadata = [ordered]@{ RelativePath = $relative; SizeBytes = $report.Length; Sha256 = $hash }
        Write-Host ('Coverage report metadata: ' + (ConvertTo-Json -InputObject $metadata -Compress))
    }
    throw "Expected $ExpectedCount Cobertura reports; found $($reports.Count)."
}
foreach ($report in $reports) {
    if ($report.Length -eq 0 -or $report.Length -gt 32MB -or ($report.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Coverage report is empty, oversized or a link.' }
    $settings = [Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $settings.MaxCharactersInDocument = 32MB
    $reader = [Xml.XmlReader]::Create($report.FullName, $settings)
    try {
        $document = [Xml.XmlDocument]::new()
        $document.XmlResolver = $null
        $document.Load($reader)
    } finally { $reader.Dispose() }
    $coverage = $document.DocumentElement
    $validLines = 0L
    if ($coverage.Name -cne 'coverage' -or ![long]::TryParse($coverage.GetAttribute('lines-valid'), [ref]$validLines) -or $validLines -le 0 -or $document.SelectNodes('/coverage/packages/package/classes/class/lines/line').Count -eq 0) {
        throw 'Coverage report must contain measured Cobertura source lines.'
    }
    $report.FullName
}
