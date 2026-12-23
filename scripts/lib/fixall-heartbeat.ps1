<#
.SYNOPSIS
    Keep this run's claim leases alive for as long as the loop lives. Task cbab533d.

.DESCRIPTION
    astrid-web ADEV-449 (PR #1123): every claim `claim-fixall-task.ts` takes carries a 15-minute
    lease, and `scripts/heartbeat-held-claims.ts --loop` renews the leases this run took until the
    pid it watches exits. A dead run stops renewing, so its task returns to Ready by lease expiry
    rather than by the 180-minute stale-Doing sweep.

    The renewal is astrid-web's and is tested there; this file only decides whether to start it,
    with what, and how to stop it. Tests: scripts/tests/fixall-heartbeat.Tests.ps1.
#>

# Whether the sibling checkout is at or past ADEV-449. Its claims carry leases only from that
# revision, and only that revision's heartbeat script has a loop mode. A file test rather than a
# revision compare, because astrid-web's history has been rewritten before and a sha would lie.
function Test-WebClaimLeases([string]$WebRepo) {
    return (Test-Path (Join-Path $WebRepo 'scripts\lib\heartbeat-loop.ts'))
}

# The sidecar's argv. No --worker: claim-fixall-task.ts takes no worker id, so the claims carry
# none, and a heartbeat under a worker id skips every claim that does not carry it (ADEV-448).
function Get-HeartbeatArgs([string]$ListId, [int]$UntilPid) {
    return @('scripts/heartbeat-held-claims.ts', '--loop', '--agent', 'claude',
        '--list', $ListId, '--until-pid', [string]$UntilPid)
}

# Start the sidecar. Returns { Process; Note } and never throws: a sidecar that cannot start costs
# a long task its lease, which is a reason to say so, not a reason to work nothing this tick.
# -Starter is injectable for the tests; the default is Start-Process from astrid-web's directory,
# where its .env.local and OAuth pair are.
function Start-FixallHeartbeat {
    param(
        [string]$Tsx,
        [string]$WebRepo,
        [string]$ListId,
        [int]$UntilPid,
        [string]$OutFile,
        [string]$ErrFile,
        [scriptblock]$Starter = {
            param($File, $ArgList, $Dir, $Out, $Err)
            Start-Process -FilePath $File -ArgumentList $ArgList -WorkingDirectory $Dir `
                -WindowStyle Hidden -PassThru -RedirectStandardOutput $Out -RedirectStandardError $Err
        }
    )
    if (-not $ListId) {
        return [pscustomobject]@{ Process = $null; Note = 'no heartbeat: the preflight resolved no board id' }
    }
    if (-not (Test-WebClaimLeases -WebRepo $WebRepo)) {
        return [pscustomobject]@{
            Process = $null
            Note    = 'no heartbeat: the astrid-web checkout predates claim leases (ADEV-449), so there is nothing to renew'
        }
    }
    try {
        $proc = & $Starter $Tsx (Get-HeartbeatArgs -ListId $ListId -UntilPid $UntilPid) $WebRepo $OutFile $ErrFile
        return [pscustomobject]@{ Process = $proc; Note = "heartbeat renewing this run's claim leases until pid $UntilPid exits" }
    }
    catch {
        return [pscustomobject]@{ Process = $null; Note = "no heartbeat: could not start it - $($_.Exception.Message)" }
    }
}

# One sidecar per board this tick may work (task 4b03915e). The script reads only the board in
# `--list`, so under a single Windows-board sidecar a spilled Web or Android claim was never renewed
# and went back after 15 minutes, mid-run. $Running (board id -> what was started) is the caller's
# and is added to, so a chained run starts only what is not covered yet. Returns the notes to log.
function Start-FixallHeartbeats {
    param(
        [Parameter(Mandatory)][hashtable]$Running,
        [string]$Tsx,
        [string]$WebRepo,
        [string[]]$ListIds,
        [int]$UntilPid,
        [string]$LogBase,
        [scriptblock]$Starter
    )
    $boards = @($ListIds | Where-Object { $_ } | Select-Object -Unique)
    # Nothing to watch is said once, by the single-board call below.
    if ($boards.Count -eq 0 -and $Running.Count -eq 0) { $boards = @('') }
    $extra = @{}
    if ($Starter) { $extra.Starter = $Starter }
    foreach ($board in $boards) {
        if ($Running.ContainsKey($board)) { continue }
        # A file each: Start-Process truncates its redirect targets.
        $file = "$LogBase-$($Running.Count + 1)"
        $one = Start-FixallHeartbeat -Tsx $Tsx -WebRepo $WebRepo -ListId $board -UntilPid $UntilPid `
            -OutFile "$file.out" -ErrFile "$file.err" @extra
        $Running[$board] = [pscustomobject]@{ Process = $one.Process; OutFile = "$file.out"; ErrFile = "$file.err" }
        if ($board) { "$($one.Note) (board $board)" } else { $one.Note }
    }
}

# Stop the sidecar AND its children: tsx.cmd is a cmd.exe whose child is the node doing the work,
# and PowerShell 5.1's Process.Kill() takes only the cmd. It would stop by itself once the loop's
# pid is gone, but up to one interval later, renewing a lease for a run that has ended.
function Stop-FixallHeartbeat($Process) {
    if (-not $Process) { return }
    try {
        if ($Process.HasExited) { return }
        & taskkill.exe /PID $Process.Id /T /F *> $null
    }
    catch { }
}
