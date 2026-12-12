# Proves pack.ps1 rejects a calibration source that is not the shared shape, and names the file
# and the problem, without publishing anything. Run:
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\tests\pack-shape-validation.ps1

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$pack = Join-Path $repoRoot 'build\pack.ps1'
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('ShoresVid.PackShapeTest.' + [Guid]::NewGuid().ToString('N'))

function Invoke-PackValidation([string]$Calibration) {
    $output = & powershell -NoProfile -ExecutionPolicy Bypass -File $pack `
        -CalibrationSource $Calibration -ValidateOnly 2>&1
    return @{
        ExitCode = $LASTEXITCODE
        Output   = ($output -join "`n")
    }
}

function Assert-Refused([string]$Name, [string]$Json, [string]$ExpectedProblem) {
    $path = Join-Path $temp "$Name.json"
    [System.IO.File]::WriteAllText($path, $Json)

    $result = Invoke-PackValidation $path
    if ($result.ExitCode -eq 0) {
        throw "pack.ps1 accepted $Name; it should have refused. Output: $($result.Output)"
    }
    if ($result.Output.IndexOf($path, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw "pack.ps1 did not name the calibration file for $Name. Output: $($result.Output)"
    }
    if ($result.Output.IndexOf($ExpectedProblem, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw "pack.ps1 did not name the problem '$ExpectedProblem' for $Name. Output: $($result.Output)"
    }

    Write-Host "PASS: pack.ps1 refused $Name and named the file and the problem."
}

try {
    New-Item -ItemType Directory -Path $temp -Force | Out-Null

    Assert-Refused 'not-json' '{ "schemaVersion": 1, "cameras": [' 'not valid JSON'
    Assert-Refused 'no-version' '{ "cameras": [] }' 'schemaVersion'
    Assert-Refused 'wrong-version' '{ "schemaVersion": 2, "cameras": [] }' 'requires 1'
    Assert-Refused 'not-an-array' '{ "schemaVersion": 1, "cameras": {} }' 'cameras'

    $valid = Join-Path $repoRoot 'calibration\cameras.json'
    $result = Invoke-PackValidation $valid
    if ($result.ExitCode -ne 0) {
        throw "pack.ps1 -ValidateOnly refused the repository calibration file. Output: $($result.Output)"
    }
    if (-not $result.Output.Contains('validation only')) {
        throw "pack.ps1 -ValidateOnly did not report validation success. Output: $($result.Output)"
    }

    Write-Host 'PASS: pack.ps1 -ValidateOnly accepted the repository calibration shape.'
} finally {
    Remove-Item -Path $temp -Recurse -Force -ErrorAction SilentlyContinue
}
