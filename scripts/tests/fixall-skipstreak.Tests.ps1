#Requires -Version 5.1
<#
.SYNOPSIS
    A repeated SKIPPED reaches a person. Task 0e0e7017.

.DESCRIPTION
    From 2026-12-13 to 12-20 the loop ended 356 ticks in a row with
    `RESULT: SKIPPED - astrid-core is dirty, leaving it alone`, and nothing reached the board. The
    count is scripts/lib/fixall-skipstreak.ps1, tested by value here; the wiring into
    fixall-loop.ps1 is asserted over its AST, because the loop cannot be run inside the gate; the
    reporter is scripts/report-skip-streak.mjs, whose node tests this file runs.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-skipstreak.Tests.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'
$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$LoopPath = Join-Path $RepoRoot 'scripts\fixall-loop.ps1'
. (Join-Path $RepoRoot 'scripts\lib\fixall-skipstreak.ps1')

$script:Failures = 0
$script:Checks = 0
$script:Ran = 0

function Assert-Equal([string]$What, $Expected, $Actual) {
    $script:Checks++
    if ("$Expected" -ne "$Actual") {
        Write-Host "    FAIL $What - expected '$Expected', got '$Actual'" -ForegroundColor Red
        $script:Failures++
    }
}
function Assert-Match([string]$What, [string]$Pattern, [string]$Actual) {
    $script:Checks++
    if ($Actual -notmatch $Pattern) {
        Write-Host "    FAIL $What - '$Actual' does not match /$Pattern/" -ForegroundColor Red
        $script:Failures++
    }
}
function Invoke-Case([string]$Name, [scriptblock]$Body) {
    $script:Ran++
    Write-Host "  - $Name"
    $before = $script:Checks
    try { & $Body }
    catch {
        Write-Host "    FAIL the case threw: $($_.Exception.Message)" -ForegroundColor Red
        $script:Failures++
    }
    if ($script:Checks -eq $before) {
        Write-Host '    FAIL the case made no assertions - it exited early' -ForegroundColor Red
        $script:Failures++
    }
}
function New-StatePath { Join-Path ([System.IO.Path]::GetTempPath()) ('skip-streak-' + [guid]::NewGuid().ToString('N') + '.json') }

$Dirty = 'RESULT: SKIPPED - astrid-core is dirty, leaving it alone'

Write-Host ''
Write-Host 'a repeated SKIPPED reaches a person (task 0e0e7017)' -ForegroundColor Cyan

Invoke-Case 'the sixth identical SKIPPED raises the alert, and the ones before it do not' {
    $p = New-StatePath
    try {
        $alerts = @()
        foreach ($i in 1..6) { $alerts += (Update-SkipStreak -Path $p -Result $Dirty).Alert }
        Assert-Equal 'ticks 1-5 are quiet' 'False False False False False' (($alerts[0..4]) -join ' ')
        Assert-Equal 'tick 6 alerts' 'True' $alerts[5]
        $s = Update-SkipStreak -Path $p -Result $Dirty
        Assert-Equal 'tick 7 is quiet again' 'False' $s.Alert
        Assert-Equal 'and the count runs on' '7' $s.Count
        Assert-Equal 'the reason is the text after the dash' 'astrid-core is dirty, leaving it alone' $s.Reason
    }
    finally { Remove-Item $p -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'the alert repeats once a day while the streak lasts' {
    $p = New-StatePath
    try {
        $alertAt = @()
        foreach ($i in 1..102) { if ((Update-SkipStreak -Path $p -Result $Dirty).Alert) { $alertAt += $i } }
        Assert-Equal 'at 6, 54 and 102 ticks' '6 54 102' ($alertAt -join ' ')
    }
    finally { Remove-Item $p -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'the sweep note does not break the streak' {
    $p = New-StatePath
    try {
        Update-SkipStreak -Path $p -Result "$Dirty | swept 1" | Out-Null
        $s = Update-SkipStreak -Path $p -Result "$Dirty | released 2"
        Assert-Equal 'two in a row' '2' $s.Count
    }
    finally { Remove-Item $p -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'an OK tick or a different reason starts over; an idle skip changes nothing' {
    $p = New-StatePath
    try {
        foreach ($i in 1..4) { Update-SkipStreak -Path $p -Result $Dirty | Out-Null }
        $idle = Update-SkipStreak -Path $p -Result 'RESULT: SKIPPED - nothing to do for claude' -Idle
        Assert-Equal 'an idle skip neither counts nor resets' '4' $idle.Count
        Assert-Equal 'the next dirty tick is the fifth' '5' (Update-SkipStreak -Path $p -Result $Dirty).Count
        Assert-Equal 'a different reason is the first of its own streak' '1' (Update-SkipStreak -Path $p -Result 'RESULT: SKIPPED - working tree is on x, not main').Count
        Update-SkipStreak -Path $p -Result 'RESULT: OK - did a task' | Out-Null
        Assert-Equal 'after an OK the count is back to one' '1' (Update-SkipStreak -Path $p -Result $Dirty).Count
    }
    finally { Remove-Item $p -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'an unreadable state file starts over instead of throwing' {
    $p = New-StatePath
    try {
        Set-Content -LiteralPath $p -Value '{ not json' -Encoding ascii
        Assert-Equal 'counted as the first' '1' (Update-SkipStreak -Path $p -Result $Dirty).Count
    }
    finally { Remove-Item $p -Force -ErrorAction SilentlyContinue }
}

# ── The wiring ────────────────────────────────────────────────────────────────────────────────
$tokens = $null
$errors = $null
$Ast = [System.Management.Automation.Language.Parser]::ParseFile($LoopPath, [ref]$tokens, [ref]$errors)
$finish = $Ast.Find({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Finish' }, $true)
$skips = @($Ast.FindAll({
            param($n)
            $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -eq 'Finish' -and
            $n.Extent.Text -match 'SKIPPED'
        }, $true))

Invoke-Case 'every tick''s result is counted, before the RESULT line is printed' {
    Assert-Equal 'the loop parses' '0' @($errors).Count
    $text = if ($finish) { $finish.Extent.Text } else { '' }
    Assert-Match 'Finish takes -Idle' '\[switch\]\$Idle' $text
    Assert-Match 'and records the result' 'Send-SkipStreakAlert' $text
    $send = $text.IndexOf('Send-SkipStreakAlert')
    $say = $text.IndexOf('Say $Result')
    Assert-Equal 'before Say, so RESULT stays the last line' 'True' ($send -ge 0 -and $say -gt $send)
    $loopText = $Ast.Extent.Text
    Assert-Match 'the alert runs the reporter' 'report-skip-streak\.mjs' $loopText
}

Invoke-Case 'the idle skips are marked idle and the stalls are not' {
    $idle = @($skips | Where-Object { $_.Extent.Text -match '-Idle\b' } | ForEach-Object { $_.Extent.Text })
    $joined = $idle -join "`n"
    foreach ($why in @('another live session', 'yieldReason', 'machineLock', 'nothing to do', 'dry run')) {
        Assert-Match "'$why' is idle" ([regex]::Escape($why)) $joined
    }
    $stall = @($skips | Where-Object { $_.Extent.Text -match 'verdict\.Reason' })
    Assert-Equal 'guard 2 is counted' '1' $stall.Count
    if ($stall.Count -eq 1) { Assert-Equal 'and not marked idle' 'False' ($stall[0].Extent.Text -match '-Idle') }
}

Write-Host ''
Write-Host 'report-skip-streak.mjs files or refreshes one task (task 0e0e7017)' -ForegroundColor Cyan
if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    Write-Host '    FAIL node is not on PATH; it runs scripts/report-skip-streak.mjs' -ForegroundColor Red
    $script:Failures++
}
else {
    & node --test (Join-Path $RepoRoot 'scripts\tests\report-skip-streak.test.mjs')
    if ($LASTEXITCODE -ne 0) {
        Write-Host "    FAIL report-skip-streak.test.mjs exited $LASTEXITCODE" -ForegroundColor Red
        $script:Failures++
    }
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "RESULT: FAILED - $($script:Failures) failure(s) in $($script:Ran) case(s)" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: OK - $($script:Ran) case(s), $($script:Checks) assertion(s)" -ForegroundColor Green
exit 0
