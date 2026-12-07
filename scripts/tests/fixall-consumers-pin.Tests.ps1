#Requires -Version 5.1
<#
.SYNOPSIS
    One CONSUMERS pin PR per row on astrid-core, updated in place rather than opened again. Task 84cdfa06.

.DESCRIPTION
    scripts/consumers-pin.mjs is node, not PowerShell, because the agent runs it from a scheduled
    /fixall session, where nested PowerShell is refused. Its tests are node's own
    (scripts/tests/consumers-pin.test.mjs); this file runs them so predeploy does, one step like
    every other loop test.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-consumers-pin.Tests.ps1
#>
[CmdletBinding()]
param()

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$TestFile = Join-Path $RepoRoot 'scripts\tests\consumers-pin.test.mjs'

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    Write-Host 'RESULT: FAILED - node is not on PATH; it runs scripts/consumers-pin.mjs' -ForegroundColor Red
    exit 1
}

Write-Host ''
Write-Host 'one CONSUMERS pin PR per row (task 84cdfa06)' -ForegroundColor Cyan
& node --test $TestFile
if ($LASTEXITCODE -ne 0) {
    Write-Host "RESULT: FAILED - consumers-pin.test.mjs exited $LASTEXITCODE" -ForegroundColor Red
    exit 1
}
Write-Host 'RESULT: OK - consumers-pin.test.mjs' -ForegroundColor Green
exit 0
