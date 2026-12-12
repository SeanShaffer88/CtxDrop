param(
    [Parameter(Mandatory)][ValidateSet('win-x64')][string]$Runtime,
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9.-]+)?$')][string]$Version,
    [Parameter(Mandatory)][string]$Destination,
    [ValidateSet('Portable','User')][string]$StateMode='Portable',
    [switch]$IncludeBackgroundRemoval,
    [switch]$AllowDirty
)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Split-Path $PSScriptRoot -Parent))
$output=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $output){throw 'Package destination must be new.'}
$revision=(& git -C $repo rev-parse HEAD).Trim()
if($LASTEXITCODE){throw 'Cannot determine source revision.'}
$dirty=[bool](& git -C $repo status --porcelain)
if($LASTEXITCODE){throw 'Cannot determine source state.'}
if($dirty -and !$AllowDirty){throw 'Source is dirty. Commit verified inputs, or explicitly use -AllowDirty for a test artifact.'}
New-Item -ItemType Directory -Path $output|Out-Null
$hostName="CtxDrop-$Version-$Runtime"
$hostRoot=Join-Path $output $hostName
$cliRoot=Join-Path $hostRoot 'cli'
function Publish([string]$Project,[string]$Target,[string]$Assembly){
    & dotnet publish (Join-Path $repo $Project) -c Release -r $Runtime --self-contained true "-p:Version=$Version" -p:PublishSingleFile=false -p:IncludeNativeLibrariesForSelfExtract=false -o $Target -nologo
    if($LASTEXITCODE){throw "Publish failed ($LASTEXITCODE): $Project"}
    foreach($name in @("$Assembly.exe","$Assembly.dll","$Assembly.deps.json","$Assembly.runtimeconfig.json",'coreclr.dll','hostfxr.dll','hostpolicy.dll')){
        if(!(Test-Path -LiteralPath (Join-Path $Target $name) -PathType Leaf)){throw "Standalone archive publish lacks separate runtime payload: $name"}
    }
}
# Native GUI and reusable CLI have mutually exclusive CtxDrop assembly identities.
# Separate publish folders avoid a loader conflict or silent DLL replacement.
Publish 'src/CtxDrop/CtxDrop.csproj' $hostRoot 'CtxDrop'
Publish 'src/CtxDrop.Cli/CtxDrop.Cli.csproj' $cliRoot 'ctxdrop-cli'
if($StateMode -eq 'Portable'){[IO.File]::WriteAllText((Join-Path $cliRoot 'CtxDrop.portable'),'')}
$nativeVersion=(Get-Item -LiteralPath (Join-Path $hostRoot 'CtxDrop.exe')).VersionInfo.ProductVersion
if(($nativeVersion -split '\+',2)[0] -ne $Version){throw 'Native executable version mismatch.'}
function Complete-Tree([string]$Root,[string]$Kind){
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $Root 'LICENSE') -Force
    Copy-Item -LiteralPath (Join-Path $repo 'THIRD-PARTY-NOTICES.txt') -Destination (Join-Path $Root 'THIRD-PARTY-NOTICES.txt') -Force
    if($StateMode -eq 'Portable' -and $Kind -eq 'desktop'){[IO.File]::WriteAllText((Join-Path $Root 'CtxDrop.portable'),'')}
    $manifest=[ordered]@{schema='ctxdrop.package/1';version=$Version;revision=$revision;dirty=$dirty;runtime=$Runtime;kind=$Kind;stateMode=$StateMode;createdUtc=[DateTime]::UtcNow.ToString('o')}
    $manifest|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $Root 'BUILD-MANIFEST.json') -Encoding utf8NoBOM
    $files=@(Get-ChildItem -LiteralPath $Root -Recurse -File|Sort-Object FullName|ForEach-Object{[ordered]@{path=[IO.Path]::GetRelativePath($Root,$_.FullName).Replace('\','/');bytes=$_.Length;sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}})
    $files|ConvertTo-Json -Depth 3|Set-Content -LiteralPath (Join-Path $Root 'FILE-HASHES.json') -Encoding utf8NoBOM
}
function Archive([string]$Root,[string[]]$Executables){
    $archive=$Root+'.zip'
    Compress-Archive -LiteralPath $Root -DestinationPath $archive -CompressionLevel Optimal
    return $archive
}
Complete-Tree $hostRoot 'desktop'
$artifacts=@(Archive $hostRoot @('CtxDrop.exe','ctxdrop-cli.exe'))
if($IncludeBackgroundRemoval){
    $background=Join-Path $output "CtxDrop-BackgroundRemoval-$Version-$Runtime"
    Publish 'src/CtxDrop.BackgroundRemoval/CtxDrop.BackgroundRemoval.csproj' $background 'CtxDrop.BackgroundRemoval'
    Complete-Tree $background 'background-removal'
    $artifacts+=Archive $background @('CtxDrop.BackgroundRemoval')
}
$summary=@($artifacts|ForEach-Object{$item=Get-Item -LiteralPath $_;[ordered]@{path=$item.FullName;bytes=$item.Length;sha256=(Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant()}})
$summary|ConvertTo-Json -Depth 3|Set-Content -LiteralPath (Join-Path $output 'package-artifacts.json') -Encoding utf8NoBOM
$summary|ConvertTo-Json -Depth 3
