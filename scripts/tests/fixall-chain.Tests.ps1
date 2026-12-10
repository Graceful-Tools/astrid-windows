#Requires -Version 5.1
<#
.SYNOPSIS
    A tick chains its runs while the queue still holds Ready work. Task 2d92bb93.

.DESCRIPTION
    The loop took one task per tick, at :10 and :40, so a task finished at :12 left the machine idle
    until :40. Now, after a run ends OK, the loop re-reads the queue and starts the next run inside
    the same tick, capped by FIXALL_MAX_CHAIN (default 8, the cloud's number).

    TWO HALVES, the split every fixall-*.Tests.ps1 makes. The decision is driven here with stubbed
    runs and queues (scripts/lib/fixall-chain.ps1). The WIRING in fixall-loop.ps1 cannot run inside
    the gate - it takes a machine-wide lock and starts a Claude session - so it is asserted over the
    parsed AST.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-chain.Tests.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$LoopPath = Join-Path $RepoRoot 'scripts\fixall-loop.ps1'
$LibPath = Join-Path $RepoRoot 'scripts\lib\fixall-chain.ps1'
$WakeLibPath = Join-Path $RepoRoot 'scripts\lib\fixall-wake.ps1'
$PredeployPath = Join-Path $RepoRoot 'scripts\predeploy.ps1'

foreach ($required in @($LoopPath, $LibPath, $WakeLibPath, $PredeployPath)) {
    if (-not (Test-Path $required)) {
        Write-Host "FAIL: missing $required" -ForegroundColor Red
        exit 1
    }
}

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
    # Clipped: half these assertions match against the whole 900-line loop.
    $shown = if ($Actual.Length -gt 200) { $Actual.Substring(0, 200) + '...' } else { $Actual }
    Write-Host "      actual:            [$shown]" -ForegroundColor Red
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

. $LibPath
. $WakeLibPath

# A stub tick: Results is what each run returns, in order; Queues is what each re-read answers.
# Everything the chain does is recorded, so a case can assert what ran AND what was never asked.
function New-StubTick {
    param([string[]]$Results, [object[]]$Queues = @(), $GuardVerdict = $null, $FitsVerdict = $null)
    $state = [pscustomobject]@{
        Results = $Results; Queues = $Queues; Runs = 0; QueueReads = 0; GuardCalls = 0
        RunQueues = New-Object System.Collections.ArrayList
        Log = New-Object System.Collections.ArrayList
        Guard = $(if ($GuardVerdict) { $GuardVerdict } else { [pscustomobject]@{ Ok = $true; Reason = '' } })
        Fits = $(if ($FitsVerdict) { $FitsVerdict } else { [pscustomobject]@{ Ok = $true; Reason = '' } })
    }
    $state | Add-Member -NotePropertyName RunBlock -NotePropertyValue ({
            param($Number, $Queue)
            $state.Runs++
            [void]$state.RunQueues.Add($Queue)
            'stray pipeline output the chain must ignore'
            $state.Results[[Math]::Min($Number - 1, $state.Results.Count - 1)]
        }.GetNewClosure())
    $state | Add-Member -NotePropertyName GuardBlock -NotePropertyValue ({ $state.GuardCalls++; $state.Guard }.GetNewClosure())
    $state | Add-Member -NotePropertyName QueueBlock -NotePropertyValue ({
            $state.QueueReads++
            $state.Queues[[Math]::Min($state.QueueReads - 1, $state.Queues.Count - 1)]
        }.GetNewClosure())
    $state | Add-Member -NotePropertyName FitsBlock -NotePropertyValue ({ param($Queue) $state.Fits }.GetNewClosure())
    $state | Add-Member -NotePropertyName LogBlock -NotePropertyValue ({ param($Line) [void]$state.Log.Add($Line) }.GetNewClosure())
    return $state
}

function Invoke-StubChain($Tick, [int]$MaxChain = 8) {
    return Invoke-FixallChain -MaxChain $MaxChain -FirstQueue 'first' -Run $Tick.RunBlock -Guard $Tick.GuardBlock `
        -NextQueue $Tick.QueueBlock -Fits $Tick.FitsBlock -Log $Tick.LogBlock
}

function Queue([int]$Count, [bool]$Known = $true) {
    return [pscustomobject]@{ Known = $Known; QueueCount = $Count; Reason = "q$Count" }
}

$OK = 'RESULT: OK - run finished (see the tasks for what changed)'

# ── Half one: the decision ────────────────────────────────────────────────────────────────────

Write-Host ''
Write-Host 'a tick chains its runs while Ready work is queued (task 2d92bb93)' -ForegroundColor Cyan

Invoke-Case 'an OK run followed by a non-empty queue starts a second run' {
    $t = New-StubTick -Results @($OK, $OK) -Queues @((Queue 2), (Queue 0))
    $r = Invoke-StubChain $t
    Assert-Equal 'two runs happened' 2 $t.Runs
    Assert-Equal 'the result is the second run, tagged' "$OK | CHAIN: 2/8" $r.Result
    Assert-Equal 'it stopped on the empty queue' 'no Ready task is left' $r.StopReason
    # The first run's RESULT is printed as it finishes, beside its CHAIN tag; the last is returned
    # for the loop's Finish, so the tick still ENDS on exactly one RESULT: line.
    Assert-Equal 'the first run logged its RESULT with CHAIN: 1/8' "$OK | CHAIN: 1/8" $t.Log[0]
    Assert-Equal 'the second RESULT is not logged - Finish prints it' 0 @($t.Log | Where-Object { $_ -match 'CHAIN: 2/8$' }).Count
    # Each run plans from the read that started it: the first from guard 3, the next from the re-read.
    Assert-Equal 'run 1 got the first queue' 'first' $t.RunQueues[0]
    Assert-Equal 'run 2 got the re-read' 'q2' $t.RunQueues[1].Reason
}

Invoke-Case 'a FAILED run ends the chain and the queue is never re-read' {
    $t = New-StubTick -Results @('RESULT: FAILED - killed after the 75m watchdog timeout') -Queues @((Queue 5))
    $r = Invoke-StubChain $t
    Assert-Equal 'one run' 1 $t.Runs
    Assert-Equal 'no re-read' 0 $t.QueueReads
    Assert-Equal 'no guard asked either' 0 $t.GuardCalls
    Assert-Match 'the FAILED line is what the tick ends on' '^RESULT: FAILED - killed.* \| CHAIN: 1/8$' $r.Result
    Assert-Match 'and the stop is said' 'CHAIN: stopped after 1/8' ($t.Log -join "`n")
}

Invoke-Case 'a SKIPPED run ends the chain' {
    $t = New-StubTick -Results @('RESULT: SKIPPED - something') -Queues @((Queue 5))
    $r = Invoke-StubChain $t
    Assert-Equal 'one run' 1 $t.Runs
    Assert-Equal 'no re-read' 0 $t.QueueReads
    Assert-Match 'the SKIPPED line ends it' '^RESULT: SKIPPED' $r.Result
}

Invoke-Case 'the cap stops a chain whose queue never empties' {
    $t = New-StubTick -Results @($OK) -Queues @((Queue 9))
    $r = Invoke-StubChain $t -MaxChain 3
    Assert-Equal 'exactly three runs' 3 $t.Runs
    # Not read after the last run: the cap is asked before the queue, so a capped tick does not
    # sweep the lanes for a run it will never start.
    Assert-Equal 'the queue was re-read twice' 2 $t.QueueReads
    Assert-Equal 'the last line is tagged 3/3' "$OK | CHAIN: 3/3" $r.Result
    Assert-Match 'it says the cap stopped it' 'cap \(3\)' $r.StopReason
}

Invoke-Case 'a PARTIAL run chains like an OK one' {
    $t = New-StubTick -Results @('RESULT: PARTIAL - one of two', $OK) -Queues @((Queue 1), (Queue 0))
    $null = Invoke-StubChain $t
    Assert-Equal 'two runs' 2 $t.Runs
}

Invoke-Case 'a guard between runs stops the chain before the queue is re-read' {
    $t = New-StubTick -Results @($OK) -Queues @((Queue 4)) `
        -GuardVerdict ([pscustomobject]@{ Ok = $false; Reason = 'only 3.00 GB free' })
    $r = Invoke-StubChain $t
    Assert-Equal 'one run' 1 $t.Runs
    Assert-Equal 'the queue was not re-read' 0 $t.QueueReads
    Assert-Equal 'the guard reason is the stop reason' 'only 3.00 GB free' $r.StopReason
    Assert-Equal 'and the tick still ends on the run it did' "$OK | CHAIN: 1/8" $r.Result
}

Invoke-Case 'a queue nobody could read stops the chain' {
    # The opposite of guard 3, deliberately: an unreadable queue RUNS the first run so the agent can
    # report, but a chained run is opportunistic, and the first run has already reported.
    $t = New-StubTick -Results @($OK) -Queues @((Queue 4 $false))
    $r = Invoke-StubChain $t
    Assert-Equal 'one run' 1 $t.Runs
    Assert-Match 'it says why' 'could not be read' $r.StopReason
}

Invoke-Case 'a run that would not fit before the scheduler deadline is not started' {
    $t = New-StubTick -Results @($OK) -Queues @((Queue 4)) `
        -FitsVerdict ([pscustomobject]@{ Ok = $false; Reason = 'would not fit' })
    $r = Invoke-StubChain $t
    Assert-Equal 'one run' 1 $t.Runs
    Assert-Equal 'the fits reason is the stop reason' 'would not fit' $r.StopReason
}

Invoke-Case 'a cap of one is a single run, as before chaining' {
    $t = New-StubTick -Results @($OK) -Queues @((Queue 4))
    $r = Invoke-StubChain $t -MaxChain 1
    Assert-Equal 'one run' 1 $t.Runs
    Assert-Equal 'no re-read' 0 $t.QueueReads
    Assert-Equal 'and no chain chatter in the log' 0 $t.Log.Count
}

Invoke-Case 'FIXALL_MAX_CHAIN is read with a default of 8' {
    Assert-Equal 'unset is 8' 8 (Get-FixallMaxChain '')
    Assert-Equal 'a number is itself' 3 (Get-FixallMaxChain '3')
    Assert-Equal 'zero turns chaining off rather than running nothing' 1 (Get-FixallMaxChain '0')
    Assert-Equal 'nonsense is the default' 8 (Get-FixallMaxChain 'lots')
}

Invoke-Case 'the deadline arithmetic' {
    # 490 = the 480-minute long-run ceiling + 10 of recovery: the installer's default deadline.
    Assert-True 'a fresh tick fits a 75m run' (Test-FixallChainRunFits -ElapsedMinutes 0 -NextRunMinutes 75 -DeadlineMinutes 490 -RecoveryMinutes 10).Ok
    Assert-True 'ON the deadline fits' (Test-FixallChainRunFits -ElapsedMinutes 405 -NextRunMinutes 75 -DeadlineMinutes 490 -RecoveryMinutes 10).Ok
    $late = Test-FixallChainRunFits -ElapsedMinutes 405.2 -NextRunMinutes 75 -DeadlineMinutes 490 -RecoveryMinutes 10
    Assert-Equal 'a part-minute over does not' 'False' $late.Ok
    Assert-Match 'and names the deadline' '490m deadline' $late.Reason
    # A LONG-RUN task only ever fits as a tick's first run.
    Assert-Equal 'an 8-hour run never chains' 'False' (Test-FixallChainRunFits -ElapsedMinutes 12 -NextRunMinutes 480 -DeadlineMinutes 490 -RecoveryMinutes 10).Ok
}

Invoke-Case 'the queue read counts the Ready tasks the preflight saw' {
    $scratch = Join-Path ([System.IO.Path]::GetTempPath()) ("astrid-chain-2d92bb93-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $scratch -Force | Out-Null
    try {
        $artifact = Join-Path $scratch 'preflight.json'
        $two = {
            param($ArtifactPath)
            Set-Content -Path $ArtifactPath -Encoding utf8 -Value '{"version":1,"listId":"l1","work":true,"reason":"queue","wakeKeys":[],"snapshot":{"queue":[{"id":"a"},{"id":"b"}]}}'
            [pscustomobject]@{ ExitCode = 0; Output = @() }
        }
        Assert-Equal 'two queued' 2 (Get-WakeVerdict -ArtifactPath $artifact -Preflight $two).QueueCount
        # Attention alone is work for guard 3 but not a Ready task for a chain - the cloud's rule.
        $inboxOnly = {
            param($ArtifactPath)
            Set-Content -Path $ArtifactPath -Encoding utf8 -Value '{"version":1,"listId":"l1","work":true,"reason":"inbox","wakeKeys":["comment:t:c"],"snapshot":{"queue":[]}}'
            [pscustomobject]@{ ExitCode = 0; Output = @() }
        }
        Assert-Equal 'an inbox-only wake queues nothing' 0 (Get-WakeVerdict -ArtifactPath $artifact -Preflight $inboxOnly).QueueCount
        $none = { param($ArtifactPath) [pscustomobject]@{ ExitCode = 2; Output = @('boom') } }
        Assert-Equal 'no artifact counts zero' 0 (Get-WakeVerdict -ArtifactPath $artifact -Preflight $none).QueueCount
    }
    finally { Remove-Item $scratch -Recurse -Force -ErrorAction SilentlyContinue }
}

# ── Half two: the wiring, over the parsed loop ────────────────────────────────────────────────

$tokens = $null
$errors = $null
$Ast = [System.Management.Automation.Language.Parser]::ParseFile($LoopPath, [ref]$tokens, [ref]$errors)
if ($errors -and $errors.Count -gt 0) {
    Write-Host "FAIL: scripts/fixall-loop.ps1 does not parse ($($errors.Count) error(s)):" -ForegroundColor Red
    $errors | Select-Object -First 5 | ForEach-Object { Write-Host "    $($_.Message)" -ForegroundColor Red }
    exit 1
}
$Commands = @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true))
function Find-LoopCommand([string[]]$AllOf) {
    foreach ($cmd in $Commands) {
        $ok = $true
        foreach ($needle in $AllOf) { if ($cmd.Extent.Text -notmatch $needle) { $ok = $false; break } }
        if ($ok) { return $cmd }
    }
    return $null
}
# The block handed to a parameter - inline, or a `$name = { ... }` assigned earlier in the loop,
# which is how the 200-line run body is passed without re-indenting it.
function Get-NamedArgument($Command, [string]$Name) {
    $elements = @($Command.CommandElements)
    for ($i = 0; $i -lt $elements.Count - 1; $i++) {
        if ($elements[$i] -is [System.Management.Automation.Language.CommandParameterAst] -and
            $elements[$i].ParameterName -eq $Name) {
            $arg = $elements[$i + 1]
            if ($arg -is [System.Management.Automation.Language.VariableExpressionAst]) {
                $assign = $Ast.FindAll({ param($n)
                        $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                        $n.Left.Extent.Text -eq $arg.Extent.Text }, $true) | Select-Object -First 1
                if ($assign) { return $assign.Right }
                return $null
            }
            return $arg
        }
    }
    return $null
}

$Chain = Find-LoopCommand @('^Invoke-FixallChain\b')
$LoopText = Get-Content $LoopPath -Raw

Invoke-Case 'the loop dot-sources the library and reads FIXALL_MAX_CHAIN' {
    Assert-True 'it dot-sources scripts/lib/fixall-chain.ps1' ($null -ne (Find-LoopCommand @('fixall-chain\.ps1')))
    Assert-Match 'it reads FIXALL_MAX_CHAIN through Get-FixallMaxChain' 'Get-FixallMaxChain\s+\$env:FIXALL_MAX_CHAIN' $LoopText
    Assert-True 'and calls Invoke-FixallChain' ($null -ne $Chain)
}

Invoke-Case 'every run - not just the first - is launched and watched inside the chain' {
    if (-not $Chain) { Assert-True 'the chain call was found' $false; return }
    $run = Get-NamedArgument $Chain 'Run'
    Assert-True 'the chain is given a -Run block' ($null -ne $run)
    if (-not $run) { return }
    # The watchdog applies PER RUN: the launch and the WaitForExit sit inside the block the chain
    # calls once per run, so a chained run gets the same bound as the first.
    Assert-Match 'claude is started inside -Run' 'Start-Process\s+-FilePath\s+\$ClaudeCmd' $run.Extent.Text
    Assert-Match 'and watched by the watchdog inside -Run' 'WaitForExit\(\$MaxMinutes' $run.Extent.Text
    Assert-Match 'each run is sized by its own plan' 'Get-RunPlan' $run.Extent.Text
    Assert-Match 'each run releases its own Doing claims' 'Invoke-DoingRelease\s+-ClaimsFile' $run.Extent.Text
    # A Finish inside -Run would exit the whole script from the middle of a chain.
    Assert-Equal 'no run ends the tick by itself' 0 ([regex]::Matches($run.Extent.Text, '(?m)^\s*Finish\b')).Count
    Assert-True 'only one claude launch exists in the loop' (@($Commands | Where-Object { $_.Extent.Text -match '^Start-Process\s+-FilePath\s+\$ClaudeCmd' }).Count -eq 1)
}

Invoke-Case 'the guards between runs are the tick''s own' {
    if (-not $Chain) { Assert-True 'the chain call was found' $false; return }
    $guard = Get-NamedArgument $Chain 'Guard'
    Assert-True 'the chain is given a -Guard block' ($null -ne $guard)
    if (-not $guard) { return }
    # The healing form since task 63bf5a0d: under the floor it prunes before it refuses.
    Assert-Match 'disk' 'Get-(Healed)?DiskSpaceVerdict' $guard.Extent.Text
    Assert-Match 'an interactive session or a pause' "fixall-pause\.ts', 'yield'" $guard.Extent.Text
    Assert-Match 'a dirty checkout' 'Get-CheckoutGuardVerdict' $guard.Extent.Text
}

Invoke-Case 'the queue is re-read with the same preflight, spill flags and all' {
    if (-not $Chain) { Assert-True 'the chain call was found' $false; return }
    $next = Get-NamedArgument $Chain 'NextQueue'
    Assert-True 'the chain is given a -NextQueue block' ($null -ne $next)
    if (-not $next) { return }
    # ONE preflight in the loop, captured at guard 3 and reused - a second copy of its arguments is
    # where the spill flags would silently drift apart.
    Assert-Match 'it re-asks through Get-WakeVerdict with the captured preflight' 'Get-WakeVerdict\b.*-Preflight\s+\$queuePreflight' $next.Extent.Text
    Assert-Match 'guard 3 captures the preflight it ran' '-Preflight\s+\(\$queuePreflight\s*=\s*\{' $LoopText
    Assert-Equal 'only one command names agent-queue-status.ts with --board' 1 (@($Commands | Where-Object { $_.Extent.Text -match "(?s)agent-queue-status\.ts'.*'--board'" -and $_.Extent.Text -notmatch '^Get-WakeVerdict' }).Count)
    Assert-Match 'and the next run''s wake keys are journalled' 'Save-WakeJournal' $next.Extent.Text
}

Invoke-Case 'the chain fits each run inside the scheduler deadline' {
    if (-not $Chain) { Assert-True 'the chain call was found' $false; return }
    $fits = Get-NamedArgument $Chain 'Fits'
    Assert-True 'the chain is given a -Fits block' ($null -ne $fits)
    if (-not $fits) { return }
    Assert-Match 'it asks Test-FixallChainRunFits' 'Test-FixallChainRunFits' $fits.Extent.Text
}

Invoke-Case 'the chain runs inside the try whose finally releases the locks' {
    $tries = @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.TryStatementAst] }, $true))
    $main = $null
    if ($Chain) {
        $main = $tries | Where-Object {
            $_.Finally -and $_.Body.Extent.StartOffset -lt $Chain.Extent.StartOffset -and
            $_.Body.Extent.EndOffset -gt $Chain.Extent.EndOffset -and $_.Finally.Extent.Text -match 'releaseLock'
        } | Select-Object -First 1
    }
    # Holding the working-tree lock BETWEEN runs is what makes a :40 tick that fires mid-chain stand
    # down, as it does behind one long run.
    Assert-True 'the chain is inside the main try' ($null -ne $main)
    if ($main) { Assert-Match 'whose finally exits the machine lock too' 'Exit-FixallMachineLock' $main.Finally.Extent.Text }
    Assert-Match 'and the tick Finishes on the chain''s last RESULT' 'Finish\s+\$chain\.Result' $LoopText
}

Invoke-Case 'predeploy runs this test' {
    Assert-Match 'predeploy.ps1 lists fixall-chain.Tests.ps1' 'fixall-chain\.Tests\.ps1' (Get-Content $PredeployPath -Raw)
}

Write-Host ''
if ($script:Checks -lt 60) {
    Write-Host "FAIL: only $($script:Checks) assertion(s) ran - this file is meant to make more" -ForegroundColor Red
    $script:Failures++
}
if ($script:Failures -gt 0) {
    Write-Host "RESULT: FAILED - $($script:Failures) failure(s) in $($script:Ran) case(s)" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: OK - $($script:Ran) case(s), $($script:Checks) assertion(s)" -ForegroundColor Green
exit 0
