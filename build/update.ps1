<#
.SYNOPSIS
    Swap an installed ShoresVid folder for a newly packed artifact, with a backup first.

.DESCRIPTION
    A manual pull, not a silent auto-update: the operator runs this, and the script refuses to
    touch a running app unless -StopApp is given explicitly.

    Order of work: verify the artifact, check the install is already current (then do nothing),
    copy the current folder into <BackupRoot>, stage the new folder next to the install root,
    rename the old folder aside, rename the staged folder into place. If any step fails, the old
    folder is put back and the backup stays.

    The data folder (config, calibration, shots) is never touched.

.PARAMETER Root
    Install folder to update. Defaults to "C:\Program Files\ShoresVid".

.PARAMETER Artifact
    Packed version folder to install. Defaults to the newest folder under artifacts\ with a
    manifest.json.

.PARAMETER DataRoot
    Shared data folder, used for the default backup folder. Defaults to "C:\ProgramData\ShoresVid".

.PARAMETER BackupRoot
    Where the pre-update copy goes. Defaults to <DataRoot>\backups.

.PARAMETER StopApp
    Close a running ShoresVid before updating, and start it again afterwards. Without this the
    update refuses to run while the app is open.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\update.ps1 -Artifact artifacts\0.1.1 -WhatIf

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\update.ps1 -StopApp
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [string]$Root,
    [string]$Artifact,
    [string]$DataRoot,
    [string]$BackupRoot,
    [switch]$StopApp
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
if (-not $BackupRoot) {
    $BackupRoot = Join-Path $DataRoot 'backups'
}

$Root = [System.IO.Path]::GetFullPath($Root)
$DataRoot = [System.IO.Path]::GetFullPath($DataRoot)
$BackupRoot = [System.IO.Path]::GetFullPath($BackupRoot)

$requiredArtifactFiles = @(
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
    Write-Host "update: FAILED: $Message" -ForegroundColor Red
    exit 1
}

function Test-Administrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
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

if ($WhatIfPreference) {
    Write-Host "update: DRY RUN (-WhatIf): nothing will be changed."
}

$artifactDir = Resolve-Artifact

$missing = @($requiredArtifactFiles | Where-Object {
    -not (Test-Path -Path (Join-Path $artifactDir $_) -PathType Leaf)
})

if ($missing.Count -gt 0) {
    Fail ("The artifact at '$artifactDir' is not installable; missing: " + ($missing -join ', '))
}

$rootManifestPath = Join-Path $Root 'manifest.json'
$rootVersionPath = Join-Path $Root 'version.txt'

if (-not (Test-Path -Path $rootManifestPath -PathType Leaf) -or
    -not (Test-Path -Path $rootVersionPath -PathType Leaf) -or
    -not (Test-Path -Path (Join-Path $Root 'ShoresVid.exe') -PathType Leaf)) {
    Fail "'$Root' is not a ShoresVid install (no manifest.json + version.txt + ShoresVid.exe). Use install.ps1 to install it first."
}

$programFiles = [Environment]::GetFolderPath('ProgramFiles')
if ($Root.StartsWith($programFiles, [System.StringComparison]::OrdinalIgnoreCase) -and
    -not $WhatIfPreference -and
    -not (Test-Administrator)) {
    Fail "Updating '$Root' needs an elevated PowerShell (Run as administrator)."
}

$currentVersion = (Get-Content -Path $rootVersionPath -Raw).Trim()
$newVersion = (Get-Content -Path (Join-Path $artifactDir 'version.txt') -Raw).Trim()
$newManifest = Get-Content -Path (Join-Path $artifactDir 'manifest.json') -Raw | ConvertFrom-Json

# --- idempotence: already at this build? ---------------------------------------------------

$alreadyCurrent = $currentVersion -eq $newVersion
if ($alreadyCurrent) {
    Write-Host "update: comparing $Root against $artifactDir (same version $newVersion)"
    foreach ($entry in @($newManifest.files)) {
        $relative = ([string]$entry.path).Replace('/', '\')
        $targetPath = Join-Path $Root $relative
        if (-not (Test-Path -Path $targetPath -PathType Leaf)) {
            $alreadyCurrent = $false
            break
        }

        $targetHash = (Get-FileHash -Path $targetPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($targetHash -ne [string]$entry.sha256) {
            $alreadyCurrent = $false
            break
        }
    }
}

if ($alreadyCurrent) {
    Write-Host "update: already at $newVersion; nothing to do."
    exit 0
}

Write-Host "update: $currentVersion -> $newVersion"

# --- the app must not be running (unless -StopApp) -----------------------------------------

$wasRunning = $false
$running = @(Get-Process -Name 'ShoresVid' -ErrorAction SilentlyContinue)

if ($running.Count -gt 0) {
    $pids = ($running | ForEach-Object { $_.Id }) -join ', '

    if (-not $StopApp) {
        Fail "ShoresVid is running (PID $pids). Close it, then run the update again, or pass -StopApp to close and restart it."
    }

    if ($PSCmdlet.ShouldProcess($Root, "Stop ShoresVid (PID $pids) and start it again after the update")) {
        foreach ($process in $running) {
            Write-Host "update: asking ShoresVid (PID $($process.Id)) to close"
            $null = $process.CloseMainWindow()
            if (-not $process.WaitForExit(30000)) {
                Fail "ShoresVid (PID $($process.Id)) did not exit within 30 seconds. Close it by hand and run the update again."
            }
        }

        $wasRunning = $true
    }
}

# --- backup the current folder -------------------------------------------------------------

$timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backupDir = Join-Path $BackupRoot ("{0}-{1}" -f $timestamp, $currentVersion)
$attempt = 1
while (Test-Path -Path $backupDir) {
    $attempt++
    $backupDir = Join-Path $BackupRoot ("{0}-{1}-{2}" -f $timestamp, $currentVersion, $attempt)
}

if ($PSCmdlet.ShouldProcess($backupDir, "Back up ShoresVid $currentVersion before the swap")) {
    New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
    Copy-Item -Path (Join-Path $Root '*') -Destination $backupDir -Recurse -Force

    if (-not (Test-Path -Path (Join-Path $backupDir 'manifest.json') -PathType Leaf)) {
        Fail "The backup at '$backupDir' is incomplete (no manifest.json). Nothing has been swapped."
    }

    Write-Host "update: backed up $currentVersion to $backupDir"
}

# --- swap ----------------------------------------------------------------------------------

$installParent = Split-Path -Path $Root -Parent
$stagingDir = Join-Path $installParent ('.shoresvid-staging-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$oldDir = Join-Path $installParent ('.shoresvid-old-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))

if ($PSCmdlet.ShouldProcess($Root, "Swap $currentVersion for $newVersion")) {
    try {
        New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null
        Copy-Item -Path (Join-Path $artifactDir '*') -Destination $stagingDir -Recurse -Force

        $stagedVersion = (Get-Content -Path (Join-Path $stagingDir 'version.txt') -Raw).Trim()
        if ($stagedVersion -ne $newVersion) {
            throw "The staged copy says version '$stagedVersion', expected '$newVersion'."
        }

        Move-Item -Path $Root -Destination $oldDir
        try {
            Move-Item -Path $stagingDir -Destination $Root
        } catch {
            Move-Item -Path $oldDir -Destination $Root
            throw
        }

        try {
            Remove-Item -Path $oldDir -Recurse -Force -ErrorAction Stop
        } catch {
            Write-Host "update: WARNING: the old folder is still at $oldDir; delete it by hand." -ForegroundColor Yellow
        }

        $installedVersion = (Get-Content -Path (Join-Path $Root 'version.txt') -Raw).Trim()
        if ($installedVersion -ne $newVersion) {
            throw "After the swap, $Root says version '$installedVersion', expected '$newVersion'."
        }

        Write-Host "update: installed $newVersion at $Root"
    } catch {
        if (Test-Path -Path $stagingDir) {
            Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
        }

        Fail ("The swap failed: {0}. The previous folder is still at {1}. The backup is at {2}." -f $_.Exception.Message, $Root, $backupDir)
    }
}

# --- restart if the update stopped it ------------------------------------------------------

if ($wasRunning) {
    if ($PSCmdlet.ShouldProcess($Root, "Start ShoresVid $newVersion")) {
        $installedConfig = Join-Path $DataRoot 'config.json'
        $startArguments = @()
        if (Test-Path -Path $installedConfig -PathType Leaf) {
            # Keep the app on this data root, which matters when rehearsing into -DataRoot.
            $startArguments = @('--config', ('"' + $installedConfig + '"'))
        }

        if ($startArguments.Count -gt 0) {
            Start-Process -FilePath (Join-Path $Root 'ShoresVid.exe') -WorkingDirectory $Root -ArgumentList $startArguments
        } else {
            Start-Process -FilePath (Join-Path $Root 'ShoresVid.exe') -WorkingDirectory $Root
        }

        Write-Host "update: started ShoresVid $newVersion"
    }
}

# --- summary -------------------------------------------------------------------------------

Write-Host ""
$stateVerb = if ($WhatIfPreference) { 'would be' } else { 'is' }
$backupVerb = if ($WhatIfPreference) { 'would be backed up' } else { 'backed up' }
$touchVerb = if ($WhatIfPreference) { 'would not be touched' } else { 'were not touched' }
Write-Host "update: ShoresVid $newVersion $stateVerb in $Root"
Write-Host "update: config and calibration ${touchVerb}: $DataRoot"
Write-Host "update: previous version $backupVerb at $backupDir"
Write-Host "update: to roll back, close ShoresVid, remove $Root, and copy the backup folder to $Root,"
Write-Host "update: or re-run: build\update.ps1 -Artifact <artifacts\$currentVersion>"
