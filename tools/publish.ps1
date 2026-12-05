# Builds release executables into ./dist
#   CtxDrop.exe       self-contained single file (no .NET install needed)
#   CtxDrop-lite.exe  framework-dependent single file (needs the .NET 10 Desktop Runtime; tiny)
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$proj = Join-Path $root 'src\CtxDrop\CtxDrop.csproj'
$dist = Join-Path $root 'dist'

if (-not $SkipTests) { dotnet test (Join-Path $root 'CtxDrop.slnx') -nologo; if ($LASTEXITCODE) { throw 'Tests failed' } }

Remove-Item $dist -Recurse -Force -ErrorAction SilentlyContinue
$tmp = Join-Path $root 'artifacts\publish'

dotnet publish $proj -c Release -r win-x64 --self-contained true -p:EnableCompressionInSingleFile=true -o "$tmp\full" -nologo
if ($LASTEXITCODE) { throw 'Publish (self-contained) failed' }
dotnet publish $proj -c Release -r win-x64 --self-contained false -o "$tmp\lite" -nologo
if ($LASTEXITCODE) { throw 'Publish (framework-dependent) failed' }

New-Item -ItemType Directory $dist | Out-Null
Copy-Item "$tmp\full\CtxDrop.exe" "$dist\CtxDrop.exe"
Copy-Item "$tmp\lite\CtxDrop.exe" "$dist\CtxDrop-lite.exe"
Get-ChildItem $dist | ForEach-Object { '{0,-18} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
