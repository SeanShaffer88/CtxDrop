param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'ReleaseSource.ps1')
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Release-source fixture destination must be new.'}
$before=@([Console]::InputEncoding,[Console]::OutputEncoding,$OutputEncoding)
$git=(Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
function Git-Fixture([string[]]$arguments){
    & $git -C $root @arguments | Out-Null
    if($LASTEXITCODE){throw 'Owned Git fixture operation failed.'}
}
function Commit-Fixture {
    Git-Fixture @('add','--','Directory.Build.props','CHANGELOG.md')
    Git-Fixture @('commit','-q','-m','Original release text fixture')
    $revision=(& $git -C $root rev-parse HEAD).Trim()
    if($LASTEXITCODE){throw 'Fixture revision cannot be read.'}
    return $revision
}
function Refuse([scriptblock]$operation,[string]$expected){
    $rejected=$false
    try{& $operation | Out-Null}catch{
        if($_.Exception.ToString() -notmatch $expected){throw}
        $rejected=$true
    }
    if(!$rejected){throw 'Invalid committed source was accepted.'}
}
New-Item -ItemType Directory -Path $root|Out-Null
Git-Fixture @('init','-q')
Git-Fixture @('config','user.name','CtxDrop owned fixture')
Git-Fixture @('config','user.email','fixture@invalid.example')
Git-Fixture @('config','core.autocrlf','false')
$utf8=[Text.UTF8Encoding]::new($false,$true)
$text="## [1.2.3-beta.1]`n`n180° — … café 中文`nSecond line.`n"
$props='<Project><PropertyGroup><Version>1.2.3-beta.1</Version></PropertyGroup></Project>'
[IO.File]::WriteAllText((Join-Path $root 'Directory.Build.props'),$props,$utf8)
[IO.File]::WriteAllText((Join-Path $root 'CHANGELOG.md'),$text,$utf8)
$revision=Commit-Fixture
$actual=Get-CtxDropReleaseSourceText $root $revision 'CHANGELOG.md'
if($actual -cne $text -or [Convert]::ToHexString($utf8.GetBytes($actual)) -cne [Convert]::ToHexString($utf8.GetBytes($text))){throw 'UTF8 committed bytes changed.'}
if((Get-CtxDropReleaseSourceText $root $revision 'Directory.Build.props') -cne $props){throw 'Committed props changed.'}
[IO.File]::WriteAllText((Join-Path $root 'CHANGELOG.md'),'uncommitted working-file decoy',$utf8)
if((Get-CtxDropReleaseSourceText $root $revision 'CHANGELOG.md') -cne $text){throw 'Reader used the working file.'}
[IO.File]::WriteAllBytes((Join-Path $root 'CHANGELOG.md'),[byte[]]@(0xC3,0x28))
$invalid=Commit-Fixture
Refuse {Get-CtxDropReleaseSourceText $root $invalid 'CHANGELOG.md'} 'DecoderFallbackException'
Git-Fixture @('rm','-q','--','CHANGELOG.md')
Git-Fixture @('commit','-q','-m','Missing blob fixture')
$missing=(& $git -C $root rev-parse HEAD).Trim()
Refuse {Get-CtxDropReleaseSourceText $root $missing 'CHANGELOG.md'} 'Native UTF8 command failed.*128'
Refuse {Get-CtxDropReleaseSourceText $root ('0'*40) 'CHANGELOG.md'} 'Native UTF8 command failed.*128'
[IO.File]::WriteAllBytes((Join-Path $root 'CHANGELOG.md'),[byte[]]::new(4MB+1))
$oversized=Commit-Fixture
Refuse {Get-CtxDropReleaseSourceText $root $oversized 'CHANGELOG.md'} 'output limit'
$after=@([Console]::InputEncoding,[Console]::OutputEncoding,$OutputEncoding)
foreach($index in 0..2){if(![object]::ReferenceEquals($before[$index],$after[$index])){throw 'Caller encoding changed.'}}
$evidence=[ordered]@{status='Passed';checks=8;unicode=$text;revision=$revision;invalidUtf8Revision=$invalid;missingBlobRevision=$missing;oversizedRevision=$oversized;callerEncodingUnchanged=$true}
$evidence|ConvertTo-Json -Depth 3|Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
$evidence|ConvertTo-Json -Depth 3
