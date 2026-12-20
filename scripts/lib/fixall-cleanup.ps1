#Requires -Version 5.1
<#
.SYNOPSIS
    Leave the checkout where the next scheduled /fixall tick can use it. Task 6392dfdb.

.DESCRIPTION
    WHY THIS EXISTS. `.claude/commands/fixall.md` works each task on its own branch and merges back
    at the end. A run that dies never gets to the end — the watchdog kills it, or `--max-budget-usd`
    makes `claude` exit 1 wherever it happens to be. On 2026-09-27 that was three times in one day,
    each leaving the working tree dirty; guard 2 in fixall-loop.ps1 then rightly refused every later
    tick, and `8aa5732c` cost seventeen of them over 8½ hours.

    So the wrapper — which holds the session lock, and whose child is by now gone — is the one place
    that may move HEAD. It commits whatever is left as a WIP commit, pushes the branch so the work is
    reviewable, and returns the checkout to main.

    THREE THINGS THIS IS CAREFUL ABOUT.

      * It never commits to main. Work found on main (or on a detached HEAD, which is what a killed
        rebase leaves) goes to a fresh `wip/` branch instead, so a died run cannot put unverified
        code on the branch everything else builds from.
      * The commit says UNFINISHED, UNVERIFIED in its subject, because it has passed no gate. A
        branch whose tip reads that is a RESUME POINT, not something to ship.
      * --no-verify, because the work is unverified by definition: a pre-commit hook would refuse it
        and put the loop back where it started, with a dirty tree nobody will clean up.

    Ported from astrid-web/scripts/fixall-loop.sh, whose cleanup block this mirrors; that repo's
    tests/rules/scheduled-loop-saves-a-killed-run.test.ts is the specification. Kept in its own file
    rather than inline in the loop so that scripts/tests/fixall-loop-cleanup.Tests.ps1 can RUN it
    against a scratch repo — where HEAD and the work end up is the whole behaviour, and no regex over
    a script can tell you that.
#>

# Run one git command against a repo and hand back both halves of the answer. `git -C` rather than
# Push-Location: the caller may be anywhere, and a cleanup that depends on the current directory is
# one more way for a run that already went wrong to go wrong again.
function Invoke-CleanupGit {
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][string[]]$GitArgs
    )
    # LOCAL to this function, because `2>&1` turns a native command's stderr into ErrorRecords and a
    # caller running under 'Stop' - scripts/predeploy.ps1 does - would then take a failed git as
    # terminating. Every failure here is one this function is meant to HANDLE: the push that cannot
    # reach origin is exactly the case where the checkout still has to get back to main.
    $ErrorActionPreference = 'Continue'
    $output = & git -C $RepoRoot @GitArgs 2>&1
    return [pscustomobject]@{
        ExitCode = $LASTEXITCODE
        Output   = (($output | Out-String) -replace '\s+$', '')
    }
}

<#
.SYNOPSIS
    Commit, push and unwind whatever a died /fixall run left behind.

.PARAMETER RepoRoot
    The checkout to clean up.

.PARAMETER ClaudeExitCode
    Recorded in the commit body, so the branch says how its run ended.

.PARAMETER WipPrefix
    Branch prefix for work found on main or on a detached HEAD.

.PARAMETER ReturnToMain
    Whether to put the checkout back on main once the work is safe. True for this repo, whose next
    tick needs a clean main to start from. FALSE for ../astrid-core, which is a plain clone shared
    with the other repos' loops rather than a git worktree: pushing a branch touches neither HEAD nor
    the working tree, but `git checkout main` moves the HEAD of every run in there, and on
    2026-09-27 that is the step that nearly destroyed another run's work.

.PARAMETER Log
    Called with one line at a time. Defaults to Write-Host; the loop passes its own Say so the lines
    reach the log file too, and the tests pass a sink.

.OUTPUTS
    SavedBranch    - the branch a WIP commit was made on, if any
    PushedBranch   - the branch that reached origin, if any
    UnpushedBranch - the branch left only locally, if the push failed
    ReturnedToMain - whether the checkout is back on main
#>

<#
.SYNOPSIS
    Why the run failed, from what the child actually said. Task 73aa3492.

.DESCRIPTION
    The loop used to append "(the $N budget cap is the usual cause)" to every exit 1, diagnosed or
    not. On 2026-10-07 two ticks did that while the line above read "Failed to authenticate: OAuth
    session expired and could not be refreshed" — and a `claude -p` that cannot sign in exits in
    seconds, never reads the board and spends nothing, so the verdict sent the reader after the
    wrong thing entirely.

    The untrusted-workspace check in the loop has always done this properly, and its comment says
    why: the CLI names the condition precisely, so read its words rather than guessing. This is the
    same discipline for the rest of the exits.

    A guess is still allowed where there is nothing to read — the cap genuinely is the usual cause
    of an undiagnosed exit 1 — but it is worded as the guess it is, and only then.

.OUTPUTS
    A hashtable: Kind ('auth' | 'budget' | 'unknown') and Reason (the text for the RESULT line and
    the task note).
#>
function Resolve-RunFailure {
    [CmdletBinding()]
    param(
        # The child's captured output, one element per line.
        [string[]]$Output = @(),
        [Parameter(Mandatory = $true)][int]$Status,
        # The cap this run was given, for the hedge. 0 or absent leaves it out.
        [int]$MaxUsd = 0
    )

    $said = { param($pattern) @($Output | Where-Object { $_ -match $pattern }).Count -gt 0 }

    # The CLI's own sign-in, not the board's OAuth scripts: this is `claude` itself refusing to
    # start, and no amount of retrying from a scheduled task will fix it.
    if ((& $said 'Failed to authenticate') -or (& $said 'OAuth session expired')) {
        return @{
            Kind   = 'auth'
            Reason = "the CLI's sign-in expired and could not be refreshed, so the run could not " +
                     'start; run claude interactively at the machine and sign in again'
        }
    }

    if (& $said 'Exceeded USD budget') {
        $cap = if ($MaxUsd) { " of `$$MaxUsd" } else { '' }
        return @{
            Kind   = 'budget'
            Reason = "the run reached its budget$cap and stopped where it was"
        }
    }

    $reason = "claude exited $Status"
    # Only where nothing could be read, and only for the code the cap exits with.
    if ($Status -eq 1 -and $MaxUsd) {
        $reason += " (the `$$MaxUsd budget cap is the usual cause)"
    }
    return @{ Kind = 'unknown'; Reason = $reason }
}

<#
.SYNOPSIS
    `git status --porcelain`, minus the git repositories nested inside the checkout.

.DESCRIPTION
    EnterWorktree makes its worktrees INSIDE the checkout it runs from (`.claude/worktrees/<name>`).
    To the outer `git status` such a worktree is untracked content, and to `git add -A` it is a
    gitlink. Before task 0e0e7017 both callers took it as work: the save step committed two merged
    core worktrees as gitlinks onto a wip/ branch, and guard 2 then read astrid-core as dirty for a
    week (356 ticks of SKIPPED). A nested repository is somebody's worktree or clone with a history
    of its own - never this checkout's unsaved work - so it is named here and left out.

    `--untracked-files=all` is what makes the nested repository visible at all: the default
    collapses `.claude/worktrees/ADEV-818/` into `.claude/`, which hides it among real files. git
    still does not descend into a nested repository, so it shows as one entry with a trailing `/`.

.OUTPUTS
    @{ Porcelain = [string] (the remaining lines, '' when clean); Nested = [string[]] (relative
    paths of the nested repositories, forward slashes, no trailing slash) }
#>
function Get-WorkPorcelain {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$RepoRoot)

    $status = Invoke-CleanupGit -RepoRoot $RepoRoot -GitArgs @('status', '--porcelain', '--untracked-files=all')
    $kept = @()
    $nested = @()
    foreach ($line in @($status.Output -split "`r?`n")) {
        if (-not $line) { continue }
        $path = if ($line.Length -gt 3) { $line.Substring(3) } else { '' }
        if ($path -match ' -> (.+)$') { $path = $Matches[1] }
        $path = $path.Trim('"').TrimEnd('/')
        $isNested = $false
        if ($path) {
            $full = Join-Path $RepoRoot ($path -replace '/', '\')
            $isNested = Test-Path -LiteralPath (Join-Path $full '.git')
        }
        if ($isNested) { $nested += $path } else { $kept += $line }
    }
    return [pscustomobject]@{ Porcelain = ($kept -join "`n"); Nested = $nested }
}

function Save-UnfinishedWork {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [int]$ClaudeExitCode = 0,
        [string]$WipPrefix = 'wip/fixall-windows',
        [bool]$ReturnToMain = $true,
        [scriptblock]$Log = $null
    )

    $result = [pscustomobject]@{
        SavedBranch    = ''
        PushedBranch   = ''
        UnpushedBranch = ''
        ReturnedToMain = $false
    }

    function Say-Line([string]$Line) {
        if ($Log) { & $Log $Line } else { Write-Host $Line }
    }

    # Nested repositories (an EnterWorktree worktree under .claude/worktrees/) are not this checkout's
    # work and are never committed as gitlinks (task 0e0e7017): see Get-WorkPorcelain.
    $work = Get-WorkPorcelain -RepoRoot $RepoRoot
    $dirty = $work.Porcelain
    $addArgs = @('add', '-A', '--', '.') + @($work.Nested | ForEach-Object { ":(exclude)$_" })
    $branch = (Invoke-CleanupGit -RepoRoot $RepoRoot -GitArgs @('rev-parse', '--abbrev-ref', 'HEAD')).Output

    if ($dirty) {
        # 'HEAD' is what --abbrev-ref answers when HEAD is detached: no branch to push, and nothing
        # that would survive the checkout back to main, so it is treated exactly like main.
        if ($branch -eq 'main' -or $branch -eq 'HEAD' -or -not $branch) {
            $branch = $WipPrefix + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
            $created = Invoke-CleanupGit -RepoRoot $RepoRoot -GitArgs @('checkout', '-q', '-b', $branch)
            if ($created.ExitCode -ne 0) {
                Say-Line "  WARNING: run left uncommitted changes and $branch could not be created - leaving it for a human"
                return $result
            }
        }

        $message = @"
wip: scheduled /fixall run ended mid-task - UNFINISHED, UNVERIFIED

Saved by scripts/fixall-loop.ps1 (claude exit $ClaudeExitCode) so the checkout can return to main.
predeploy has not been run on this. Continue from here; do not ship it.
"@
        $added = Invoke-CleanupGit -RepoRoot $RepoRoot -GitArgs $addArgs
        $committed = $added
        if ($added.ExitCode -eq 0) {
            $committed = Invoke-CleanupGit -RepoRoot $RepoRoot -GitArgs @('commit', '-q', '--no-verify', '-m', $message)
        }
        if ($committed.ExitCode -eq 0) {
            $result.SavedBranch = $branch
            Say-Line "  run left uncommitted changes - saved as a WIP commit on $branch"
        }
        else {
            Say-Line "  WARNING: run left $branch with uncommitted changes and they could not be committed - leaving it for a human"
            return $result
        }
    }

    # A CLEAN branch that is not main is the other half of the same problem, and the one that cost
    # `95c7a68f` eleven ticks: the run committed its work and died before pushing or merging, so the
    # code existed only here, invisible, while the task sat in Doing.
    $stillDirty = (Get-WorkPorcelain -RepoRoot $RepoRoot).Porcelain
    if ($branch -ne 'main' -and -not $stillDirty) {
        $pushed = Invoke-CleanupGit -RepoRoot $RepoRoot -GitArgs @('push', '-q', '-u', 'origin', $branch)
        if ($pushed.ExitCode -eq 0) {
            $result.PushedBranch = $branch
            Say-Line "  run left $branch - pushed it to origin for review"
        }
        else {
            $result.UnpushedBranch = $branch
            Say-Line "  WARNING: run left $branch and it could not be pushed - the work is still in $RepoRoot"
        }
        if (-not $ReturnToMain) {
            # Deliberate, and only for a shared clone: the work is on origin, which is what makes it
            # reviewable, and the branch guard is not applied to that checkout for exactly this reason.
            Say-Line "  left $branch checked out - this checkout is shared, so its HEAD is not moved"
        }
        else {
            $back = Invoke-CleanupGit -RepoRoot $RepoRoot -GitArgs @('checkout', '-q', 'main')
            if ($back.ExitCode -eq 0) {
                $result.ReturnedToMain = $true
                Say-Line "  returned to main from $branch"
            }
            else {
                Say-Line "  WARNING: could not return to main from $branch - the next tick will skip on the branch guard"
            }
        }
    }
    elseif ($branch -eq 'main') {
        $result.ReturnedToMain = $true
    }

    return $result
}
