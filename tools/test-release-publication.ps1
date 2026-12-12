param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Regression destination must be new.'}
if(Test-Path Function:global:Get-CtxDropNativeUtf8Text){throw 'Run this isolated fixture in a fresh PowerShell process.'}
New-Item -ItemType Directory -Path $root|Out-Null
$ready=Join-Path $root 'ready';New-Item -ItemType Directory -Path $ready|Out-Null
. (Join-Path $PSScriptRoot 'StagedRelease.ps1')
$fixtureNames=@(Get-CtxDropStagedPackageNames '0.22.1')
$fixtureName=$fixtureNames[0]
foreach($name in $fixtureNames){[IO.File]::WriteAllText((Join-Path $ready $name),"fixture $name")}
$fixtureChecksums=@(foreach($name in $fixtureNames){(Get-CtxDropReleaseHash (Join-Path $ready $name))+'  '+$name})
[IO.File]::WriteAllLines((Join-Path $ready 'SHA256SUMS'),$fixtureChecksums)
$fixtureNotes="Original 180° — … café 中文`nExact semantic fixture notes."
[IO.File]::WriteAllText((Join-Path $ready 'release-notes.md'),$fixtureNotes,[Text.UTF8Encoding]::new($false))
$scriptPath=Join-Path $PSScriptRoot 'publish-release.ps1'
# Semantic mock only: retain publisher control flow but replace the native capture boundary.
# Actual raw-byte execution is independently covered by test-native-utf8.ps1.
$source=[IO.File]::ReadAllText($scriptPath)
$load=". (Join-Path `$PSScriptRoot 'NativeUtf8.ps1')"
if(([regex]::Matches($source,[regex]::Escape($load))).Count -ne 1){throw 'Publisher capture import changed; review the semantic fixture.'}
$loadStage=". (Join-Path `$PSScriptRoot 'StagedRelease.ps1')"
if(([regex]::Matches($source,[regex]::Escape($loadStage))).Count -ne 1){throw 'Publisher stage import changed.'}
$scriptPath=[scriptblock]::Create($source.Replace($load,'').Replace($loadStage,''))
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
        if($route -match '/git/matching-refs/') { ConvertTo-Json -InputObject @($(if($state.tagExists){@{ref='refs/tags/v0.22.1'}}));return }
        if($route -match '/git/refs$') {
            if($Arguments -notcontains 'POST' -or $Arguments -notcontains "sha=$revision" -or $Arguments -notcontains 'ref=refs/tags/v0.22.1'){throw 'Invalid reference creation contract.'}
            if($state.race){$state.tagExists=$true;$state.revision=if($state.race -eq 'matching'){$revision}else{'b'*40};throw 'Semantic native command failure'}
            [void]$state.mutations.Add('tag');$state.tagExists=$true;return
        }
        if($route -match '/git/ref/') { if(!$state.tagExists){throw 'Semantic native command failure'};@{object=@{type='commit';sha=$state.revision}}|ConvertTo-Json -Depth 4;return }
        if($route -match '/assets\?') { ConvertTo-Json -InputObject @($state.assets.Values|ForEach-Object{@{name=$_.name;size=$_.bytes.Length}}) -Depth 5;return }
        if($route -match '/releases/tags/') { throw 'Drafts cannot use published-release tag lookup (404).' }
        if($route -match '/releases$') {
            $notesArg=@($Arguments|Where-Object {$_.StartsWith('body=@')})
            if($Arguments -notcontains 'POST' -or $Arguments -notcontains 'draft=true' -or
                $Arguments -notcontains 'prerelease=false' -or $Arguments -notcontains 'tag_name=v0.22.1' -or
                $Arguments -notcontains 'name=CtxDrop 0.22.1' -or $Arguments -notcontains "target_commitish=$revision" -or
                $notesArg.Count -ne 1 -or [IO.File]::ReadAllText($notesArg[0].Substring(6),[Text.UTF8Encoding]::new($false,$true)) -cne $state.notes){
                throw 'Unexpected draft creation parameters or Unicode notes.'
            }
            if($state.release){throw 'Publisher attempted a second draft POST.'}
            [void]$state.mutations.Add('create')
            $state.release=@{id=1;tag_name='v0.22.1';name='CtxDrop 0.22.1';body=$state.notes;prerelease=$false;draft=$true;target_commitish=$revision}
            if($state.scenario -eq 'uncertain-post'){throw 'POST response was lost.'}
            if($state.scenario -eq 'missing-id'){@{draft=$true;tag_name=$state.release.tag_name;target_commitish=$revision}|ConvertTo-Json;return}
            $state.release|ConvertTo-Json;return
        }
        if($route -match '/releases\?') {
            $state.listCalls++
            if($state.scenario -eq 'full-page'){
                ConvertTo-Json -InputObject @(1..100|ForEach-Object{@{id=$_;tag_name="v0.0.$_"}});return
            }
            if($state.scenario -eq 'malformed-row'){ '[{}]';return }
            $listed=@()
            if($state.release -and $state.hiddenLists -gt 0){$state.hiddenLists--}
            elseif($state.release){
                $listed+= $state.release.Clone()
                switch($state.scenario){
                    'duplicate' {$listed+= $state.release.Clone();$listed[1].id=2}
                    'wrong-id' {$listed[0].id=2}
                    'not-draft' {$listed[0].draft=$false}
                    'changed-target' {$listed[0].target_commitish='b'*40}
                    'listing-error' {throw 'Listing failed.'}
                }
            }
            ConvertTo-Json -InputObject $listed -Depth 5;return
        }
        throw "Unexpected mock route: $route"
    }
    if($Arguments[0] -ne 'release'){throw 'Unexpected mocked command.'}
    switch($Arguments[1]){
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
function New-PublicationFixture([string]$Scenario,[int]$HiddenLists=0){
    return @{revision=$revision;notes=$fixtureNotes;tagExists=$false;race=$false;release=$null;assets=@{};
        mutations=[Collections.Generic.List[string]]::new();delays=[Collections.Generic.List[int]]::new();
        scenario=$Scenario;hiddenLists=$HiddenLists;listCalls=0}
}
# Substitute a script-local clock: validate the backoff without sleeps or network.
function Start-Sleep([int]$Seconds){[void]$global:CtxDropPublicationFixture.delays.Add($Seconds)}
try{
    $global:CtxDropPublicationFixture=New-PublicationFixture 'lag' 2
    & $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'
    $state=$global:CtxDropPublicationFixture
    if($state.release.draft -or $state.assets.Count -ne 4 -or ($state.mutations -join ',') -ne 'create,upload,upload,upload,upload,tag,publish'){throw 'Fresh untagged draft publication contract failed.'}
    if($state.listCalls -ne 4 -or ($state.delays -join ',') -ne '1,2'){throw 'Lag did not resolve via bounded read-only polling.'}
    $state.mutations.Clear()
    & $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'
    if($state.mutations.Count){throw 'Exact published retry mutated remote state.'}
    foreach($scenario in @('bytes','tag','metadata','notes','incomplete')){
        $oldBytes=$state.assets[$fixtureName].bytes
        switch($scenario){
            'bytes' {$state.assets[$fixtureName].bytes=[Text.Encoding]::UTF8.GetBytes('bad-bytes')}
            'tag' {$state.revision='b'*40}
            'metadata' {$state.release.name='wrong title'}
            'notes' {$state.release.body='Wrong Unicode 180┬░'}
            'incomplete' {$state.assets.Remove($fixtureName)}
        }
        $failed=$false
        try{& $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'}catch{$failed=$true}
        if(!$failed -or $state.mutations.Count){throw "Mismatch scenario did not refuse without mutation: $scenario"}
        $state.revision=$revision;$state.release.name='CtxDrop 0.22.1';$state.release.body=$fixtureNotes
        $state.assets[$fixtureName]=@{name=$fixtureName;bytes=$oldBytes}
    }
    # A matching interrupted draft can resume only its missing immutable assets.
    $state.release.draft=$true;$state.assets.Remove($fixtureName)
    & $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'
    if($state.release.draft -or ($state.mutations -join ',') -ne 'upload,publish'){throw 'Matching partial draft retry failed.'}
    $state.mutations.Clear();$state.release.draft=$true;$state.tagExists=$false;$state.race='foreign'
    $failed=$false
    try{& $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'}catch{$failed=$true}
    if(!$failed -or !$state.release.draft -or $state.mutations.Count){throw 'Foreign tag-creation race did not refuse without overwrite/publication.'}
    $state.race=$false;$state.tagExists=$false;$state.revision=$revision;$state.release.target_commitish='b'*40
    $failed=$false
    try{& $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'}catch{$failed=$true}
    if(!$failed -or $state.mutations.Count){throw 'Untagged draft with foreign target was not refused.'}
    $state.release.target_commitish=$revision;$state.race='matching'
    & $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'
    if($state.release.draft -or ($state.mutations -join ',') -ne 'publish'){throw 'Matching ref-creation race did not safely resume publication.'}
    foreach($case in @(
        @{name='never-visible';hidden=20;calls=6;message='did not become visible'},
        @{name='duplicate';hidden=1;calls=3;message='Duplicate remote releases'},
        @{name='wrong-id';hidden=0;calls=2;message='does not match new draft'},
        @{name='not-draft';hidden=0;calls=2;message='does not match new draft'},
        @{name='changed-target';hidden=0;calls=2;message='does not match new draft'},
        @{name='listing-error';hidden=0;calls=2;message='Listing failed'},
        @{name='missing-id';hidden=0;calls=1;message='did not return the expected identity'},
        @{name='uncertain-post';hidden=0;calls=1;message='POST response was lost'},
        @{name='full-page';hidden=0;calls=1;message='complete bounded release listing'},
        @{name='malformed-row';hidden=0;calls=1;message='listing has an incomplete entry'}
    )){
        $global:CtxDropPublicationFixture=New-PublicationFixture $case.name $case.hidden
        $state=$global:CtxDropPublicationFixture
        $errorText=''
        try{& $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'}catch{$errorText=$_.Exception.Message}
        $expectedMutations=if($case.name -in @('full-page','malformed-row')){''}else{'create'}
        if($errorText -notlike "*$($case.message)*" -or ($state.mutations -join ',') -ne $expectedMutations -or $state.tagExists -or
            $state.assets.Count -or $state.listCalls -ne $case.calls){
            throw "Unsafe or unexpected discovery result for $($case.name): $errorText"
        }
        if($case.name -eq 'never-visible' -and ($state.delays -join ',') -ne '1,2,4,8'){
            throw 'Missing draft did not stop at the retry limit.'
        }
    }
    # An Actions rerun cannot POST a second draft after the first response was lost.
    $global:CtxDropPublicationFixture=New-PublicationFixture 'uncertain-post'
    $state=$global:CtxDropPublicationFixture
    try{& $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture'}catch{
        if($_.Exception.Message -ne 'POST response was lost.'){throw}
    }
    $state.mutations.Clear();$state.hiddenLists=6
    $errorText=''
    try{& $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture' -ResumeOnly}catch{$errorText=$_.Exception.Message}
    if($errorText -notlike '*retry will not create*' -or $state.mutations.Count -or $state.tagExists){throw 'Invisible resume created or changed state.'}
    & $scriptPath -Version '0.22.1' -ExpectedRevision $revision -Directory $ready -Repository 'owner/fixture' -ResumeOnly
    if($state.release.draft -or ($state.mutations -join ',') -ne 'upload,upload,upload,upload,tag,publish'){
        throw 'Visible resume could not publish the exact draft without a second creation.'
    }
    $after=@([Console]::InputEncoding,[Console]::OutputEncoding,$OutputEncoding)
    foreach($index in 0..2){if(![object]::ReferenceEquals($before[$index],$after[$index])){throw 'Caller encoding changed.'}}
    [ordered]@{status='Passed';kind='Semantic publication mock, no native gh execution or network';unicodeNotes=$state.release.body;checks=24;callerEncodingUnchanged=$true}|ConvertTo-Json|Set-Content (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
    Write-Output 'PASS: absent tag, draft tag-lookup 404 guard, exact retry, five mismatch refusals, partial draft resume, matching/foreign ref races and foreign draft target; bounded draft discovery, identity refusals and resume-only safety. No network calls.'
}finally{
    Remove-Item Function:global:Get-CtxDropNativeUtf8Text
    Remove-Variable CtxDropPublicationFixture -Scope Global
}
