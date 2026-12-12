# Pure helpers on import. Inspection never loads a PE file.
function Invoke-CtxDropInstallerCommand {
    param([Parameter(Mandatory)][string]$Executable,[Parameter(Mandatory)][string[]]$Arguments)
    $start=[Diagnostics.ProcessStartInfo]::new($Executable)
    $start.UseShellExecute=$false;$start.CreateNoWindow=$true
    $start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
    foreach($argument in $Arguments){$start.ArgumentList.Add($argument)}
    $process=[Diagnostics.Process]::Start($start)
    try{
        $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
        if(!$process.WaitForExit(120000)){$process.Kill($true);$process.WaitForExit();throw 'Owned installer-tool command timed out.'}
        $output=$stdout.GetAwaiter().GetResult();$errorText=$stderr.GetAwaiter().GetResult()
        if($process.ExitCode){throw "Installer tool command failed ($($process.ExitCode)): $($Arguments[0]): $errorText"}
        return $output
    }finally{$process.Dispose()}
}

function Get-CtxDropInstallerSourceHash {
    param([Parameter(Mandatory)][string]$Path)
    $text=[Text.UTF8Encoding]::new($false,$true).GetString([IO.File]::ReadAllBytes($Path)).TrimStart([char]0xFEFF).Replace("`r`n","`n")
    [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.UTF8Encoding]::new($false).GetBytes($text))).ToLowerInvariant()
}

function Test-CtxDropInstallerToolRecord {
    param([Parameter(Mandatory)]$Record)
    $expected=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'expected-patched-sources.json') -Raw|ConvertFrom-Json
    $binding = [ordered]@{
        schema = 'ctxdrop.installer-tool/1'
        upstreamRevision = 'af577a671975a1a1b7698165e58e0394c63955ee'
        originalSourceSha256 = 'bfcf8d272628d2fda455e457471dabf3a1cfdaaf09d3f8623d9a6bebda6fd597'
        patchSha256 = Get-CtxDropInstallerSourceHash (Join-Path $PSScriptRoot 'crimsoninstall-0.16.1-semver.patch')
        semverSha256 = Get-CtxDropInstallerSourceHash (Join-Path $PSScriptRoot 'ctxdrop_semver.rs')
        guardTestsSha256 = Get-CtxDropInstallerSourceHash (Join-Path $PSScriptRoot 'ctxdrop_upgrade_tests.rs')
        sourceManifestSha256 = Get-CtxDropInstallerSourceHash (Join-Path $PSScriptRoot 'upstream-files.json')
        expectedSourcesSha256 = Get-CtxDropInstallerSourceHash (Join-Path $PSScriptRoot 'expected-patched-sources.json')
        builderSha256 = Get-CtxDropInstallerSourceHash (Join-Path $PSScriptRoot '../../tools/build-installer-tool.ps1')
        validatorSha256 = Get-CtxDropInstallerSourceHash (Join-Path $PSScriptRoot 'InstallerTool.ps1')
        originalBuildSourceSha256 = '2096ece9a9b510413fd18d0f45d8a4f5a46bd62cf9579880cdf819efdbbdcbac'
        patchedSourceSha256 = $expected.library
        patchedBuildSourceSha256 = $expected.build
        originalMainSourceSha256 = 'afcc6e774c1dd75758c17b05a1423659d9558b5fba149e7a1882b3b676c653f7'
        patchedMainSourceSha256 = $expected.main
        cargoLockSha256 = $expected.cargoLock
        target = 'x86_64-pc-windows-gnu'
        testsPassed = $true
        resourceVersion = '1.0.0'
        manifestSha256 = $expected.manifest
    }
    foreach($field in $binding.Keys){
        if($Record.$field -ne $binding[$field]){
            # Only print an observed value if it is a bounded SHA-256 digest.
            $digest = if($field.EndsWith('Sha256') -and $Record.$field -is [string] -and $Record.$field -cmatch '\A[0-9a-f]{64}\z'){
                " (found $($Record.$field), expected $($binding[$field]))"
            }else{''}
            throw "Patched installer-tool provenance mismatch: $field$digest."
        }
    }
    if($Record.outputSha256 -notmatch '\A[0-9a-f]{64}\z' -or $Record.importAudit.sha256 -ne $Record.outputSha256 -or
        $Record.importAudit.architecture -ne 'x64' -or @($Record.importAudit.manifests).Count -ne 1 -or
        $Record.importAudit.manifests[0].sha256 -ne $expected.manifest){throw 'Patched installer-tool PE audit identity mismatch.'}
    foreach($required in @(3,14,16,24)){if($required -notin $Record.importAudit.resourceTypes){throw 'Installer tool receipt lacks required resource types.'}}
    if($Record.toolchain.schema -ne 'ctxdrop.installer-toolchain/1' -or
        $Record.toolchain.archiveSha256 -ne '1d4842404cc394b15e49978707e8995c8ba29da366bcd2c34561381ddd556d5e' -or
        $Record.toolchain.archiveBytes -ne 69533216 -or $Record.toolchain.target -ne 'x86_64-w64-mingw32' -or
        $Record.gccSha256 -ne $Record.toolchain.gccSha256 -or $Record.windresSha256 -ne $Record.toolchain.windresSha256){throw 'Pinned GNU toolchain provenance mismatch.'}
    if($Record.compatibilityLibrary){
        $compat=$Record.compatibilityLibrary
        if($compat.sourceSha256 -notmatch '\A[0-9a-f]{64}\z' -or $compat.aliasSha256 -ne $compat.sourceSha256 -or
            $compat.alias -cne 'libgcc_eh.a' -or $compat.bytes -lt 8 -or $compat.bytes -gt 32MB -or
            [IO.Path]::GetFileName($compat.source) -cne 'libgcc.a' -or
            !$Record.encodedRustFlags.StartsWith('-C'+[char]31+'target-feature=+crt-static'+[char]31+'-L'+[char]31+'native=',[StringComparison]::Ordinal)){throw 'Static GCC compatibility archive identity mismatch.'}
    }elseif($Record.encodedRustFlags -cne ('-C'+[char]31+'target-feature=+crt-static')){throw 'Unexpected installer tool compiler flags.'}
}

function Get-CtxDropInstallerImports {
    param([Parameter(Mandatory)][string]$Path)
    $file=Get-Item -LiteralPath $Path
    if($file.Length -lt 512 -or $file.Length -gt 32MB){throw 'Installer tool PE exceeds inspection bounds.'}
    $bytes=[IO.File]::ReadAllBytes($file.FullName)
    function U16([int]$offset){if($offset -lt 0 -or $offset+2 -gt $bytes.Length){throw 'Truncated PE.'};[BitConverter]::ToUInt16($bytes,$offset)}
    function U32([int]$offset){if($offset -lt 0 -or $offset+4 -gt $bytes.Length){throw 'Truncated PE.'};[BitConverter]::ToUInt32($bytes,$offset)}
    $pe=[int](U32 60)
    if((U16 0) -ne 0x5A4D -or (U32 $pe) -ne 0x4550 -or (U16 ($pe+4)) -ne 0x8664){throw 'Expected a Windows x64 PE.'}
    $sections=U16 ($pe+6);$optional=$pe+24;$optionalSize=U16 ($pe+20)
    if($sections -lt 1 -or $sections -gt 96 -or $optionalSize -lt 240 -or (U16 $optional) -ne 0x20B){throw 'Unsupported PE headers.'}
    if((U32 ($optional+108)) -lt 14){throw 'PE data directories are incomplete.'}
    $headers=U32 ($optional+60);$table=$optional+$optionalSize
    function Rva([uint32]$value){
        if($value -lt $headers -and $value -lt $bytes.Length){return [int]$value}
        for($i=0;$i -lt $sections;$i++){
            $entry=$table+40*$i;$virtual=U32 ($entry+12);$rawSize=U32 ($entry+16);$raw=U32 ($entry+20)
            if([long]$value -ge $virtual -and [long]$value -lt ([long]$virtual+$rawSize)){
                $offset=[long]$raw+$value-$virtual
                if($offset -ge $bytes.Length){throw 'PE RVA exceeds file.'};return [int]$offset
            }
        };throw 'Unmapped PE RVA.'
    }
    function Name([uint32]$value){
        $offset=Rva $value;$name=[Text.StringBuilder]::new()
        for($i=0;$i -lt 260;$i++){
            if($offset+$i -ge $bytes.Length){throw 'Truncated import name.'};$b=$bytes[$offset+$i]
            if(!$b){if(!$name.Length){throw 'Empty import name.'};return $name.ToString()}
            if($b -lt 0x21 -or $b -gt 0x7E -or $b -in @(47,92,58)){throw 'Invalid import name.'};[void]$name.Append([char]$b)
        };throw 'Import name exceeds bound.'
    }
    $imports=@(foreach($directory in @(@{index=1;size=20;nameOffset=12;kind='direct'},@{index=13;size=32;nameOffset=4;kind='delay'})){
        $data=$optional+112+8*$directory.index;$rva=U32 $data;$length=U32 ($data+4)
        if(!$rva -and !$length){continue};if(!$rva -or $length -lt $directory.size -or $length -gt 1MB){throw 'Invalid import directory.'}
        $terminated=$false
        for($i=0;$i -lt 256;$i++){
            if(($i+1)*$directory.size -gt $length){break};$entry=Rva ($rva+$i*$directory.size)
            $zero=$true;for($j=0;$j -lt $directory.size;$j+=4){if((U32 ($entry+$j)) -ne 0){$zero=$false}}
            if($zero){$terminated=$true;break}
            if($directory.kind -eq 'delay' -and (U32 $entry) -ne 1){throw 'Unsupported VA-based delay import.'}
            [pscustomobject]@{kind=$directory.kind;name=(Name (U32 ($entry+$directory.nameOffset)))}
        }
        if(!$terminated){throw 'Unterminated or oversized import directory.'}
    })
    $resourceTypes=@();$manifests=[Collections.Generic.List[object]]::new()
    $resourceRva=U32 ($optional+112+8*2);$resourceLength=U32 ($optional+112+8*2+4)
    if($resourceRva -and $resourceLength -ge 16){
        $resource=Rva $resourceRva;$count=(U16 ($resource+12))+(U16 ($resource+14))
        if($count -gt 256 -or 16+8*$count -gt $resourceLength){throw 'Resource directory exceeds bounds.'}
        $resourceTypes=@(for($i=0;$i -lt $count;$i++){$name=U32 ($resource+16+8*$i);if(($name -band 0x80000000L) -eq 0){$name}})
        $visited=[Collections.Generic.HashSet[uint32]]::new()
        function Read-ManifestDirectory([uint32]$Relative,[int]$Depth){
            if($Depth -gt 3 -or $visited.Count -ge 1000 -or !$visited.Add($Relative) -or [long]$Relative+16 -gt $resourceLength){throw 'Manifest directory traversal exceeds bounds.'}
            $directory=Rva ($resourceRva+$Relative);$entries=(U16 ($directory+12))+(U16 ($directory+14))
            if($entries -gt 256 -or [long]$Relative+16+8*$entries -gt $resourceLength){throw 'Manifest entries exceed bounds.'}
            for($j=0;$j -lt $entries;$j++){
                $target=U32 ($directory+20+8*$j)
                if($target -band 0x80000000L){Read-ManifestDirectory ([uint32]($target -band 0x7FFFFFFF)) ($Depth+1);continue}
                if([long]$target+16 -gt $resourceLength -or $manifests.Count -ge 16){throw 'Manifest data entry exceeds bounds.'}
                $data=Rva ($resourceRva+$target);$dataRva=U32 $data;$size=U32 ($data+4)
                if(!$size -or $size -gt 1MB){throw 'Manifest data exceeds bounds.'}
                $offset=Rva $dataRva;if([long]$offset+$size -gt $bytes.Length){throw 'Manifest data is truncated.'}
                $content=[byte[]]::new($size);[Array]::Copy($bytes,$offset,$content,0,$size)
                $text=[Text.UTF8Encoding]::new($false,$true).GetString($content)
                $manifests.Add([pscustomobject]@{bytes=$size;sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($content)).ToLowerInvariant();text=$text})
            }
        }
        for($i=0;$i -lt $count;$i++){
            if((U32 ($resource+16+8*$i)) -eq 24){
                $target=U32 ($resource+20+8*$i)
                if(!($target -band 0x80000000L)){throw 'Manifest resource has no directory.'}
                Read-ManifestDirectory ([uint32]($target -band 0x7FFFFFFF)) 0
            }
        }
    }
    $allowed=@('advapi32.dll','bcrypt.dll','bcryptprimitives.dll','comctl32.dll','comdlg32.dll','crypt32.dll','dwmapi.dll',
        'gdi32.dll','imm32.dll','iphlpapi.dll','kernel32.dll','msvcrt.dll','ncrypt.dll','normaliz.dll','ntdll.dll',
        'ole32.dll','oleaut32.dll','propsys.dll','rpcrt4.dll','secur32.dll','shell32.dll','shlwapi.dll','user32.dll',
        'userenv.dll','uxtheme.dll','version.dll','winhttp.dll','winmm.dll','winspool.drv','ws2_32.dll','wtsapi32.dll')
    foreach($import in $imports){
        if($import.name -notin $allowed -and $import.name -notmatch '\A(?:api-ms-win-|ext-ms-win-)[a-z0-9-]+\.dll\z'){
            throw "Installer tool has a non-OS import: $($import.name)"
        }
    }
    [pscustomobject]@{schema='ctxdrop.pe-imports/1';architecture='x64';sha256=(Get-FileHash -LiteralPath $Path).Hash.ToLowerInvariant();imports=$imports;resourceTypes=$resourceTypes;manifests=$manifests.ToArray();qualification='static direct and delay import inspection; not loader emulation'}
}

function Read-CtxDropInstallerTool {
    param([Parameter(Mandatory)][string]$Path)
    $receiptPath=Join-Path (Split-Path ([IO.Path]::GetFullPath($Path)) -Parent) 'ctxdrop-installer-tool.json'
    if(!(Test-Path -LiteralPath $receiptPath) -or (Get-Item -LiteralPath $receiptPath).Length -gt 64KB){throw 'Missing bounded patched installer-tool provenance.'}
    $record=Get-Content -LiteralPath $receiptPath -Raw|ConvertFrom-Json
    Test-CtxDropInstallerToolRecord $record
    if($record.outputSha256 -ne (Get-FileHash -LiteralPath $Path).Hash){throw 'Patched installer tool bytes changed.'}
    $audit=Get-CtxDropInstallerImports $Path
    if($record.importAudit.sha256 -ne $audit.sha256 -or $record.importAudit.architecture -ne 'x64'){throw 'Installer import audit identity mismatch.'}
    return $record
}
