param(
    [Parameter(Mandatory)][string]$Executable,
    [Parameter(Mandatory)][string]$SourceDirectory,
    [Parameter(Mandatory)][string]$RustBinDirectory,
    [Parameter(Mandatory)][string]$GnuBinDirectory,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../packaging/installer-patches/InstallerTool.ps1')
$valid=Read-CtxDropInstallerTool $Executable
$roundTrip=@([ordered]@{schema='ctxdrop.legacy-artifact/1';installerTool=$valid})|ConvertTo-Json -Depth 12|ConvertFrom-Json
Test-CtxDropInstallerToolRecord $roundTrip.installerTool
if($roundTrip.installerTool.importAudit.imports[0].name -cne $valid.importAudit.imports[0].name){throw 'Producer JSON lost nested import audit records.'}
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Guard-test destination must be new.'}
New-Item -ItemType Directory $root|Out-Null
$checks=0
foreach($property in @('upstreamRevision','patchSha256','semverSha256','guardTestsSha256','sourceManifestSha256','expectedSourcesSha256','builderSha256','validatorSha256','originalBuildSourceSha256','patchedBuildSourceSha256','originalMainSourceSha256','patchedMainSourceSha256','cargoLockSha256')){
    $mutated=$valid|ConvertTo-Json -Depth 10|ConvertFrom-Json
    $mutated.$property='invalid'
    $refused=$false;try{Test-CtxDropInstallerToolRecord $mutated}catch{$refused=$true}
    if(!$refused){throw "Changed provenance accepted: $property"};$checks++
}
$missing=Join-Path $root 'no-provenance.exe';Copy-Item -LiteralPath $Executable -Destination $missing
$refused=$false;try{Read-CtxDropInstallerTool $missing|Out-Null}catch{$refused=$true}
if(!$refused){throw 'Tool without provenance accepted.'};$checks++
$badPe=Join-Path $root 'truncated.exe';[IO.File]::WriteAllBytes($badPe,[byte[]](0..255))
$refused=$false;try{Get-CtxDropInstallerImports $badPe|Out-Null}catch{$refused=$true}
if(!$refused){throw 'Truncated PE accepted.'};$checks++

# This original, explicit failure fixture is never used for a release build.
# GCC/nm and the real static archive retain their verified original bytes.
$fixture=Join-Path $root 'gnu-failure-fixture';$bin=Join-Path $fixture 'bin';New-Item -ItemType Directory $bin|Out-Null
foreach($name in @('gcc.exe','nm.exe')){Copy-Item -LiteralPath (Join-Path $GnuBinDirectory $name) -Destination (Join-Path $bin $name)}
$archive=(& (Join-Path $GnuBinDirectory 'gcc.exe') '-print-libgcc-file-name') -join ''
if($LASTEXITCODE){throw 'Cannot locate fixture archive.'}
$gnuRoot=[IO.Path]::GetFullPath((Split-Path ([IO.Path]::GetFullPath($GnuBinDirectory)) -Parent))
$relative=[IO.Path]::GetRelativePath($gnuRoot,[IO.Path]::GetFullPath($archive))
if($relative -match '^\.\.'){throw 'Fixture archive is outside GNU tree.'}
$copy=Join-Path $fixture $relative;New-Item -ItemType Directory (Split-Path $copy -Parent) -Force|Out-Null
Copy-Item -LiteralPath $archive -Destination $copy
$source=Join-Path $root 'windres-failure.rs'
@'
fn main() {
    if std::env::args().any(|a| a == "--version") { println!("GNU windres owned failure fixture"); }
    else { eprintln!("owned deterministic resource failure"); std::process::exit(77); }
}
'@|Set-Content -LiteralPath $source -Encoding utf8NoBOM
$rustc=Join-Path $RustBinDirectory 'rustc.exe'
$rustArgs=@('--edition=2021','--target','x86_64-pc-windows-gnu','-C','panic=abort','-C',('linker='+[IO.Path]::GetFullPath((Join-Path $GnuBinDirectory 'gcc.exe'))),$source,'-o',(Join-Path $bin 'windres.exe'))
$compat=Join-Path (Split-Path (Split-Path $Executable -Parent) -Parent) 'native-compat'
if(Test-Path -LiteralPath $compat){$rustArgs+=@('-L',('native='+$compat))}
& $rustc @rustArgs;if($LASTEXITCODE){throw 'Owned resource-failure fixture compilation failed.'}
$target=Join-Path $root 'expected-failed-build'
$psi=[Diagnostics.ProcessStartInfo]::new((Get-Process -Id $PID).Path)
$psi.UseShellExecute=$false;$psi.CreateNoWindow=$true;$psi.RedirectStandardOutput=$true;$psi.RedirectStandardError=$true
foreach($argument in @('-NoProfile','-File',(Join-Path $PSScriptRoot '../tools/build-installer-tool.ps1'),'-SourceDirectory',$SourceDirectory,'-Destination',$target,'-RustBinDirectory',$RustBinDirectory,'-GnuBinDirectory',$bin)){$psi.ArgumentList.Add($argument)}
$process=[Diagnostics.Process]::Start($psi)
try{
    $stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
    if(!$process.WaitForExit(120000)){$process.Kill($true);$process.WaitForExit();throw 'Owned negative builder timed out.'}
    $out=$stdout.GetAwaiter().GetResult();$errorText=$stderr.GetAwaiter().GetResult()
    [IO.File]::WriteAllText((Join-Path $root 'failure.stdout.log'),$out)
    [IO.File]::WriteAllText((Join-Path $root 'failure.stderr.log'),$errorText)
    if($process.ExitCode -eq 0 -or $errorText -notmatch 'owned deterministic resource failure' -or
        $errorText -notmatch 'refusing an installer without resources' -or
        (Test-Path -LiteralPath (Join-Path $target 'bin/ctxdrop-installer-tool.json'))){throw 'Resource failure did not stop the builder without a success receipt.'}
    $failureExit=$process.ExitCode;$checks++
}finally{$process.Dispose()}
[ordered]@{schema='ctxdrop.installer-guards/1';checks=$checks;toolSha256=$valid.outputSha256;negativeBuilderExitCode=$failureExit;receiptCreated=$false;hostInstallationRun=$false}|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $root 'evidence.json') -Encoding utf8NoBOM
Write-Output "$checks installer provenance/resource guard checks passed."
