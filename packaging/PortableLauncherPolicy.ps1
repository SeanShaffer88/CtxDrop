# The support statement in release notes is not a runtime OS restriction.
function Assert-CtxDropPortableLauncherPolicy([string[]]$Lines) {
    $launch = $false
    foreach ($line in $Lines) {
        if ($line -match '^\s*\[([^\]]+)\]\s*(?:[;#].*)?$') {
            $launch = $Matches[1].Trim() -ieq 'Launch'
        } elseif ($launch -and $line -match '^\s*(MinOS|MaxOS)\s*=') {
            throw "Remove [Launch]:$($Matches[1]) from the CtxDrop launcher. Declare the supported OS in the release notes."
        }
    }
}
