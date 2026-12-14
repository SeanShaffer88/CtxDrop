param([Parameter(Mandatory)][string]$Version,[Parameter(Mandatory)][string]$ArtifactsDirectory,[Parameter(Mandatory)][string]$Destination,[Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$ExpectedRevision)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'MsiVersion.ps1')
. (Join-Path $PSScriptRoot 'ReleaseSource.ps1')
$repo=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$output=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $output){throw 'Release destination must be new.'}
Assert-CtxDropMsiVersion $Version
$revision=(& git -C $repo rev-parse HEAD).Trim();if($LASTEXITCODE -or $revision -ne $ExpectedRevision){throw 'Checkout HEAD differs from expected release revision.'}
$committedProps=Get-CtxDropReleaseSourceText -Repository $repo -Revision $ExpectedRevision -Path 'Directory.Build.props'
$sourceVersion=([xml]$committedProps).Project.PropertyGroup.Version
if($sourceVersion -ne $Version){throw 'Requested release differs from the committed source version.'}
$required=@("CtxDropPortable_$Version.paf.exe","CtxDrop-v$Version-x64-Setup.msi","CtxDrop-$Version-mcp.mcpb",
    "CtxDrop-$Version-win-x64.zip","CtxDrop-BackgroundRemoval-$Version-win-x64.zip")
$available=@(Get-ChildItem -LiteralPath ([IO.Path]::GetFullPath($ArtifactsDirectory)) -File -Recurse)
$selected=@{}
foreach($name in $required){$found=@($available|Where-Object Name -EQ $name);if($found.Count -ne 1){throw "Expected one verified artifact: $name"};$selected[$name]=$found[0]}
function Read-ManifestText([IO.Stream]$Stream){
    $reader=[IO.StreamReader]::new($Stream,[Text.Encoding]::UTF8,$true,4096,$true)
    try{$text=[Text.StringBuilder]::new();$buffer=[char[]]::new(4096);while(($count=$reader.Read($buffer,0,$buffer.Length)) -gt 0){if($text.Length+$count -gt 16384){throw 'Package manifest is too large.'};[void]$text.Append($buffer,0,$count)};return $text.ToString()|ConvertFrom-Json}finally{$reader.Dispose()}
}
function Read-ArchiveManifest([string]$Path){
    if($Path.EndsWith('.zip',[StringComparison]::OrdinalIgnoreCase)){
        $zip=[IO.Compression.ZipFile]::OpenRead($Path)
        try{$entries=@($zip.Entries|Where-Object{$_.FullName.EndsWith('/BUILD-MANIFEST.json',[StringComparison]::Ordinal)});if($entries.Count -ne 1 -or $entries[0].Length -gt 16384){throw 'Archive lacks one bounded build manifest.'};$stream=$entries[0].Open();try{return Read-ManifestText $stream}finally{$stream.Dispose()}}finally{$zip.Dispose()}
    }
    $file=[IO.File]::OpenRead($Path);$gzip=[IO.Compression.GZipStream]::new($file,[IO.Compression.CompressionMode]::Decompress);$reader=[System.Formats.Tar.TarReader]::new($gzip)
    try{$found=$null;$entries=0;$expanded=0L;while($entry=$reader.GetNextEntry()){
        if(++$entries -gt 10000 -or ($expanded+=$entry.Length) -gt 2GB){throw 'Archive exceeds release verification limits.'}
        if($entry.Name.EndsWith('/BUILD-MANIFEST.json',[StringComparison]::Ordinal)){
            if($found -or $entry.Length -gt 16384 -or !$entry.DataStream){throw 'Archive lacks one bounded build manifest.'}
            $found=Read-ManifestText $entry.DataStream
        }
    };if(!$found){throw 'Archive lacks a build manifest.'};return $found}finally{$reader.Dispose();$gzip.Dispose();$file.Dispose()}
}
function Verify-ZipInventory([string]$Path){
    $zip=[IO.Compression.ZipFile]::OpenRead($Path)
    try{
        if($zip.Entries.Count -gt 5000){throw 'Package has too many entries.'}
        $files=@($zip.Entries|Where-Object{!$_.FullName.EndsWith('/')})
        $inventory=@($files|Where-Object{$_.FullName.EndsWith('/FILE-HASHES.json',[StringComparison]::Ordinal)})
        if($inventory.Count -ne 1 -or $inventory[0].Length -gt 4MB){throw 'Missing bounded package file inventory.'}
        $stream=$inventory[0].Open();$reader=[IO.StreamReader]::new($stream)
        try{$records=@($reader.ReadToEnd()|ConvertFrom-Json)}finally{$reader.Dispose()}
        $prefix=$inventory[0].FullName.Substring(0,$inventory[0].FullName.Length-'FILE-HASHES.json'.Length)
        $seen=[Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        if($files.Count -ne $records.Count+1){throw 'Package payload inventory count differs.'}
        $total=0L
        foreach($record in $records){
            if(!$seen.Add($record.path) -or $record.path -match '(^/|\\|(^|/)\.\.(/|$))' -or $record.path -eq 'FILE-HASHES.json'){throw 'Unsafe or duplicate package inventory path.'}
            $entries=@($files|Where-Object FullName -CEQ ($prefix+$record.path))
            if($entries.Count -ne 1 -or $entries[0].Length -ne $record.bytes -or $record.bytes -lt 0 -or ($total+=$record.bytes) -gt 2GB){throw 'Package payload length differs.'}
            $stream=$entries[0].Open();$hash=[Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
            try{
                $buffer=[byte[]]::new(65536);$readTotal=0L
                while(($count=$stream.Read($buffer,0,$buffer.Length)) -gt 0){$readTotal+=$count;if($readTotal -gt $record.bytes){throw 'Package entry expands beyond inventory.'};$hash.AppendData($buffer,0,$count)}
                if($readTotal -ne $record.bytes -or [Convert]::ToHexString($hash.GetHashAndReset()) -ne $record.sha256){throw 'Package payload hash differs.'}
            }finally{$stream.Dispose();$hash.Dispose()}
        }
    }finally{$zip.Dispose()}
}
# Portable artifacts must match their packaging-job hash records AND the current source/version.
$records=@($available|Where-Object Name -EQ 'package-artifacts.json'|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json})
foreach($name in $required|Where-Object{$_ -match '\.(zip|tar\.gz)$'}){
    $artifact=$selected[$name]
    $record=@($records|Where-Object{(($_.path -split '[\\/]')[-1]) -eq $name})
    if($record.Count -ne 1 -or $record[0].bytes -ne $artifact.Length -or $record[0].sha256 -ne (Get-FileHash -LiteralPath $artifact.FullName -Algorithm SHA256).Hash){throw "Package hash inventory mismatch: $name"}
    $manifest=Read-ArchiveManifest $artifact.FullName
    Verify-ZipInventory $artifact.FullName
    $rid=if($name -match 'linux-x64'){'linux-x64'}else{'win-x64'}
    $kind=if($name -match 'BackgroundRemoval'){'background-removal'}else{'desktop'}
    if($manifest.schema -ne 'ctxdrop.package/1' -or $manifest.version -ne $Version -or $manifest.revision -ne $revision -or $manifest.dirty -ne $false -or $manifest.runtime -ne $rid -or $manifest.kind -ne $kind){throw "Package source/version identity mismatch: $name"}
}
$windowsRecords=@($available|Where-Object Name -EQ 'windows-artifacts.json'|ForEach-Object{Get-Content -LiteralPath $_.FullName -Raw|ConvertFrom-Json})
foreach($name in $required|Where-Object{$_ -notmatch '\.zip$'}){
    $artifact=$selected[$name];$record=@($windowsRecords|Where-Object name -EQ $name)
    if($record.Count -ne 1 -or $record[0].schema -ne 'ctxdrop.windows-artifact/2' -or $record[0].revision -ne $revision -or
        $record[0].version -ne $Version -or $record[0].runtime -ne 'win-x64' -or $record[0].dirty -ne $false -or $record[0].payloadVerified -ne $true -or
        ($record[0].payloadVersion -split '\+',2)[0] -ne $Version -or $record[0].exeSha256 -notmatch '^[0-9a-f]{64}$' -or
        $record[0].noticesSha256 -notmatch '^[0-9a-f]{64}$' -or $record[0].bytes -ne $artifact.Length -or
        $record[0].sha256 -ne (Get-FileHash -LiteralPath $artifact.FullName).Hash){throw "Windows producer provenance mismatch: $name"}
    $format=switch -Wildcard ($name) { '*.msi' {'windows-installer'} '*.paf.exe' {'portableapps'} '*.mcpb' {'mcpb'} }
    if($record[0].format -cne $format){throw "Wrong Windows package format: $name"}
}
if(@($windowsRecords|Select-Object -ExpandProperty exeSha256 -Unique).Count -ne 1 -or @($windowsRecords|Select-Object -ExpandProperty noticesSha256 -Unique).Count -ne 1){throw 'Windows artifacts do not share one verified payload.'}
$changelog=Get-CtxDropReleaseSourceText -Repository $repo -Revision $ExpectedRevision -Path 'CHANGELOG.md'
$section=[regex]::Match($changelog,"(?ms)^## \[$([regex]::Escape($Version))\][^\n]*\n(.*?)(?=^## \[|\z)").Groups[1].Value.Trim()
if(!$section){throw 'A reviewed changelog section is required before release.'}
New-Item -ItemType Directory -Path $output|Out-Null
foreach($name in $required){Copy-Item -LiteralPath $selected[$name].FullName -Destination (Join-Path $output $name)}
$checksums=@($required|Sort-Object|ForEach-Object{(Get-FileHash -LiteralPath (Join-Path $output $_) -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+$_})
[IO.File]::WriteAllLines((Join-Path $output 'SHA256SUMS'),$checksums,[Text.UTF8Encoding]::new($false))
$notes=@"
$section

## Packages

Windows 11 x64: PortableApps package, per-user MSI, MCP bundle, and desktop archive with a separate CLI folder. Before you remove an older EXE install, follow [the migration steps](https://github.com/SeanShaffer88/CtxDrop#install). They explain which versions to update first and how to keep your data. The MSI does not start CtxDrop or download FFmpeg. The archive contains the self-contained .NET runtime. Extract to a writable folder; included markers enable portable state. GUI and CLI keep separate Data folders. Avalonia remains development-only. No Linux or macOS packages are released.

BackgroundRemoval is a separate optional Windows x64 module using an original bounded managed CPU evaluator for its documented U2netp-compatible ONNX profile. Models and external tools are not bundled. The self-contained Windows archive includes the standard .NET runtime; framework-dependent builds and NuGet consumers require .NET 10. No ONNX Runtime, WinML or VC140 redistributable is shipped. Review model trust, license and resource requirements before use.

Source: $revision. Archive build manifests and all producer hash records were checked against this source/version. The Windows packaging job checked the files inside the MSI, PortableApps package, and MCP bundle without running them. Installer upgrade/lifecycle claims require separately recorded checks.

## SHA-256

``````text
$($checksums -join "`n")
``````
"@
[IO.File]::WriteAllText((Join-Path $output 'release-notes.md'),$notes,[Text.UTF8Encoding]::new($false))
Write-Output "Prepared $($required.Count) verified release artifacts in $output"
