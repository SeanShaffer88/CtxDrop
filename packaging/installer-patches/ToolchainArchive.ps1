# Pure bounded listing parser. The caller verifies the archive bytes before extraction.
function Read-CtxDropToolchainListing {
    param([Parameter(Mandatory)][string]$Listing,[Parameter(Mandatory)][string]$ArchiveSha256)
    if($ArchiveSha256 -cne '1d4842404cc394b15e49978707e8995c8ba29da366bcd2c34561381ddd556d5e'){throw 'Unexpected toolchain archive identity.'}
    if($Listing.Length -gt 32MB){throw 'Archive listing exceeds output bound.'}
    $lines=$Listing -split '\r?\n';$separator=[Array]::IndexOf($lines,'----------')
    if($separator -lt 0){throw 'Archive member listing is missing.'}
    $blocks=@((($lines|Select-Object -Skip ($separator+1)) -join "`n") -split "`n`n"|Where-Object{$_ -match '(?m)^Path = '})
    if(!$blocks.Count -or $blocks.Count -gt 100000){throw 'GNU archive entry count exceeds bounds.'}
    $names=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $seen=[Collections.Generic.Dictionary[string,object]]::new([StringComparer]::OrdinalIgnoreCase)
    $aliases=[Collections.Generic.List[object]]::new();$total=0L
    function Is-KnownEmptyDirectory([string]$Block){
        return $Block -cmatch '(?m)^Size = 0$' -and $Block -cmatch '(?m)^Packed Size = 0$' -and
            $Block -cmatch '(?m)^Attributes = D drwxr-xr-x$' -and $Block -cmatch '(?m)^CRC = $' -and
            $Block -cmatch '(?m)^Method = $' -and $Block -notmatch '(?m)^(Symbolic Link|Hard Link|Reparse Point) = .+'
    }
    foreach($block in $blocks){
        $name=[regex]::Match($block,'(?m)^Path = (.+)$').Groups[1].Value.TrimEnd("`r").Replace('\','/')
        if($name.Length -gt 4096 -or $name -match '(^/|:|(^|/)\.\.(/|$)|[\x00-\x1f])' -or
            ($name -cne 'w64devkit' -and $name -cnotmatch '\Aw64devkit/') -or
            $block -match '(?m)^(Symbolic Link|Hard Link|Reparse Point) = .+' -or $block -match '(?m)^Attributes = .*\bL\b'){
            throw 'Unsafe or linked GNU archive member.'
        }
        $size=[regex]::Match($block,'(?m)^Size = ([0-9]+)$')
        if(!$size.Success){throw 'GNU archive member size is missing.'}
        $total+=[long]$size.Groups[1].Value;if($total -gt 2GB){throw 'GNU archive expanded-size budget exceeded.'}
        if(!$names.Add($name)){
            $prior=$seen[$name]
            $knownPair=($prior.name -ceq 'w64devkit/share/nsis/Bin' -and $name -ceq 'w64devkit/share/nsis/bin') -or
                ($prior.name -ceq 'w64devkit/share/nsis/bin' -and $name -ceq 'w64devkit/share/nsis/Bin')
            if(!$knownPair -or $aliases.Count -ne 0 -or !(Is-KnownEmptyDirectory $block) -or !(Is-KnownEmptyDirectory $prior.block)){
                throw 'Duplicate GNU archive member refused.'
            }
            $aliases.Add([pscustomobject]@{first=$prior.name;second=$name;reason='Pinned archive contains this exact pair of empty directory entries.'})
        }else{$seen.Add($name,[pscustomobject]@{name=$name;block=$block})}
    }
    [pscustomobject]@{entries=$blocks.Count;expandedBytes=$total;names=$names;coalescedDirectoryAliases=$aliases.ToArray()}
}
