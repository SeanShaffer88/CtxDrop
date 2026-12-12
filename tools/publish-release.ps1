param(
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-(beta|rc)(\.\d+)?)?$')][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$ExpectedRevision,
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$')][string]$Repository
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
$releases=Invoke-GitHub @('api',"repos/$Repository/releases?per_page=100")|ConvertFrom-Json
$matching=@($releases|Where-Object tag_name -EQ $tag)
if($matching.Count -gt 1){throw 'Duplicate remote releases.'}
$release=if($matching.Count){$matching[0]}else{$null}
if(!$release){
    # A matching tag may already exist from a tag-triggered workflow. Never retag it.
    if(Test-RemoteTag){Verify-RemoteTag}
    $arguments=@('release','create',$tag,'--repo',$Repository,'--title',"CtxDrop $Version",'--notes-file',(Join-Path $root 'release-notes.md'),'--target',$ExpectedRevision,'--draft')
    if($Version.Contains('-')){$arguments+='--prerelease'}
    $null=Invoke-GitHub $arguments
    # REST's tag lookup is for published releases. Authorized listing includes drafts.
    $created=@(Invoke-GitHub @('api',"repos/$Repository/releases?per_page=100")|ConvertFrom-Json|Where-Object tag_name -EQ $tag)
    if($created.Count -ne 1){throw 'New draft was not uniquely visible in the bounded release listing.'}
    $release=$created[0]
}
if(Test-RemoteTag){Verify-RemoteTag}
elseif(!$release.draft -or $release.target_commitish -ne $ExpectedRevision){throw 'An untagged draft must target the exact expected revision.'}
if($release.name -ne "CtxDrop $Version" -or $release.prerelease -ne $Version.Contains('-') -or $release.body.Trim() -ne $notes.Trim()){
    throw 'Existing release metadata differs. No overwrite is allowed.'
}
$assets=@(Invoke-GitHub @('api',"repos/$Repository/releases/$($release.id)/assets?per_page=100")|ConvertFrom-Json)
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
$remote=@(Invoke-GitHub @('api',"repos/$Repository/releases/$($release.id)/assets?per_page=100")|ConvertFrom-Json)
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
