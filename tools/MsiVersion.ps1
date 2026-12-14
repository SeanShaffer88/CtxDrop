function Assert-CtxDropMsiVersion([string]$Version) {
    # Windows Installer compares exactly three numeric fields. Never alias a prerelease to stable.
    if ($Version -cnotmatch '^(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,4})$' -or
        [int]$Matches[1] -gt 255 -or [int]$Matches[2] -gt 255 -or [int]$Matches[3] -gt 65535) {
        throw 'The current MSI build needs a stable version in the range 0.0.0 to 255.255.65535.'
    }
}