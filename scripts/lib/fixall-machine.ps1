<#
.SYNOPSIS
    One unattended /fixall per machine, not per checkout. Task 8f8c8c58.

.DESCRIPTION
    The lock is astrid-web's (ADEV-450, PR #1126): `fixall-session.ts acquire|release --machine`,
    held by a pid in a directory every checkout on the host shares, exit 2 when another live run has
    it. This file only decides whether to ask for it, and remembers whether it was given. Tests:
    scripts/tests/fixall-machine.Tests.ps1.
#>

# Whether the sibling checkout knows `--machine`. NOT OPTIONAL: an older fixall-session.ts ignores a
# flag it does not know, so `release --machine` there releases the WORKING-TREE lock under a live
# tick. A content test rather than a revision compare, as in fixall-heartbeat.ps1.
function Test-WebMachineLock([string]$WebRepo) {
    $lib = Join-Path $WebRepo 'scripts\lib\fixall-session-lock.ts'
    if (-not (Test-Path $lib)) { return $false }
    return [bool](Select-String -Path $lib -Pattern 'machineLockDir' -SimpleMatch -Quiet)
}

# Take it. Returns { Held; Skip; Note } and never throws. Only "another live run has it" skips: a
# lock that could not be consulted runs the tick and says so, the call guards 1b and 1c make too.
# The working tree is already locked by then, so what is at stake here is load and not files.
#
# -Runner is handed the arguments after the script name and answers { ExitCode; Output }.
function Enter-FixallMachineLock {
    param(
        [string]$WebRepo,
        [int]$OwnerPid,
        [scriptblock]$Runner
    )
    if (-not (Test-WebMachineLock -WebRepo $WebRepo)) {
        return [pscustomobject]@{
            Held = $false
            Skip = $false
            Note = 'no machine lock: the astrid-web checkout predates it (ADEV-450)'
        }
    }
    try {
        $result = & $Runner @('acquire', '--machine', '--pid', [string]$OwnerPid, '--harness', 'claude-code')
        $code = $result.ExitCode
        $said = (($result.Output | Out-String) -replace '\s+', ' ').Trim()
    }
    catch {
        $code = 1
        $said = $_.Exception.Message
    }
    if ($code -eq 0) { return [pscustomobject]@{ Held = $true; Skip = $false; Note = $said } }
    if ($code -eq 2) {
        if (-not $said) { $said = 'another unattended run holds this machine' }
        return [pscustomobject]@{ Held = $false; Skip = $true; Note = $said }
    }
    return [pscustomobject]@{
        Held = $false
        Skip = $false
        Note = "WARNING: could not take the machine lock, running anyway: $said"
    }
}

# Give back only what was taken. Never throws: it runs in the loop's finally, ahead of the release
# of the tree lock, and a holder that has exited is reclaimed by liveness anyway.
function Exit-FixallMachineLock {
    param($Lock, [int]$OwnerPid, [scriptblock]$Runner)
    if (-not $Lock -or -not $Lock.Held) { return }
    try { & $Runner @('release', '--machine', '--pid', [string]$OwnerPid) | Out-Null } catch { }
}
