$ErrorActionPreference = 'Stop'

$allowedPackages = @(
    'com.unity.inputsystem',
    'com.unity.localization',
    'com.unity.render-pipelines.universal',
    'com.unity.test-framework',
    'com.unity.modules.androidjni',
    'com.unity.modules.imageconversion',
    'com.unity.modules.jsonserialize',
    'com.unity.modules.physics',
    'com.unity.modules.ui',
    'com.unity.modules.uielements'
)

$manifest = Get-Content -Raw 'Packages/manifest.json' | ConvertFrom-Json
$declared = @($manifest.dependencies.PSObject.Properties.Name)
$unexpected = @($declared | Where-Object { $_ -notin $allowedPackages })
if ($unexpected.Count -gt 0) {
    throw "Unreviewed Unity package dependencies: $($unexpected -join ', ')"
}

$vendoredBinaries = @(Get-ChildItem -Path 'Assets' -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Extension -in @('.dll', '.aar', '.jar', '.so') })
if ($vendoredBinaries.Count -gt 0) {
    throw "Vendored binary dependencies require a notice and explicit review: $($vendoredBinaries.FullName -join ', ')"
}

$requiredNoticeMarkers = @('Saba', 'pmx_parser', 'PMXUtil', 'Ucupaint', 'mmd_tools')
$notices = Get-Content -Raw 'THIRD_PARTY_NOTICES.md'
foreach ($marker in $requiredNoticeMarkers) {
    if ($notices -notmatch [regex]::Escape($marker)) {
        throw "THIRD_PARTY_NOTICES.md is missing required reference '$marker'."
    }
}

Write-Host "License verification passed for $($declared.Count) Unity packages; no vendored binaries found."
