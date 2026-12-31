# Proves pack.ps1 rejects a calibration source or a models folder that is not the shared shape,
# and names the file and the problem, without publishing anything. Run:
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\tests\pack-shape-validation.ps1

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$pack = Join-Path $repoRoot 'build\pack.ps1'
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('ShoresVid.PackShapeTest.' + [Guid]::NewGuid().ToString('N'))

function Invoke-PackValidation([string]$Calibration, [string]$Models) {
    $arguments = @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $pack,
        '-CalibrationSource', $Calibration, '-ValidateOnly'
    )
    if ($Models) {
        $arguments += @('-ModelsSource', $Models)
    }
    $output = & powershell @arguments 2>&1
    return @{
        ExitCode = $LASTEXITCODE
        Output   = ($output -join "`n")
    }
}

function Assert-Refused([string]$Name, [string]$Json, [string]$ExpectedProblem) {
    $path = Join-Path $temp "$Name.json"
    [System.IO.File]::WriteAllText($path, $Json)

    $result = Invoke-PackValidation $path $null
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

function New-ModelsFolder([string]$Name) {
    $path = Join-Path $temp $Name
    New-Item -ItemType Directory -Path $path -Force | Out-Null
    return $path
}

function Assert-ModelsRefused([string]$Name, [string]$ModelsPath, [string]$ExpectedProblem) {
    $calibration = Join-Path $repoRoot 'calibration\cameras.json'
    $result = Invoke-PackValidation $calibration $ModelsPath
    if ($result.ExitCode -eq 0) {
        throw "pack.ps1 accepted models source $Name; it should have refused. Output: $($result.Output)"
    }
    if ($result.Output.IndexOf($ModelsPath, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw "pack.ps1 did not name the models folder for $Name. Output: $($result.Output)"
    }
    if ($result.Output.IndexOf($ExpectedProblem, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw "pack.ps1 did not name the problem '$ExpectedProblem' for $Name. Output: $($result.Output)"
    }

    Write-Host "PASS: pack.ps1 refused models $Name and named the folder and the problem."
}

function Write-Utf8NoBom([string]$Path, [string]$Text) {
    [System.IO.File]::WriteAllText($Path, $Text, (New-Object System.Text.UTF8Encoding($false)))
}

function New-ModelProvenance([string]$File, [string]$Hash, [string]$Licence) {
    return @"
{
  "schemaVersion": 1,
  "models": [
    {
      "file": "$File",
      "sha256": "$Hash",
      "licence": "$Licence"
    }
  ]
}
"@
}

try {
    New-Item -ItemType Directory -Path $temp -Force | Out-Null

    Assert-Refused 'not-json' '{ "schemaVersion": 1, "cameras": [' 'not valid JSON'
    Assert-Refused 'no-version' '{ "cameras": [] }' 'schemaVersion'
    Assert-Refused 'wrong-version' '{ "schemaVersion": 2, "cameras": [] }' 'requires 1'
    Assert-Refused 'not-an-array' '{ "schemaVersion": 1, "cameras": {} }' 'cameras'

    $valid = Join-Path $repoRoot 'calibration\cameras.json'
    $result = Invoke-PackValidation $valid $null
    if ($result.ExitCode -ne 0) {
        throw "pack.ps1 -ValidateOnly refused the repository calibration file. Output: $($result.Output)"
    }
    if (-not $result.Output.Contains('validation only')) {
        throw "pack.ps1 -ValidateOnly did not report validation success. Output: $($result.Output)"
    }

    Write-Host 'PASS: pack.ps1 -ValidateOnly accepted the repository calibration shape and model assets.'

    # Missing provenance manifest.
    $noProvenance = New-ModelsFolder 'no-provenance'
    Assert-ModelsRefused 'without provenance.json' $noProvenance 'provenance.json'

    # Model named in the manifest but absent from the folder.
    $missingModel = New-ModelsFolder 'missing-model'
    $missingHash = '0' * 64
    Write-Utf8NoBom (Join-Path $missingModel 'provenance.json') (New-ModelProvenance 'absent.onnx' $missingHash 'Apache-2.0')
    Assert-ModelsRefused 'with a missing model file' $missingModel 'absent.onnx'

    # Model present but its SHA-256 differs from the manifest.
    $badHash = New-ModelsFolder 'bad-hash'
    Write-Utf8NoBom (Join-Path $badHash 'tiny.onnx') 'not a real model'
    Write-Utf8NoBom (Join-Path $badHash 'provenance.json') (New-ModelProvenance 'tiny.onnx' $missingHash 'Apache-2.0')
    Assert-ModelsRefused 'with a mismatched SHA-256' $badHash 'SHA-256'

    # A model that is present and hashes correctly but is not Apache-2.0.
    $badLicence = New-ModelsFolder 'bad-licence'
    $tiny = Join-Path $badLicence 'tiny.onnx'
    Write-Utf8NoBom $tiny 'not a real model'
    $tinyHash = (Get-FileHash -Path $tiny -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Utf8NoBom (Join-Path $badLicence 'provenance.json') (New-ModelProvenance 'tiny.onnx' $tinyHash 'AGPL-3.0')
    Assert-ModelsRefused 'with a non-Apache licence' $badLicence 'Apache-2.0'

    # A model whose file name names a disallowed artefact family.
    $badName = New-ModelsFolder 'bad-name'
    $badFile = Join-Path $badName 'ultralytics_yolov8.onnx'
    Write-Utf8NoBom $badFile 'not a real model'
    $badFileHash = (Get-FileHash -Path $badFile -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Utf8NoBom (Join-Path $badName 'provenance.json') (New-ModelProvenance 'ultralytics_yolov8.onnx' $badFileHash 'Apache-2.0')
    Assert-ModelsRefused 'with an Ultralytics file name' $badName 'open-mmlab'

    # Valid models and provenance but the licence text is missing.
    $noLicence = New-ModelsFolder 'no-licence'
    $goodFile = Join-Path $noLicence 'tiny.onnx'
    Write-Utf8NoBom $goodFile 'not a real model'
    $goodHash = (Get-FileHash -Path $goodFile -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Utf8NoBom (Join-Path $noLicence 'provenance.json') (New-ModelProvenance 'tiny.onnx' $goodHash 'Apache-2.0')
    Write-Utf8NoBom (Join-Path $noLicence 'LICENSE-APACHE-2.0.txt') 'licence text'
    Assert-ModelsRefused 'without LICENSES.md' $noLicence 'LICENSES.md'

    # The app project must publish the model files and runtime licence files into the app folder.
    $csproj = Get-Content -Path (Join-Path $repoRoot 'src\ShoresVid.App\ShoresVid.App.csproj') -Raw
    foreach ($needle in @('Models\*.onnx', 'Models\provenance.json', 'Models\LICENSES.md', 'Models\LICENSE-APACHE-2.0.txt', 'Licenses\*.txt')) {
        if ($csproj.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
            throw "ShoresVid.App.csproj does not copy '$needle' into the app folder."
        }
    }

    Write-Host 'PASS: ShoresVid.App.csproj publishes the perception models and runtime licences into the app folder.'

    # The pinned ONNX Runtime DirectML package and its licence files must be part of the shape.
    $coreProject = Get-Content -Path (Join-Path $repoRoot 'src\ShoresVid.Core\ShoresVid.Core.csproj') -Raw
    if ($coreProject.IndexOf('Microsoft.ML.OnnxRuntime.DirectML', [StringComparison]::OrdinalIgnoreCase) -lt 0 -or
        $coreProject.IndexOf('1.24.4', [StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw 'ShoresVid.Core.csproj must reference Microsoft.ML.OnnxRuntime.DirectML 1.24.4.'
    }

    $licenceChecks = @{
        'ONNX-RUNTIME-LICENSE.txt' = 'MIT License'
        'ONNX-RUNTIME-THIRD-PARTY-NOTICES.txt' = 'Microsoft'
        'DIRECTML-LICENSE.txt' = 'DIRECTX MACHINE LEARNING'
        'DIRECTML-LICENSE-CODE.txt' = 'MIT License'
        'DIRECTML-THIRD-PARTY-NOTICES.txt' = 'Microsoft'
    }
    foreach ($name in $licenceChecks.Keys) {
        $path = Join-Path $repoRoot "src\ShoresVid.App\Licenses\$name"
        if (-not (Test-Path -Path $path -PathType Leaf)) {
            throw "Runtime licence file is missing: $path"
        }
        $text = Get-Content -Path $path -Raw
        if ($text.IndexOf($licenceChecks[$name], [StringComparison]::OrdinalIgnoreCase) -lt 0) {
            throw "Runtime licence file $name does not contain '$($licenceChecks[$name])'."
        }
    }

    $notice = Get-Content -Path (Join-Path $repoRoot 'NOTICE') -Raw
    foreach ($needle in @('ONNX Runtime', 'DirectML', 'yolox_nano_person_416.onnx', 'rtmpose_m_256x192.onnx')) {
        if ($notice.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
            throw "NOTICE does not name '$needle'."
        }
    }

    # pack.ps1 and install.ps1 must require the runtime, models and licence files inside the app folder.
    foreach ($scriptName in @('build\pack.ps1', 'build\install.ps1')) {
        $scriptText = Get-Content -Path (Join-Path $repoRoot $scriptName) -Raw
        foreach ($needle in @(
            'onnxruntime.dll',
            'onnxruntime_providers_shared.dll',
            'DirectML.dll',
            'Microsoft.ML.OnnxRuntime.dll',
            'Licenses/ONNX-RUNTIME-LICENSE.txt',
            'Licenses/DIRECTML-LICENSE.txt',
            'Models/')) {
            if ($scriptText.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -lt 0) {
                throw "$scriptName does not require '$needle' inside the app folder."
            }
        }
    }

    Write-Host 'PASS: ONNX Runtime DirectML, model and licence files are part of the packed app folder shape.'
} finally {
    Remove-Item -Path $temp -Recurse -Force -ErrorAction SilentlyContinue
}
