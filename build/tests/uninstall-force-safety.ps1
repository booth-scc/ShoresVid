# Proves uninstall.ps1 refuses paths that install-state.json did not record, and that a recorded
# install still uninstalls. Run:
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\tests\uninstall-force-safety.ps1

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$uninstall = Join-Path $repoRoot 'build\uninstall.ps1'
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('ShoresVid.UninstallTest.' + [Guid]::NewGuid().ToString('N'))

function Invoke-Uninstall([string[]]$Arguments) {
    $output = & powershell -NoProfile -ExecutionPolicy Bypass -File $uninstall @Arguments 2>&1
    return @{
        ExitCode = $LASTEXITCODE
        Output   = ($output -join "`n")
    }
}

function Write-State([string]$Data, [string]$Root, [string]$DataRoot, [string]$Shortcut) {
    $state = [ordered]@{
        installedAtUtc     = '2026-12-09T20:00:00Z'
        version            = '0.1.0'
        artifact           = 'artifacts\0.1.0'
        root               = $Root
        dataRoot           = $DataRoot
        createdRoot        = $true
        createdDataRoot    = $true
        createdConfig      = $true
        createdCalibration = $true
        autostartShortcut  = $Shortcut
    }

    [System.IO.File]::WriteAllText(
        (Join-Path $Data 'install-state.json'),
        (($state | ConvertTo-Json -Depth 4) + [Environment]::NewLine))
}

try {
    New-Item -ItemType Directory -Path $temp -Force | Out-Null

    # 1. An arbitrary folder with no install record must still be refused.
    $unrecordedRoot = Join-Path $temp 'unrecorded\ProgramFiles\ShoresVid'
    $unrecordedData = Join-Path $temp 'unrecorded\ProgramData\ShoresVid'
    $startup = Join-Path $temp 'Startup'
    $sentinel = Join-Path $unrecordedRoot 'do-not-delete.txt'
    New-Item -ItemType Directory -Path $unrecordedRoot -Force | Out-Null
    New-Item -ItemType Directory -Path $unrecordedData -Force | Out-Null
    New-Item -ItemType Directory -Path $startup -Force | Out-Null
    [System.IO.File]::WriteAllText($sentinel, 'this folder is not an install')

    $result = Invoke-Uninstall @(
        '-Root', $unrecordedRoot, '-DataRoot', $unrecordedData,
        '-StartupDirectory', $startup, '-Force')
    if ($result.ExitCode -eq 0) {
        throw "uninstall.ps1 exited 0; it should have refused an unrecorded -Root. Output: $($result.Output)"
    }
    if (-not (Test-Path -Path $sentinel -PathType Leaf)) {
        throw 'uninstall.ps1 deleted the sentinel file; the recursive-delete guard failed.'
    }
    if ($result.Output.IndexOf('Refusing to remove', [StringComparison]::Ordinal) -lt 0) {
        throw "uninstall.ps1 refused but did not say why. Output: $($result.Output)"
    }
    Write-Host 'PASS: uninstall.ps1 -Force refused an unrecorded -Root and left its files alone.'

    # 2. A forged DataRoot must not be deleted even when the root matches the record.
    $legitRoot = Join-Path $temp 'forged\ProgramFiles\ShoresVid'
    $legitData = Join-Path $temp 'forged\ProgramData\ShoresVid'
    $forgedData = Join-Path $temp 'forged\Forged-DataRoot'
    New-Item -ItemType Directory -Path $legitRoot -Force | Out-Null
    New-Item -ItemType Directory -Path $legitData -Force | Out-Null
    New-Item -ItemType Directory -Path $forgedData -Force | Out-Null
    $forgedSentinel = Join-Path $forgedData 'unrelated-file.txt'
    [System.IO.File]::WriteAllText($forgedSentinel, 'this is not ShoresVid data')

    # The state lives in the forged root but names the real data root; the caller supply of the
    # forged root must be refused before config, calibration or the data folder is touched.
    Write-State -Data $forgedData -Root $legitRoot -DataRoot $legitData -Shortcut ''
    $result = Invoke-Uninstall @(
        '-Root', $legitRoot, '-DataRoot', $forgedData, '-Force')
    if ($result.ExitCode -eq 0) {
        throw "uninstall.ps1 exited 0; it should have refused a forged -DataRoot. Output: $($result.Output)"
    }
    if (-not (Test-Path -Path $forgedSentinel -PathType Leaf)) {
        throw 'uninstall.ps1 deleted a file in the forged data root.'
    }
    if ($result.Output.IndexOf('records it as', [StringComparison]::Ordinal) -lt 0) {
        throw "uninstall.ps1 refused the forged data root but did not name the recorded value. Output: $($result.Output)"
    }
    Write-Host 'PASS: uninstall.ps1 refused a forged -DataRoot and left the unrelated folder alone.'

    # 3. The recorded install still uninstalls: root, config, calibration, shortcut and data root.
    $positiveRoot = Join-Path $temp 'positive\ProgramFiles\ShoresVid'
    $positiveData = Join-Path $temp 'positive\ProgramData\ShoresVid'
    $positiveStartup = Join-Path $temp 'positive\Startup'
    $shortcut = Join-Path $positiveStartup 'ShoresVid.lnk'
    New-Item -ItemType Directory -Path $positiveRoot -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $positiveData 'calibration') -Force | Out-Null
    New-Item -ItemType Directory -Path $positiveStartup -Force | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $positiveRoot 'ShoresVid.exe'), 'app')
    [System.IO.File]::WriteAllText(
        (Join-Path $positiveRoot 'manifest.json'),
        '{"files":[{"path":"ShoresVid.exe"}]}')
    [System.IO.File]::WriteAllText((Join-Path $positiveData 'config.json'), '{}')
    [System.IO.File]::WriteAllText((Join-Path $positiveData 'calibration\cameras.json'), '{}')
    [System.IO.File]::WriteAllText($shortcut, 'shortcut')
    Write-State -Data $positiveData -Root $positiveRoot -DataRoot $positiveData -Shortcut $shortcut

    $result = Invoke-Uninstall @(
        '-Root', $positiveRoot, '-DataRoot', $positiveData,
        '-StartupDirectory', $positiveStartup)
    if ($result.ExitCode -ne 0) {
        throw "uninstall.ps1 refused a matching recorded install. Output: $($result.Output)"
    }
    foreach ($removed in @($positiveRoot, $positiveData, $shortcut)) {
        if (Test-Path -Path $removed) {
            throw "uninstall.ps1 left '$removed' behind after a recorded uninstall. Output: $($result.Output)"
        }
    }
    Write-Host 'PASS: uninstall.ps1 removed the recorded install root, data root and shortcut.'
} finally {
    Remove-Item -Path $temp -Recurse -Force -ErrorAction SilentlyContinue
}
