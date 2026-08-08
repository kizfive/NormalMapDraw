param(
    [string]$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..'))
)

$ErrorActionPreference = 'Stop'
$failures = [System.Collections.Generic.List[string]]::new()

function Add-Failure([string]$message) {
    $script:failures.Add($message)
}

$runtimeRoot = Join-Path $RepositoryRoot 'Assets/NormalMapDraw/Runtime'
$sourceFiles = Get-ChildItem -LiteralPath $runtimeRoot -Recurse -File -Filter '*.cs'
$normalizedRoot = (Resolve-Path -LiteralPath $RepositoryRoot).Path.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)

foreach ($file in $sourceFiles) {
    $content = Get-Content -Raw -LiteralPath $file.FullName
    $relative = $file.FullName.Substring($normalizedRoot.Length + 1)
    if ($content -match '(?m)^\s*using\s+UnityEditor\s*;') {
        Add-Failure "${relative}: Runtime assembly imports UnityEditor."
    }
    if ($content -match '<<<<<<<|=======|>>>>>>>') {
        Add-Failure "${relative}: Merge conflict marker detected."
    }
}

$assemblyNames = @{}
Get-ChildItem -LiteralPath (Join-Path $RepositoryRoot 'Assets') -Recurse -File -Filter '*.asmdef' |
    ForEach-Object {
        try {
            $definition = Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json
            if ([string]::IsNullOrWhiteSpace($definition.name)) {
                Add-Failure "$($_.FullName): asmdef is missing a name."
            } elseif ($assemblyNames.ContainsKey($definition.name)) {
                Add-Failure "Duplicate assembly name '$($definition.name)'."
            } else {
                $assemblyNames[$definition.name] = $_.FullName
            }
        } catch {
            Add-Failure "$($_.FullName): invalid asmdef JSON: $($_.Exception.Message)"
        }
    }

$projectVersion = Get-Content -Raw -LiteralPath (Join-Path $RepositoryRoot 'ProjectSettings/ProjectVersion.txt')
if ($projectVersion -notmatch 'm_EditorVersion:\s+6000\.3\.') {
    Add-Failure 'Project is not pinned to Unity 6.3 LTS.'
}

if ($failures.Count -gt 0) {
    $failures | ForEach-Object { Write-Error $_ }
    exit 1
}

Write-Output "Source verification passed for $($sourceFiles.Count) runtime C# files and $($assemblyNames.Count) assemblies."
