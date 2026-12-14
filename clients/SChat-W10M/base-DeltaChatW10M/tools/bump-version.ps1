# Increments the patch (third) digit of the app's version in Package.appxmanifest, e.g.
# 0.1.0.0 -> 0.1.1.0 -> 0.1.2.0. Run by build.cmd before each build, so every package has
# a new version (Windows also refuses to re-register a dev package at the same version).
# Only the <Identity> Version is touched, never the MinVersion/MaxVersionTested numbers.
$ErrorActionPreference = 'Stop'
$manifest = (Resolve-Path (Join-Path $PSScriptRoot '..\src\DeltaChat.W10M\Package.appxmanifest')).Path
$text = [System.IO.File]::ReadAllText($manifest)
$pattern = '(<Identity\b[^>]*\bVersion=")(\d+)\.(\d+)\.(\d+)\.(\d+)(")'
$script:newVersion = $null
$text = [regex]::Replace($text, $pattern, {
    param($m)
    $patch = [int]$m.Groups[4].Value + 1
    $script:newVersion = "$($m.Groups[2].Value).$($m.Groups[3].Value).$patch.0"
    "$($m.Groups[1].Value)$script:newVersion$($m.Groups[6].Value)"
})
if (-not $script:newVersion) { Write-Error "Could not find <Identity Version=...> in $manifest"; exit 1 }
[System.IO.File]::WriteAllText($manifest, $text, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Version bumped to $script:newVersion"
