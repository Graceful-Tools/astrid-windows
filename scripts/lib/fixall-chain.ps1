#Requires -Version 5.1
<#
.SYNOPSIS
    Chain runs inside one tick while the queue still holds Ready work. Task 2d92bb93.

.DESCRIPTION
    WHY. The loop takes one task per tick, and ticks fire at :10 and :40. A task that finishes at
    :12 leaves the machine idle until :40, and a 40-minute task skips a slot. Over the 40 Windows
    completions of the week before this task that came to roughly 10-20 idle hours, and spill
    (fe3e13a9) adds Web work to the same machine. The cloud already chains its runs: astrid-web's
    `agent-run.yml`, `ASTRID_AGENT_MAX_CHAIN`, default 8 (docs/AGENT_FLEET.md -> Parallel workers).

    WHAT A CHAIN IS. After a run ends `RESULT: OK` (or `RESULT: PARTIAL`, which astrid-web's loop
    prints and this one may one day), the loop re-reads the queue with the same flags and, if it
    offers another READY task, starts the next run at once - inside the same tick, under the same
    working-tree and machine locks, so a tick that fires mid-chain stands down exactly as it does
    behind a single long run. Each run keeps its own watchdog, cap and plan.

    WHAT ENDS IT, in the order it is asked:

      1. the run's own result - FAILED or SKIPPED ends the chain. A run that died has left a branch
         and a Doing claim the next tick's sweep must see first, and a skip means a guard spoke;
      2. the cap, FIXALL_MAX_CHAIN, default 8 - the cloud's number;
      3. the guards between runs - disk, an interactive session or a pause, a dirty checkout. The
         same questions the tick asks before its first run, asked again, because an hour has passed;
      4. the queue - unreadable or holding no Ready task. ONLY Ready work chains, as in the cloud
         (slots after the first work `snapshot.queue` and nothing else): an unanswered comment
         woke the first run, and that run read it;
      5. the deadline - the next run's watchdog has to fit before Task Scheduler's execution time
         limit, or the scheduler kills it mid-task and none of the loop's recovery runs. That limit
         is sized for ONE long run (scripts/lib/fixall-schedule.ps1), not for eight ordinary ones.

    THE LOG. Every run's RESULT line carries `CHAIN: n/max`. The runs before the last are printed as
    they finish; the last one is returned, so the loop's own Finish still prints the tick's final
    line - the header's promise that a tick ENDS on exactly one RESULT: line holds. Why the chain
    stopped is said on the line before it.

    WHY A LIBRARY. Same reason as scripts/lib/fixall-wake.ps1: the loop itself cannot run inside the
    gate - it takes a machine-wide lock and starts a Claude session - so the decision lives here and
    is driven with stubs, while the wiring in fixall-loop.ps1 is asserted over its parsed AST. See
    scripts/tests/fixall-chain.Tests.ps1.
#>

$script:FixallDefaultMaxChain = 8

<#
.SYNOPSIS
    The chain cap from FIXALL_MAX_CHAIN's text.

.DESCRIPTION
    Empty or not a number -> the default, 8. A number under 1 -> 1, which turns chaining off: zero
    is what somebody types to mean "never chain", and a cap of zero runs would be a loop that never
    starts the run its guards just approved.
#>
function Get-FixallMaxChain {
    [CmdletBinding()]
    param([string]$Setting)

    $parsed = 0
    if (-not $Setting -or -not [int]::TryParse($Setting.Trim(), [ref]$parsed)) { return $script:FixallDefaultMaxChain }
    if ($parsed -lt 1) { return 1 }
    return $parsed
}

<#
.SYNOPSIS
    Whether a run's RESULT line lets the chain go on.
#>
function Test-FixallChainableResult {
    [CmdletBinding()]
    param([string]$Result)

    return ([string]$Result).StartsWith('RESULT: OK') -or ([string]$Result).StartsWith('RESULT: PARTIAL')
}

<#
.SYNOPSIS
    Does a run of NextRunMinutes still fit before the scheduler's deadline?

.DESCRIPTION
    The deadline already holds one recovery allowance on top of the longest watchdog
    (Get-FixallScheduleDeadlineMinutes), and every run needs one - the save, the Doing release, the
    wake acknowledgement and the died-run comment all happen after its watchdog. So a run fits when
    what has been spent, plus its watchdog, plus its recovery, is inside the deadline. ON the
    deadline fits; one minute over does not.
#>
function Test-FixallChainRunFits {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][double]$ElapsedMinutes,
        [Parameter(Mandatory = $true)][int]$NextRunMinutes,
        [Parameter(Mandatory = $true)][int]$DeadlineMinutes,
        [Parameter(Mandatory = $true)][int]$RecoveryMinutes
    )

    $needed = [Math]::Ceiling($ElapsedMinutes) + $NextRunMinutes + $RecoveryMinutes
    if ($needed -le $DeadlineMinutes) { return [pscustomobject]@{ Ok = $true; Reason = '' } }
    return [pscustomobject]@{
        Ok     = $false
        Reason = "the next run's ${NextRunMinutes}m watchdog would not fit: $([Math]::Ceiling($ElapsedMinutes))m spent + ${NextRunMinutes}m + ${RecoveryMinutes}m recovery is past the scheduler's ${DeadlineMinutes}m deadline"
    }
}

<#
.SYNOPSIS
    Run, and keep running while the queue has Ready work and nothing says stop.

.PARAMETER FirstQueue
    The queue read that approved the first run - the tick's guard 3 verdict, or $null with
    -IgnoreQueue. Handed to Run so each run plans from the read that started it.

.PARAMETER Run
    param($Number, $Queue) -> a RESULT: line. Whatever else it writes to the pipeline is ignored;
    the LAST object is the result, which is how Get-WakeVerdict reads its preflight.

.PARAMETER Guard
    param() -> @{ Ok; Reason }. Asked between runs, before the queue is re-read.

.PARAMETER NextQueue
    param() -> @{ Known; QueueCount; Reason; ... }, the same object Get-WakeVerdict returns.

.PARAMETER Fits
    param($Queue) -> @{ Ok; Reason }. Asked last, once the queue has said which run comes next,
    because only then is that run's watchdog known.

.PARAMETER Log
    param($Line). Where the earlier runs' RESULT lines and the stop reason go.

.OUTPUTS
    @{ Result; Runs; StopReason }. Result is the LAST run's RESULT line with its CHAIN tag, for the
    caller to Finish with.
#>
function Invoke-FixallChain {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][int]$MaxChain,
        $FirstQueue = $null,
        [Parameter(Mandatory = $true)][scriptblock]$Run,
        [Parameter(Mandatory = $true)][scriptblock]$Guard,
        [Parameter(Mandatory = $true)][scriptblock]$NextQueue,
        [scriptblock]$Fits = { param($Queue) [pscustomobject]@{ Ok = $true; Reason = '' } },
        [scriptblock]$Log = { param($Line) }
    )

    # Prefixed, every one: Run is a scriptblock from the loop, and PowerShell's dynamic scoping would
    # let it read a local here by accident wherever it reads a name it has not yet assigned.
    if ($MaxChain -lt 1) { $MaxChain = 1 }
    $chainNumber = 0
    $chainQueue = $FirstQueue
    while ($true) {
        $chainNumber++
        $chainRaw = & $Run $chainNumber $chainQueue
        $chainResult = [string](@($chainRaw)[-1])
        if (-not $chainResult.StartsWith('RESULT:')) {
            $chainResult = 'RESULT: FAILED - the run reported no RESULT line'
        }
        $chainLine = "$chainResult | CHAIN: $chainNumber/$MaxChain"

        $chainStop = ''
        if (-not (Test-FixallChainableResult $chainResult)) {
            $chainStop = 'that run did not end OK'
        }
        elseif ($chainNumber -ge $MaxChain) {
            $chainStop = "the chain cap ($MaxChain) is reached"
        }
        else {
            $chainGuard = @(& $Guard)[-1]
            if (-not $chainGuard -or -not $chainGuard.Ok) {
                $chainStop = if ($chainGuard -and $chainGuard.Reason) { [string]$chainGuard.Reason } else { 'a guard between runs said stop' }
            }
            else {
                $chainQueue = @(& $NextQueue)[-1]
                if (-not $chainQueue -or -not $chainQueue.Known) {
                    $chainStop = 'the queue could not be read again'
                }
                elseif ([int]$chainQueue.QueueCount -lt 1) {
                    $chainStop = 'no Ready task is left'
                }
                else {
                    $chainFits = @(& $Fits $chainQueue)[-1]
                    if (-not $chainFits -or -not $chainFits.Ok) {
                        $chainStop = if ($chainFits -and $chainFits.Reason) { [string]$chainFits.Reason } else { 'the next run would not fit' }
                    }
                }
            }
        }

        if ($chainStop) {
            if ($MaxChain -gt 1) { & $Log "  CHAIN: stopped after $chainNumber/$MaxChain - $chainStop" }
            return [pscustomobject]@{ Result = $chainLine; Runs = $chainNumber; StopReason = $chainStop }
        }
        & $Log $chainLine
        & $Log "  CHAIN: $($chainQueue.QueueCount) Ready task(s) still queued - starting run $($chainNumber + 1)/$MaxChain"
    }
}
