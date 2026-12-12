# The release handoff is a fixed flat inventory. The stage job runs the existing
# source/producer verification before it makes a receipt. Promotion never builds.
function Get-CtxDropStagedPackageNames([string]$Version) {
    if ($Version -cne '0.22.1') { throw 'This stable backport stages only CtxDrop 0.22.1.' }
    @("CtxDropPortable_$Version.paf.exe", "CtxDrop-v$Version-x64-Setup.exe", "CtxDrop-$Version-mcp.mcpb")
}

function Get-CtxDropReleaseHash([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-CtxDropReleaseInventory([string]$Directory,[string]$Version) {
    $packages = @(Get-CtxDropStagedPackageNames $Version)
    $names = @($packages; 'SHA256SUMS'; 'release-notes.md')
    $actual = @(Get-ChildItem -LiteralPath $Directory -Force)
    if ($actual.Count -ne $names.Count -or @($actual | Where-Object {
        $_.PSIsContainer -or $_.Name -cnotin $names -or ($_.Attributes -band [IO.FileAttributes]::ReparsePoint)
    }).Count) { throw 'Release-ready directory does not have the exact five files.' }
    $inventory = @(foreach ($name in $names) {
        $file = Get-Item -LiteralPath (Join-Path $Directory $name)
        if ($file.Length -lt 1 -or $file.Length -gt 1GB -or ($name -in @('SHA256SUMS','release-notes.md') -and $file.Length -gt 512KB)) {
            throw "Staged release file has an invalid size: $name."
        }
        [ordered]@{ name = $name; bytes = $file.Length; sha256 = Get-CtxDropReleaseHash $file.FullName }
    })
    $checksums = @(Get-Content -LiteralPath (Join-Path $Directory 'SHA256SUMS'))
    if ($checksums.Count -ne $packages.Count) { throw 'SHA256SUMS does not inventory all three packages.' }
    foreach ($file in $inventory | Where-Object name -CIn $packages) {
        if (($file.sha256 + '  ' + $file.name) -cnotin $checksums) { throw "SHA256SUMS differs for $($file.name)." }
    }
    $inventory
}

function Write-CtxDropStagedReleaseReceipt([string]$Directory,[string]$Version,[string]$Revision,[string]$RunId) {
    $inventory = @(Get-CtxDropReleaseInventory $Directory $Version)
    $receipt = [ordered]@{ schema = 'ctxdrop.staged-release/1'; operation = 'stage'; revision = $Revision
        version = $Version; stageRunId = $RunId; files = $inventory }
    $file = Join-Path $Directory 'stage-receipt.json'
    [IO.File]::WriteAllText($file, ($receipt | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
    ($inventory | Where-Object name -CEQ "CtxDrop-v$Version-x64-Setup.exe").sha256
}

function Find-CtxDropTrustedReleaseStage($Run,$ArtifactList,[string]$RunId,[string]$Revision,[string]$Version,[string]$ArchiveSha) {
    $repo = 'SeanShaffer88/CtxDrop'
    if ([string]$Run.id -cne $RunId -or $Run.workflow_id -ne 441687372 -or $Run.path -cne '.github/workflows/release.yml' -or
        $Run.event -cne 'workflow_dispatch' -or $Run.head_branch -cne 'release/0.22.1' -or $Run.head_sha -cne $Revision -or
        $Run.repository.full_name -cne $repo -or $Run.head_repository.full_name -cne $repo -or
        $Run.status -cne 'completed' -or $Run.conclusion -cne 'success' -or $Run.run_attempt -ne 1) {
        throw 'Select a completed, successful first-attempt Release stage from this exact stable branch revision.'
    }
    $all = @($ArtifactList.artifacts)
    if ($ArtifactList.total_count -ne $all.Count -or $all.Count -gt 100) { throw 'Ambiguous staged artifact listing.' }
    $matched = @($all | Where-Object name -CEQ "verified-release-$Version")
    if ($matched.Count -ne 1) { throw 'Expected exactly one complete staged release archive.' }
    $artifact = $matched[0]
    if ([string]$artifact.id -cnotmatch '^[1-9][0-9]{0,18}$' -or $artifact.expired -ne $false -or
        $artifact.size_in_bytes -lt 1 -or $artifact.size_in_bytes -gt 1GB -or $artifact.digest -cne "sha256:$ArchiveSha" -or
        [string]$artifact.workflow_run.id -cne $RunId -or $artifact.workflow_run.head_sha -cne $Revision -or
        $artifact.workflow_run.head_branch -cne 'release/0.22.1' -or $artifact.workflow_run.repository_id -ne $Run.repository.id -or
        $artifact.workflow_run.head_repository_id -ne $Run.repository.id) {
        throw 'Staged archive metadata or manually entered digest does not match.'
    }
    $artifact
}

function Expand-CtxDropVerifiedRelease([string]$Archive,[string]$Directory,[string]$Version,[string]$Revision,
    [string]$RunId,[string]$ArchiveSha,[string]$TestedSetupSha) {
    if ((Get-Item -LiteralPath $Archive).Length -gt 1GB -or (Get-CtxDropReleaseHash $Archive) -cne $ArchiveSha) {
        throw 'Downloaded staged archive does not match the approved digest.'
    }
    if (Test-Path -LiteralPath $Directory) { throw 'Promotion output directory must be new.' }
    $names = @(Get-CtxDropStagedPackageNames $Version; 'SHA256SUMS'; 'release-notes.md')
    $expectedEntries = @($names; 'stage-receipt.json')
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        $entries = [Collections.Generic.Dictionary[string,IO.Compression.ZipArchiveEntry]]::new([StringComparer]::Ordinal)
        if ($zip.Entries.Count -ne $expectedEntries.Count) { throw 'Staged archive has the wrong inventory size.' }
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -cnotin $expectedEntries -or !$entries.TryAdd($entry.FullName,$entry) -or $entry.Length -lt 1 -or $entry.Length -gt 1GB) {
                throw 'Staged archive has an unexpected, duplicate or oversized entry.'
            }
        }
        $receiptEntry = $entries['stage-receipt.json']
        if ($receiptEntry.Length -gt 32KB) { throw 'Stage receipt is too large.' }
        $stream = $receiptEntry.Open()
        try {
            $buffer = [byte[]]::new([int]$receiptEntry.Length)
            $stream.ReadExactly($buffer)
            if ($stream.ReadByte() -ne -1) { throw 'Stage receipt exceeds its recorded length.' }
            $receipt = [Text.UTF8Encoding]::new($false,$true).GetString($buffer) | ConvertFrom-Json -Depth 8
        } finally { $stream.Dispose() }
        if ($receipt.schema -cne 'ctxdrop.staged-release/1' -or $receipt.operation -cne 'stage' -or
            $receipt.version -cne $Version -or $receipt.revision -cne $Revision -or $receipt.stageRunId -cne $RunId -or
            @($receipt.files).Count -ne $names.Count) { throw 'Stage receipt does not match the approved source/run/version.' }
        $records = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
        $total = 0L
        foreach ($file in $receipt.files) {
            if ($file.name -cnotin $names -or !$records.TryAdd($file.name,$file) -or
                $file.sha256 -cnotmatch '^[a-f0-9]{64}$' -or $file.bytes -ne $entries[$file.name].Length -or
                ($file.name -cin @('SHA256SUMS','release-notes.md') -and $file.bytes -gt 512KB) -or
                ($total += $entries[$file.name].Length) -gt 2GB) { throw 'Stage receipt has an invalid file record.' }
        }
        if ($records["CtxDrop-v$Version-x64-Setup.exe"].sha256 -cne $TestedSetupSha) {
            throw 'The staged Setup is not the exact Setup approved by the Windows Settings check.'
        }
        [void][IO.Directory]::CreateDirectory($Directory)
        foreach ($name in $names) {
            # Extract only explicit literal leaf names. No archive paths or links are followed.
            $sourceStream = $entries[$name].Open()
            try {
                $output = [IO.File]::Open((Join-Path $Directory $name),[IO.FileMode]::CreateNew)
                try {
                    $buffer = [byte[]]::new(65536)
                    $read = 0L
                    while (($count = $sourceStream.Read($buffer,0,$buffer.Length)) -gt 0) {
                        $read += $count
                        if ($read -gt $entries[$name].Length) { throw "Staged file expands beyond its recorded length: $name." }
                        $output.Write($buffer,0,$count)
                    }
                    if ($read -ne $entries[$name].Length) { throw "Staged file has a short read: $name." }
                } finally { $output.Dispose() }
            } finally { $sourceStream.Dispose() }
        }
    } finally { $zip.Dispose() }
    # Rehash every actual ready file (including notes and checksum file), and
    # separately require that SHA256SUMS lists exactly the three package hashes.
    foreach ($file in Get-CtxDropReleaseInventory $Directory $Version) {
        if ($file.bytes -ne $records[$file.name].bytes -or $file.sha256 -cne $records[$file.name].sha256) {
            throw "Expanded staged file differs from the approved receipt: $($file.name)."
        }
    }
}
