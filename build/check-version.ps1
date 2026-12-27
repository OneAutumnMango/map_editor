#requires -Version 7
# Fails unless every place that states the mod version says $Version.
param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$v = [regex]::Escape($Version)

$checks = [ordered]@{
    'thunderstore/manifest.json'                   = "`"version_number`":\s*`"$v`""
    'thunderstore/CHANGELOG.md'                    = "(?m)^## $v\s*$"
    'src/MapEditor/MapEditor.csproj'               = "<Version>$v</Version>"
    'src/MapEditor.Format/MapEditor.Format.csproj' = "<Version>$v</Version>"
    'src/MapEditor/Plugin.cs'                      = "`"MapEditor`", `"$v`"\)[\s\S]*MapEditor $v loaded"
}
$wrong = $checks.Keys | Where-Object { (Get-Content (Join-Path $root $_) -Raw) -notmatch $checks[$_] }
if ($wrong) { throw "Version $Version is missing from: $($wrong -join ', ')" }
Write-Host "All version strings are $Version"
