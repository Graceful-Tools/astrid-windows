#Requires -Version 5.1
<#
.SYNOPSIS
    One unattended /fixall per machine, not per checkout. Task 8f8c8c58 (astrid-web ADEV-450).

.DESCRIPTION
    The working-tree lock cannot see a second checkout. astrid-web's `fixall-session.ts` gained
    `--machine`, a lock every checkout on the host shares; this covers how the loop and the
    in-session helper call it. The shared script is stubbed: the real one would write the real
    machine lock from inside the gate, and need astrid-web beside this repo.

    THE CASE A CARELESS PORT GETS WRONG is an astrid-web checkout older than ADEV-450. Its script
    does not know the flag and IGNORES it, so `release --machine` there releases the WORKING-TREE
    lock, mid-tick. Hence the capability test, and hence "releases only what it took".

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-machine.Tests.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$LibPath = Join-Path $RepoRoot 'scripts\lib\fixall-machine.ps1'
$LoopPath = Join-Path $RepoRoot 'scripts\fixall-loop.ps1'
$HelperPath = Join-Path $RepoRoot 'scripts\fixall-session.ps1'

$script:Failures = 0
$script:Ran = 0
$script:Checks = 0

function Assert-Equal([string]$What, $Expected, $Actual) {
    $script:Checks++
    if ([string]$Expected -ceq [string]$Actual) { return }
    Write-Host "    FAIL $What" -ForegroundColor Red
    Write-Host "      expected: [$Expected]" -ForegroundColor Red
    Write-Host "      actual:   [$Actual]" -ForegroundColor Red
    $script:Failures++
}
function Assert-Match([string]$What, [string]$Pattern, [string]$Actual) {
    $script:Checks++
    if ($Actual -match $Pattern) { return }
    Write-Host "    FAIL $What" -ForegroundColor Red
    Write-Host "      expected to match: [$Pattern]" -ForegroundColor Red
    Write-Host "      actual:            [$Actual]" -ForegroundColor Red
    $script:Failures++
}
function Assert-True([string]$What, $Actual) { Assert-Equal $What 'True' ([bool]$Actual) }

function Invoke-Case([string]$Name, [scriptblock]$Body) {
    $script:Ran++
    Write-Host "  - $Name"
    $before = $script:Checks
    try { & $Body }
    catch {
        Write-Host "    FAIL the case threw: $($_.Exception.Message)" -ForegroundColor Red
        $script:Failures++
    }
    finally {
        if ($script:Checks -eq $before) {
            Write-Host '    FAIL the case made no assertions - it exited early' -ForegroundColor Red
            $script:Failures++
        }
    }
}

if (-not (Test-Path $LibPath)) {
    Write-Host "FAIL: no library at $LibPath" -ForegroundColor Red
    exit 1
}
. $LibPath

# Two astrid-web checkouts: one at ADEV-450, one before it.
$Scratch = Join-Path $env:TEMP "astrid-fixall-machine-test-$PID"
$NewWeb = Join-Path $Scratch 'new'
$OldWeb = Join-Path $Scratch 'old'
foreach ($web in @($NewWeb, $OldWeb)) {
    New-Item -ItemType Directory -Force -Path (Join-Path $web 'scripts\lib') | Out-Null
}
$lockLib = 'scripts\lib\fixall-session-lock.ts'
Set-Content -Path (Join-Path $NewWeb $lockLib) -Encoding utf8 -Value 'export function machineLockDir(stateDir: string): string {'
Set-Content -Path (Join-Path $OldWeb $lockLib) -Encoding utf8 -Value 'export function fixallLockPath(gitDir: string): string {'

# What the shared script was asked for, and what it answers.
$script:Calls = @()
$script:Answer = 0
$script:Said = ''
$Runner = {
    param($SessionArgs)
    $script:Calls += , ($SessionArgs -join ' ')
    return [pscustomobject]@{ ExitCode = $script:Answer; Output = $script:Said }
}
function Reset-Stub([int]$ExitCode, [string]$Output = '') {
    $script:Calls = @()
    $script:Answer = $ExitCode
    $script:Said = $Output
}

Write-Host ''
Write-Host 'one unattended run per machine (task 8f8c8c58)' -ForegroundColor Cyan

try {
    Invoke-Case 'a free machine: the lock is taken, for the pid given' {
        Reset-Stub 0 'Acquired machine lock (pid 4242)'
        $lock = Enter-FixallMachineLock -WebRepo $NewWeb -OwnerPid 4242 -Runner $Runner
        Assert-Equal 'one call' 1 $script:Calls.Count
        Assert-Equal 'with --machine and the pid' 'acquire --machine --pid 4242 --harness claude-code' $script:Calls[0]
        Assert-True 'the lock is held' $lock.Held
        Assert-True 'and the tick goes on' (-not $lock.Skip)
    }

    Invoke-Case 'a held machine: the tick skips and holds nothing' {
        Reset-Stub 2 "REFUSED: claude-code (pid 7) has had`r`n an unattended run"
        $lock = Enter-FixallMachineLock -WebRepo $NewWeb -OwnerPid 4242 -Runner $Runner
        Assert-True 'the tick skips' $lock.Skip
        Assert-True 'and holds nothing to release' (-not $lock.Held)
        # It is pasted into the one RESULT line.
        Assert-Equal 'the reason is one line' 'REFUSED: claude-code (pid 7) has had an unattended run' $lock.Note
    }

    Invoke-Case 'a lock that cannot be consulted runs the tick and says so' {
        Reset-Stub 1 'boom'
        $lock = Enter-FixallMachineLock -WebRepo $NewWeb -OwnerPid 4242 -Runner $Runner
        Assert-True 'no skip' (-not $lock.Skip)
        Assert-True 'nothing held' (-not $lock.Held)
        Assert-Match 'it warns' 'WARNING.*boom' $lock.Note
    }

    Invoke-Case 'a lock call that throws runs the tick too' {
        $lock = Enter-FixallMachineLock -WebRepo $NewWeb -OwnerPid 4242 -Runner { throw 'no tsx' }
        Assert-True 'no skip' (-not $lock.Skip)
        Assert-True 'nothing held' (-not $lock.Held)
        Assert-Match 'it warns' 'WARNING.*no tsx' $lock.Note
    }

    Invoke-Case 'an astrid-web before ADEV-450 is never handed --machine' {
        Reset-Stub 0
        $lock = Enter-FixallMachineLock -WebRepo $OldWeb -OwnerPid 4242 -Runner $Runner
        Assert-Equal 'the shared script is not called' 0 $script:Calls.Count
        Assert-True 'nothing held' (-not $lock.Held)
        Assert-True 'no skip' (-not $lock.Skip)
        Assert-Match 'and it says why' 'ADEV-450' $lock.Note
        Exit-FixallMachineLock -Lock $lock -OwnerPid 4242 -Runner $Runner
        Assert-Equal 'nor is it on the way out' 0 $script:Calls.Count
    }

    Invoke-Case 'release gives back only what was taken' {
        Reset-Stub 0
        Exit-FixallMachineLock -Lock ([pscustomobject]@{ Held = $true }) -OwnerPid 4242 -Runner $Runner
        Assert-Equal 'a held lock is released' 'release --machine --pid 4242' $script:Calls[0]
        Reset-Stub 0
        Exit-FixallMachineLock -Lock ([pscustomobject]@{ Held = $false }) -OwnerPid 4242 -Runner $Runner
        Exit-FixallMachineLock -Lock $null -OwnerPid 4242 -Runner $Runner
        Assert-Equal 'a lock not held is not' 0 $script:Calls.Count
    }

    # ── The wiring, over the parsed loop ─────────────────────────────────────────────────────
    $tokens = $null
    $errors = $null
    $Ast = [System.Management.Automation.Language.Parser]::ParseFile($LoopPath, [ref]$tokens, [ref]$errors)
    $Commands = @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true))
    function Find-Named([string]$Name) {
        return $Commands | Where-Object { $_.GetCommandName() -eq $Name } | Select-Object -First 1
    }
    $Enter = Find-Named 'Enter-FixallMachineLock'
    $Exit = Find-Named 'Exit-FixallMachineLock'
    $Sweep = Find-Named 'Invoke-StartOfTickSweep'
    $Queue = Find-Named 'Get-WakeVerdict'

    Invoke-Case 'the loop takes it before it sweeps or reads the queue' {
        Assert-True 'the loop takes the machine lock' ($null -ne $Enter)
        Assert-True 'the sweep and the queue are still there' ($Sweep -and $Queue)
        if (-not $Enter) { return }
        Assert-True 'before the sweep' ($Enter.Extent.StartOffset -lt $Sweep.Extent.StartOffset)
        Assert-True 'before the queue' ($Enter.Extent.StartOffset -lt $Queue.Extent.StartOffset)
        Assert-Match 'for this process' '-OwnerPid\s+\$PID' $Enter.Extent.Text
    }

    Invoke-Case 'a held machine skips the tick, and every end of the tick releases it' {
        $main = $Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.TryStatementAst] }, $true) |
            Where-Object { $Enter -and $_.Finally -and $_.Body.Extent.StartOffset -lt $Enter.Extent.StartOffset -and
                $_.Body.Extent.EndOffset -gt $Enter.Extent.EndOffset } | Select-Object -First 1
        Assert-True 'taken inside the main try' ($null -ne $main)
        if (-not $main) { return }
        Assert-True 'released in its finally' ($Exit -and
            $Exit.Extent.StartOffset -gt $main.Finally.Extent.StartOffset -and
            $Exit.Extent.EndOffset -lt $main.Finally.Extent.EndOffset)
        $skip = @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.IfStatementAst] }, $true) |
                Where-Object { $_.Extent.Text -match '^if \(\$machineLock\.Skip\)' })
        Assert-Equal 'one branch on the skip' 1 $skip.Count
        if ($skip.Count) { Assert-Match 'and it is a SKIP' 'RESULT: SKIPPED' $skip[0].Extent.Text }
    }

    Invoke-Case 'the in-session helper passes it through, only where it is understood' {
        $helper = Get-Content -Raw -Path $HelperPath
        Assert-Match 'a -Machine switch, off unless asked for' '\[switch\]\$Machine' $helper
        Assert-Match 'passed as --machine' "'--machine'" $helper
        Assert-Match 'guarded by the capability test' 'Test-WebMachineLock' $helper
    }

    Invoke-Case 'the gate runs this file' {
        $predeploy = Get-Content -Raw -Path (Join-Path $RepoRoot 'scripts\predeploy.ps1')
        Assert-Match 'predeploy names it' 'fixall-machine\.Tests\.ps1' $predeploy
    }
}
finally { Remove-Item -Recurse -Force $Scratch -ErrorAction SilentlyContinue }

Write-Host ''
if ($script:Checks -lt 30) {
    Write-Host "FAIL: only $($script:Checks) assertion(s) ran - this file is meant to make more" -ForegroundColor Red
    $script:Failures++
}
if ($script:Failures -gt 0) {
    Write-Host "RESULT: FAILED - $($script:Failures) failure(s) in $($script:Ran) case(s)" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: OK - $($script:Ran) case(s), $($script:Checks) assertion(s)" -ForegroundColor Green
exit 0
