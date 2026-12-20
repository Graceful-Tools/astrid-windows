#Requires -Version 5.1
<#
.SYNOPSIS
    Is there room to build, and what to say when there is not. Task 4d9d42e6.

.DESCRIPTION
    THE FAILURE THIS EXISTS FOR. The scheduled tick of 2026-11-13 05:10 spent itself getting to

        error: failed to build archive at `...\target\debug\deps\libastrid_core-....rlib`:
        There is not enough space on the disk. (os error 112)

    with 31 MB free of 509 GB used. `astrid-windows/target` was 103 GB and `astrid-core/target`
    51 GB. An `os error 112` three quarters of the way through a build reads exactly like a broken
    change; it is not, and finding that out costs a whole tick. A reading taken before anything is
    compiled costs milliseconds.

    WHY THE CACHES GET THIS BIG. `npm run predeploy` builds, in one run: host debug, host release,
    the ARM64 cross-build, the x64 cross-build and the .NET shell in Release - and `deny.toml`'s
    all-features graph compiles the dependency tree more than one way. Every pin bump adds a fresh
    `astrid-core-<hash>` tree beside the ones before it, and until this task nothing ever collected
    them: the artefacts of every revision this app has ever pinned were still on disk.

    THE TWO MARKS, and why they are different numbers.

      * THE FLOOR is the point below which starting is pointless - the tick would die mid-build and
        report something that looks like a code failure. Under it the tick stops as FAILED.
      * THE WARN MARK is the point at which the next few ticks are in danger. Above the floor the
        tick RUNS; the warning exists so the log says "this is coming" while there is still time,
        rather than only once it has already happened.

    FAILED AND NOT SKIPPED. A SKIPPED tick is indistinguishable from an empty board, and this
    machine would go quiet for a week with nobody knowing why. A full disk is something to fix.

    AND A GUARD WITH NO WAY TO CLEAR IT IS A LOOP THAT STOPS FOR EVER, so both messages name
    scripts/prune-build-caches.ps1 - which is also why that script is age-based rather than a
    `cargo clean`: a full clean costs the next gate a cold build of the whole graph, so the obvious
    remedy would make the loop's next tick worse than the one it just saved.

    AN UNREADABLE READING RUNS THE TICK. Same call guard 1b makes about an unreadable pause state
    and guard 2b about an unreadable load average (fixall-loop.ps1): a loop that stalls on a reading
    it could not take is a worse outage than one build too many.

    WHY IT IS A LIBRARY. Same reason as scripts/lib/fixall-wake.ps1 - the loop itself cannot run
    inside the gate, so the decision lives here and is tested by value, while the WIRING in the loop
    is asserted over the parsed AST. See scripts/tests/fixall-disk.Tests.ps1.
#>

# Defaults, in bytes. Exposed as script-scope so the loop can name them in one place and a future
# machine with a different disk can override them without editing the decision.
#
# THE FLOOR IS 15 GB. A cold `npm run predeploy` compiles the whole graph five ways; the measured
# trees say that is tens of gigabytes, and the floor only has to cover the single build in front of
# it plus the shell's bin/obj. 15 GB is comfortably above a warm gate's incremental write and far
# enough from zero that the tick stops while the message is still the true one.
#
# THE WARN MARK IS 40 GB, which on 2026-11-12 was just under what the machine actually had (45 GB)
# - deliberately, because with 103 GB of unpruned cache still in place "you are close" is the true
# statement about this machine, and a warning that only fires after the floor has been crossed is a
# warning nobody can act on.
$script:DiskFloorBytes = 15GB
$script:DiskWarnBytes = 40GB

<#
.SYNOPSIS
    Free bytes on the volume holding a path, or -1 if the reading could not be taken.

.DESCRIPTION
    THE VOLUME THE PATH IS ON, not `C:`. This repo and astrid-core are both under the user profile
    today, but a checkout moved to a second disk would otherwise be guarded against the free space
    of a drive it never writes to - a guard that is wrong in both directions at once.

    -1 RATHER THAN A THROW. Every caller's answer to "the reading failed" is the same: run the tick
    anyway. Returning a sentinel keeps that decision in Get-DiskSpaceVerdict with the other three
    instead of putting half of it in a try/catch at each call site.
#>
function Get-FreeSpaceBytes {
    [CmdletBinding()]
    param([Parameter(Mandatory = $true)][string]$Path)

    try {
        $full = [System.IO.Path]::GetFullPath($Path)
        $root = [System.IO.Path]::GetPathRoot($full)
        if (-not $root) { return -1L }
        # DriveInfo and not Get-PSDrive: Get-PSDrive reports the PROVIDER drive, whose Free is null
        # for anything that is not a filesystem drive, and null compares as 0 - which would read as
        # a disk with no space at all and stop every tick.
        $drive = New-Object System.IO.DriveInfo($root)
        if (-not $drive.IsReady) { return -1L }
        return [long]$drive.AvailableFreeSpace
    }
    catch { return -1L }
}

<#
.SYNOPSIS
    Decide whether a tick may start, given the free space it measured.

.OUTPUTS
    @{ Ok = [bool]; Level = 'ok'|'low'|'critical'|'unknown'; Reason = [string] }

    Ok is whether the tick runs. Level is for the log and the tests. Reason is pasted verbatim into
    a RESULT: line, so it is one line, and it always names the way out.
#>
function Get-DiskSpaceVerdict {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][long]$FreeBytes,
        [long]$FloorBytes = $script:DiskFloorBytes,
        [long]$WarnBytes = $script:DiskWarnBytes
    )

    $prune = 'powershell -File scripts/prune-build-caches.ps1 -Apply'

    if ($FreeBytes -lt 0) {
        return [pscustomobject]@{
            Ok     = $true
            Level  = 'unknown'
            Reason = 'could not read the free space on this volume; running the tick anyway'
        }
    }

    $freeGb = '{0:N2}' -f ($FreeBytes / 1GB)
    $floorGb = '{0:N0}' -f ($FloorBytes / 1GB)
    $warnGb = '{0:N0}' -f ($WarnBytes / 1GB)

    # STRICTLY BELOW. At exactly the floor the tick still starts: the floor is the lowest reading a
    # build is allowed to begin on, not the first one it is refused at. Written down because the
    # boundary is the half of a threshold that silently flips in a refactor.
    if ($FreeBytes -lt $FloorBytes) {
        return [pscustomobject]@{
            Ok     = $false
            Level  = 'critical'
            Reason = "only $freeGb GB free, under the $floorGb GB floor - the build would die part-way through with an os error 112 that reads like a broken change; prune the build caches with ``$prune``"
        }
    }

    if ($FreeBytes -lt $WarnBytes) {
        return [pscustomobject]@{
            Ok     = $true
            Level  = 'low'
            Reason = "$freeGb GB free, under the $warnGb GB warn mark - running, but prune the build caches soon with ``$prune``"
        }
    }

    return [pscustomobject]@{ Ok = $true; Level = 'ok'; Reason = '' }
}

<#
.SYNOPSIS
    Guard 1c's verdict, but a disk under the floor is PRUNED and read again before it refuses.
    Task 63bf5a0d.

.DESCRIPTION
    THE GUARD USED TO ONLY REFUSE. From 2026-12-09 00:10 to 02:10 every tick read 4-8 GB free,
    named the pruner in its RESULT line and stopped, and the next tick did the same, until a person
    ran the command the log had been quoting all along. A loop that knows the remedy and will not
    apply it is a loop that stops for ever on its own, so under the floor the prune runs here.

    ONLY UNDER THE FLOOR. Between the floor and the warn mark the tick runs and warns, as before:
    an age prune walks a hundred gigabytes of metadata, and minutes of that on every merely-low tick
    is a cost with no outage to justify it.

    -ReadFree and -Prune are script blocks so the decision is tested by value, with no disk and no
    pruner; the loop passes Get-FreeSpaceBytes and prune-build-caches.ps1 -Apply.

.OUTPUTS
    The same shape as Get-DiskSpaceVerdict, plus Pruned = [bool].
#>
function Get-HealedDiskSpaceVerdict {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][scriptblock]$ReadFree,
        [Parameter(Mandatory = $true)][scriptblock]$Prune,
        [long]$FloorBytes = $script:DiskFloorBytes,
        [long]$WarnBytes = $script:DiskWarnBytes
    )

    $first = Get-DiskSpaceVerdict -FreeBytes ([long](& $ReadFree)) -FloorBytes $FloorBytes -WarnBytes $WarnBytes
    if ($first.Ok) {
        return [pscustomobject]@{ Ok = $first.Ok; Level = $first.Level; Reason = $first.Reason; Pruned = $false }
    }

    # Out-Null: whatever the prune writes to the pipeline must not become part of this verdict.
    & $Prune | Out-Null

    $after = Get-DiskSpaceVerdict -FreeBytes ([long](& $ReadFree)) -FloorBytes $FloorBytes -WarnBytes $WarnBytes
    if ($after.Ok) {
        $now = if ($after.Reason) { $after.Reason } else { 'now above the warn mark' }
        return [pscustomobject]@{
            Ok     = $true
            Level  = $after.Level
            Reason = "pruned the build caches and merged worktrees under the floor ($($first.Reason -replace ' - .*$', '')); $now"
            Pruned = $true
        }
    }
    return [pscustomobject]@{
        Ok     = $false
        Level  = $after.Level
        Reason = "$($after.Reason) (already pruned this tick - what is left is not a build cache this script knows; see where the space went)"
        Pruned = $true
    }
}

# ── Merged task worktrees (task 63bf5a0d) ─────────────────────────────────────────────────────
#
# WHAT THEY COST. An Android task is worked in its own worktree of astrid-android (in `.wt/`, or
# `../astrid-android-wt-<id>` beside it), and each one builds its own Gradle and cargo output: about
# 9 GB apiece. Nothing ever removed one after its PR merged. On 2026-12-09 five of them (ADEV-342,
# -509, -674, -703, -739), all merged and clean, held 36 GB and stopped the loop for two hours.
#
# WHAT MAKES ONE SAFE TO REMOVE, all three at once:
#   * its HEAD is an ancestor of origin/main - the work is on main, so nothing is lost. Android lands
#     PRs as merge commits (not squash), so the branch tip itself is in main's history;
#   * `git status --porcelain` is empty - no edit, staged or not, and no untracked file, exists only
#     here;
#   * nothing has touched its git state for -MinIdleHours. A run that has just done
#     `worktree add -b ... origin/main` has a worktree that passes both tests above and is about to be
#     worked in; the idle window is what keeps a tick from pulling it out from under that run.
#
# The main checkout is never a candidate, and a locked worktree is left for a person.

# Run git with native stderr kept out of PowerShell's error stream: under a caller's
# $ErrorActionPreference = 'Stop', PS 5.1 turns "Preparing worktree" chatter into a terminating error.
function Invoke-WorktreeGit {
    param([string]$Repo, [string[]]$GitArgs)
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & git -C $Repo @GitArgs 2>$null
        return [pscustomobject]@{ Code = $LASTEXITCODE; Out = @($out) }
    }
    finally { $ErrorActionPreference = $old }
}

<#
.SYNOPSIS
    Judge every linked worktree of a repository: remove it or keep it, and why.

.OUTPUTS
    One @{ Path; Branch; Remove = [bool]; Why = [string] } per linked worktree. Empty when the repo
    is absent.
#>
function Get-MergedWorktreeVerdicts {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Repo,
        [string]$Base = 'origin/main',
        [double]$MinIdleHours = 2,
        # Only worktrees under this folder of the repo are judged; the rest are not listed at all.
        # astrid-core passes '.claude\worktrees', where EnterWorktree puts them (task 0e0e7017).
        [string]$Under = '',
        # Untracked files matching these wildcards are not work: a gate's `.check-design.log`, a
        # crashed grep's `.stackdump`. Anything else untracked still keeps the worktree.
        [string[]]$DisposableUntracked = @(),
        # For a repo that SQUASH-merges (astrid-core): asked with (Branch, Head) when HEAD is not an
        # ancestor of $Base, and answers whether a PR from that branch merged AT that head. Asking at
        # the head is what makes it "no unpushed commits": a commit after the merge keeps it.
        [scriptblock]$MergedProbe = $null
    )

    if (-not (Test-Path -LiteralPath (Join-Path $Repo '.git'))) { return @() }
    $mainPath = [System.IO.Path]::GetFullPath($Repo).TrimEnd('\')
    $underPath = if ($Under) { (Join-Path $mainPath $Under).TrimEnd('\') + '\' } else { '' }

    $list = Invoke-WorktreeGit $Repo @('worktree', 'list', '--porcelain')
    if ($list.Code -ne 0) { return @() }

    # Porcelain: blocks separated by blank lines, `worktree <path>` first, then HEAD / branch /
    # detached / locked / prunable.
    $entries = @()
    $current = $null
    foreach ($line in ($list.Out + '')) {
        if ($line -match '^worktree (.+)$') {
            $current = @{ Path = $Matches[1]; Branch = ''; Locked = $false; Prunable = $false }
        }
        elseif ($null -ne $current -and $line -match '^branch refs/heads/(.+)$') { $current.Branch = $Matches[1] }
        elseif ($null -ne $current -and $line -match '^locked') { $current.Locked = $true }
        elseif ($null -ne $current -and $line -match '^prunable') { $current.Prunable = $true }
        elseif ($null -ne $current -and $line -eq '') { $entries += , $current; $current = $null }
    }

    $baseOk = (Invoke-WorktreeGit $Repo @('rev-parse', '--verify', '--quiet', $Base)).Code -eq 0
    $cutoff = (Get-Date).AddHours(-$MinIdleHours)
    $verdicts = @()

    foreach ($e in $entries) {
        $full = [System.IO.Path]::GetFullPath(($e.Path -replace '/', '\')).TrimEnd('\')
        if ($full -ieq $mainPath) { continue }
        if ($underPath -and -not ($full + '\').StartsWith($underPath, [System.StringComparison]::OrdinalIgnoreCase)) { continue }

        $keep = { param($why) [pscustomobject]@{ Path = $full; Branch = $e.Branch; Remove = $false; Why = $why } }

        if ($e.Locked) { $verdicts += & $keep 'locked - left for a person'; continue }
        if ($e.Prunable -or -not (Test-Path -LiteralPath $full)) {
            # The folder is already gone; `git worktree prune` only forgets the record.
            $verdicts += [pscustomobject]@{ Path = $full; Branch = $e.Branch; Remove = $true; Why = 'folder already gone - forgetting the record' }
            continue
        }
        if (-not $baseOk) { $verdicts += & $keep "$Base cannot be read, so nothing can be shown merged"; continue }

        # READ WHEN IT WAS LAST TOUCHED BEFORE ASKING GIT ANYTHING about it: `git status` below
        # refreshes the index, so a reading taken after it would always say "just now" and no
        # worktree would ever be idle. The worktree's own git dir: HEAD moves on checkout and
        # commit, index on add. The `.git` FILE in the worktree names that dir.
        $touched = [datetime]::MinValue
        $dotGit = Join-Path $full '.git'
        if (Test-Path -LiteralPath $dotGit -PathType Leaf) {
            $pointer = (Get-Content -LiteralPath $dotGit -TotalCount 1) -replace '^gitdir:\s*', ''
            $gitDirPath = $pointer.Trim() -replace '/', '\'
            if (-not [System.IO.Path]::IsPathRooted($gitDirPath)) { $gitDirPath = Join-Path $full $gitDirPath }
            foreach ($name in @('HEAD', 'index', 'logs\HEAD')) {
                $p = Join-Path $gitDirPath $name
                if (Test-Path -LiteralPath $p) {
                    $t = (Get-Item -LiteralPath $p -Force).LastWriteTime
                    if ($t -gt $touched) { $touched = $t }
                }
            }
        }

        $mergedWhy = "merged into $Base and clean"
        $ancestor = Invoke-WorktreeGit $full @('merge-base', '--is-ancestor', 'HEAD', $Base)
        if ($ancestor.Code -ne 0) {
            $merged = $false
            if ($MergedProbe -and $e.Branch) {
                $head = (Invoke-WorktreeGit $full @('rev-parse', 'HEAD')).Out | Select-Object -First 1
                try { $merged = [bool](& $MergedProbe $e.Branch ([string]$head)) } catch { $merged = $false }
            }
            if (-not $merged) { $verdicts += & $keep "not merged - HEAD is not an ancestor of $Base"; continue }
            $mergedWhy = "its PR merged at this HEAD, and it is clean"
        }

        $status = Invoke-WorktreeGit $full @('status', '--porcelain', '--untracked-files=all')
        if ($status.Code -ne 0) { $verdicts += & $keep 'git status failed - left alone'; continue }
        $work = @($status.Out | Where-Object { $_ } | Where-Object {
                $line = [string]$_
                if (-not $line.StartsWith('?? ')) { return $true }
                $leaf = Split-Path -Leaf ($line.Substring(3).Trim('"').TrimEnd('/'))
                return -not @($DisposableUntracked | Where-Object { $leaf -like $_ }).Count
            })
        if ($work.Count -gt 0) { $verdicts += & $keep 'has uncommitted changes'; continue }

        if ($MinIdleHours -gt 0 -and $touched -gt $cutoff) {
            $verdicts += & $keep ("merged, but touched at {0:yyyy-MM-dd HH:mm} - possibly in use" -f $touched)
            continue
        }

        $verdicts += [pscustomobject]@{ Path = $full; Branch = $e.Branch; Remove = $true; Why = $mergedWhy }
    }
    return $verdicts
}

<#
.SYNOPSIS
    Remove one worktree, surviving the paths Windows calls too long.

.DESCRIPTION
    `git worktree remove` failed on 2026-12-09 with "Filename too long": a Gradle build folder nests
    past MAX_PATH. So: git with core.longpaths first, then a `\\?\` rmdir (which takes no MAX_PATH
    limit), then `git worktree prune` to forget the record either way.
#>
function Remove-MergedWorktree {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Repo,
        [Parameter(Mandatory = $true)][string]$Path
    )
    if (Test-Path -LiteralPath $Path) {
        Invoke-WorktreeGit $Repo @('-c', 'core.longpaths=true', 'worktree', 'remove', '--force', $Path) | Out-Null
    }
    if (Test-Path -LiteralPath $Path) {
        $old = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try { & cmd.exe /d /c "rmdir /s /q `"\\?\$Path`"" 2>$null | Out-Null }
        finally { $ErrorActionPreference = $old }
    }
    Invoke-WorktreeGit $Repo @('worktree', 'prune') | Out-Null
    return -not (Test-Path -LiteralPath $Path)
}

<#
.SYNOPSIS
    Remove every merged, clean, idle worktree of a repository; keep and name the rest.

.DESCRIPTION
    The loop calls this every tick, before guard 1c reads the disk, so a merged Android task's
    worktree goes by the next tick rather than accumulating until the floor is hit. Cheap: a few git
    calls per worktree, no tree walk. -Fetch refreshes origin/main first; a fetch that fails only
    means fewer worktrees can be shown merged, never a wrong removal.

.OUTPUTS
    @{ Removed = [int]; Kept = [int]; Lines = [string[]] } - Lines are ready for the log.
#>
function Invoke-MergedWorktreePrune {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Repo,
        [double]$MinIdleHours = 2,
        [switch]$Fetch,
        # Passed through to Get-MergedWorktreeVerdicts (task 0e0e7017).
        [string]$Under = '',
        [string[]]$DisposableUntracked = @(),
        [scriptblock]$MergedProbe = $null
    )

    $result = [pscustomobject]@{ Removed = 0; Kept = 0; Lines = @() }
    if (-not (Test-Path -LiteralPath (Join-Path $Repo '.git'))) { return $result }

    if ($Fetch) { Invoke-WorktreeGit $Repo @('fetch', '--quiet', 'origin', 'main') | Out-Null }

    $judged = Get-MergedWorktreeVerdicts -Repo $Repo -MinIdleHours $MinIdleHours -Under $Under `
        -DisposableUntracked $DisposableUntracked -MergedProbe $MergedProbe
    foreach ($v in @($judged)) {
        if ($v.Remove) {
            if (Remove-MergedWorktree -Repo $Repo -Path $v.Path) {
                $result.Removed++
                $result.Lines += "worktree removed: $($v.Path) ($($v.Why))"
            }
            else {
                $result.Kept++
                $result.Lines += "worktree NOT removed (delete failed): $($v.Path)"
            }
        }
        else {
            $result.Kept++
            $result.Lines += "worktree kept: $($v.Path) - $($v.Why)"
        }
    }
    return $result
}
