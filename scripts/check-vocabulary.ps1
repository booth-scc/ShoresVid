# Fails when product code or product docs use a word GLOSSARY.md says to avoid.
# Scoped to the shipped app and its product docs; research, prototypes and Companion
# documents quote other vocabularies and are deliberately out of scope.
# Run: powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check-vocabulary.ps1

[CmdletBinding()]
param([string]$Root)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $Root) {
    $Root = Split-Path -Parent $PSScriptRoot
}
$Root = [System.IO.Path]::GetFullPath($Root)

# Each rule is a case-sensitive .NET regex plus the glossary term to use instead.
$rules = @(
    @{ Pattern = '(?i)\bon[-\s]air\b';      Replacement = 'Live' }
    @{ Pattern = '(?i)\bPTZ cameras?\b';    Replacement = 'Camera / Cameras' }
    @{ Pattern = '(?i)\bselected camera\b'; Replacement = 'Camera on Next / Camera on Live' }
    @{ Pattern = '(?i)\bactive camera\b';   Replacement = 'Camera on Next / Camera on Live' }
    @{ Pattern = '(?i)\bprogram camera\b';  Replacement = 'Camera on Live' }
    @{ Pattern = '(?i)\bauto[-\s]?follow\b';   Replacement = 'Follow' }
    @{ Pattern = '(?i)\bauto[-\s]?tracking\b'; Replacement = 'Follow (or Camera tracking for the BirdDog)' }
    @{ Pattern = '(?i)\btarget lost\b';        Replacement = 'Lost' }
    @{ Pattern = '(?i)\btracking error\b';     Replacement = 'Lost' }
    @{ Pattern = '(?i)\bsafety lock\b';        Replacement = 'Actuation guard' }
    @{ Pattern = '(?i)\bkill switch\b';        Replacement = 'Safety stop' }
    @{ Pattern = '(?i)\bemergency stop\b';     Replacement = 'Safety stop' }
    @{ Pattern = '(?i)\bpanic stop\b';         Replacement = 'Safety stop' }
    @{ Pattern = '(?i)\blow-res\b';            Replacement = 'Preview' }
    @{ Pattern = '(?i)\bthumbnail\b';          Replacement = 'Preview' }
    @{ Pattern = '(?i)\btakeover\b';           Replacement = 'Live move (Handoff only for Follow)' }
)

$files = [System.Collections.Generic.List[System.IO.FileInfo]]::new()

$src = Join-Path $Root 'src'
if (Test-Path -LiteralPath $src) {
    Get-ChildItem -LiteralPath $src -Recurse -File |
        Where-Object {
            ($_.Extension -eq '.cs' -or $_.Extension -eq '.axaml') -and
            $_.FullName -notmatch '\\(bin|obj)\\'
        } |
        ForEach-Object { $files.Add($_) }
}

$readme = Join-Path $Root 'README.md'
if (Test-Path -LiteralPath $readme) {
    $files.Add((Get-Item -LiteralPath $readme))
}

$productDocs = @(
    'docs\operator-screen.md',
    'docs\operator-screen-failure-states.md',
    'docs\safety.md',
    'docs\actuation-guard.md',
    'docs\camera-transport.md',
    'docs\pilot',
    'docs\distribution',
    'docs\config',
    'docs\previews',
    'docs\agents'
)

foreach ($entry in $productDocs) {
    $path = Join-Path $Root $entry
    if (Test-Path -LiteralPath $path -PathType Container) {
        Get-ChildItem -LiteralPath $path -Recurse -File -Filter '*.md' |
            ForEach-Object { $files.Add($_) }
    } elseif (Test-Path -LiteralPath $path -PathType Leaf) {
        $files.Add((Get-Item -LiteralPath $path))
    }
}

$violations = 0

foreach ($file in $files) {
    $relative = $file.FullName.Substring($Root.Length).TrimStart('\', '/')
    $lines = [System.IO.File]::ReadAllLines($file.FullName)
    for ($index = 0; $index -lt $lines.Length; $index++) {
        $line = $lines[$index]
        foreach ($rule in $rules) {
            $match = [regex]::Match($line, $rule.Pattern)
            if ($match.Success) {
                $violations++
                Write-Host ("{0}:{1}: '{2}' - use '{3}'" -f $relative, ($index + 1), $match.Value, $rule.Replacement)
            }
        }
    }
}

if ($violations -gt 0) {
    Write-Host ""
    Write-Host "Vocabulary check failed: $violations match(es) on GLOSSARY.md's avoid lists."
    exit 1
}

Write-Host "Vocabulary check passed: $($files.Count) files checked."
exit 0
