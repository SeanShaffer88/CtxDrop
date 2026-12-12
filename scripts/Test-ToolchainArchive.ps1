$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../packaging/installer-patches/ToolchainArchive.ps1')
$pin='1d4842404cc394b15e49978707e8995c8ba29da366bcd2c34561381ddd556d5e'
function Entry([string]$Path,[string]$Attributes='D drwxr-xr-x',[string]$Size='0'){
    "Path = $Path`nSize = $Size`nPacked Size = 0`nAttributes = $Attributes`nCRC = `nMethod = `n"
}
$upper=Entry 'w64devkit/share/nsis/Bin';$lower=Entry 'w64devkit/share/nsis/bin'
$positive=Read-CtxDropToolchainListing -Listing ("----------`n"+$upper+"`n"+$lower) -ArchiveSha256 $pin
if($positive.names.Count -ne 1 -or $positive.entries -ne 2 -or $positive.coalescedDirectoryAliases.Count -ne 1){throw 'Known directory pair did not coalesce exactly once.'}
$checks=1
foreach($listing in @(
    ("----------`n"+$upper+"`n"+(Entry 'w64devkit/share/nsis/bin' 'A -rw-r--r--')),
    ("----------`n"+$upper+"`n"+(Entry 'w64devkit/share/nsis/bin' 'D drwx------')),
    ("----------`n"+$upper+"`n"+(Entry 'w64devkit/share/nsis/bin' 'D drwxr-xr-x' '1')),
    ("----------`n"+(Entry 'w64devkit/Bin')+"`n"+(Entry 'w64devkit/bin')),
    ("----------`n"+$upper+"`n"+$lower+"`n"+$upper),
    ("----------`n"+(Entry 'w64devkit/file' 'A -rw-r--r--')+"`n"+(Entry 'w64devkit/file' 'A -rw-r--r--')),
    ("----------`n"+(Entry '../outside')),
    ("----------`n"+(Entry 'C:/outside')),
    ("----------`n"+(Entry 'w64devkit/link')+"Symbolic Link = outside`n"),
    ("----------`n"+(Entry 'w64devkit/file' 'A -rw-r--r--' '2147483649'))
)){
    $refused=$false;try{Read-CtxDropToolchainListing -Listing $listing -ArchiveSha256 $pin|Out-Null}catch{$refused=$true}
    if(!$refused){throw 'Invalid archive listing was accepted.'};$checks++
}
$refused=$false;try{Read-CtxDropToolchainListing -Listing ("----------`n"+$upper) -ArchiveSha256 ('0'*64)|Out-Null}catch{$refused=$true}
if(!$refused){throw 'Wrong archive identity was accepted.'};$checks++
Write-Output "$checks toolchain archive boundary checks passed."
