param(
    [Parameter(Mandatory)][string]$SourceDirectory,
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$RustBinDirectory,
    [Parameter(Mandatory)][string]$GnuBinDirectory
)
$ErrorActionPreference='Stop'
$patchRoot=Join-Path $PSScriptRoot '../packaging/installer-patches'
. (Join-Path $patchRoot 'InstallerTool.ps1')
$source=[IO.Path]::GetFullPath($SourceDirectory)
$destinationRoot=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $destinationRoot){throw 'Installer tool destination must be new.'}
if(!(Test-Path -LiteralPath $source -PathType Container) -or (Get-Item -LiteralPath $source).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Expected a plain verified source directory.'}
$rust=[IO.Path]::GetFullPath($RustBinDirectory);$gnu=[IO.Path]::GetFullPath($GnuBinDirectory)
foreach($tool in @((Join-Path $rust 'rustc.exe'),(Join-Path $rust 'cargo.exe'),(Join-Path $gnu 'gcc.exe'),(Join-Path $gnu 'windres.exe'))){if(!(Test-Path -LiteralPath $tool -PathType Leaf)){throw "Required explicit tool missing: $tool"}}
$rustVersion=(& (Join-Path $rust 'rustc.exe') --version) -join "`n";if($LASTEXITCODE -or $rustVersion -notmatch '\Arustc 1\.99\.1 '){throw 'Expected pinned Rust 1.99.1.'}
$cargoVersion=(& (Join-Path $rust 'cargo.exe') --version) -join "`n";if($LASTEXITCODE -or $cargoVersion -notmatch '\Acargo 1\.99\.1 '){throw 'Expected matching Cargo 1.99.1.'}
$gccVersion=(& (Join-Path $gnu 'gcc.exe') --version) -join "`n";if($LASTEXITCODE){throw 'GCC version failed.'}
$machine=(& (Join-Path $gnu 'gcc.exe') -dumpmachine) -join "`n";if($LASTEXITCODE -or $machine.Trim() -ne 'x86_64-w64-mingw32'){throw 'Expected x64 MinGW GNU linker.'}
$windresVersion=(& (Join-Path $gnu 'windres.exe') --version) -join "`n";if($LASTEXITCODE){throw 'windres version failed.'}
$toolchainPath=Join-Path (Split-Path (Split-Path (Split-Path $gnu -Parent) -Parent) -Parent) 'ctxdrop-installer-toolchain.json'
$toolchain=$null
if(Test-Path -LiteralPath $toolchainPath){
    if((Get-Item -LiteralPath $toolchainPath).Length -gt 64KB){throw 'GNU toolchain provenance exceeds bounds.'}
    $toolchain=Get-Content -LiteralPath $toolchainPath -Raw|ConvertFrom-Json
    if($toolchain.gccSha256 -ne (Get-FileHash -LiteralPath (Join-Path $gnu 'gcc.exe')).Hash -or
        $toolchain.windresSha256 -ne (Get-FileHash -LiteralPath (Join-Path $gnu 'windres.exe')).Hash){throw 'Provisioned GNU compiler bytes changed.'}
}
$manifestPath=Join-Path $patchRoot 'upstream-files.json'
$manifest=Get-Content -LiteralPath $manifestPath -Raw|ConvertFrom-Json
if($manifest.Count -lt 5 -or $manifest.Count -gt 1000){throw 'Invalid original source manifest.'}
$stage=Join-Path $destinationRoot 'source';$bin=Join-Path $destinationRoot 'bin';$testRoot=Join-Path $destinationRoot 'owned-tests'
New-Item -ItemType Directory $stage,$bin,$testRoot|Out-Null
$total=0L
foreach($entry in $manifest){
    if($entry.path -match '(^[/\\]|:|(^|[/\\])\.\.([/\\]|$))'){throw 'Unsafe source manifest path.'}
    $input=Join-Path $source $entry.path;$item=Get-Item -LiteralPath $input
    if($item.PSIsContainer -or $item.Length -gt 8MB -or ($total+=$item.Length) -gt 64MB){throw 'Original source exceeds bounds.'}
    $ancestor=$item
    while($ancestor.FullName.Length -ge $source.Length){
        if($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Source reparse point refused.'}
        $ancestor=if($ancestor.PSIsContainer){$ancestor.Parent}else{$ancestor.Directory};if(!$ancestor){break}
    }
    $bytes=[IO.File]::ReadAllBytes($input)
    if($entry.normalizeText){$text=[Text.UTF8Encoding]::new($false,$true).GetString($bytes).TrimStart([char]0xFEFF).Replace("`r`n","`n");$bytes=[Text.UTF8Encoding]::new($false).GetBytes($text)}
    if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -ne $entry.sha256){throw "Original source hash mismatch: $($entry.path)"}
    $output=Join-Path $stage $entry.path
    New-Item -ItemType Directory -Force (Split-Path $output -Parent)|Out-Null
    [IO.File]::WriteAllBytes($output,$bytes)
}
$lib=Join-Path $stage 'src/lib.rs';$originalHash=(Get-FileHash -LiteralPath $lib).Hash.ToLowerInvariant()
if($originalHash -ne 'cf361458b9c669133958325f6cff344fc2d6d63ac4698be3a89e537746d8fe1d'){throw 'Pinned original library mismatch.'}
$build=Join-Path $stage 'build.rs';$originalBuildHash=(Get-FileHash -LiteralPath $build).Hash.ToLowerInvariant()
if($originalBuildHash -ne '2096ece9a9b510413fd18d0f45d8a4f5a46bd62cf9579880cdf819efdbbdcbac'){throw 'Pinned original resource build script mismatch.'}
$main=Join-Path $stage 'src/main.rs';$originalMainHash=(Get-FileHash -LiteralPath $main).Hash.ToLowerInvariant()
if($originalMainHash -ne '258c37bb3ee63d484f0a65a0da5a7f61fabb8cd4a0aa3a979dc57eae829253ad'){throw 'Pinned original installer entry point mismatch.'}
$patch=Join-Path $patchRoot 'crimsoninstall-0.16.1-semver.patch'
& git -C $stage apply --check -- $patch;if($LASTEXITCODE){throw 'Pinned source patch preflight failed.'}
& git -C $stage apply -- $patch;if($LASTEXITCODE){throw 'Pinned source patch failed.'}
# Git on Windows can apply the same valid patch and write CRLF. Canonicalize the
# four patched text inputs exactly like the verified upstream files, then check
# the pinned hashes before Cargo can build or run the new tool.
$utf8 = [Text.UTF8Encoding]::new($false,$true)
foreach($sourceFile in @($lib,$build,$main,(Join-Path $stage 'src/install.rs'))){
    $canonical = $utf8.GetString([IO.File]::ReadAllBytes($sourceFile)).TrimStart([char]0xFEFF).Replace([string]([char]13)+[char]10,[string][char]10)
    [IO.File]::WriteAllBytes($sourceFile,$utf8.GetBytes($canonical))
}
$expected=Get-Content -LiteralPath (Join-Path $patchRoot 'expected-patched-sources.json') -Raw|ConvertFrom-Json
if((Get-FileHash -LiteralPath $lib).Hash -ne $expected.library -or
    (Get-FileHash -LiteralPath $build).Hash -ne $expected.build -or
    (Get-FileHash -LiteralPath $main).Hash -ne $expected.main){
    throw 'Canonical patched sources do not match the pinned hashes.'
}
foreach($name in @('ctxdrop_semver.rs','ctxdrop_upgrade_tests.rs')){Copy-Item -LiteralPath (Join-Path $patchRoot $name) -Destination (Join-Path $stage "src/$name")}
$compatibilityLibrary=$null
$encodedFlags='-C'+[char]31+'target-feature=+crt-static'
$eh=(& (Join-Path $gnu 'gcc.exe') '-print-file-name=libgcc_eh.a') -join "`n"
if($LASTEXITCODE){throw 'Cannot locate the GNU exception runtime.'}
if(!(Test-Path -LiteralPath $eh -PathType Leaf)){
    $archive=(& (Join-Path $gnu 'gcc.exe') '-print-libgcc-file-name') -join "`n"
    if($LASTEXITCODE -or !(Test-Path -LiteralPath $archive -PathType Leaf)){throw 'Real compiler libgcc archive is missing.'}
    $archive=[IO.Path]::GetFullPath($archive);$gnuRoot=[IO.Path]::GetFullPath((Split-Path $gnu -Parent)).TrimEnd('/','\')+[IO.Path]::DirectorySeparatorChar
    $item=Get-Item -LiteralPath $archive
    if(!$archive.StartsWith($gnuRoot,[StringComparison]::OrdinalIgnoreCase) -or $item.Length -gt 32MB -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Compiler runtime archive is outside the verified GNU tree.'}
    $symbols=(& (Join-Path $gnu 'nm.exe') $archive 2>$null) -join "`n"
    if($LASTEXITCODE){throw 'Cannot inspect the real static unwind archive.'}
    foreach($symbol in @('_Unwind_RaiseException','_Unwind_Resume','__gcc_personality_seh0')){
        if($symbols -notmatch "(?m) T $([regex]::Escape($symbol))\r?$"){throw "Real GCC archive lacks $symbol."}
    }
    $compat=Join-Path $destinationRoot 'native-compat';New-Item -ItemType Directory $compat|Out-Null
    $alias=Join-Path $compat 'libgcc_eh.a';Copy-Item -LiteralPath $archive -Destination $alias
    $archiveHash=(Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant()
    if((Get-FileHash -LiteralPath $alias).Hash -ne $archiveHash -or (Get-Item -LiteralPath $alias).Length -ne $item.Length){throw 'Static runtime alias copy differs.'}
    $compatibilityLibrary=[ordered]@{reason='Compiler combines exception symbols in libgcc.a; expected libgcc_eh.a is absent';source=$archive;sourceSha256=$archiveHash;alias='libgcc_eh.a';aliasSha256=$archiveHash;bytes=$item.Length}
    $encodedFlags+=[char]31+'-L'+[char]31+'native='+$compat
}
$saved=@{}
$systemRoot=[IO.Path]::GetFullPath($env:SystemRoot)
$childPath=@($gnu,$rust,(Join-Path $systemRoot 'System32'),$systemRoot) -join ';'
if($childPath.Length -gt 7000){throw 'Explicit child tool path exceeds the Windows command processor bound.'}
$overrides=@{PATH=$childPath;RUSTC=(Join-Path $rust 'rustc.exe');CARGO_TARGET_DIR=(Join-Path $destinationRoot 'target');CARGO_TARGET_X86_64_PC_WINDOWS_GNU_LINKER=(Join-Path $gnu 'gcc.exe');CTXDROP_INSTALLER_TEST_ROOT=$testRoot;RUSTFLAGS='';CARGO_ENCODED_RUSTFLAGS=$encodedFlags}
try{
    foreach($key in $overrides.Keys){$saved[$key]=[Environment]::GetEnvironmentVariable($key,'Process');[Environment]::SetEnvironmentVariable($key,$overrides[$key],'Process')}
    $cargo=Join-Path $rust 'cargo.exe';$cargoManifest=Join-Path $stage 'Cargo.toml'
    & $cargo test --locked --target x86_64-pc-windows-gnu --manifest-path $cargoManifest --lib ctxdrop_ -- --test-threads=1
    if($LASTEXITCODE){throw 'Patched comparison/owned upgrade tests failed.'}
    & $cargo test --locked --target x86_64-pc-windows-gnu --manifest-path $cargoManifest --test uninstall_ownership_tests --test install_scope_tests -- --test-threads=1
    if($LASTEXITCODE){throw 'Installer ownership or scope tests failed.'}
    & $cargo build --locked --release --target x86_64-pc-windows-gnu --manifest-path $cargoManifest
    if($LASTEXITCODE){throw 'Patched installer tool build failed.'}
}finally{foreach($key in $saved.Keys){[Environment]::SetEnvironmentVariable($key,$saved[$key],'Process')}}
$exe=Join-Path $bin 'crimsoninstall.exe'
Copy-Item -LiteralPath (Join-Path $destinationRoot 'target/x86_64-pc-windows-gnu/release/crimsoninstall.exe') -Destination $exe
Copy-Item -LiteralPath (Join-Path $stage 'LICENSE') -Destination (Join-Path $bin 'LICENSE-CrimsonInstall')
foreach($name in @('LICENSE-MinGW-w64-runtime','LICENSE-GCC-GPLv3','LICENSE-GCC-Runtime-Exception')){Copy-Item -LiteralPath (Join-Path $patchRoot $name) -Destination (Join-Path $bin $name)}
$audit=Get-CtxDropInstallerImports $exe
foreach($required in @(3,14,16,24)){if($required -notin $audit.resourceTypes){throw 'Built installer lacks icon, group icon, manifest or version resources.'}}
$expected=Get-Content -LiteralPath (Join-Path $patchRoot 'expected-patched-sources.json') -Raw|ConvertFrom-Json
if(@($audit.manifests).Count -ne 1 -or $audit.manifests[0].sha256 -ne $expected.manifest){throw 'Embedded installer manifest bytes differ from pinned source.'}
[IO.File]::WriteAllText((Join-Path $bin 'manifest.xml'),$audit.manifests[0].text,[Text.UTF8Encoding]::new($false))
if((Get-FileHash -LiteralPath (Join-Path $bin 'manifest.xml')).Hash -ne $expected.manifest){throw 'Manifest readback bytes changed.'}
$resourceVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
if($resourceVersion -ne '1.0.0'){throw 'Built installer template resource version differs from pinned source.'}
Invoke-CtxDropInstallerCommand -Executable $exe -Arguments @('--help')|Set-Content -LiteralPath (Join-Path $bin 'help.txt') -Encoding utf8NoBOM
$record=[ordered]@{
    schema='ctxdrop.installer-tool/1';upstreamRevision='4528d418700153e959eda10ba49123bf7f8187c5';originalSourceSha256=$originalHash
    originalBuildSourceSha256=$originalBuildHash;patchedBuildSourceSha256=(Get-FileHash -LiteralPath $build).Hash.ToLowerInvariant()
    originalMainSourceSha256=$originalMainHash;patchedMainSourceSha256=(Get-FileHash -LiteralPath $main).Hash.ToLowerInvariant()
    patchSha256=(Get-CtxDropInstallerSourceHash $patch);patchedSourceSha256=(Get-FileHash -LiteralPath $lib).Hash.ToLowerInvariant()
    semverSha256=(Get-CtxDropInstallerSourceHash (Join-Path $patchRoot 'ctxdrop_semver.rs'))
    guardTestsSha256=(Get-CtxDropInstallerSourceHash (Join-Path $patchRoot 'ctxdrop_upgrade_tests.rs'))
    sourceManifestSha256=(Get-CtxDropInstallerSourceHash $manifestPath);cargoLockSha256=(Get-FileHash -LiteralPath (Join-Path $stage 'Cargo.lock')).Hash.ToLowerInvariant()
    expectedSourcesSha256=(Get-CtxDropInstallerSourceHash (Join-Path $patchRoot 'expected-patched-sources.json'))
    builderSha256=(Get-CtxDropInstallerSourceHash $PSCommandPath)
    validatorSha256=(Get-CtxDropInstallerSourceHash (Join-Path $patchRoot 'InstallerTool.ps1'));resourceVersion=$resourceVersion
    manifestSha256=$audit.manifests[0].sha256
    rustc=$rustVersion;cargo=$cargoVersion;gcc=$gccVersion;windres=$windresVersion;target='x86_64-pc-windows-gnu';testsPassed=$true
    gccSha256=(Get-FileHash -LiteralPath (Join-Path $gnu 'gcc.exe')).Hash.ToLowerInvariant();windresSha256=(Get-FileHash -LiteralPath (Join-Path $gnu 'windres.exe')).Hash.ToLowerInvariant();toolchain=$toolchain
    flags='upstream release: opt-level=z,lto=true,codegen-units=1,panic=abort,strip=true; explicit GNU linker'
    compatibilityLibrary=$compatibilityLibrary;encodedRustFlags=$encodedFlags
    outputSha256=(Get-FileHash -LiteralPath $exe).Hash.ToLowerInvariant();importAudit=$audit
}
Test-CtxDropInstallerToolRecord ([pscustomobject]$record)
$record|ConvertTo-Json -Depth 12|Set-Content -LiteralPath (Join-Path $bin 'ctxdrop-installer-tool.json') -Encoding utf8NoBOM
Read-CtxDropInstallerTool $exe|Out-Null
Write-Output "Built verified patched installer tool: $exe"
