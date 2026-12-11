# One command for everything CI gates on. Run from anywhere:
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check.ps1
# Exits non-zero when any check fails.

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root

$script:failed = @()

function Invoke-Check {
    param([string]$Name, [scriptblock]$Body)

    Write-Host ""
    Write-Host "== $Name"
    & $Body
    if ($LASTEXITCODE -ne 0) {
        $script:failed += $Name
        Write-Host "FAILED: $Name (exit $LASTEXITCODE)"
    }
}

Invoke-Check 'solution tests' { dotnet test ShoresVid.slnx --nologo }
Invoke-Check 'operator-screen prototype' { dotnet test prototypes/operator-screen --nologo }
Invoke-Check 'framing-controller prototype' { dotnet test prototypes/framing-controller --nologo }
Invoke-Check 'calibration tool' { dotnet test tools/ShoresVid.Calibration/tests --nologo }
Invoke-Check 'pack shape validation' { powershell -NoProfile -ExecutionPolicy Bypass -File build/tests/pack-shape-validation.ps1 }
Invoke-Check 'uninstall safety' { powershell -NoProfile -ExecutionPolicy Bypass -File build/tests/uninstall-force-safety.ps1 }
Invoke-Check 'vocabulary' { powershell -NoProfile -ExecutionPolicy Bypass -File scripts/check-vocabulary.ps1 }
Invoke-Check 'claims' { powershell -NoProfile -ExecutionPolicy Bypass -File scripts/check-claims.ps1 }

Write-Host ""
if ($script:failed.Count -gt 0) {
    Write-Host ("check failed: " + ($script:failed -join ', '))
    exit 1
}

Write-Host 'check passed'
exit 0
