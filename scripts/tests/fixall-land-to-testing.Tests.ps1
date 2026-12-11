#Requires -Version 5.1
<#
.SYNOPSIS
    Landed work moves to Testing; only a person moves it to Done. Task 4a33895d (web ADEV-783).

.DESCRIPTION
    scripts/land-to-testing.mjs is node, not PowerShell, because the agent runs it from a scheduled
    /fixall session, where nested PowerShell is refused. Its tests are node's own
    (scripts/tests/land-to-testing.test.mjs), including the scan that no script here completes a
    task; this file runs them so predeploy does, one step like every other loop test.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-land-to-testing.Tests.ps1
#>
[CmdletBinding()]
param()

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$TestFile = Join-Path $RepoRoot 'scripts\tests\land-to-testing.test.mjs'

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    Write-Host 'RESULT: FAILED - node is not on PATH; it runs scripts/land-to-testing.mjs' -ForegroundColor Red
    exit 1
}

Write-Host ''
Write-Host 'landed work moves to Testing, never to Done (task 4a33895d)' -ForegroundColor Cyan
& node --test $TestFile
if ($LASTEXITCODE -ne 0) {
    Write-Host "RESULT: FAILED - land-to-testing.test.mjs exited $LASTEXITCODE" -ForegroundColor Red
    exit 1
}
Write-Host 'RESULT: OK - land-to-testing.test.mjs' -ForegroundColor Green
exit 0
