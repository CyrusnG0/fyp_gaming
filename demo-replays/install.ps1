$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$runDirectory = Join-Path $repo 'runs'
$project = Join-Path $repo 'fyp_gaming'
$presetPath = Join-Path $project 'replay-presets.local.json'

$presets = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'presets.json') -Raw | ConvertFrom-Json
$files = foreach ($preset in $presets.presets) {
    $id = $preset.run_id
    "$id-bootstrap.json"
    "pilot-$id-summary.json"
    "$id.jsonl"
    "$id-exchanges.ndjson"
}

# Verify all sources and existing destinations before copying anything.
foreach ($name in $files) {
    $source = Join-Path $PSScriptRoot $name
    $destination = Join-Path $runDirectory $name
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing packaged file: $name" }
    if (Test-Path -LiteralPath $destination) {
        if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) {
            throw "Existing replay differs: $destination. Keep it and use a clean checkout or an alternate runs directory."
        }
    }
}

[void](New-Item -ItemType Directory -Path $runDirectory -Force)
foreach ($name in $files) {
    $destination = Join-Path $runDirectory $name
    if (-not (Test-Path -LiteralPath $destination)) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $destination
    }
}
if (Test-Path -LiteralPath $presetPath) {
    Write-Host "Existing replay presets were kept. Paste a run ID from SEMESTER_REPLAYS.md into Load run."
} else {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'presets.json') -Destination $presetPath
}
Write-Host "Installed three offline replays. Open the fyp_gaming Unity project."
