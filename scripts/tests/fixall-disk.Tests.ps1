#Requires -Version 5.1
<#
.SYNOPSIS
    A tick checks for disk before it spends itself finding out, and the caches have a pruner.
    Task 4d9d42e6.

.DESCRIPTION
    WHAT HAPPENED. The scheduled tick of 2026-11-13 05:10 died three quarters of the way through
    its first build with

        error: failed to build archive at `...\target\debug\deps\libastrid_core-....rlib`:
        There is not enough space on the disk. (os error 112)

    `C:` had 31 MB free of 509 GB used: `astrid-windows/target` was 103 GB and
    `astrid-core/target` 51 GB. `cargo clean` in astrid-core freed the 51 GB and the tick's work
    continued, but nothing has ever pruned either tree - `npm run predeploy` builds host debug,
    host release, both cross targets and the .NET shell in Release, and every pin bump adds a
    fresh `astrid-core-<hash>` tree beside the ones before it. The artefacts of every revision
    this app has ever pinned are still on disk.

    SO THERE ARE TWO BUGS, and they need different fixes.

    1. THE TICK FINDS OUT BY FAILING. An `os error 112` deep inside a build reads exactly like a
       broken change, and it costs a whole tick to produce. A free-space check is three lines and
       runs before anything is built.

    2. NOTHING PRUNES. A guard with no way to clear it is a loop that stops for ever, so the
       guard's own message has to name a command that fixes it - and that command has to be
       cheaper than `cargo clean`, which costs the next gate a cold build of the whole graph.

    WHY THIS FILE IS SPLIT IN THREE. The decision is pure and lives in scripts/lib/fixall-disk.ps1,
    so it is tested by value over its thresholds. The WIRING in fixall-loop.ps1 cannot be executed
    inside the gate - the loop takes a machine-wide lock and starts a Claude session - so it is
    asserted over the parsed AST, the same choice fixall-loop-guards.Tests.ps1 makes and explains.
    The pruner IS run, against a scratch tree, because "report-only unless -Apply" is a claim about
    behaviour and an AST assertion would not catch a `Remove-Item` that ran anyway.

    THE UNREADABLE CASE RUNS THE TICK. Same call guard 1b and guard 2b already make about an
    unreadable pause state and an unreadable load average: a loop that stalls on a reading it could
    not take is a worse outage than one build too many.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-disk.Tests.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$LoopPath = Join-Path $RepoRoot 'scripts\fixall-loop.ps1'
$LibPath = Join-Path $RepoRoot 'scripts\lib\fixall-disk.ps1'
$PrunePath = Join-Path $RepoRoot 'scripts\prune-build-caches.ps1'
$PredeployPath = Join-Path $RepoRoot 'scripts\predeploy.ps1'

foreach ($required in @($LoopPath, $LibPath, $PrunePath, $PredeployPath)) {
    if (-not (Test-Path $required)) {
        Write-Host "FAIL: missing $required" -ForegroundColor Red
        exit 1
    }
}

$script:Failures = 0
$script:Ran = 0
# Assertions MADE, not passed - a case that exits early makes none, and that is the one outcome a
# failure count cannot see. See fixall-loop-guards.Tests.ps1.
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

. $LibPath

$GB = 1073741824L

# ── The decision, by value ────────────────────────────────────────────────────────────────────

Write-Host ''
Write-Host 'a tick decides on free space before it builds anything (task 4d9d42e6)' -ForegroundColor Cyan

Invoke-Case 'plenty of room is a silent OK' {
    $v = Get-DiskSpaceVerdict -FreeBytes (200 * $GB) -FloorBytes (15 * $GB) -WarnBytes (40 * $GB)
    Assert-Equal 'the tick runs' 'True' $v.Ok
    Assert-Equal 'and says nothing' 'ok' $v.Level
    Assert-Equal 'with no reason to print' '' $v.Reason
}

Invoke-Case 'under the floor stops the tick BEFORE it builds' {
    # 31 MB, which is what the 05:10 tick actually had.
    $v = Get-DiskSpaceVerdict -FreeBytes 32505856L -FloorBytes (15 * $GB) -WarnBytes (40 * $GB)
    Assert-Equal 'the tick does not start' 'False' $v.Ok
    Assert-Equal 'and it is a failure, not a skip' 'critical' $v.Level
    # The numbers, because the point of the guard is that the log says what was wrong rather than
    # leaving an os error 112 that reads like a broken change.
    Assert-Match 'the reason gives the measured free space' '0\.03 GB' $v.Reason
    Assert-Match 'and the floor it is under' '15 GB' $v.Reason
    # A guard with no way to clear it is a loop that stops for ever.
    Assert-Match 'and names the command that clears it' 'prune-build-caches' $v.Reason
}

Invoke-Case 'between the floor and the warn mark the tick runs, and says so' {
    $v = Get-DiskSpaceVerdict -FreeBytes (30 * $GB) -FloorBytes (15 * $GB) -WarnBytes (40 * $GB)
    Assert-Equal 'the tick still runs' 'True' $v.Ok
    Assert-Equal 'but it is low' 'low' $v.Level
    Assert-Match 'and the warning names the pruner too' 'prune-build-caches' $v.Reason
}

Invoke-Case 'exactly on the floor is not under it' {
    # The boundary, written down: the 05:10 failure was a build that needed more than was there, so
    # "at the floor" is the lowest value the tick is still allowed to start on.
    $v = Get-DiskSpaceVerdict -FreeBytes (15 * $GB) -FloorBytes (15 * $GB) -WarnBytes (40 * $GB)
    Assert-Equal 'the tick runs' 'True' $v.Ok
    Assert-Equal 'as a low one' 'low' $v.Level
}

Invoke-Case 'a reading nobody could take RUNS the tick' {
    # Same call guard 1b makes about an unreadable pause state and guard 2b about an unreadable
    # load average: stalling on a reading that failed is a worse outage than one build too many.
    # PARENTHESISED. `-FreeBytes -1L` is not negative one: PowerShell reads the `-1L` that follows
    # a parameter name as a bare argument TOKEN and hands the string "-1L" to the [long] cast,
    # which fails with "Input string was not in a correct format". The parentheses force it to be
    # parsed as an expression.
    $v = Get-DiskSpaceVerdict -FreeBytes (-1L) -FloorBytes (15 * $GB) -WarnBytes (40 * $GB)
    Assert-Equal 'the tick runs' 'True' $v.Ok
    Assert-Equal 'and the level says why it is not a verdict' 'unknown' $v.Level
    Assert-Match 'the reason says the reading failed' 'could not' $v.Reason
}

# ── The wiring, over the parsed loop ──────────────────────────────────────────────────────────

$tokens = $null
$errors = $null
$Ast = [System.Management.Automation.Language.Parser]::ParseFile($LoopPath, [ref]$tokens, [ref]$errors)
if ($errors -and $errors.Count -gt 0) {
    Write-Host "FAIL: scripts/fixall-loop.ps1 does not parse ($($errors.Count) error(s)):" -ForegroundColor Red
    $errors | Select-Object -First 5 | ForEach-Object { Write-Host "    $($_.Message)" -ForegroundColor Red }
    exit 1
}
$Commands = @($Ast.FindAll(
        { param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true))

function Find-LoopCommand([string[]]$AllOf) {
    foreach ($cmd in $Commands) {
        $text = $cmd.Extent.Text
        $ok = $true
        foreach ($needle in $AllOf) { if ($text -notmatch $needle) { $ok = $false; break } }
        if ($ok) { return $cmd }
    }
    return $null
}

$DotSource = Find-LoopCommand @('fixall-disk\.ps1')
# Either form: guard 1c asks the healing verdict since task 63bf5a0d, which wraps this one.
$Verdict = Find-LoopCommand @('Get-(Healed)?DiskSpaceVerdict')
$Yield = Find-LoopCommand @('fixall-pause\.ts', "'yield'")
$Sweep = Find-LoopCommand @('Invoke-StartOfTickSweep')

Invoke-Case 'the loop takes the reading and asks the library' {
    Assert-True 'it dot-sources scripts/lib/fixall-disk.ps1' ($null -ne $DotSource)
    Assert-True 'and calls Get-DiskSpaceVerdict' ($null -ne $Verdict)
}

Invoke-Case 'guard 1c runs after the stand-down and before the sweep' {
    if (-not $Verdict -or -not $Yield -or -not $Sweep) {
        Assert-True 'the guard and its neighbours were all found' $false
        return
    }
    # AFTER 1b: a machine someone else is working is not this tick's disk problem to report.
    Assert-True 'the disk check comes after guard 1b' ($Verdict.Extent.StartOffset -gt $Yield.Extent.StartOffset)
    # BEFORE the sweep, which makes git commits in two checkouts and posts board comments. A commit
    # onto a full disk is how a checkout gets a corrupt object, and reporting after it has already
    # written is reporting too late.
    Assert-True 'and before the start-of-tick sweep' ($Verdict.Extent.StartOffset -lt $Sweep.Extent.StartOffset)
}

Invoke-Case 'a stop on disk still releases the working-tree lock' {
    $tries = @($Ast.FindAll(
            { param($n) $n -is [System.Management.Automation.Language.TryStatementAst] }, $true))
    $main = $null
    if ($Sweep) {
        $main = $tries | Where-Object {
            $_.Body.Extent.StartOffset -lt $Sweep.Extent.StartOffset -and
            $_.Body.Extent.EndOffset -gt $Sweep.Extent.EndOffset
        } | Select-Object -First 1
    }
    Assert-True 'the sweep runs inside a try/finally' ($null -ne $main)
    if (-not $main -or -not $Verdict) { return }
    Assert-Match 'whose finally releases the lock' 'releaseLock' $main.Finally.Extent.Text
    # Outside the try, a stop here would leak the lock and the NEXT tick would refuse this checkout
    # as held by a process that is gone - the same trap guard 1b documents.
    Assert-True 'and guard 1c is inside that same try' (
        $Verdict.Extent.StartOffset -gt $main.Body.Extent.StartOffset -and
        $Verdict.Extent.EndOffset -lt $main.Body.Extent.EndOffset)
}

Invoke-Case 'the stop is a FAILED, and a low reading is not' {
    $region = ((@($Ast.FindAll(
                    { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] }, $true)) |
            Where-Object { $_.Extent.Text -match '\$diskVerdict' } |
            ForEach-Object { $_.Extent.Text }) -join "`n")
    Assert-True 'the verdict is branched on' ($region.Length -gt 0)
    # FAILED and not SKIPPED: a full disk is something to fix, not a quiet day. A SKIPPED tick is
    # indistinguishable from an empty board, which is how this machine would go silent for a week.
    Assert-Match 'a critical reading ends the tick as FAILED' 'RESULT: FAILED' $region
    Assert-Match 'carrying the reason the library wrote' '\$diskVerdict\.Reason' $region
}

# ── The pruner, actually run ──────────────────────────────────────────────────────────────────

function New-ScratchTree {
    $root = Join-Path ([System.IO.Path]::GetTempPath()) ("astrid-prune-4d9d42e6-" + [guid]::NewGuid().ToString('N'))
    $deps = Join-Path $root 'target\debug\deps'
    New-Item -ItemType Directory -Path $deps -Force | Out-Null
    $stale = Join-Path $deps 'libastrid_core-0ldrev.rlib'
    $fresh = Join-Path $deps 'libastrid_core-newrev.rlib'
    Set-Content -LiteralPath $stale -Value 'stale' -Encoding ascii
    Set-Content -LiteralPath $fresh -Value 'fresh' -Encoding ascii
    # The artefacts of a revision this app pinned months ago, which is what 103 GB is made of.
    (Get-Item $stale).LastWriteTime = (Get-Date).AddDays(-90)

    # A BUILD SCRIPT OUTPUT, old for an honest reason: it was generated once when the crate was
    # first built and never written again, so it ages out while the crate it belongs to is in
    # daily use. This is the real `libsqlite3-sys/out/bindgen.rs`, in miniature.
    $outDir = Join-Path $root 'target\debug\build\libsqlite3-sys-56892577545eccf3\out'
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    $generated = Join-Path $outDir 'bindgen.rs'
    Set-Content -LiteralPath $generated -Value 'pub const FFI: u32 = 1;' -Encoding ascii
    (Get-Item $generated).LastWriteTime = (Get-Date).AddDays(-90)

    return [pscustomobject]@{ Root = $root; Stale = $stale; Fresh = $fresh; Generated = $generated }
}

Invoke-Case 'the pruner reports and deletes NOTHING by default' {
    $t = New-ScratchTree
    try {
        $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $PrunePath -Root $t.Root -Days 14 2>&1 | Out-String
        # CLAUDE.md requires asking before deleting files. A pruner whose default run deletes is one
        # a scheduled loop could be pointed at by accident.
        Assert-True 'the stale artefact is still there' (Test-Path $t.Stale)
        Assert-True 'and so is the fresh one' (Test-Path $t.Fresh)
        Assert-Match 'it says it changed nothing' '(?i)report only|-Apply' $out
        # Option 3 on the task: bin/ and obj/ hold their own copies per configuration and target.
        Assert-Match 'and it measures the tree it was given' '(?i)target' $out
    }
    finally { Remove-Item $t.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case '-Apply removes what is stale and keeps what the current build needs' {
    $t = New-ScratchTree
    try {
        & powershell -NoProfile -ExecutionPolicy Bypass -File $PrunePath -Root $t.Root -Days 14 -Apply 2>&1 | Out-Null
        # Age, not name: cargo rebuilds anything it finds missing, so the only unsafe prune is one
        # that takes what the CURRENT build is still touching.
        Assert-Equal 'the 90-day-old revision is gone' 'False' (Test-Path $t.Stale)
        Assert-Equal 'the one this build is using is kept' 'True' (Test-Path $t.Fresh)
    }
    finally { Remove-Item $t.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a build script output is never pruned, however old it is' {
    $t = New-ScratchTree
    try {
        & powershell -NoProfile -ExecutionPolicy Bypass -File $PrunePath -Root $t.Root -Days 14 -Apply 2>&1 | Out-Null

        # THE ONE THING CARGO WILL NOT REPLACE. It decides whether to re-run a build script from a
        # fingerprint kept elsewhere in the tree, so taking a file out of `out/` leaves the
        # fingerprint saying fresh, the script never runs again, and the crate fails to compile
        # against a file that is simply gone:
        #
        #   error: couldn't read .../libsqlite3-sys-<hash>/out/bindgen.rs: The system cannot find
        #   the file specified. (os error 2)
        #
        # Not hypothetical. On 2026-11-14 the pruner freed exactly ONE file from astrid-core's
        # target - 126,710 bytes - and it was that bindgen.rs. astrid-core would not build until
        # `cargo clean -p libsqlite3-sys` forced the script to run again.
        #
        # The age rule is right for compilation artefacts and wrong for these, and they are old for
        # an honest reason: written once, never again, while the crate stays in daily use.
        Assert-Equal 'the generated binding survives -Apply' 'True' (Test-Path $t.Generated)

        # And the age rule still works beside it, so this guard narrowed nothing it should not.
        Assert-Equal 'the 90-day-old revision is still gone' 'False' (Test-Path $t.Stale)
        Assert-Equal 'and the current one is still kept' 'True' (Test-Path $t.Fresh)
    }
    finally { Remove-Item $t.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

# ── Merged Android worktrees, and a disk that heals itself (task 63bf5a0d) ────────────────────
#
# WHAT HAPPENED. The loop stood down from 2026-12-09 00:10 to 02:10, every tick "only 4-8 GB free,
# under the 15 GB floor". astrid-android/.wt/ held five task worktrees (ADEV-342, -509, -674, -703,
# -739), all merged and clean, each with its own ~9 GB build folder: 36 GB nothing ever removed, and
# that the pruner never measured, so its advice to prune could not reach them. And the guard only
# ever REFUSED - it named the pruner and then stopped, tick after tick, until a person ran it.

Write-Host ''
Write-Host 'merged worktrees are pruned, and a full disk heals before it refuses (task 63bf5a0d)' -ForegroundColor Cyan

function Invoke-Git([string]$Repo) {
    # Native stderr ("Preparing worktree", "Switched to") is chatter, not failure: keep it out of
    # the error stream so it cannot read as a thrown case.
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & git -C $Repo @args 2>$null | Out-Null }
    finally { $ErrorActionPreference = $old }
}

function New-WorktreeRepo {
    $root = Join-Path ([System.IO.Path]::GetTempPath()) ("astrid-wt-63bf5a0d-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    Invoke-Git $root init -q -b main
    Invoke-Git $root config user.email 'test@example.invalid'
    Invoke-Git $root config user.name 'test'
    Set-Content -LiteralPath (Join-Path $root 'README') -Value 'one' -Encoding ascii
    Invoke-Git $root add README
    Invoke-Git $root commit -q -m one

    $wt = Join-Path $root '.wt'
    # MERGED: its branch is already in main - ADEV-739 after its PR landed.
    Invoke-Git $root worktree add -q -b merged (Join-Path $wt 'merged') main
    # UNMERGED: work that is still in review. Never ours to remove.
    Invoke-Git $root worktree add -q -b unmerged (Join-Path $wt 'unmerged') main
    Set-Content -LiteralPath (Join-Path $wt 'unmerged\NEW') -Value 'wip' -Encoding ascii
    Invoke-Git (Join-Path $wt 'unmerged') add NEW
    Invoke-Git (Join-Path $wt 'unmerged') commit -q -m wip
    # DIRTY: merged HEAD, but somebody has edits in it that exist nowhere else.
    Invoke-Git $root worktree add -q -b dirty (Join-Path $wt 'dirty') main
    Set-Content -LiteralPath (Join-Path $wt 'dirty\EDIT') -Value 'unsaved' -Encoding ascii

    # origin/main without a remote: the ref is all the ancestor test reads.
    Invoke-Git $root update-ref refs/remotes/origin/main main

    return [pscustomobject]@{
        Root     = $root
        Merged   = (Join-Path $wt 'merged')
        Unmerged = (Join-Path $wt 'unmerged')
        Dirty    = (Join-Path $wt 'dirty')
    }
}

function Find-Verdict($Verdicts, [string]$Path) {
    $want = [System.IO.Path]::GetFullPath($Path).TrimEnd('\')
    return $Verdicts | Where-Object { [System.IO.Path]::GetFullPath($_.Path).TrimEnd('\') -ieq $want } | Select-Object -First 1
}

Invoke-Case 'a merged, clean worktree is removable; unmerged and dirty ones are kept, with reasons' {
    $r = New-WorktreeRepo
    try {
        $v = @(Get-MergedWorktreeVerdicts -Repo $r.Root -MinIdleHours 0)
        Assert-Equal 'every linked worktree is judged, and the main checkout is not one of them' '3' $v.Count
        Assert-Equal 'the merged one goes' 'True' (Find-Verdict $v $r.Merged).Remove
        Assert-Equal 'the unmerged one stays' 'False' (Find-Verdict $v $r.Unmerged).Remove
        Assert-Match 'and says why' '(?i)not merged|not an ancestor' (Find-Verdict $v $r.Unmerged).Why
        Assert-Equal 'the dirty one stays' 'False' (Find-Verdict $v $r.Dirty).Remove
        Assert-Match 'and says why' '(?i)uncommitted' (Find-Verdict $v $r.Dirty).Why
    }
    finally { Remove-Item $r.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a worktree touched in the last hours is kept even when merged' {
    # A run that has just done `worktree add ... origin/main` has a merged, clean worktree and is
    # about to work in it. The idle window is what keeps a tick from pulling it out from under it.
    $r = New-WorktreeRepo
    try {
        $v = @(Get-MergedWorktreeVerdicts -Repo $r.Root -MinIdleHours 2)
        Assert-Equal 'the fresh merged worktree stays' 'False' (Find-Verdict $v $r.Merged).Remove
        Assert-Match 'because it was just used' '(?i)touched|in use|recent' (Find-Verdict $v $r.Merged).Why
    }
    finally { Remove-Item $r.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

# ── Worktrees EnterWorktree left inside astrid-core (task 0e0e7017) ───────────────────────────
#
# ADEV-818 and ADEV-840 were worked in `astrid-core/.claude/worktrees/<name>`. Their PRs merged, as
# SQUASH merges - so the branch tip is NOT an ancestor of origin/main - and each worktree kept an
# untracked `.check-design.log`. Neither rule above could ever remove them.
function New-CoreWorktreeRepo {
    $root = Join-Path ([System.IO.Path]::GetTempPath()) ("astrid-wt-0e0e7017-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    Invoke-Git $root init -q -b main
    Invoke-Git $root config user.email 'test@example.invalid'
    Invoke-Git $root config user.name 'test'
    Set-Content -LiteralPath (Join-Path $root 'README') -Value 'one' -Encoding ascii
    Invoke-Git $root add README
    Invoke-Git $root commit -q -m one
    Invoke-Git $root update-ref refs/remotes/origin/main main

    $wt = Join-Path $root '.claude\worktrees'
    $made = @{}
    foreach ($name in @('ADEV-818', 'ADEV-900', 'ADEV-901')) {
        $p = Join-Path $wt $name
        Invoke-Git $root worktree add -q -b "agent/claude-code/$name" $p main
        Set-Content -LiteralPath (Join-Path $p "$name.txt") -Value $name -Encoding ascii
        Invoke-Git $p add "$name.txt"
        Invoke-Git $p commit -q -m $name
        Set-Content -LiteralPath (Join-Path $p '.check-design.log') -Value 'ok' -Encoding ascii
        $made[$name] = $p
    }
    # ADEV-901 holds a file nobody committed: not a log, so it is somebody's work.
    Set-Content -LiteralPath (Join-Path $made['ADEV-901'] 'unsaved.rs') -Value 'fn x() {}' -Encoding ascii
    # And one worktree OUTSIDE .claude/worktrees, which this pass must not judge at all.
    $outside = Join-Path $root '.wt\elsewhere'
    Invoke-Git $root worktree add -q -b 'elsewhere' $outside main
    $made['outside'] = $outside
    $made['Root'] = $root
    return $made
}

# Squash-merged: the PR's head is the worktree's HEAD. ADEV-900's PR is still open.
$CoreProbe = {
    param($Branch, $Head)
    return ($Branch -eq 'agent/claude-code/ADEV-818' -or $Branch -eq 'agent/claude-code/ADEV-901')
}

Invoke-Case 'a squash-merged core worktree holding only logs is removable (task 0e0e7017)' {
    $r = New-CoreWorktreeRepo
    try {
        $v = @(Get-MergedWorktreeVerdicts -Repo $r.Root -MinIdleHours 0 -Under '.claude\worktrees' `
                -DisposableUntracked @('*.log', '*.stackdump') -MergedProbe $CoreProbe)
        Assert-Equal 'only the worktrees under .claude\worktrees are judged' '3' $v.Count
        Assert-Equal 'the merged one goes' 'True' (Find-Verdict $v $r['ADEV-818']).Remove
        Assert-Match 'and says its PR merged' '(?i)merged' (Find-Verdict $v $r['ADEV-818']).Why
        Assert-Equal 'the one whose PR is open stays' 'False' (Find-Verdict $v $r['ADEV-900']).Remove
        Assert-Equal 'a merged one with an uncommitted source file stays' 'False' (Find-Verdict $v $r['ADEV-901']).Remove
        Assert-Match 'and says why' '(?i)uncommitted' (Find-Verdict $v $r['ADEV-901']).Why
    }
    finally { Remove-Item $r.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'the merged probe is told the HEAD, so an unpushed commit keeps the worktree (task 0e0e7017)' {
    $r = New-CoreWorktreeRepo
    try {
        $headOf818 = (& git -C $r['ADEV-818'] rev-parse HEAD)
        Set-Content -LiteralPath (Join-Path $r['ADEV-818'] 'later.txt') -Value 'later' -Encoding ascii
        Invoke-Git $r['ADEV-818'] add later.txt
        Invoke-Git $r['ADEV-818'] commit -q -m later
        # The PR merged at the OLD head: the commit after it was never pushed.
        $probe = { param($Branch, $Head) return ($Head -eq $headOf818) }.GetNewClosure()
        $v = @(Get-MergedWorktreeVerdicts -Repo $r.Root -MinIdleHours 0 -Under '.claude\worktrees' `
                -DisposableUntracked @('*.log') -MergedProbe $probe)
        Assert-Equal 'the worktree with a commit past its merged PR stays' 'False' (Find-Verdict $v $r['ADEV-818']).Remove
    }
    finally { Remove-Item $r.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'the core prune removes the merged worktree and nothing outside .claude\worktrees (task 0e0e7017)' {
    $r = New-CoreWorktreeRepo
    try {
        $p = Invoke-MergedWorktreePrune -Repo $r.Root -MinIdleHours 0 -Under '.claude\worktrees' `
            -DisposableUntracked @('*.log') -MergedProbe $CoreProbe
        Assert-Equal 'one removed' '1' $p.Removed
        Assert-Equal 'its folder is gone' 'False' (Test-Path -LiteralPath $r['ADEV-818'])
        Assert-Equal 'the open one is still on disk' 'True' (Test-Path -LiteralPath $r['ADEV-900'])
        Assert-Equal 'the worktree outside .claude\worktrees too' 'True' (Test-Path -LiteralPath $r['outside'])
    }
    finally { Remove-Item $r.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

$CorePrune = @($Ast.FindAll({
            param($n)
            $n -is [System.Management.Automation.Language.CommandAst] -and
            $n.GetCommandName() -eq 'Invoke-MergedWorktreePrune' -and $n.Extent.Text -match 'CoreRepo'
        }, $true))

Invoke-Case 'the loop prunes merged worktrees inside astrid-core every tick (task 0e0e7017)' {
    Assert-Equal 'one prune names the core' '1' $CorePrune.Count
    if ($CorePrune.Count -eq 1) {
        $text = $CorePrune[0].Extent.Text
        Assert-Match 'only under .claude\worktrees' "-Under\s+'\.claude\\worktrees'" $text
        Assert-Match 'and asks GitHub which PRs merged' '-MergedProbe' $text
    }
}

Invoke-Case 'no Android checkout is a quiet no-op' {
    $missing = Join-Path ([System.IO.Path]::GetTempPath()) ("astrid-wt-absent-" + [guid]::NewGuid().ToString('N'))
    $p = Invoke-MergedWorktreePrune -Repo $missing
    Assert-Equal 'nothing was removed' '0' $p.Removed
}

Invoke-Case 'the prune removes the merged worktree and keeps the rest' {
    $r = New-WorktreeRepo
    try {
        $p = Invoke-MergedWorktreePrune -Repo $r.Root -MinIdleHours 0
        Assert-Equal 'one removed' '1' $p.Removed
        Assert-Equal 'its folder is gone' 'False' (Test-Path -LiteralPath $r.Merged)
        Assert-Equal 'the unmerged one is still on disk' 'True' (Test-Path -LiteralPath $r.Unmerged)
        Assert-Equal 'the dirty one too' 'True' (Test-Path -LiteralPath $r.Dirty)
        Assert-Match 'and the kept ones are named' 'unmerged' ($p.Lines -join "`n")
        $listed = (& git -C $r.Root worktree list --porcelain) -join "`n"
        Assert-True 'git no longer lists the removed worktree' ($listed -notmatch '/merged')
    }
    finally { Remove-Item $r.Root -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'prune-build-caches reports worktrees and removes only the merged one with -Apply' {
    $r = New-WorktreeRepo
    $t = New-ScratchTree
    try {
        $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $PrunePath -Root $t.Root -AndroidRepo $r.Root -WorktreeIdleHours 0 2>&1 | Out-String
        Assert-True 'a bare run removes no worktree' (Test-Path -LiteralPath $r.Merged)
        Assert-Match 'but it reports them' '(?i)worktree' $out
        & powershell -NoProfile -ExecutionPolicy Bypass -File $PrunePath -Root $t.Root -AndroidRepo $r.Root -WorktreeIdleHours 0 -Apply 2>&1 | Out-Null
        Assert-Equal '-Apply removes the merged one' 'False' (Test-Path -LiteralPath $r.Merged)
        Assert-Equal 'and keeps the unmerged one' 'True' (Test-Path -LiteralPath $r.Unmerged)
    }
    finally {
        Remove-Item $r.Root -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item $t.Root -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Invoke-Case 'under the floor the guard prunes, reads again, and runs if that freed enough' {
    $script:reads = 0
    $script:pruned = 0
    $read = { $script:reads++; if ($script:pruned -gt 0) { 55 * 1073741824L } else { 5 * 1073741824L } }
    $prune = { $script:pruned++ }
    $v = Get-HealedDiskSpaceVerdict -ReadFree $read -Prune $prune -FloorBytes (15 * $GB) -WarnBytes (40 * $GB)
    Assert-Equal 'the prune ran' '1' $script:pruned
    Assert-Equal 'the tick runs' 'True' $v.Ok
    Assert-Match 'and the log says it healed' '(?i)pruned' $v.Reason
}

Invoke-Case 'a prune that frees too little still refuses, as FAILED' {
    $script:pruned = 0
    $v = Get-HealedDiskSpaceVerdict -ReadFree { 5 * 1073741824L } -Prune { $script:pruned++ } -FloorBytes (15 * $GB) -WarnBytes (40 * $GB)
    Assert-Equal 'the prune was tried' '1' $script:pruned
    Assert-Equal 'the tick does not start' 'False' $v.Ok
    Assert-Match 'and the reason still names the floor' '15 GB' $v.Reason
}

Invoke-Case 'above the floor nothing is pruned' {
    $script:pruned = 0
    $v = Get-HealedDiskSpaceVerdict -ReadFree { 30 * 1073741824L } -Prune { $script:pruned++ } -FloorBytes (15 * $GB) -WarnBytes (40 * $GB)
    Assert-Equal 'no prune on a merely low disk' '0' $script:pruned
    Assert-Equal 'and the tick runs' 'True' $v.Ok
}

$Healed = Find-LoopCommand @('Get-HealedDiskSpaceVerdict')
$WorktreePrune = Find-LoopCommand @('Invoke-MergedWorktreePrune')

Invoke-Case 'the loop heals before it refuses, and prunes merged worktrees every tick' {
    Assert-True 'guard 1c asks the healing verdict' ($null -ne $Healed)
    Assert-True 'the loop prunes merged worktrees' ($null -ne $WorktreePrune)
    if ($Healed) { Assert-Match 'with a prune to run' '-Prune\s+\$pruneUnderFloor' $Healed.Extent.Text }
    $loopText = $Ast.Extent.Text
    Assert-Match 'which is the cache pruner' "\`$prunePath\s*=\s*Join-Path \`$PSScriptRoot 'prune-build-caches\.ps1'" $loopText
    Assert-Match 'run with -Apply' '-File \$prunePath -Apply' $loopText
    # The pruner prints its own RESULT: OK, and the scheduler reads this tick's RESULT line.
    Assert-Match 'whose own RESULT line is kept out of the log' "notmatch '\^\\s\*RESULT:'" $loopText
    if ($WorktreePrune -and $Verdict) {
        Assert-True 'the worktree prune runs before the disk is read' ($WorktreePrune.Extent.StartOffset -lt $Verdict.Extent.StartOffset)
    }
}

# ── And the gate runs this file ───────────────────────────────────────────────────────────────

Invoke-Case 'predeploy runs this test' {
    # The script tests run FIRST in predeploy and seconds long, because what they guard is the
    # scheduled loop that runs everything below them. A test file nothing runs guards nothing.
    $predeploy = Get-Content $PredeployPath -Raw
    Assert-Match 'predeploy.ps1 lists fixall-disk.Tests.ps1' 'fixall-disk\.Tests\.ps1' $predeploy
}

Write-Host ''
if ($script:Checks -lt 25) {
    Write-Host "FAIL: only $($script:Checks) assertion(s) ran - this file is meant to make more" -ForegroundColor Red
    $script:Failures++
}
if ($script:Failures -gt 0) {
    Write-Host "RESULT: FAILED - $($script:Failures) failure(s) in $($script:Ran) case(s)" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: OK - $($script:Ran) case(s), $($script:Checks) assertion(s)" -ForegroundColor Green
exit 0
