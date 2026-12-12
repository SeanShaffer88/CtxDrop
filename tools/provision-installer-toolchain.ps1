param(
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$SevenZip,
    [string]$ArchivePath
)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../packaging/installer-patches/ToolchainArchive.ps1')
$root=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $root){throw 'Toolchain destination must be new.'}
$extractor=[IO.Path]::GetFullPath($SevenZip)
if(!(Test-Path -LiteralPath $extractor -PathType Leaf)){throw 'An explicitly trusted 7-Zip executable is required.'}
$parent=Get-Item -LiteralPath (Split-Path $root -Parent)
if($parent.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Toolchain destination parent must not be a reparse point.'}
New-Item -ItemType Directory $root|Out-Null
$url='https://github.com/skeeto/w64devkit/releases/download/v2.12.0/w64devkit-x64-2.12.0.7z.exe'
$expected='1d4842404cc394b15e49978707e8995c8ba29da366bcd2c34561381ddd556d5e'
if(!$ArchivePath){$ArchivePath=Join-Path $root 'download.7z.exe';Invoke-WebRequest -Uri $url -OutFile $ArchivePath -TimeoutSec 120 -MaximumRedirection 5}
$archive=Join-Path $root 'verified.7z.exe'
$inputStream=[IO.File]::Open([IO.Path]::GetFullPath($ArchivePath),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
try{
    if($inputStream.Length -ne 69533216 -or [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputStream)) -ne $expected){throw 'Pinned GNU archive size/hash mismatch.'}
    $inputStream.Position=0
    $output=[IO.File]::Open($archive,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try{$inputStream.CopyTo($output)}finally{$output.Dispose()}
}finally{$inputStream.Dispose()}
if((Get-FileHash -LiteralPath $archive).Hash -ne $expected){throw 'Copied GNU archive changed.'}
if(!('CtxDropBuild.BoundedTool' -as [type])){
    Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace CtxDropBuild {
    public static class BoundedTool {
        static async Task<string> Read(TextReader reader, int limit, CancellationTokenSource cancel) {
            var text = new StringBuilder(); var buffer = new char[4096];
            while (true) {
                int count = await reader.ReadAsync(buffer.AsMemory(), cancel.Token);
                if (count == 0) return text.ToString();
                if (text.Length + count > limit) { cancel.Cancel(); throw new IOException("Tool output exceeds bound."); }
                text.Append(buffer, 0, count);
            }
        }
        public static string Run(string file, string[] args, int seconds, int limit) {
            var start = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException("Cannot start declared tool.");
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            var output = Read(process.StandardOutput, limit, cancel); var error = Read(process.StandardError, limit, cancel);
            try {
                Task.WhenAll(output, error, process.WaitForExitAsync(cancel.Token)).GetAwaiter().GetResult();
                if (process.ExitCode != 0) throw new IOException("Declared tool exit " + process.ExitCode + ": " + error.Result);
                return output.Result;
            } catch { if (!process.HasExited) { process.Kill(true); process.WaitForExit(); } throw; }
        }
    }
}
'@
}
$listing=[CtxDropBuild.BoundedTool]::Run($extractor,@('l','-slt',$archive),60,32MB)
[IO.File]::WriteAllText((Join-Path $root 'archive-list.txt'),$listing,[Text.UTF8Encoding]::new($false))
$members=Read-CtxDropToolchainListing -Listing $listing -ArchiveSha256 $expected
$extracted=Join-Path $root 'extracted';New-Item -ItemType Directory $extracted|Out-Null
$log=[CtxDropBuild.BoundedTool]::Run($extractor,@('x','-y',('-o'+$extracted),$archive),120,4MB)
[IO.File]::WriteAllText((Join-Path $root 'extract.log'),$log,[Text.UTF8Encoding]::new($false))
$actual=@(Get-ChildItem -LiteralPath $extracted -Recurse -Force)
if($actual.Count -gt 100000){throw 'Extracted GNU entry count exceeds bounds.'}
foreach($item in $actual){
    $relative=[IO.Path]::GetRelativePath($extracted,$item.FullName).Replace('\','/')
    if(($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or !$members.names.Contains($relative)){throw 'Unexpected or reparse-point extracted GNU member.'}
}
if($actual.Count -ne $members.names.Count){throw 'GNU extraction omitted listed members.'}
$gnu=Join-Path $extracted 'w64devkit/bin'
$gcc=[CtxDropBuild.BoundedTool]::Run((Join-Path $gnu 'gcc.exe'),@('--version'),10,64KB)
$machine=[CtxDropBuild.BoundedTool]::Run((Join-Path $gnu 'gcc.exe'),@('-dumpmachine'),10,64KB).Trim()
$windres=[CtxDropBuild.BoundedTool]::Run((Join-Path $gnu 'windres.exe'),@('--version'),10,64KB)
if($gcc -notmatch '\Agcc\.exe \(GCC\) 16\.2\.0\b' -or $machine -ne 'x86_64-w64-mingw32' -or $windres -notmatch '\AGNU windres .*2\.47'){throw 'Extracted GNU compiler identity differs from pin.'}
$record=[ordered]@{schema='ctxdrop.installer-toolchain/1';url=$url;archiveSha256=$expected;archiveBytes=69533216;entries=$members.entries;expandedBytes=$members.expandedBytes;coalescedDirectoryAliases=$members.coalescedDirectoryAliases;sevenZipSha256=(Get-FileHash -LiteralPath $extractor).Hash.ToLowerInvariant();gcc=$gcc;gccSha256=(Get-FileHash -LiteralPath (Join-Path $gnu 'gcc.exe')).Hash.ToLowerInvariant();target=$machine;windres=$windres;windresSha256=(Get-FileHash -LiteralPath (Join-Path $gnu 'windres.exe')).Hash.ToLowerInvariant();gnuBinDirectory=$gnu}
$record|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $root 'ctxdrop-installer-toolchain.json') -Encoding utf8NoBOM
Write-Output $gnu
