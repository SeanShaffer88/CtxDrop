param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'NativeUtf8.ps1')
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Native capture fixture destination must be new.'}
New-Item -ItemType Directory -Path $root|Out-Null
$before=@([Console]::InputEncoding,[Console]::OutputEncoding,$OutputEncoding)
$pwsh=(Get-Command pwsh -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source
$emitter=Join-Path $root 'original-byte-emitter.ps1'
@'
param([string]$Mode,[string]$Payload,[string]$IdentityPath)
$ErrorActionPreference='Stop'
$output=[Console]::OpenStandardOutput()
switch($Mode){
    'unicode' {$bytes=[Convert]::FromBase64String($Payload);$output.Write($bytes);exit 0}
    'invalid' {$output.Write([byte[]]@(0xC3,0x28));exit 0}
    'nonzero' {$output.Write([Convert]::FromBase64String($Payload));exit 7}
    'stdout-limit' {$output.Write([byte[]]::new(4MB+1));exit 0}
    'stderr-limit' {[Console]::OpenStandardError().Write([byte[]]::new(64KB+1));exit 0}
    'timeout' {
        [IO.File]::WriteAllText($IdentityPath,([ordered]@{pid=$PID;startUtc=(Get-Process -Id $PID).StartTime.ToUniversalTime().ToString('o')}|ConvertTo-Json))
        Start-Sleep -Seconds 10
    }
    default {exit 9}
}
'@|Set-Content -LiteralPath $emitter -Encoding utf8NoBOM
$text="180° — … café 中文`nSecond line.`n"
$payload=[Convert]::ToBase64String([Text.UTF8Encoding]::new($false,$true).GetBytes($text))
function Capture([string]$mode,[int]$timeout=30){
    Get-CtxDropNativeUtf8Text -Executable $pwsh -ArgumentList @('-NoProfile','-File',$emitter,'-Mode',$mode,'-Payload',$payload,'-IdentityPath',(Join-Path $root 'child.json')) -TimeoutSeconds $timeout -MaxOutputBytes 4MB -MaxErrorBytes 64KB
}
function Refuse([scriptblock]$operation,[string]$expected){
    $failed=$false
    try{& $operation|Out-Null}catch{if($_.Exception.ToString() -notmatch $expected){throw};$failed=$true}
    if(!$failed){throw 'Invalid native capture accepted.'}
}
if((Capture 'unicode') -cne $text){throw 'Native UTF8 byte roundtrip changed.'}
Refuse {Capture 'invalid'} 'DecoderFallbackException'
Refuse {Capture 'nonzero'} 'exit 7'
Refuse {Capture 'stdout-limit'} 'output limit'
Refuse {Capture 'stderr-limit'} 'output limit'
Refuse {Capture 'timeout' 1} 'OperationCanceledException|TaskCanceledException'
$identity=Get-Content -LiteralPath (Join-Path $root 'child.json') -Raw|ConvertFrom-Json
$child=Get-Process -Id $identity.pid -ErrorAction SilentlyContinue
if($child -and $child.StartTime.ToUniversalTime().ToString('o') -ceq $identity.startUtc){throw 'Owned timed-out emitter remains alive.'}
Refuse {Get-CtxDropNativeUtf8Text -Executable 'pwsh.exe' -ArgumentList @()} 'absolute verified application path'
$after=@([Console]::InputEncoding,[Console]::OutputEncoding,$OutputEncoding)
foreach($index in 0..2){if(![object]::ReferenceEquals($before[$index],$after[$index])){throw 'Caller encoding changed.'}}
$evidence=[ordered]@{status='Passed';kind='Actual owned native byte-emitter execution';checks=9;executable=$pwsh;executableSha256=(Get-FileHash $pwsh).Hash;emitterSha256=(Get-FileHash $emitter).Hash;unicode=$text;timeoutChildIdentity=$identity;callerEncodingUnchanged=$true}
$evidence|ConvertTo-Json -Depth 4|Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
$evidence|ConvertTo-Json -Depth 4
