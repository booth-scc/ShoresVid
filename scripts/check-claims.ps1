# Fails when product docs repeat a claim the switcher research and its tests contradict.
# Scoped to product docs, README/GLOSSARY and src; research and Companion notes quote other sources.
# Run: powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check-claims.ps1

[CmdletBinding()]
param([string]$Root)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $Root) {
    $Root = Split-Path -Parent $PSScriptRoot
}
$Root = [System.IO.Path]::GetFullPath($Root)

# Each rule is a case-sensitive .NET regex plus the wording the research/tests support.
$rules = @(
    @{ Pattern = '(?i)\bNext and Live are (the )?same\b'; Replacement = 'a Cut swaps them; the controls follow Next' }
    @{ Pattern = '(?i)\bNext and Live stay (the )?same\b'; Replacement = 'a Cut swaps them; the controls follow Next' }
    @{ Pattern = '(?i)\bevery camera command asks\b'; Replacement = 'a command on the incoming Camera asks' }
    @{ Pattern = '(?i)\bmove either camera\b'; Replacement = 'move the incoming Camera' }
)

$files = [System.Collections.Generic.List[System.IO.FileInfo]]::new()

$singleFiles = @(
    'README.md',
    'GLOSSARY.md',
    'docs\operator-screen.md',
    'docs\operator-screen-failure-states.md',
    'docs\prototypes\operator-screen.md',
    'docs\agents\architecture.md'
)

foreach ($entry in $singleFiles) {
    $path = Join-Path $Root $entry
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        $files.Add((Get-Item -LiteralPath $path))
    }
}

$pilot = Join-Path $Root 'docs\pilot'
if (Test-Path -LiteralPath $pilot -PathType Container) {
    Get-ChildItem -LiteralPath $pilot -Recurse -File -Filter '*.md' |
        ForEach-Object { $files.Add($_) }
}

$src = Join-Path $Root 'src'
if (Test-Path -LiteralPath $src -PathType Container) {
    Get-ChildItem -LiteralPath $src -Recurse -File |
        Where-Object {
            ($_.Extension -eq '.cs' -or $_.Extension -eq '.axaml') -and
            $_.FullName -notmatch '\\(bin|obj)\\'
        } |
        ForEach-Object { $files.Add($_) }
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
    Write-Host "Claim check failed: $violations match(es) contradict the switcher research/tests."
    exit 1
}

Write-Host "Claim check passed: $($files.Count) files checked."
exit 0
