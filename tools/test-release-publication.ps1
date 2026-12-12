param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Regression destination must be new.'}
if(Test-Path Function:global:Get-CtxDropNativeUtf8Text){throw 'Run this isolated fixture in a fresh PowerShell process.'}
New-Item -ItemType Directory -Path $root|Out-Null
$ready=Join-Path $root 'ready';New-Item -ItemType Directory -Path $ready|Out-Null
foreach($index in 1..5){[IO.File]::WriteAllText((Join-Path $ready "fixture-$index.zip"),"fixture-$index")}
[IO.File]::WriteAllText((Join-Path $ready 'SHA256SUMS'),'original fixture checksums')
$fixtureNotes="Original 180° — … café 中文`nExact semantic fixture notes."
[IO.File]::WriteAllText((Join-Path $ready 'release-notes.md'),$fixtureNotes,[Text.UTF8Encoding]::new($false))
$scriptPath=Join-Path $PSScriptRoot 'publish-release.ps1'
# Semantic mock only: retain publisher control flow but replace the native capture boundary.
# Actual raw-byte execution is independently covered by test-native-utf8.ps1.
$source=[IO.File]::ReadAllText($scriptPath)
$load=". (Join-Path `$PSScriptRoot 'NativeUtf8.ps1')"
if(([regex]::Matches($source,[regex]::Escape($load))).Count -ne 1){throw 'Publisher capture import changed; review the semantic fixture.'}
$scriptPath=[scriptblock]::Create($source.Replace($load,''))
$before=@([Console]::InputEncoding,[Console]::OutputEncoding,$OutputEncoding)
$revision='a'*40
$global:CtxDropPublicationFixture=$null
function global:Get-CtxDropNativeUtf8Text {
    param([string]$Executable,[string[]]$ArgumentList,[int]$TimeoutSeconds,[int]$MaxOutputBytes,[int]$MaxErrorBytes)
    $actualGh=(Get-Command gh -CommandType Application -ErrorAction Stop|Select-Object -First 1).Source
    if($Executable -cne $actualGh -or $TimeoutSeconds -ne 600 -or $MaxOutputBytes -ne 4MB -or $MaxErrorBytes -ne 64KB){throw 'Publisher capture boundary differs.'}
    $Arguments=$ArgumentList
    $state=$global:CtxDropPublicationFixture
    if($Arguments[0] -eq 'api'){
        $route=$Arguments[1]
        if($route -match '/git/matching-refs/') { ConvertTo-Json -InputObject @($(if($state.tagExists){@{ref='refs/tags/v1.2.3-beta.1'}}));return }
        if($route -match '/git/refs$') {
            if($Arguments -notcontains 'POST' -or $Arguments -notcontains "sha=$revision" -or $Arguments -notcontains 'ref=refs/tags/v1.2.3-beta.1'){throw 'Invalid reference creation contract.'}
            if($state.race){$state.tagExists=$true;$state.revision=if($state.race -eq 'matching'){$revision}else{'b'*40};throw 'Semantic native command failure'}
            [void]$state.mutations.Add('tag');$state.tagExists=$true;return
        }
        if($route -match '/git/ref/') { if(!$state.tagExists){throw 'Semantic native command failure'};@{object=@{type='commit';sha=$state.revision}}|ConvertTo-Json -Depth 4;return }
        if($route -match '/assets\?') { ConvertTo-Json -InputObject @($state.assets.Values|ForEach-Object{@{name=$_.name;size=$_.bytes.Length}}) -Depth 5;return }
        if($route -match '/releases/tags/') { throw 'Drafts cannot use published-release tag lookup (404).' }
        if($route -match '/releases\?') { ConvertTo-Json -InputObject @($(if($state.release){$state.release})) -Depth 5;return }
        throw "Unexpected mock route: $route"
    }
    if($Arguments[0] -ne 'release'){throw 'Unexpected mocked command.'}
    switch($Arguments[1]){
        'create' {
            $notesPath=$Arguments[[Array]::IndexOf($Arguments,'--notes-file')+1]
            if([IO.File]::ReadAllText($notesPath,[Text.UTF8Encoding]::new($false,$true)) -cne $state.notes){throw 'Unicode draft notes differ.'}
            [void]$state.mutations.Add('create')
            $state.release=@{id=1;tag_name='v1.2.3-beta.1';name='CtxDrop 1.2.3-beta.1';body=$state.notes;prerelease=$true;draft=$true;target_commitish=$revision}
        }
        'upload' {
            [void]$state.mutations.Add('upload')
            $file=Get-Item -LiteralPath $Arguments[3]
            $state.assets[$file.Name]=@{name=$file.Name;bytes=[IO.File]::ReadAllBytes($file.FullName)}
        }
        'download' {
            $name=$Arguments[[Array]::IndexOf($Arguments,'--pattern')+1]
            $directory=$Arguments[[Array]::IndexOf($Arguments,'--dir')+1]
            [IO.File]::WriteAllBytes((Join-Path $directory $name),$state.assets[$name].bytes)
        }
        'edit' { if(!$state.tagExists -or $state.revision -ne $revision){throw 'Publish preceded exact tag verification.'};[void]$state.mutations.Add('publish');$state.release.draft=$false }
        default {throw 'Unexpected mocked release command.'}
    }
}
try{
    $global:CtxDropPublicationFixture=@{revision=$revision;notes=$fixtureNotes;tagExists=$false;race=$false;release=$null;assets=@{};mutations=[Collections.Generic.List[string]]::new()}
    & $scriptPath -Version '1.2.3-beta.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'
    $state=$global:CtxDropPublicationFixture
    if($state.release.draft -or $state.assets.Count -ne 6 -or ($state.mutations -join ',') -ne 'create,upload,upload,upload,upload,upload,upload,tag,publish'){throw 'Fresh untagged draft publication contract failed.'}
    $state.mutations.Clear()
    & $scriptPath -Version '1.2.3-beta.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'
    if($state.mutations.Count){throw 'Exact published retry mutated remote state.'}
    foreach($scenario in @('bytes','tag','metadata','notes','incomplete')){
        $oldBytes=$state.assets['fixture-1.zip'].bytes
        switch($scenario){
            'bytes' {$state.assets['fixture-1.zip'].bytes=[Text.Encoding]::UTF8.GetBytes('bad-bytes')}
            'tag' {$state.revision='b'*40}
            'metadata' {$state.release.name='wrong title'}
            'notes' {$state.release.body='Wrong Unicode 180┬░'}
            'incomplete' {$state.assets.Remove('fixture-1.zip')}
        }
        $failed=$false
        try{& $scriptPath -Version '1.2.3-beta.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'}catch{$failed=$true}
        if(!$failed -or $state.mutations.Count){throw "Mismatch scenario did not refuse without mutation: $scenario"}
        $state.revision=$revision;$state.release.name='CtxDrop 1.2.3-beta.1';$state.release.body=$fixtureNotes
        $state.assets['fixture-1.zip']=@{name='fixture-1.zip';bytes=$oldBytes}
    }
    # A matching interrupted draft can resume only its missing immutable assets.
    $state.release.draft=$true;$state.assets.Remove('fixture-1.zip')
    & $scriptPath -Version '1.2.3-beta.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'
    if($state.release.draft -or ($state.mutations -join ',') -ne 'upload,publish'){throw 'Matching partial draft retry failed.'}
    $state.mutations.Clear();$state.release.draft=$true;$state.tagExists=$false;$state.race='foreign'
    $failed=$false
    try{& $scriptPath -Version '1.2.3-beta.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'}catch{$failed=$true}
    if(!$failed -or !$state.release.draft -or $state.mutations.Count){throw 'Foreign tag-creation race did not refuse without overwrite/publication.'}
    $state.race=$false;$state.tagExists=$false;$state.revision=$revision;$state.release.target_commitish='b'*40
    $failed=$false
    try{& $scriptPath -Version '1.2.3-beta.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'}catch{$failed=$true}
    if(!$failed -or $state.mutations.Count){throw 'Untagged draft with foreign target was not refused.'}
    $state.release.target_commitish=$revision;$state.race='matching'
    & $scriptPath -Version '1.2.3-beta.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'
    if($state.release.draft -or ($state.mutations -join ',') -ne 'publish'){throw 'Matching ref-creation race did not safely resume publication.'}
    $after=@([Console]::InputEncoding,[Console]::OutputEncoding,$OutputEncoding)
    foreach($index in 0..2){if(![object]::ReferenceEquals($before[$index],$after[$index])){throw 'Caller encoding changed.'}}
    [ordered]@{status='Passed';kind='Semantic publication mock, no native gh execution or network';unicodeNotes=$state.release.body;checks=11;callerEncodingUnchanged=$true}|ConvertTo-Json|Set-Content (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
    Write-Output 'PASS: absent tag, draft tag-lookup 404 guard, exact retry, five mismatch refusals, partial draft resume, matching/foreign ref races and foreign draft target. No network calls.'
}finally{
    Remove-Item Function:global:Get-CtxDropNativeUtf8Text
    Remove-Variable CtxDropPublicationFixture -Scope Global
}
