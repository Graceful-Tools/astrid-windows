#Requires -Version 5.1
<#
.SYNOPSIS
    Is the Android toolchain on this PC? Exit 0 when every piece is there, 1 naming what is missing.

.DESCRIPTION
    The scheduled fixall loop takes Android Ready work only when this check passes (task 60a3af1f).
    Each path defaults to where the pieces live on this machine; see Get-AndroidToolchainDefaults in
    scripts/lib/android-toolchain.ps1. Laying the pieces out (-Install) is a follow-up task.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/android-toolchain.ps1 -Status
#>
[CmdletBinding()]
param(
    [switch]$Status,
    [string]$Root,
    [string]$CargoBin,
    [string]$RustupHome,
    [string]$AndroidRepo
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\android-toolchain.ps1')

$paths = Get-AndroidToolchainDefaults -RepoRoot (Split-Path -Parent $PSScriptRoot)
foreach ($name in @('Root', 'CargoBin', 'RustupHome', 'AndroidRepo')) {
    $given = Get-Variable -Name $name -ValueOnly
    if ($given) { $paths[$name] = $given }
}

$result = Get-AndroidToolchainStatus @paths
Write-Host "toolchain root: $($result.Root)"
Write-Host "astrid-android: $($result.AndroidRepo)"
if ($result.Ready) {
    Write-Host 'RESULT: OK - the Android toolchain is complete; the loop may take Android work'
    exit 0
}
Write-Host "RESULT: MISSING - $($result.Missing -join ', ')"
exit 1
