# A dry-run for uninstall.ps1's recursive-delete guard. It must refuse an arbitrary -Root that
# install-state.json does not name, and leave every file in it alone. Run:
#   powershell -NoProfile -ExecutionPolicy Bypass -File build\tests\uninstall-force-safety.ps1

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$uninstall = Join-Path $repoRoot 'build\uninstall.ps1'
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('ShoresVid.UninstallTest.' + [Guid]::NewGuid().ToString('N'))
$root = Join-Path $temp 'ProgramFiles\ShoresVid'
$data = Join-Path $temp 'ProgramData\ShoresVid'
$startup = Join-Path $temp 'Startup'
$sentinel = Join-Path $root 'do-not-delete.txt'

try {
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    New-Item -ItemType Directory -Path $startup -Force | Out-Null
    [System.IO.File]::WriteAllText($sentinel, 'this folder is not an install')

    $output = & powershell -NoProfile -ExecutionPolicy Bypass -File $uninstall `
        -Root $root -DataRoot $data -StartupDirectory $startup -Force 2>&1
    $exitCode = $LASTEXITCODE

    if ($exitCode -eq 0) {
        throw "uninstall.ps1 exited 0; it should have refused an unrecorded -Root. Output: $output"
    }

    if (-not (Test-Path -Path $sentinel -PathType Leaf)) {
        throw 'uninstall.ps1 deleted the sentinel file; the recursive-delete guard failed.'
    }

    if (($output -join "`n") -notmatch 'Refusing to remove') {
        throw "uninstall.ps1 refused but did not say why. Output: $output"
    }

    Write-Host 'PASS: uninstall.ps1 -Force refused an unrecorded -Root and left its files alone.'
} finally {
    Remove-Item -Path $temp -Recurse -Force -ErrorAction SilentlyContinue
}
