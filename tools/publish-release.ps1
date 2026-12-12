param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-(beta|rc)(\.\d+)?)?$')][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$ExpectedRevision,
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')][string]$Repository,
    [switch]$ResumeOnly
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'NativeUtf8.ps1')
$root=[IO.Path]::GetFullPath($Directory)
$tag="v$Version"
$notes=Get-Content -LiteralPath (Join-Path $root 'release-notes.md') -Raw
$files=@(Get-ChildItem -LiteralPath $root -File|Where-Object Name -NE 'release-notes.md')
if($files.Count -ne 6 -or !($files.Name -contains 'SHA256SUMS')){throw 'Expected five verified packages and SHA256SUMS.'}
function Invoke-GitHub([string[]]$Arguments){
    $gh=(Get-Command gh -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    return Get-CtxDropNativeUtf8Text -Executable $gh -ArgumentList $Arguments -TimeoutSeconds 600 -MaxOutputBytes 4MB -MaxErrorBytes 64KB
}
function Verify-RemoteTag {
    $ref=Invoke-GitHub @('api',"repos/$Repository/git/ref/tags/$tag")|ConvertFrom-Json
    $object=$ref.object
    for($depth=0;$object.type -eq 'tag' -and $depth -lt 4;$depth++){$object=(Invoke-GitHub @('api',"repos/$Repository/git/tags/$($object.sha)")|ConvertFrom-Json).object}
    if($object.type -ne 'commit' -or $object.sha -ne $ExpectedRevision){throw 'Existing remote tag targets a different revision; no retagging is allowed.'}
}
function Test-RemoteTag {
    $refs=Invoke-GitHub @('api',"repos/$Repository/git/matching-refs/tags/$tag")|ConvertFrom-Json
    $exact=@($refs|Where-Object ref -EQ "refs/tags/$tag")
    if($exact.Count -gt 1){throw 'Duplicate exact remote tag references.'}
    return $exact.Count -eq 1
}
function Ensure-RemoteTag {
    if(!(Test-RemoteTag)){
        try{$null=Invoke-GitHub @('api',"repos/$Repository/git/refs",'--method','POST','-f',"ref=refs/tags/$tag",'-f',"sha=$ExpectedRevision")}
        catch{
            # A concurrent creator is acceptable only if its exact reference verifies below.
            if(!(Test-RemoteTag)){throw}
        }
    }
    Verify-RemoteTag
}
function Find-RemoteRelease {
    $releases=ConvertFrom-Json -InputObject (Invoke-GitHub @('api',"repos/$Repository/releases?per_page=100")) -NoEnumerate
    if($releases -isnot [array] -or $releases.Count -ge 100){throw 'Cannot verify a complete bounded release listing.'}
    foreach($row in $releases){
        if($row.tag_name -isnot [string] -or [string]::IsNullOrWhiteSpace($row.tag_name)){
            throw 'Release listing has an incomplete entry. Cannot verify that a draft is absent.'
        }
    }
    $matching=@($releases|Where-Object tag_name -EQ $tag)
    if($matching.Count -gt 1){throw 'Duplicate remote releases.'}
    if($matching.Count){return $matching[0]}
}
function Wait-RemoteRelease {
    foreach($delay in @(0,1,2,4,8)){
        if($delay){Start-Sleep -Seconds $delay}
        $listed=Find-RemoteRelease
        if($listed){return $listed}
    }
}
$release=if($ResumeOnly){Wait-RemoteRelease}else{Find-RemoteRelease}
if(!$release){
    if($ResumeOnly){throw 'No existing release or draft became visible. A retry will not create a new draft.'}
    # A matching tag may already exist from a tag-triggered workflow. Never retag it.
    $tagAlreadyExists=Test-RemoteTag
    if($tagAlreadyExists){Verify-RemoteTag}
    $prerelease=$Version.Contains('-').ToString().ToLowerInvariant()
    $notesPath=Join-Path $root 'release-notes.md'
    # The REST create response gives an exact ID; never repeat this POST on uncertainty.
    $created=Invoke-GitHub @('api',"repos/$Repository/releases",'--method','POST',
        '-f',"tag_name=$tag",'-f',"name=CtxDrop $Version",'-f',"target_commitish=$ExpectedRevision",
        '-F','draft=true','-F',"prerelease=$prerelease",'-F',"body=@$notesPath")|ConvertFrom-Json
    [long]$createdId=0
    if(![long]::TryParse([string]$created.id,[ref]$createdId) -or $createdId -le 0 -or
        $created.tag_name -cne $tag -or $created.draft -isnot [bool] -or !$created.draft -or
        (!$tagAlreadyExists -and $created.target_commitish -cne $ExpectedRevision)){
        throw 'GitHub did not return the expected identity for the new draft. No further changes are allowed.'
    }
    # The later gh release commands resolve by tag; wait until the authorized listing agrees with the POST.
    $release=Wait-RemoteRelease
    if(!$release){throw "New draft ID $createdId did not become visible within the retry limit. Retry the failed job; do not create another draft."}
    if($release.id -ne $createdId -or !$release.draft -or (!$tagAlreadyExists -and $release.target_commitish -cne $ExpectedRevision)){
        throw "Remote release does not match new draft ID $createdId and revision."
    }
}
[long]$releaseId=0
if(![long]::TryParse([string]$release.id,[ref]$releaseId) -or $releaseId -le 0 -or $release.draft -isnot [bool]){
    throw 'Remote release identity is incomplete.'
}
if(Test-RemoteTag){Verify-RemoteTag}
elseif(!$release.draft -or $release.target_commitish -ne $ExpectedRevision){throw 'An untagged draft must target the exact expected revision.'}
if($release.tag_name -cne $tag -or $release.name -cne "CtxDrop $Version" -or $release.prerelease -ne $Version.Contains('-') -or $release.body.Trim() -cne $notes.Trim()){
    throw 'Existing release metadata differs. No overwrite is allowed.'
}
$assets=@(Invoke-GitHub @('api',"repos/$Repository/releases/$releaseId/assets?per_page=100")|ConvertFrom-Json)
if(@($assets|Where-Object{$files.Name -notcontains $_.name}).Count){throw 'Existing release has unexpected assets; no deletion is allowed.'}
$scratch=Join-Path ([IO.Path]::GetDirectoryName($root)) ('release-remote-check-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch|Out-Null
foreach($asset in $assets){
    $local=@($files|Where-Object Name -EQ $asset.name)
    if($local.Count -ne 1 -or $asset.size -ne $local[0].Length){throw 'Existing asset size/name mismatch; no overwrite is allowed.'}
    $download=Join-Path $scratch $asset.name
    $null=Invoke-GitHub @('release','download',$tag,'--repo',$Repository,'--pattern',$asset.name,'--dir',$scratch)
    if((Get-FileHash -LiteralPath $download).Hash -ne (Get-FileHash -LiteralPath $local[0].FullName).Hash){throw 'Existing release asset hash mismatch; no overwrite is allowed.'}
}
$missing=@($files|Where-Object{$assets.name -notcontains $_.Name})
if(!$release.draft -and $missing.Count){throw 'Published release is incomplete. Refusing to mutate it.'}
foreach($file in $missing){$null=Invoke-GitHub @('release','upload',$tag,$file.FullName,'--repo',$Repository)}
# Read back the full remote set before leaving draft state.
$remote=@(Invoke-GitHub @('api',"repos/$Repository/releases/$releaseId/assets?per_page=100")|ConvertFrom-Json)
if($remote.Count -ne $files.Count){throw 'Remote asset inventory is incomplete.'}
foreach($asset in $remote){
    $local=@($files|Where-Object Name -EQ $asset.name)
    if($local.Count -ne 1 -or $asset.size -ne $local[0].Length){throw 'Remote asset inventory differs.'}
    if($missing.Name -contains $asset.name){
        $null=Invoke-GitHub @('release','download',$tag,'--repo',$Repository,'--pattern',$asset.name,'--dir',$scratch)
        if((Get-FileHash -LiteralPath (Join-Path $scratch $asset.name)).Hash -ne (Get-FileHash -LiteralPath $local[0].FullName).Hash){throw 'Uploaded remote asset hash mismatch.'}
    }
}
if($release.draft){
    # Draft creation does not create a Git reference. Create it only after all assets verify.
    Ensure-RemoteTag
    $null=Invoke-GitHub @('release','edit',$tag,'--repo',$Repository,'--draft=false')
}
Verify-RemoteTag
Write-Output "Verified release $tag at $ExpectedRevision; exact existing publication is a no-op."
