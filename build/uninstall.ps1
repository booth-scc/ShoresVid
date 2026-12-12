<#
.SYNOPSIS
    Remove what install.ps1 created: the application folder, the config and calibration files
    it created, the opt-in startup shortcut, and the shared data folder if the install made it.

.DESCRIPTION
    Reads install-state.json from the data folder to know what install.ps1 created. Files in the
    install folder are removed from the artifact's manifest.json list, so a stray file added by
    hand is left behind and reported rather than silently deleted.

    An existing booth config that install.ps1 did not create is kept. Logs under
    %LocalAppData%\ShoresVid\logs are kept: the app made them, not the installer.

.PARAMETER Root
    Install folder. Defaults to "C:\Program Files\ShoresVid".

.PARAMETER DataRoot
    Shared data folder. Defaults to "C:\ProgramData\ShoresVid".

.PARAMETER StartupDirectory
    Per-user Startup folder used by -Autostart. Defaults to the current user's Startup folder.

.PARAMETER Force
    Remove -Root even when it has no manifest.json, but only when install-state.json names that
    exact root as an install this installer made. The supplied -Root, -DataRoot and (when given)
    -StartupDirectory must match the normalised paths in that record; it refuses a folder or a
    shortcut it cannot prove it installed, and never deletes a path the record does not name.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\uninstall.ps1 -WhatIf

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\uninstall.ps1
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [string]$Root,
    [string]$DataRoot,
    [string]$StartupDirectory,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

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

function Fail([string]$Message) {
    Write-Host "uninstall: FAILED: $Message" -ForegroundColor Red
    exit 1
}

function Normalize-Path([string]$Path) {
    if (-not $Path) {
        return ''
    }

    return [System.IO.Path]::GetFullPath($Path).TrimEnd([char[]]@('\', '/'))
}

function Test-SamePath([string]$Left, [string]$Right) {
    if (-not $Left -or -not $Right) {
        return $false
    }

    return [string]::Equals(
        (Normalize-Path $Left),
        (Normalize-Path $Right),
        [System.StringComparison]::OrdinalIgnoreCase)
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

function Remove-EmptyDirectories([string]$Folder) {
    $directories = @(Get-ChildItem -Path $Folder -Recurse -Directory |
        Sort-Object { ($_.FullName -split '\\').Count } -Descending)

    foreach ($directory in $directories) {
        if (@(Get-ChildItem -Path $directory.FullName -Force).Count -eq 0) {
            Remove-Item -Path $directory.FullName -Force
        }
    }
}

# --- checks --------------------------------------------------------------------------------

if ($WhatIfPreference) {
    Write-Host "uninstall: DRY RUN (-WhatIf): nothing will be changed."
}

$running = @(Get-Process -Name 'ShoresVid' -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    $pids = ($running | ForEach-Object { $_.Id }) -join ', '
    Fail "ShoresVid is running (PID $pids). Close it, then run uninstall again."
}

$programFiles = [Environment]::GetFolderPath('ProgramFiles')
if ($Root.StartsWith($programFiles, [System.StringComparison]::OrdinalIgnoreCase) -and
    -not $WhatIfPreference -and
    -not (Test-Administrator)) {
    Fail "Removing '$Root' needs an elevated PowerShell (Run as administrator)."
}

$statePath = Join-Path $DataRoot 'install-state.json'
$state = $null
if (Test-Path -Path $statePath -PathType Leaf) {
    try {
        $state = Get-Content -Path $statePath -Raw | ConvertFrom-Json
    } catch {
        Write-Host "uninstall: WARNING: could not read $statePath; falling back to what is on disk." -ForegroundColor Yellow
    }
} else {
    Write-Host "uninstall: no install-state.json at $statePath; falling back to what is on disk."
}

# --- the supplied paths must be the recorded install ----------------------------------------

$recordedRoot = [string](Get-StateValue -State $state -Name 'root' -Default '')
$recordedDataRoot = [string](Get-StateValue -State $state -Name 'dataRoot' -Default '')
$recordedShortcut = [string](Get-StateValue -State $state -Name 'autostartShortcut' -Default '')

if ($null -ne $state) {
    if (-not $recordedRoot) {
        Fail "install-state.json at $statePath does not record a root; refusing to remove anything."
    }

    if (-not (Test-SamePath $recordedRoot $Root)) {
        Fail (
            "Refusing '$Root': install-state.json at '$statePath' records the install root as " +
            "'$recordedRoot'. Pass that root, or remove the folder by hand if that is truly what you mean."
        )
    }

    if (-not $recordedDataRoot) {
        Fail "install-state.json at $statePath does not record a data root; refusing to remove anything."
    }

    if (-not (Test-SamePath $recordedDataRoot $DataRoot)) {
        Fail (
            "Refusing data root '$DataRoot': install-state.json at '$statePath' records it as " +
            "'$recordedDataRoot'. Pass the recorded data root; do not let a forged state file point at another folder."
        )
    }

    if ($PSBoundParameters.ContainsKey('StartupDirectory') -and $recordedShortcut) {
        $suppliedShortcut = Join-Path $StartupDirectory 'ShoresVid.lnk'
        if (-not (Test-SamePath $recordedShortcut $suppliedShortcut)) {
            Fail (
                "Refusing startup folder '$StartupDirectory': install-state.json records the shortcut as " +
                "'$recordedShortcut'. Pass its recorded folder; uninstall deletes only the path it recorded."
            )
        }
    }
}

# --- opt-in startup shortcut ---------------------------------------------------------------

$shortcutPath = $recordedShortcut

if ($shortcutPath -and (Test-Path -Path $shortcutPath -PathType Leaf)) {
    if ($PSCmdlet.ShouldProcess($shortcutPath, 'Remove the startup shortcut')) {
        Remove-Item -Path $shortcutPath -Force
        Write-Host "uninstall: removed startup shortcut $shortcutPath"
    }
}

# --- install folder ------------------------------------------------------------------------

$manifestPath = Join-Path $Root 'manifest.json'

if (-not (Test-Path -Path $Root -PathType Container)) {
    Write-Host "uninstall: no install folder at $Root; nothing to remove there."
} elseif (Test-Path -Path $manifestPath -PathType Leaf) {
    $manifest = Get-Content -Path $manifestPath -Raw | ConvertFrom-Json
    $removed = 0

    foreach ($entry in @($manifest.files)) {
        $relative = ([string]$entry.path).Replace('/', '\')
        if ($relative -match '(^|\\)\.\.(\\|$)' -or [System.IO.Path]::IsPathRooted($relative)) {
            Fail "The manifest lists an unsafe path '$($entry.path)'; refusing to remove anything."
        }

        $filePath = Join-Path $Root $relative
        if (-not (Test-Path -Path $filePath -PathType Leaf)) {
            continue
        }

        if ($PSCmdlet.ShouldProcess($filePath, 'Remove the installed file')) {
            Remove-Item -Path $filePath -Force
            $removed++
        }
    }

    if ($PSCmdlet.ShouldProcess($manifestPath, 'Remove the install manifest')) {
        Remove-Item -Path $manifestPath -Force
        $removed++
    }

    if ($PSCmdlet.ShouldProcess($Root, 'Remove the install folder if it is now empty')) {
        Remove-EmptyDirectories -Folder $Root
        if (@(Get-ChildItem -Path $Root -Force).Count -eq 0) {
            Remove-Item -Path $Root -Force
            Write-Host "uninstall: removed install folder $Root ($removed files)"
        } else {
            Write-Host "uninstall: kept $Root because files install.ps1 did not create are still in it:" -ForegroundColor Yellow
            Get-ChildItem -Path $Root -Force | ForEach-Object { Write-Host "  $($_.Name)" }
        }
    }
} elseif ($Force) {
    if (-not (Test-SamePath $recordedRoot $Root)) {
        Fail (
            "Refusing to remove '$Root' recursively: no install-state.json in '$DataRoot' names it as " +
            "an install. -Force only removes a folder this installer recorded. Remove it by hand if " +
            "that is truly what you mean."
        )
    }

    if ($PSCmdlet.ShouldProcess($Root, 'Remove the recorded install folder even though it has no manifest (-Force)')) {
        Remove-Item -Path $Root -Recurse -Force
        Write-Host "uninstall: removed $Root (-Force, recorded by install-state.json)"
    }
} else {
    Fail "No manifest.json in '$Root', so install.ps1 did not install it. Pass -Force to remove it anyway."
}

# --- config, calibration and the install record --------------------------------------------

$createdConfig = [bool](Get-StateValue -State $state -Name 'createdConfig' -Default $false)
$createdCalibration = [bool](Get-StateValue -State $state -Name 'createdCalibration' -Default $false)
$configPath = Join-Path $DataRoot 'config.json'
$calibrationPath = Join-Path $DataRoot 'calibration\cameras.json'

if (Test-Path -Path $configPath -PathType Leaf) {
    if ($createdConfig) {
        if ($PSCmdlet.ShouldProcess($configPath, 'Remove the config this install created')) {
            Remove-Item -Path $configPath -Force
            Write-Host "uninstall: removed config $configPath"
        }
    } else {
        Write-Host "uninstall: keeping config $configPath (install.ps1 did not create it)"
    }
}

if (Test-Path -Path $calibrationPath -PathType Leaf) {
    if ($createdCalibration) {
        if ($PSCmdlet.ShouldProcess($calibrationPath, 'Remove the calibration file this install created')) {
            Remove-Item -Path $calibrationPath -Force
            Write-Host "uninstall: removed calibration $calibrationPath"
        }
    } else {
        Write-Host "uninstall: keeping calibration $calibrationPath (install.ps1 did not create it)"
    }
}

if (Test-Path -Path $statePath -PathType Leaf) {
    if ($PSCmdlet.ShouldProcess($statePath, 'Remove the install record')) {
        Remove-Item -Path $statePath -Force
    }
}

# --- data folder ---------------------------------------------------------------------------

$createdDataRoot = [bool](Get-StateValue -State $state -Name 'createdDataRoot' -Default $false)
$calibrationDirectory = Join-Path $DataRoot 'calibration'

if ($createdDataRoot -and (Test-Path -Path $DataRoot -PathType Container)) {
    if ($PSCmdlet.ShouldProcess($DataRoot, 'Remove the data folder if it is now empty')) {
        Remove-EmptyDirectories -Folder $DataRoot
        if (@(Get-ChildItem -Path $DataRoot -Force).Count -eq 0) {
            Remove-Item -Path $DataRoot -Force
            Write-Host "uninstall: removed data folder $DataRoot"
        } else {
            Write-Host "uninstall: kept $DataRoot because files install.ps1 did not create are in it:" -ForegroundColor Yellow
            Get-ChildItem -Path $DataRoot -Force | ForEach-Object { Write-Host "  $($_.Name)" }
        }
    }
} elseif (Test-Path -Path $DataRoot -PathType Container) {
    Write-Host "uninstall: keeping data folder $DataRoot (install.ps1 did not create it)"
}

$logDirectory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ShoresVid\logs'
Write-Host "uninstall: logs left in place: $logDirectory"
Write-Host "uninstall: done."
