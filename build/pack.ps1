<#
.SYNOPSIS
    Build one ShoresVid artifact: a self-contained win-x64 publish plus the NDI runtime,
    NOTICE, templates and a manifest of every file.

.DESCRIPTION
    Writes artifacts\<version>\ by default. The artifact is the whole deployable folder:
    install.ps1 copies it verbatim into the install root.

    The pack fails rather than shipping an application folder without the NDI licence text,
    without the calibration template, or with a calibrated (non-null) calibration file
    standing in for the template.

.PARAMETER Version
    SemVer version, for example 0.1.0. Defaults to <Version> in ShoresVid.App.csproj.

.PARAMETER OutputRoot
    Folder that holds version folders. Defaults to artifacts\ at the repository root.

.PARAMETER NdiSource
    Folder holding Processing.NDI.Lib.x64.dll and Processing.NDI.Lib.Licenses.txt. Defaults to
    vendor\ndi\, then "C:\Program Files\NDI\NDI 6 Tools\Runtime". When given, this is the only
    source used: the pack fails if either file is missing there.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\pack.ps1 -Version 0.2.0 -NdiSource D:\ndi-runtime
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$OutputRoot,
    [string]$NdiSource
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $OutputRoot) {
    $OutputRoot = Join-Path $repoRoot 'artifacts'
}
$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)

$ndiFiles = @('Processing.NDI.Lib.x64.dll', 'Processing.NDI.Lib.Licenses.txt')
$requiredFiles = @(
    'ShoresVid.exe',
    'Processing.NDI.Lib.x64.dll',
    'Processing.NDI.Lib.Licenses.txt',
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
$calibrationSource = Join-Path $repoRoot 'calibration\cameras.json'

foreach ($source in @($noticeSource, $configSource, $calibrationSource)) {
    if (-not (Test-Path -Path $source -PathType Leaf)) {
        Fail "Required source file is missing: $source"
    }
}

$calibrationTemplate = Get-Content -Path $calibrationSource -Raw | ConvertFrom-Json
if ($null -ne $calibrationTemplate.measuredAt) {
    Fail ("calibration/cameras.json carries measurements (measuredAt = '$($calibrationTemplate.measuredAt)'). " +
        "The pack ships the all-null template; do not publish a calibrated file as the template.")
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

$templateDir = Join-Path $artifactDir 'templates'
New-Item -ItemType Directory -Path (Join-Path $templateDir 'calibration') -Force | Out-Null
Copy-Item -Path $configSource -Destination (Join-Path $templateDir 'config.example.json') -Force
Copy-Item -Path $calibrationSource -Destination (Join-Path $templateDir 'calibration\cameras.json') -Force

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
