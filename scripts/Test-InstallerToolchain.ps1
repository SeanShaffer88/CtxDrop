param([Parameter(Mandatory)][string]$Destination,[Parameter(Mandatory)][string]$SevenZip,[Parameter(Mandatory)][string]$PositiveProvisionDirectory)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Toolchain test destination must be new.'}
New-Item -ItemType Directory $root|Out-Null
$script=Join-Path $PSScriptRoot '../tools/provision-installer-toolchain.ps1'
$invalid=Join-Path $root 'invalid-archive.exe';[IO.File]::WriteAllBytes($invalid,[byte[]](1,2,3))
$bad=Join-Path $root 'bad-hash'
$refused=$false;try{& $script -Destination $bad -SevenZip $SevenZip -ArchivePath $invalid|Out-Null}catch{$refused=$_.Exception.Message -match 'size/hash mismatch'}
if(!$refused -or (Test-Path (Join-Path $bad 'ctxdrop-installer-toolchain.json')) -or (Test-Path (Join-Path $bad 'archive-list.txt'))){throw 'Bad archive was not refused before inspection with no completion receipt.'}
$sameSize=Join-Path $root 'same-size-wrong-hash.exe'
$file=[IO.File]::Open($sameSize,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
try{$file.SetLength(69533216)}finally{$file.Dispose()}
$wrongHash=Join-Path $root 'wrong-hash'
$refused=$false;try{& $script -Destination $wrongHash -SevenZip $SevenZip -ArchivePath $sameSize|Out-Null}catch{$refused=$_.Exception.Message -match 'size/hash mismatch'}
if(!$refused -or (Test-Path (Join-Path $wrongHash 'archive-list.txt')) -or (Test-Path (Join-Path $wrongHash 'ctxdrop-installer-toolchain.json'))){throw 'Same-size incorrect digest reached inspection or a completion receipt.'}
$existing=Join-Path $root 'existing';New-Item -ItemType Directory $existing|Out-Null
$marker=Join-Path $existing 'preserve.txt';[IO.File]::WriteAllText($marker,'preserve')
$hash=(Get-FileHash -LiteralPath $marker).Hash
$refused=$false;try{& $script -Destination $existing -SevenZip $SevenZip -ArchivePath $invalid|Out-Null}catch{$refused=$_.Exception.Message -match 'must be new'}
if(!$refused -or (Get-FileHash -LiteralPath $marker).Hash -ne $hash){throw 'Existing destination was changed.'}
$positive=Get-Content -LiteralPath (Join-Path $PositiveProvisionDirectory 'ctxdrop-installer-toolchain.json') -Raw|ConvertFrom-Json
if($positive.archiveSha256 -cne '1d4842404cc394b15e49978707e8995c8ba29da366bcd2c34561381ddd556d5e' -or
    $positive.archiveBytes -ne 69533216 -or $positive.target -cne 'x86_64-w64-mingw32' -or
    @($positive.coalescedDirectoryAliases).Count -ne 1 -or
    $positive.gccSha256 -ne (Get-FileHash -LiteralPath (Join-Path $positive.gnuBinDirectory 'gcc.exe')).Hash -or
    $positive.windresSha256 -ne (Get-FileHash -LiteralPath (Join-Path $positive.gnuBinDirectory 'windres.exe')).Hash){throw 'Actual positive provision receipt/compiler bytes differ.'}
[ordered]@{schema='ctxdrop.toolchain-guards/1';badArchiveRefusedBeforeInspection=$true;wrongSameSizeHashRefused=$true;existingDestinationPreserved=$true;actualPositiveReceiptAndBinariesMatch=$true}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
Write-Output 'Four offline provisioner refusal/positive-consumption checks passed.'
