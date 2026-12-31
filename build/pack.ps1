<#
.SYNOPSIS
    Build one ShoresVid artifact: a self-contained win-x64 publish plus the NDI runtime,
    NOTICE, templates and a manifest of every file.

.DESCRIPTION
    Writes artifacts\<version>\ by default. The artifact is the whole deployable folder:
    install.ps1 copies it verbatim into the install root.

    The pack fails rather than shipping an application folder without the NDI licence text or
    the calibration template. The template is generated from calibration\cameras.json with every
    measured field reset to null, so a calibrated repository can still be packed.

.PARAMETER Version
    SemVer version, for example 0.1.0. Defaults to <Version> in ShoresVid.App.csproj.

.PARAMETER OutputRoot
    Folder that holds version folders. Defaults to artifacts\ at the repository root.

.PARAMETER NdiSource
    Folder holding Processing.NDI.Lib.x64.dll and Processing.NDI.Lib.Licenses.txt. Defaults to
    vendor\ndi\, then "C:\Program Files\NDI\NDI 6 Tools\Runtime". When given, this is the only
    source used: the pack fails if either file is missing there.

.PARAMETER CalibrationSource
    The calibration file to build the all-null template from. Defaults to
    calibration\cameras.json. Exists so build\tests\pack-shape-validation.ps1 can point at a
    malformed copy in temp.

.PARAMETER ValidateOnly
    Run the preflight checks, including the calibration shape, then stop before publishing.
    Nothing is written; the exit code and message say whether the sources are packable.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1 -Version 0.2.0 -NdiSource D:\ndi-runtime
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$OutputRoot,
    [string]$NdiSource,
    [string]$CalibrationSource,
    [string]$ModelsSource,
    [switch]$ValidateOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $OutputRoot) {
    $OutputRoot = Join-Path $repoRoot 'artifacts'
}
$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)

$calibrationSource = if ($CalibrationSource) {
    [System.IO.Path]::GetFullPath($CalibrationSource)
} else {
    Join-Path $repoRoot 'calibration\cameras.json'
}

$modelsSource = if ($ModelsSource) {
    [System.IO.Path]::GetFullPath($ModelsSource)
} else {
    Join-Path $repoRoot 'src\ShoresVid.App\Models'
}

$ndiFiles = @('Processing.NDI.Lib.x64.dll', 'Processing.NDI.Lib.Licenses.txt')
$requiredFiles = @(
    'ShoresVid.exe',
    'Processing.NDI.Lib.x64.dll',
    'Processing.NDI.Lib.Licenses.txt',
    'onnxruntime.dll',
    'onnxruntime_providers_shared.dll',
    'DirectML.dll',
    'Microsoft.ML.OnnxRuntime.dll',
    'Licenses/ONNX-RUNTIME-LICENSE.txt',
    'Licenses/ONNX-RUNTIME-THIRD-PARTY-NOTICES.txt',
    'Licenses/DIRECTML-LICENSE.txt',
    'Licenses/DIRECTML-LICENSE-CODE.txt',
    'Licenses/DIRECTML-THIRD-PARTY-NOTICES.txt',
    'NOTICE',
    'version.txt',
    'manifest.json',
    'templates/config.example.json',
    'templates/calibration/cameras.json'
)

function Fail([string]$Message) {
    Write-Host "pack: FAILED: $Message" -ForegroundColor Red
    exit 1
}

function Write-Utf8NoBom([string]$Path, [string]$Text) {
    $parent = Split-Path -Path $Path -Parent
    if ($parent) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }

    [System.IO.File]::WriteAllText($Path, $Text, (New-Object System.Text.UTF8Encoding($false)))
}

# The repo's calibration file may be calibrated. The artifact must still carry a usable template,
# so build one from the same identities with every measured field null. Vendor reference defaults
# stay: they are documented numbers, not measurements.
function New-AllNullCalibrationTemplate([object]$Source) {
    $cameras = @()
    foreach ($camera in @($Source.cameras)) {
        $cameras += [ordered]@{
            id       = $camera.id
            model    = $camera.model
            ip       = $camera.ip
            fixed    = [bool]$camera.fixed
            status   = if ($camera.fixed) { 'fixed' } else { 'uncalibrated' }
            notes    = $camera.notes
            mount    = [ordered]@{
                position      = $null
                inverted      = $null
                positionSpace = $null
                homePanCounts = $null
                homeTiltCounts = $null
            }
            pan      = [ordered]@{
                countsPerDegree  = $null
                minCounts        = $null
                maxCounts        = $null
                linearAtExtremes = $null
                derivation       = $null
                maxResidualDegrees = $null
                samples          = $null
            }
            tilt     = [ordered]@{
                countsPerDegree  = $null
                minCounts        = $null
                maxCounts        = $null
                linearAtExtremes = $null
                derivation       = $null
                maxResidualDegrees = $null
                samples          = $null
            }
            zoom     = [ordered]@{
                maxPosition  = $null
                hfovDegrees  = @()
                homePosition = $null
                wideEnd      = $null
            }
            speed    = [ordered]@{
                panDegPerSecondWide  = $null
                panDegPerSecondTele  = $null
                tiltDegPerSecondWide = $null
                tiltDegPerSecondTele = $null
                method               = $null
                speedCode            = $null
            }
            latencyMs = [ordered]@{
                commandToMotion                   = $null
                positionPollLowerBoundMs          = $null
                absolutePositionAccuracyCounts    = $null
                commandToAck                      = $null
                commandToMotionMethod             = $null
                positionPollIntervalMs            = $null
                absolutePositionAccuracyMeanCounts = $null
                absolutePositionAccuracySamples   = $null
            }
            referenceDefaults = $camera.referenceDefaults
        }
    }

    return [ordered]@{
        schemaVersion = $Source.schemaVersion
        measuredAt    = $null
        tool          = $Source.tool
        notes         = 'All-null template generated by build\pack.ps1. Every measured field is null; referenceDefaults holds documented vendor numbers only.'
        cameras       = $cameras
    }
}

# --- preflight: version --------------------------------------------------------------------

if (-not $Version) {
    $csprojPath = Join-Path $repoRoot 'src\ShoresVid.App\ShoresVid.App.csproj'
    $csprojText = Get-Content -Path $csprojPath -Raw
    $versionMatch = [regex]::Match($csprojText, '<Version>\s*([^<\s]+)\s*</Version>')
    if (-not $versionMatch.Success) {
        Fail "Could not read <Version> from $csprojPath. Pass -Version explicitly."
    }

    $Version = $versionMatch.Groups[1].Value
}

if ($Version -notmatch '^\d+\.\d+\.\d+([-+][0-9A-Za-z][0-9A-Za-z.-]*)?$') {
    Fail "Version '$Version' is not SemVer. Use something like 0.1.0 or 0.2.0-rc.1."
}

# --- preflight: calibration shape ----------------------------------------------------------
# The pack promises a template in the shared calibration shape. Do not discover a malformed or
# differently-versioned source halfway through by generating a broken template.

if (-not (Test-Path -Path $calibrationSource -PathType Leaf)) {
    Fail "Calibration source is missing: '$calibrationSource'."
}

try {
    $calibrationSourceJson = Get-Content -Path $calibrationSource -Raw | ConvertFrom-Json
} catch {
    Fail "Calibration source '$calibrationSource' is not valid JSON: $($_.Exception.Message)"
}

if ($null -eq $calibrationSourceJson -or $calibrationSourceJson -isnot [pscustomobject]) {
    $found = if ($null -eq $calibrationSourceJson) { 'null' } else { $calibrationSourceJson.GetType().Name }
    Fail "Calibration source '$calibrationSource' must be a JSON object; found '$found'."
}

$schemaProperty = $calibrationSourceJson.PSObject.Properties['schemaVersion']
if ($null -eq $schemaProperty) {
    Fail "Calibration source '$calibrationSource' is missing 'schemaVersion'; the shared shape requires 1."
}
if ($schemaProperty.Value -ne 1) {
    Fail "Calibration source '$calibrationSource' has schemaVersion '$($schemaProperty.Value)'; the shared shape requires 1."
}

$camerasProperty = $calibrationSourceJson.PSObject.Properties['cameras']
if ($null -eq $camerasProperty -or -not ($camerasProperty.Value -is [System.Array])) {
    $found = if ($null -eq $camerasProperty) { 'nothing' } else { $camerasProperty.Value.GetType().Name }
    Fail "Calibration source '$calibrationSource' must contain a 'cameras' array; found $found."
}

$calibrationTemplate = New-AllNullCalibrationTemplate -Source $calibrationSourceJson

# --- preflight: perception models ----------------------------------------------------------
# The artifact promises both ONNX models and their licence text in Models\. Validate the
# provenance manifest and every file's SHA-256 before publishing anything.

if (-not (Test-Path -Path $modelsSource -PathType Container)) {
    Fail "Models source folder is missing: '$modelsSource'."
}

$provenancePath = Join-Path $modelsSource 'provenance.json'
if (-not (Test-Path -Path $provenancePath -PathType Leaf)) {
    Fail "Model provenance manifest is missing: '$provenancePath'."
}

try {
    $provenanceJson = Get-Content -Path $provenancePath -Raw | ConvertFrom-Json
} catch {
    Fail "Model provenance manifest '$provenancePath' is not valid JSON: $($_.Exception.Message)"
}

if ($null -eq $provenanceJson -or $provenanceJson -isnot [pscustomobject]) {
    Fail "Model provenance manifest '$provenancePath' must be a JSON object."
}

$provenanceSchema = $provenanceJson.PSObject.Properties['schemaVersion']
if ($null -eq $provenanceSchema -or $provenanceSchema.Value -ne 1) {
    Fail "Model provenance manifest '$provenancePath' must declare schemaVersion 1."
}

$modelsProperty = $provenanceJson.PSObject.Properties['models']
if ($null -eq $modelsProperty -or -not ($modelsProperty.Value -is [System.Array]) -or $modelsProperty.Value.Count -eq 0) {
    Fail "Model provenance manifest '$provenancePath' must contain a non-empty 'models' array."
}

$modelFiles = @()
foreach ($model in @($modelsProperty.Value)) {
    $fileProperty = $model.PSObject.Properties['file']
    $modelFile = if ($null -eq $fileProperty) { '' } else { [string]$fileProperty.Value }
    if ([string]::IsNullOrWhiteSpace($modelFile)) {
        Fail "A model entry in '$provenancePath' has no 'file' name."
    }
    if ($modelFile -match '(?i)ultralytics|yolo11|yolov8') {
        Fail "Model file '$modelFile' in '$provenancePath' is not an open-mmlab Apache-2.0 artefact."
    }

    $modelPath = Join-Path $modelsSource $modelFile
    if (-not (Test-Path -Path $modelPath -PathType Leaf)) {
        Fail "Model file '$modelFile' named in '$provenancePath' is missing from '$modelsSource'."
    }

    $hashProperty = $model.PSObject.Properties['sha256']
    $expectedHash = if ($null -eq $hashProperty) { '' } else { ([string]$hashProperty.Value).ToLowerInvariant() }
    if ($expectedHash -notmatch '^[0-9a-f]{64}$') {
        Fail "Model entry '$modelFile' in '$provenancePath' has no valid SHA-256."
    }
    $actualHash = (Get-FileHash -Path $modelPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -ne $expectedHash) {
        Fail "Model file '$modelFile' in '$modelsSource' has SHA-256 $actualHash but '$provenancePath' declares $expectedHash."
    }

    $licenceProperty = $model.PSObject.Properties['licence']
    $licence = if ($null -eq $licenceProperty) { '' } else { [string]$licenceProperty.Value }
    if ($licence -ne 'Apache-2.0') {
        Fail "Model entry '$modelFile' in '$provenancePath' has licence '$licence'; the open-mmlab models must be Apache-2.0."
    }

    $modelFiles += $modelFile
}

foreach ($modelDoc in @('LICENSES.md', 'LICENSE-APACHE-2.0.txt')) {
    if (-not (Test-Path -Path (Join-Path $modelsSource $modelDoc) -PathType Leaf)) {
        Fail "The models folder '$modelsSource' is missing '$modelDoc'."
    }
}

foreach ($modelFile in $modelFiles) {
    $requiredFiles += "Models/$modelFile"
}
foreach ($modelDoc in @('provenance.json', 'LICENSES.md', 'LICENSE-APACHE-2.0.txt')) {
    $requiredFiles += "Models/$modelDoc"
}

$runtimeLicenceSource = Join-Path $repoRoot 'src\ShoresVid.App\Licenses'
$runtimeLicenceFiles = @(
    'ONNX-RUNTIME-LICENSE.txt',
    'ONNX-RUNTIME-THIRD-PARTY-NOTICES.txt',
    'DIRECTML-LICENSE.txt',
    'DIRECTML-LICENSE-CODE.txt',
    'DIRECTML-THIRD-PARTY-NOTICES.txt'
)
foreach ($licenceFile in $runtimeLicenceFiles) {
    if (-not (Test-Path -Path (Join-Path $runtimeLicenceSource $licenceFile) -PathType Leaf)) {
        Fail "The runtime licences folder '$runtimeLicenceSource' is missing '$licenceFile'."
    }
}

$coreProjectPath = Join-Path $repoRoot 'src\ShoresVid.Core\ShoresVid.Core.csproj'
$coreProjectText = Get-Content -Path $coreProjectPath -Raw
if ($coreProjectText.IndexOf('Microsoft.ML.OnnxRuntime.DirectML', [StringComparison]::OrdinalIgnoreCase) -lt 0 -or
    $coreProjectText.IndexOf('1.24.4', [StringComparison]::OrdinalIgnoreCase) -lt 0) {
    Fail "ShoresVid.Core does not reference the pinned Microsoft.ML.OnnxRuntime.DirectML 1.24.4 package."
}

if ($ValidateOnly) {
    Write-Host "pack: OK (validation only) $calibrationSource"
    exit 0
}

# --- preflight: NDI runtime ----------------------------------------------------------------

$ndiCandidates = New-Object System.Collections.Generic.List[string]
$ndiSourceIsExplicit = [bool]$NdiSource
if ($ndiSourceIsExplicit) {
    $ndiCandidates.Add([System.IO.Path]::GetFullPath($NdiSource))
} else {
    $ndiCandidates.Add((Join-Path $repoRoot 'vendor\ndi'))
    if ($env:ProgramFiles) {
        $ndiCandidates.Add((Join-Path $env:ProgramFiles 'NDI\NDI 6 Tools\Runtime'))
    }
}

$ndiDir = $null
foreach ($candidate in $ndiCandidates) {
    if ($ndiSourceIsExplicit -or (Test-Path -Path (Join-Path $candidate 'Processing.NDI.Lib.x64.dll') -PathType Leaf)) {
        $ndiDir = $candidate
        break
    }
}

if (-not $ndiDir) {
    Fail ("Processing.NDI.Lib.x64.dll was not found. Looked in:`n  " +
        ($ndiCandidates -join "`n  ") +
        "`nInstall the NDI 6 tools, copy both files into vendor\ndi\ (see vendor\ndi\README.md), or pass -NdiSource <folder>.")
}

foreach ($ndiFile in $ndiFiles) {
    if (-not (Test-Path -Path (Join-Path $ndiDir $ndiFile) -PathType Leaf)) {
        Fail "The NDI runtime in '$ndiDir' is missing '$ndiFile'. Both files must come from the same folder; the licence text is not optional."
    }
}

# --- preflight: templates ------------------------------------------------------------------

$noticeSource = Join-Path $repoRoot 'NOTICE'
$configSource = Join-Path $repoRoot 'docs\config\example.json'

foreach ($source in @($noticeSource, $configSource)) {
    if (-not (Test-Path -Path $source -PathType Leaf)) {
        Fail "Required source file is missing: $source"
    }
}

# --- publish -------------------------------------------------------------------------------

$artifactDir = Join-Path $OutputRoot $Version
if (Test-Path -Path $artifactDir -PathType Container) {
    Write-Host "pack: removing the previous $Version artifact at $artifactDir"
    Remove-Item -Path $artifactDir -Recurse -Force
}

New-Item -ItemType Directory -Path $artifactDir -Force | Out-Null

Write-Host "pack: dotnet publish ShoresVid.App $Version (win-x64, self-contained)"
$publishArguments = @(
    'publish',
    (Join-Path $repoRoot 'src\ShoresVid.App\ShoresVid.App.csproj'),
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', 'true',
    "-p:Version=$Version",
    '-p:DebugType=None',
    '-o', $artifactDir
)

& dotnet @publishArguments
if ($LASTEXITCODE -ne 0) {
    Fail "dotnet publish exited with code $LASTEXITCODE."
}

if (-not (Test-Path -Path (Join-Path $artifactDir 'ShoresVid.exe') -PathType Leaf)) {
    Fail "The publish produced no ShoresVid.exe in $artifactDir."
}

$symbolFiles = @(Get-ChildItem -Path $artifactDir -Recurse -File -Filter '*.pdb')
foreach ($symbolFile in $symbolFiles) {
    Remove-Item -Path $symbolFile.FullName -Force
}

if ($symbolFiles.Count -gt 0) {
    Write-Host ("pack: removed {0} debug symbol file(s); a release artifact does not ship .pdb files" -f $symbolFiles.Count)
}

# --- NDI runtime, NOTICE and templates -----------------------------------------------------

foreach ($ndiFile in $ndiFiles) {
    Copy-Item -Path (Join-Path $ndiDir $ndiFile) -Destination (Join-Path $artifactDir $ndiFile) -Force
}

Copy-Item -Path $noticeSource -Destination (Join-Path $artifactDir 'NOTICE') -Force

# --- perception models ---------------------------------------------------------------------

$artifactModelsDir = Join-Path $artifactDir 'Models'
New-Item -ItemType Directory -Path $artifactModelsDir -Force | Out-Null
foreach ($modelDoc in @('provenance.json', 'LICENSES.md', 'LICENSE-APACHE-2.0.txt')) {
    Copy-Item -Path (Join-Path $modelsSource $modelDoc) -Destination (Join-Path $artifactModelsDir $modelDoc) -Force
}
foreach ($modelFile in $modelFiles) {
    Copy-Item -Path (Join-Path $modelsSource $modelFile) -Destination (Join-Path $artifactModelsDir $modelFile) -Force
}

$artifactLicencesDir = Join-Path $artifactDir 'Licenses'
New-Item -ItemType Directory -Path $artifactLicencesDir -Force | Out-Null
foreach ($licenceFile in $runtimeLicenceFiles) {
    Copy-Item -Path (Join-Path $runtimeLicenceSource $licenceFile) -Destination (Join-Path $artifactLicencesDir $licenceFile) -Force
}

$templateDir = Join-Path $artifactDir 'templates'
New-Item -ItemType Directory -Path (Join-Path $templateDir 'calibration') -Force | Out-Null
Copy-Item -Path $configSource -Destination (Join-Path $templateDir 'config.example.json') -Force
Write-Utf8NoBom -Path (Join-Path $templateDir 'calibration\cameras.json') `
    -Text (($calibrationTemplate | ConvertTo-Json -Depth 10) + [Environment]::NewLine)

Write-Utf8NoBom -Path (Join-Path $artifactDir 'version.txt') -Text ($Version + [Environment]::NewLine)

# --- guard: nothing from prototypes, tools or spikes ---------------------------------------

$forbiddenFiles = @(Get-ChildItem -Path $artifactDir -Recurse -File |
    Where-Object { $_.FullName -match '\\(prototypes|tools|spike)\\' })

if ($forbiddenFiles.Count -gt 0) {
    Fail ("The artifact contains files that must not ship: " +
        (($forbiddenFiles | ForEach-Object { $_.FullName }) -join ', '))
}

# --- manifest ------------------------------------------------------------------------------

$files = @(Get-ChildItem -Path $artifactDir -Recurse -File | Sort-Object FullName)
$fileEntries = @()
foreach ($file in $files) {
    $relative = $file.FullName.Substring($artifactDir.Length + 1).Replace('\', '/')
    $fileEntries += [ordered]@{
        path   = $relative
        size   = $file.Length
        sha256 = (Get-FileHash -Path $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

$ndiVersion = (Get-Item -Path (Join-Path $artifactDir 'Processing.NDI.Lib.x64.dll')).VersionInfo.FileVersion

$manifest = [ordered]@{
    name         = 'ShoresVid'
    publisher    = 'Shores Community Church'
    version      = $Version
    runtime      = 'win-x64'
    selfContained = $true
    builtAtUtc   = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    ndi          = [ordered]@{
        dll         = 'Processing.NDI.Lib.x64.dll'
        licenceText = 'Processing.NDI.Lib.Licenses.txt'
        fileVersion = $ndiVersion
    }
    files        = $fileEntries
}

$manifestJson = $manifest | ConvertTo-Json -Depth 6
Write-Utf8NoBom -Path (Join-Path $artifactDir 'manifest.json') -Text ($manifestJson + [Environment]::NewLine)

# --- verify --------------------------------------------------------------------------------

$missing = @($requiredFiles | Where-Object {
    -not (Test-Path -Path (Join-Path $artifactDir $_) -PathType Leaf)
})

if ($missing.Count -gt 0) {
    Fail ("The artifact is incomplete; missing: " + ($missing -join ', '))
}

$artifactSize = (Get-ChildItem -Path $artifactDir -Recurse -File | Measure-Object -Property Length -Sum).Sum

Write-Host ""
Write-Host "pack: OK  $artifactDir"
Write-Host ("pack: {0} files, {1:N1} MB, NDI runtime from {2}" -f @(
    $fileEntries.Count,
    ($artifactSize / 1MB),
    $ndiDir
))
