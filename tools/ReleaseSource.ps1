. (Join-Path $PSScriptRoot 'NativeUtf8.ps1')
# Read committed release text without PowerShell's native-command text decoding.
function Get-CtxDropReleaseSourceText {
    param(
        [Parameter(Mandatory)][string]$Repository,
        [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$Revision,
        [Parameter(Mandatory)][ValidateSet('Directory.Build.props','CHANGELOG.md','.github/workflows/release.yml')][string]$Path
    )
    $git=(Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    Get-CtxDropNativeUtf8Text -Executable $git -ArgumentList @('-C',[IO.Path]::GetFullPath($Repository),'show',"${Revision}:$Path") -TimeoutSeconds 30 -MaxOutputBytes 4MB -MaxErrorBytes 64KB
}
