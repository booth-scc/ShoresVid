<#
.SYNOPSIS
    Install a packed ShoresVid artifact into an install folder and prepare its data folder.

.DESCRIPTION
    Copies the artifact's application folder (exe, NDI runtime, templates) into -Root, creates
    the shared data folder with an ACL the app can write to, and creates config.json and the
    calibration file ONLY when they do not already exist. An existing booth config is never
    overwritten.

    Nothing else is registered: no service, no registry value, no scheduled task. Autostart is
    opt-in (-Autostart) and is a per-user Startup shortcut, removable by hand.

    What the install created is recorded next to the data in install-state.json so that
    uninstall.ps1 removes exactly that.

.PARAMETER Root
    Install folder. Defaults to "C:\Program Files\ShoresVid". Program Files needs an elevated
    PowerShell; any other folder does not.

.PARAMETER Artifact
    A packed version folder, for example artifacts\0.1.0. Defaults to the newest folder under
    artifacts\ that has a manifest.json.

.PARAMETER DataRoot
    Shared data folder. Defaults to "C:\ProgramData\ShoresVid".

.PARAMETER StartupDirectory
    Per-user Startup folder for the opt-in shortcut. Defaults to the current user's Startup
    folder.

.PARAMETER Autostart
    Opt in to starting ShoresVid when this user signs in. Without it, nothing is registered.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1 -WhatIf

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\install.ps1
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [string]$Root,
    [string]$Artifact,
    [string]$DataRoot,
    [string]$StartupDirectory,
    [switch]$Autostart
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))

if (-not $Root) {
    $Root = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'ShoresVid'
}
if (-not $DataRoot) {
    $DataRoot = Join-Path ([Environment]::GetFolderPath('CommonApplicationData')) 'ShoresVid'
}
if (-not $StartupDirectory) {
    $StartupDirectory = [Environment]::GetFolderPath('Startup')
}

$Root = [System.IO.Path]::GetFullPath($Root)
$DataRoot = [System.IO.Path]::GetFullPath($DataRoot)

$requiredArtifactFiles = @(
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
    'Models/yolox_nano_person_416.onnx',
    'Models/rtmpose_m_256x192.onnx',
    'Models/provenance.json',
    'Models/LICENSES.md',
    'Models/LICENSE-APACHE-2.0.txt',
    'NOTICE',
    'version.txt',
    'manifest.json',
    'templates/config.example.json',
    'templates/calibration/cameras.json'
)

function Fail([string]$Message) {
    Write-Host "install: FAILED: $Message" -ForegroundColor Red
    exit 1
}

function Write-Utf8NoBom([string]$Path, [string]$Text) {
    $parent = Split-Path -Path $Path -Parent
    if ($parent) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }

    [System.IO.File]::WriteAllText($Path, $Text, (New-Object System.Text.UTF8Encoding($false)))
}

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-StateValue([object]$State, [string]$Name, [object]$Default) {
    if ($null -eq $State) {
        return $Default
    }

    $property = $State.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $Default
    }

    return $property.Value
}

function Resolve-Artifact {
    if ($Artifact) {
        $resolved = [System.IO.Path]::GetFullPath($Artifact)
        if (-not (Test-Path -Path $resolved -PathType Container)) {
            Fail "Artifact folder not found: $resolved"
        }

        return $resolved
    }

    $artifactsRoot = Join-Path $repoRoot 'artifacts'
    $candidates = @(Get-ChildItem -Path $artifactsRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path -Path (Join-Path $_.FullName 'manifest.json') -PathType Leaf } |
        Sort-Object LastWriteTimeUtc -Descending)

    if ($candidates.Count -eq 0) {
        Fail "No packed artifact under $artifactsRoot. Run build\pack.ps1 first, or pass -Artifact <folder>."
    }

    return $candidates[0].FullName
}

# --- checks --------------------------------------------------------------------------------

$artifactDir = Resolve-Artifact

$missing = @($requiredArtifactFiles | Where-Object {
    -not (Test-Path -Path (Join-Path $artifactDir $_) -PathType Leaf)
})

if ($missing.Count -gt 0) {
    Fail ("The artifact at '$artifactDir' is not installable; missing: " + ($missing -join ', '))
}

$version = (Get-Content -Path (Join-Path $artifactDir 'version.txt') -Raw).Trim()

if ($WhatIfPreference) {
    Write-Host "install: DRY RUN (-WhatIf): nothing will be changed."
}

$programFiles = [Environment]::GetFolderPath('ProgramFiles')
$programFilesX86 = [Environment]::GetFolderPath('ProgramFilesX86')
$underProgramFiles =
    $Root.StartsWith($programFiles, [System.StringComparison]::OrdinalIgnoreCase) -or
    ($programFilesX86 -and $Root.StartsWith($programFilesX86, [System.StringComparison]::OrdinalIgnoreCase))

if ($underProgramFiles -and -not $WhatIfPreference) {
    if (-not (Test-Administrator)) {
        Fail "Installing to '$Root' needs an elevated PowerShell (Run as administrator), because Program Files is administrator-owned. Use -Root <folder> for a test install, or -WhatIf to see the plan."
    }
}

$rootExisted = Test-Path -Path $Root -PathType Container
$dataRootExisted = Test-Path -Path $DataRoot -PathType Container
$statePath = Join-Path $DataRoot 'install-state.json'

$targetExe = Join-Path $Root 'ShoresVid.exe'
$runningFromTarget = @(Get-Process -Name 'ShoresVid' -ErrorAction SilentlyContinue | Where-Object {
    try {
        $processPath = $_.Path
    } catch {
        $processPath = ''
    }

    $processPath -and ($processPath -eq $targetExe)
})

if ($runningFromTarget.Count -gt 0 -and -not $WhatIfPreference) {
    $pids = ($runningFromTarget | ForEach-Object { $_.Id }) -join ', '
    Fail "ShoresVid is running from '$Root' (PID $pids). Close it, then install again."
}

$previousState = $null
if (Test-Path -Path $statePath -PathType Leaf) {
    try {
        $previousState = Get-Content -Path $statePath -Raw | ConvertFrom-Json
    } catch {
        Write-Host "install: WARNING: could not read $statePath; the install will replace it." -ForegroundColor Yellow
    }
}

# --- install folder ------------------------------------------------------------------------

if ($PSCmdlet.ShouldProcess($Root, "Install ShoresVid $version")) {
    New-Item -ItemType Directory -Path $Root -Force | Out-Null
    Copy-Item -Path (Join-Path $artifactDir '*') -Destination $Root -Recurse -Force
}

Write-Host "install: ShoresVid $version -> $Root"

# --- data folder and its ACL ---------------------------------------------------------------

if ($PSCmdlet.ShouldProcess($DataRoot, 'Create the data folder and grant the users group Modify (inherited)')) {
    New-Item -ItemType Directory -Path $DataRoot -Force | Out-Null
    $aclOutput = & icacls $DataRoot /grant '*S-1-5-32-545:(OI)(CI)M' 2>&1
    if ($LASTEXITCODE -ne 0) {
        Fail ("icacls could not grant the users group Modify on '{0}': {1}" -f $DataRoot, ($aclOutput -join ' '))
    }
}

# --- config: created only when absent ------------------------------------------------------

$configPath = Join-Path $DataRoot 'config.json'
$createdConfig = [bool](Get-StateValue -State $previousState -Name 'createdConfig' -Default $false)

if (Test-Path -Path $configPath -PathType Leaf) {
    Write-Host "install: keeping the existing config, never overwritten: $configPath"
} elseif ($PSCmdlet.ShouldProcess($configPath, 'Create the config from templates/config.example.json')) {
    New-Item -ItemType Directory -Path $DataRoot -Force | Out-Null
    Copy-Item -Path (Join-Path $artifactDir 'templates\config.example.json') -Destination $configPath
    $createdConfig = $true
    Write-Host "install: created $configPath from the packaged example - edit it before the first service"
}

# --- calibration template: created only when absent ----------------------------------------

$calibrationDirectory = Join-Path $DataRoot 'calibration'
$calibrationPath = Join-Path $calibrationDirectory 'cameras.json'
$createdCalibration = [bool](Get-StateValue -State $previousState -Name 'createdCalibration' -Default $false)

if (Test-Path -Path $calibrationPath -PathType Leaf) {
    Write-Host "install: keeping the existing calibration file, never overwritten: $calibrationPath"
} elseif ($PSCmdlet.ShouldProcess($calibrationPath, 'Create the all-null calibration template')) {
    New-Item -ItemType Directory -Path $calibrationDirectory -Force | Out-Null
    Copy-Item -Path (Join-Path $artifactDir 'templates\calibration\cameras.json') -Destination $calibrationPath
    $createdCalibration = $true
    Write-Host "install: created the all-null calibration template at $calibrationPath"
}

# --- autostart: opt-in, per user -----------------------------------------------------------

$shortcutPath = [string](Get-StateValue -State $previousState -Name 'autostartShortcut' -Default '')

if ($Autostart) {
    if (-not $StartupDirectory) {
        Fail "No per-user Startup folder was found. Pass -StartupDirectory <folder>."
    }

    $shortcutPath = Join-Path $StartupDirectory 'ShoresVid.lnk'

    if ($PSCmdlet.ShouldProcess($shortcutPath, 'Create the opt-in startup shortcut')) {
        New-Item -ItemType Directory -Path $StartupDirectory -Force | Out-Null
        $wshShell = New-Object -ComObject WScript.Shell
        $shortcut = $wshShell.CreateShortcut($shortcutPath)
        $shortcut.TargetPath = Join-Path $Root 'ShoresVid.exe'
        $shortcut.WorkingDirectory = $Root
        $shortcut.Description = "ShoresVid $version - Shores Community Church livestream control"
        $shortcut.Save()
        Write-Host "install: autostart ON -> $shortcutPath"
    }
} else {
    Write-Host "install: autostart is off (opt in with -Autostart)."
    if ($shortcutPath) {
        Write-Host "install: a shortcut from an earlier install remains at $shortcutPath"
    }
}

# --- record what this install created ------------------------------------------------------

$createdRoot = (-not $rootExisted) -or [bool](Get-StateValue -State $previousState -Name 'createdRoot' -Default $false)
$createdDataRoot = (-not $dataRootExisted) -or [bool](Get-StateValue -State $previousState -Name 'createdDataRoot' -Default $false)

$state = [ordered]@{
    installedAtUtc   = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    version          = $version
    artifact         = $artifactDir
    root             = $Root
    dataRoot         = $DataRoot
    createdRoot      = $createdRoot
    createdDataRoot  = $createdDataRoot
    createdConfig    = $createdConfig
    createdCalibration = $createdCalibration
    autostartShortcut = $shortcutPath
}

if ($PSCmdlet.ShouldProcess($statePath, 'Record what the install created, for uninstall.ps1')) {
    Write-Utf8NoBom -Path $statePath -Text (($state | ConvertTo-Json -Depth 4) + [Environment]::NewLine)
}

# --- summary -------------------------------------------------------------------------------

Write-Host ""
$summaryVerb = if ($WhatIfPreference) { 'would be installed' } else { 'installed' }
Write-Host "install: ShoresVid $version $summaryVerb at $Root"
Write-Host "install: config $configPath"
Write-Host "install: logs   $(Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ShoresVid\logs')"
Write-Host "install: to remove everything this install created:"
Write-Host "install:   powershell -NoProfile -ExecutionPolicy Bypass -File build\uninstall.ps1 -Root `"$Root`" -DataRoot `"$DataRoot`""
