param([string]$Destination)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(!$Destination){$Destination=Join-Path $repo ('artifacts/portable-consumer/'+[guid]::NewGuid().ToString('N'))}
$destinationRoot=[IO.Path]::GetFullPath($Destination)
if(Test-Path -LiteralPath $destinationRoot){throw 'Consumer destination must be new.'}
New-Item -ItemType Directory -Path $destinationRoot | Out-Null
$feed=Join-Path $destinationRoot 'feed'
New-Item -ItemType Directory -Path $feed | Out-Null
$version='0.0.0-consumer.'+[guid]::NewGuid().ToString('N')
foreach($project in @('src/CtxDrop.Domain/CtxDrop.Domain.csproj','src/CtxDrop.Runtime/CtxDrop.Runtime.csproj')){
    dotnet pack (Join-Path $repo $project) -c Release -o $feed "-p:PackageVersion=$version" -nologo
    if($LASTEXITCODE){throw "Packing $project failed with exit $LASTEXITCODE"}
}
$consumer=Join-Path $destinationRoot 'consumer';$pack=Join-Path $destinationRoot 'sample-pack';$packs=Join-Path $destinationRoot 'packs'
New-Item -ItemType Directory -Path $consumer,$pack,$packs|Out-Null
$escapedFeed=[Security.SecurityElement]::Escape($feed)
@"
<configuration><packageSources><clear/><add key="local" value="$escapedFeed"/><add key="nuget" value="https://api.nuget.org/v3/index.json"/></packageSources><packageSourceMapping><packageSource key="local"><package pattern="CtxDrop.*"/></packageSource><packageSource key="nuget"><package pattern="*"/></packageSource></packageSourceMapping></configuration>
"@|Set-Content (Join-Path $destinationRoot 'NuGet.Config')
@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable><AssemblyName>CtxDrop.SamplePack</AssemblyName></PropertyGroup><ItemGroup><PackageReference Include="CtxDrop.Runtime" Version="$version" /></ItemGroup></Project>
"@|Set-Content (Join-Path $pack 'SamplePack.csproj')
Copy-Item -LiteralPath (Join-Path $repo 'samples/SamplePack/SamplePack.cs') -Destination (Join-Path $pack 'SamplePack.cs')
@"
<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><PackageReference Include="CtxDrop.Runtime" Version="$version" /><PackageReference Include="CtxDrop.Domain" Version="$version" /></ItemGroup></Project>
"@|Set-Content (Join-Path $consumer 'Consumer.csproj')
@'
using CtxDrop.Core;
using CtxDrop.Domain;
if(TextUtilities.SortByLength("long\na\nbb\n",false)!="a\nbb\nlong\n")throw new Exception("Packed Domain text contract failed.");
var settings=new Settings(){PluginDirectory=args[0]};
var packs=PackLoader.Load(settings);
if(packs.Packs.Count!=1||packs.Packs[0].Rows.Single().Id!="sample.remux.mp4")throw new Exception("Packed SamplePack contract load failed: "+string.Join("; ",packs.Diagnostics));
string source=Path.Combine(AppContext.BaseDirectory,"input.txt");await File.WriteAllTextAsync(source,"long\na\nbb\n");
var run=await Automation.RunAsync(new("text.lines.length",[source],new Dictionary<string,string>(),null),settings,null,CancellationToken.None);
if(run["ok"]?.GetValue<bool>()!=true||await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"input_length.txt"))!="a\nbb\nlong\n")throw new Exception("Packed Runtime action failed.");
var bundle=await ContextBundleOperations.CreateAsync([source],settings,new ContextExtractionOptions(),CancellationToken.None);
if(ContextBundles.Search(bundle,"long")["matches"]!.AsArray().Count!=1)throw new Exception("Packed context search failed.");
if(ContextBundles.OutputSchema("Contacts")["type"]?.ToString()!="object")throw new Exception("Packed schema contract failed.");
string bundlePath=Path.Combine(AppContext.BaseDirectory,"context-bundle.json");await File.WriteAllTextAsync(bundlePath,bundle.ToJsonString());
var tracked=await Automation.RunTrackedAsync(new("context.bundle.search",[bundlePath],new Dictionary<string,string>{{"query","long"}},null)
    {Origins=new Dictionary<string,InputOrigin>{{bundlePath,new(AppContext.BaseDirectory,null)}}},settings,null,Guid.NewGuid().ToString("N"),CancellationToken.None);
if(tracked["ok"]?.GetValue<bool>()!=true)throw new Exception("Packed tracked bundle search failed: "+tracked);
var search=System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"context-bundle_search.json")));
if(search?["schema"]?.ToString()!="ctxdrop.search/1"||search["matches"]!.AsArray().Count!=1)throw new Exception("Packed tracked bundle citation output failed.");
Console.WriteLine("PASS: packed Domain, Runtime, actual SamplePack, action execution, cited context search and tracked bundle UI action/origin contract.");
'@|Set-Content (Join-Path $consumer 'Program.cs')
foreach($project in @((Join-Path $pack 'SamplePack.csproj'),(Join-Path $consumer 'Consumer.csproj'))){
    dotnet build $project -c Release -nologo
    if($LASTEXITCODE){throw "Independent build failed with exit $LASTEXITCODE"}
}
Copy-Item -LiteralPath (Join-Path $pack 'bin/Release/net10.0/CtxDrop.SamplePack.dll') -Destination $packs
$consumerOutput=Join-Path $consumer 'bin/Release/net10.0'
New-Item -ItemType File -Path (Join-Path $consumerOutput 'CtxDrop.portable')|Out-Null
dotnet (Join-Path $consumerOutput 'Consumer.dll') $packs
if($LASTEXITCODE){throw "Packed consumer failed with exit $LASTEXITCODE"}
$hashes=Get-ChildItem -LiteralPath $feed -Filter '*.nupkg'|Get-FileHash -Algorithm SHA256
$hashes|ConvertTo-Json|Set-Content (Join-Path $destinationRoot 'package-hashes.json')
Write-Output "Consumer evidence: $destinationRoot"
