# The support statement in release notes is not a runtime OS restriction.
function Assert-CtxDropPortableLauncherPolicy([string[]]$Lines) {
    $launch = $false
    foreach ($line in $Lines) {
        if ($line -match '^\s*\[([^\]]+)\]\s*(?:[;#].*)?$') {
            $launch = $Matches[1].Trim() -ieq 'Launch'
        } elseif ($launch -and $line -match '^\s*(MinOS|MaxOS)\s*=') {
            throw "Remove [Launch]:$($Matches[1]) from the CtxDrop launcher. Declare the supported OS in the release notes."
        } elseif ($launch -and $line -match '^\s*RunAsAdmin\s*=') {
            throw 'Omit [Launch]:RunAsAdmin. The CtxDrop launcher must not request elevation.'
        } elseif ($launch -and $line -match '^\s*SupportsUNC\s*=\s*(.*?)\s*$') {
            if ($Matches[1] -inotmatch '^(yes|warn|no)$') {
                throw 'Use yes, warn, or no for [Launch]:SupportsUNC.'
            }
        }
    }
}
