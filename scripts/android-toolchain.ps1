#Requires -Version 5.1
<#
.SYNOPSIS
    Is the Android toolchain on this PC? Exit 0 when every piece is there, 1 naming what is missing.
    -Install lays out whatever is missing first.

.DESCRIPTION
    The scheduled fixall loop takes Android Ready work only when this check passes (task 60a3af1f).
    Each path defaults to where the pieces live on this machine; see Get-AndroidToolchainDefaults in
    scripts/lib/android-toolchain.ps1.

    -Install (task c2b5fa83) downloads and unpacks each missing piece, every archive checked against
    a pinned SHA-256, runs sdkmanager, rustup and cargo for the rest, and clones astrid-android
    beside this repo. User scope only: no PATH or registry changes. A piece already present is
    skipped, so it is safe to re-run. -DryRun prints the plan and changes nothing.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/android-toolchain.ps1 -Status
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/android-toolchain.ps1 -Install -DryRun
.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/android-toolchain.ps1 -Install
#>
[CmdletBinding()]
param(
    [switch]$Status,
    [switch]$Install,
    [switch]$DryRun,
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

if ($Install) {
    $plan = @(Get-AndroidToolchainInstallPlan @paths)
    if ($plan.Count -eq 0) {
        Write-Host 'INSTALL: nothing to install'
    }
    elseif ($DryRun) {
        foreach ($step in $plan) {
            $what = if ($step.Download) { "$($step.Download.Url) sha256 $($step.Download.Sha256)" }
            elseif ($step.Packages.Count) { "sdkmanager --install $($step.Packages -join ' ')" }
            else { $step.Command -join ' ' }
            Write-Host "PLAN: $($step.Name) - $what"
        }
        Write-Host "RESULT: DRY RUN - $($plan.Count) step(s), nothing changed"
        exit 0
    }
    else {
        try { $null = Invoke-AndroidToolchainInstall @paths }
        catch {
            Write-Host "RESULT: FAILED - $($_.Exception.Message)"
            exit 1
        }
    }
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
