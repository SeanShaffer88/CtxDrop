param([Parameter(Mandatory)][string]$InputImage,[Parameter(Mandatory)][string]$Model,[Parameter(Mandatory)][string]$ModelSha256,[Parameter(Mandatory)][string]$Ffmpeg,[Parameter(Mandatory)][string]$Destination,[switch]$AnalyticMean)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$destinationRoot=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $destinationRoot){throw 'Consumer destination must be new.'}
$feed=Join-Path $destinationRoot 'feed';$consumer=Join-Path $destinationRoot 'consumer'
New-Item -ItemType Directory -Path $feed,$consumer|Out-Null
$version='0.0.0-consumer.'+[guid]::NewGuid().ToString('N')
foreach($name in @('Domain','Runtime','BackgroundRemoval')){
    dotnet pack (Join-Path $repo "src/CtxDrop.$name/CtxDrop.$name.csproj") -c Release -o $feed "-p:PackageVersion=$version" -nologo
    if($LASTEXITCODE){throw "Packing $name failed with exit $LASTEXITCODE"}
}
$escapedFeed=[Security.SecurityElement]::Escape($feed)
@"
<configuration><packageSources><clear/><add key="local" value="$escapedFeed"/><add key="nuget" value="https://api.nuget.org/v3/index.json"/></packageSources><packageSourceMapping><packageSource key="local"><package pattern="CtxDrop.*"/></packageSource><packageSource key="nuget"><package pattern="*"/></packageSource></packageSourceMapping></configuration>
"@|Set-Content (Join-Path $destinationRoot 'NuGet.Config')
@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><PackageReference Include="CtxDrop.BackgroundRemoval" Version="$version"/></ItemGroup></Project>
"@|Set-Content (Join-Path $consumer 'Consumer.csproj')
@'
using System.Security.Cryptography;
File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"CtxDrop.portable"),"");
var before=SHA256.HashData(await File.ReadAllBytesAsync(args[0]));
string output=Path.Combine(AppContext.BaseDirectory,"result.png");
string[] command=["--input",args[0],"--output",output,"--model",args[1],"--model-sha256",args[2],"--ffmpeg",args[3],"--work-dir",AppContext.BaseDirectory];
if(await CtxDrop.BackgroundRemoval.Program.Main(command)!=0||!File.Exists(output))throw new Exception("Packed optional inference failed.");
var png=await File.ReadAllBytesAsync(output);
if(!png.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new Exception("Packed output is not PNG.");
var after=SHA256.HashData(await File.ReadAllBytesAsync(args[0]));
if(!before.SequenceEqual(after))throw new Exception("Source changed.");
var saved=SHA256.HashData(png);
int refusal=await CtxDrop.BackgroundRemoval.Program.Main(command);
var retained=SHA256.HashData(await File.ReadAllBytesAsync(output));
if(refusal!=2||!saved.SequenceEqual(retained))throw new Exception("Existing output was changed.");
if(Directory.GetDirectories(AppContext.BaseDirectory,"background-*").Length!=0)throw new Exception("Owned staging remained.");
string deps=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"Consumer.deps.json"));
if(deps.Contains("Microsoft.ML.OnnxRuntime",StringComparison.OrdinalIgnoreCase)||Directory.EnumerateFiles(AppContext.BaseDirectory,"*onnxruntime*",SearchOption.AllDirectories).Any())throw new Exception("Native inference dependency leaked into consumer.");
if(args.Length>4&&args[4]=="analytic-mean")
{
    string alphaPath=Path.Combine(AppContext.BaseDirectory,"actual-alpha.u8");
    var result=await CtxDrop.Core.ProcessRunner.RunAsync(args[3],["-v","error","-nostdin","-protocol_whitelist","file,pipe","-i",output,"-vf","alphaextract","-frames:v","1","-pix_fmt","gray","-f","rawvideo",alphaPath],null,null,TimeSpan.FromSeconds(30),CancellationToken.None);
    if(result.ExitCode!=0)throw new Exception("Packed alpha decode failed.");
    byte[] actualAlpha=await File.ReadAllBytesAsync(alphaPath);if(actualAlpha.Length!=320*320)throw new Exception("Analytic fixture dimensions differ.");
    var means=new float[320*320];
    for(int y=0;y<320;y++)for(int x=0;x<320;x++)means[y*320+x]=((x*255/319/255f-.485f)/.229f+(y*255/319/255f-.456f)/.224f+((x+y)*255/638/255f-.406f)/.225f)/3;
    float min=means.Min(),max=means.Max();for(int i=0;i<means.Length;i++)if(actualAlpha[i]!=(byte)Math.Clamp((int)Math.Round((means[i]-min)/(max-min)*255),0,255))throw new Exception("Packed analytic channel-mean alpha mismatch.");
    Console.WriteLine("PASS: all 102400 packed PNG alpha bytes equal the independent analytic channel-mean fixture.");
}
Console.WriteLine("PASS: actual packed pure-managed optional module, source preservation, overwrite refusal, owned cleanup and no native inference dependency.");
'@|Set-Content (Join-Path $consumer 'Program.cs')
dotnet run --project (Join-Path $consumer 'Consumer.csproj') -c Release -- $InputImage $Model $ModelSha256 $Ffmpeg $(if($AnalyticMean){'analytic-mean'}else{'image-only'})
if($LASTEXITCODE){throw "Independent packed consumer failed with exit $LASTEXITCODE"}
Get-ChildItem -LiteralPath $feed -Filter '*.nupkg'|Get-FileHash -Algorithm SHA256|ConvertTo-Json|Set-Content (Join-Path $destinationRoot 'package-hashes.json')
Write-Output "Packed optional-module evidence: $destinationRoot"
