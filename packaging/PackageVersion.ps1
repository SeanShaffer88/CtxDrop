# Pure version mapping shared by the PAF producer and its tests. No I/O on import.
function Get-CtxDropPackageVersion {
    param([Parameter(Mandatory)][string]$Version)
    $pattern='\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-(beta|rc)(?:\.([1-9][0-9]*))?)?\z'
    $match=[regex]::Match($Version,$pattern,[Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if(!$match.Success){throw 'Expected a stable, beta or rc version; explicit ordinal zero and leading zeroes are not supported.'}
    $core=foreach($index in 1..3){
        $value=0
        if(![int]::TryParse($match.Groups[$index].Value,[ref]$value) -or $value -gt 65535){throw 'Package version components must be within 0..65535.'}
        $value
    }
    $channel=$match.Groups[4].Value
    $ordinal=0
    if($match.Groups[5].Success -and ![int]::TryParse($match.Groups[5].Value,[ref]$ordinal)){throw 'Prerelease ordinal is too large.'}
    $fourth=switch($channel){
        'beta' {if($ordinal -gt 32767){throw 'Beta ordinal exceeds 32767.'};$ordinal}
        'rc' {if($ordinal -gt 32766){throw 'RC ordinal exceeds 32766.'};32768+$ordinal}
        default {65535}
    }
    [pscustomobject]@{
        DisplayVersion=$Version
        PackageVersion=($core -join '.')+".$fourth"
        FileName="CtxDropPortable_$Version.paf.exe"
    }
}
