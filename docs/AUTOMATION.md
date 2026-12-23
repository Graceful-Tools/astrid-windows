# The task loops

*How work reaches this repo from the Astrid board, and what has to be configured for it to.*

Three paths, two of them the pair astrid-web and astrid-ios run:

| Path | Harness | What it does |
|---|---|---|
| [`scripts/fixall-loop.ps1`](../scripts/fixall-loop.ps1) | Claude Code CLI, on this machine | Every 30 minutes at :10 and :40, works whatever the **Astrid Windows To-do** board has marked *Ready*. **This is the one that runs today** |
| [`.github/workflows/fixall.yml`](../.github/workflows/fixall.yml) | GitHub Copilot | The same queue, on a GitHub runner. **By hand only** — its schedule was removed; see below |
| [`.github/workflows/fixstuff.yml`](../.github/workflows/fixstuff.yml) | GitHub Copilot | Run by hand against one task id |

## The local loop

**Assigning a task to Claude Agent in Astrid starts nothing.** In polling mode Astrid calls out to
no one, by design (astrid-web `docs/AGENT_POLLING_MODE.md`, after the 2026-08-23 retry storm), so
something has to poll. On the Mac that is launchd; here it is Task Scheduler, and the pass it runs
is `scripts/fixall-loop.ps1` — a port of `astrid-web/scripts/fixall-loop.sh` with the same three
guards and the same one-line contract.

```powershell
# install, at :10 and :40 every hour, for the logged-on user, no elevation
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/install-fixall-task.ps1

# prove it, and read what it did
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/install-fixall-task.ps1 -RunNow
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/install-fixall-task.ps1 -Status

# one pass by hand; -DryRun stops before Claude starts
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/fixall-loop.ps1 -DryRun

# stop it again
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/install-fixall-task.ps1 -Uninstall
```

One caveat on the `RESULT:` contract: it holds for every way the loop can end *itself*, including
a watchdog kill. It cannot hold when the loop is killed from outside — `Stop-ScheduledTask`, or
Task Scheduler's own execution limit — because the process tree goes down before the last line is
written. A log entry that ends at `-> /fixall` with no `RESULT:` therefore means somebody stopped
it, and the working-tree lock it held is left behind marked STALE, which the next run reclaims by
liveness rather than by a timeout.

It runs on the **Claude Code CLI subscription, never the Anthropic API**: `claude -p` is the whole
runtime, no API key is read anywhere in that path, and the budget bound is a CLI safety limit
rather than metered spend. The log is `%LOCALAPPDATA%\Astrid\logs\fixall-windows.log`, and its
last line is always exactly one `RESULT:` line — `OK`, `SKIPPED` or `FAILED` — so a glance tells
you what happened. **A skip is the healthy common case:** most ticks have nothing to do.

**But a skip that repeats is a stall, and it files a task** (task `0e0e7017`). From 2026-12-13 to
12-20 the loop ended 356 ticks in a row with `SKIPPED - astrid-core is dirty`, and nothing reached
the board. Now every result is counted
([`scripts/lib/fixall-skipstreak.ps1`](../scripts/lib/fixall-skipstreak.ps1)): the same `SKIPPED`
reason six ticks running (three hours) makes
[`scripts/report-skip-streak.mjs`](../scripts/report-skip-streak.mjs) file one task on this board,
assigned to its owner and titled *The Windows loop keeps skipping: …*, and comment on it once a
day while the streak lasts. The skips that are the loop working as designed — nothing to do, a
person or another loop on the machine, a dry run — are marked idle at their `Finish` call and
neither count nor reset.

**What was dirty, and why it no longer can be.** EnterWorktree makes its worktrees *inside* the
checkout it runs from, so a core task worked from astrid-core leaves
`astrid-core/.claude/worktrees/<name>`. ADEV-818 and ADEV-840 merged and stayed, each with an
untracked gate log; the save step committed them as gitlinks onto a `wip/` branch and guard 2 read
the core as dirty from then on. Now a git repository nested in a checkout is never its work
(`Get-WorkPorcelain` in [`scripts/lib/fixall-cleanup.ps1`](../scripts/lib/fixall-cleanup.ps1): not
dirty to guard 2 or the sweep, never `git add`ed), and every tick removes a worktree under
`astrid-core/.claude/worktrees/` once GitHub says its branch's PR merged **at that worktree's HEAD**
(core squash-merges, so ancestry cannot say) and it holds nothing but `*.log` / `*.stackdump`.

Four guards (1, 1b, 2, 3), cheapest first, because the expensive thing is starting a session at
all:

1. **One session per working tree.** `fixall-session.ts acquire --scheduled`, keyed to this repo's
   git directory, so this tree and astrid-web's never see each other and a dead holder's lock is
   reclaimed by liveness rather than by a timeout. **`--scheduled` is load-bearing:** without it the
   acquire also publishes a machine-wide "someone is working here" and logs *the scheduled /fixall
   loops will stand down until this session exits* — about itself. The loop omitted it until task
   `38a93fca`, so every tick said that, untruthfully, to anyone reading the log.
   - **Guard 1b — stand down while someone is working.** `fixall-pause.ts yield --self-pid`. Guard 1
     is per **working tree**; contention for a machine is per **machine** — on 2026-10-11 three
     concurrent builds drove the 5-minute load average over 890 and turned green tests red on
     timeouts. A tick here runs `npm run predeploy`, which cross-builds ARM64 every run, so it is
     worth standing down. An interactive `acquire` in *any* checkout on this machine stands this
     loop down, and `npm run fixall:pause` (run it from the astrid-web checkout — the state is
     machine-local, `~/.cache/astrid-fixall`) covers work no session knows about, like a manual
     build. An unreadable pause state **runs the tick** and says so: a loop that stalls on a bad
     state file is a worse outage than one run too many. It runs *before* the start-of-tick sweep,
     which commits and comments; standing down after those would be standing down too late. Added
     by task `38a93fca` — before it, nothing could pause this loop.
   - **One unattended run per machine** (task `8f8c8c58`, astrid-web ADEV-450). Right after 1b the
     loop takes `fixall-session.ts acquire --machine`
     ([`scripts/lib/fixall-machine.ps1`](../scripts/lib/fixall-machine.ps1)), so a tick in another
     checkout on this machine skips instead of building alongside this one. Interactive sessions
     never take it. **It is inert while the sibling astrid-web checkout predates ADEV-450**, and the
     tick says so: that script ignores the flag, so sending it would act on the working-tree lock.
   - **Guard 1c — is there room to build?** `Get-DiskSpaceVerdict`
     ([`scripts/lib/fixall-disk.ps1`](../scripts/lib/fixall-disk.ps1)). The 05:10 tick of
     2026-11-13 spent itself reaching `os error 112` three quarters of the way into its first
     build, with **31 MB** free: `target/` was **103 GB** here and **51 GB** in astrid-core, and
     nothing had ever pruned either — `predeploy` builds host debug, host release, both cross
     targets and the shell in Release, and every pin bump leaves another `astrid-core-<hash>` tree
     behind. Under **15 GB** the tick stops; under **40 GB** it runs and warns. **`FAILED`, not
     `SKIPPED`** — a skip is indistinguishable from an empty board, and the machine would go quiet
     for a week. A reading that could not be taken **runs the tick**, like 1b above. It sits before
     the sweep for the same reason 1b does, and a commit onto a full disk is also how a checkout
     gets a corrupt object. Clear it with
     `powershell -File scripts/prune-build-caches.ps1 -Apply` — age-based, so cargo keeps what the
     current build touches; a bare `cargo clean` would cost the next tick a cold build of the whole
     graph. Task `4d9d42e6`.

     **The tick now does that itself before it refuses, and it removes merged Android worktrees
     every time** (task `63bf5a0d`). On 2026-12-09 the loop stood down from 00:10 to 02:10 because
     five merged task worktrees in `astrid-android/.wt/` held **36 GB**, about 9 GB of build output
     each, and the pruner never measured them. So: (a) every tick, before reading the disk, removes
     each astrid-android worktree whose `HEAD` is an ancestor of `origin/main`, that has no
     uncommitted changes and that has not been touched for 2 hours. The rest are kept and named in
     the log. (b) Under the floor the tick runs `prune-build-caches.ps1 -Apply`, which now covers
     those worktrees too, then reads the disk again, and refuses only if that did not free enough.
     The removal uses `core.longpaths` and falls back to a `\\?\` `rmdir`, because
     `git worktree remove` fails there with "Filename too long".
2. **Never clobber work in progress.** A dirty tree, or a `HEAD` that is not `main`, skips — and it
   **names which checkout** stopped the tick, because `astrid-core is dirty` is a different
   instruction to a human than `working tree is dirty`. An interactive session takes no lock, so
   this is the only thing between a tick and your uncommitted work. The
   [start-of-tick sweep](#the-start-of-tick-sweep) runs just before it, since the leftovers it
   clears are exactly what this guard trips on.
3. **Is there any work, or anything unanswered?** `agent-queue-status.ts --board windows --agent
   claude --include-unassigned --require-polling`, which answers three things in one request: the
   **queue** (Ready, due, this mailbox, plus unassigned Ready work — on this board that is the
   hand-off); **attention**, the comments and list chat nobody has answered; and the **lanes**,
   swept first, so a Waiting task whose date arrived counts this tick. A queue that cannot be read
   is a reason to run and let the agent report, never a reason to go quiet.
   See [waking for replies](#waking-for-replies) for the two-phase acknowledgement this guard is
   half of.

### One task per run, and runs chain within a tick

A **run** takes **one** Ready task. `ASTRID_FIXALL_MAX_TASKS`, which the loop exports as `1`, is the
shared contract (`astrid-web/docs/FIXALL_WORKFLOW.md` → *One task per scheduled run*): stop after
that many, push, report, end the run. `RECHECK` / `REVIEW` do not count. An interactive `/fixall`
leaves it unset and drives the queue to empty.

A **tick** may hold several runs (task `2d92bb93`). When a run ends `RESULT: OK` (or `PARTIAL`),
the loop re-reads the queue through the same preflight, spill flags included, and if it offers
another **Ready** task it starts the next run at once instead of idling until the next `:10`/`:40`.
That is the cloud's chaining (`agent-run.yml`, `ASTRID_AGENT_MAX_CHAIN`), and its rule: only Ready
work chains, never an inbox item alone. Each run keeps its own watchdog, budget cap and LONG-RUN
plan, and the tick keeps the working-tree and machine locks between runs, so a tick that fires
mid-chain stands down as it would behind one long run.

The chain stops on the first of: a run ending `FAILED` or `SKIPPED`; the cap, `FIXALL_MAX_CHAIN`
(default `8`; `1` turns chaining off); a guard between runs — disk under the floor, an interactive
session or `npm run fixall:pause`, a dirty checkout; a queue that is unreadable or holds no Ready
task; or a next run whose watchdog would not fit before Task Scheduler's deadline (that deadline
is sized for one long run, not eight ordinary ones). Every run's `RESULT:` line carries
`CHAIN: n/max`, a `CHAIN: stopped after …` line says why it ended, and the tick still ends on exactly
one `RESULT:` line. The decision is `scripts/lib/fixall-chain.ps1`, tested by
`scripts/tests/fixall-chain.Tests.ps1`.

### A task that will not fit one tick

Some tasks cannot be finished in 75 minutes however they are split. Those carry a `LONG-RUN` line
in their description (`astrid-web/docs/FIXALL_WORKFLOW.md` → *Tasks longer than one run*), and
since task `0216d83c` this loop honours it. **The decision is astrid-web's** — how long the flag
asks for, and whether the overnight window is open — in `scripts/lib/long-run.ts`, printed by the
preflight this loop already runs. `scripts/lib/fixall-longrun.ps1` only reads the answer:

| Preflight line | What the loop does with it |
|---|---|
| `RUN-MINUTES: <n>` | raises `-MaxMinutes` to `n` — never lowers it |
| `RUN-LONG: 1` | raises the budget cap to `-LongMaxUsd` (`FIXALL_LONG_MAX_USD`, default `50`) |
| `RUN-TASK: <id>` | exported as `ASTRID_FIXALL_NEXT_TASK` |
| `RUN-DEFER: <ids>` | exported as `ASTRID_FIXALL_DEFER_TASKS` |
| `RUN: <note>` | logged |

The window is `-LongRunWindow` (`FIXALL_LONG_RUN_WINDOW`, default `22-6`), because a tick holds the
working-tree lock for its whole length: an 8-hour run is sixteen ticks in which nothing else on
this board moves, so a long task only *starts* overnight. Outside the window its id is deferred and
the rest of the queue is worked under the ordinary bounds — and a queue holding **nothing but**
deferred work reads as idle, so that tick never starts a session at all. Anything malformed leaves
both bounds exactly alone; the asymmetry is deliberate, since a long task run under a 75-minute
watchdog dies mid-task and a short task given eight hours merely wastes a night.

**The run side owes two things**, and `.claude/commands/fixall.md` is where they are asked for:
take `ASTRID_FIXALL_NEXT_TASK` first, and never take an id listed in `ASTRID_FIXALL_DEFER_TASKS` —
leave those in Ready, untouched and **without comment**, since the loop's log already records the
deferral and a comment every half hour is the churn the flag exists to stop.

`install-fixall-task.ps1 -LongRunMinutes` (default `480`) is the other half, and it is not
optional: Task Scheduler's `ExecutionTimeLimit` is fixed at registration, long before any tick
knows which task it is taking, and a kill by the scheduler runs **none** of the recovery below. So
the deadline is `max(watchdog, long-run ceiling) + recovery`. That weakens the outer guard against
the launcher itself wedging — accepted, because the loop's own watchdog still kills an ordinary
wedged run at 75 minutes, and the alternative is a tick legitimately given eight hours being killed
at 85 with no WIP commit, no `Doing` release and no comment. `-LongRunMinutes 0` opts out.

### Why the bounds are what they are, and what happens when a tick dies

The cap is a count of **tasks**, not of dollars, because the agent cannot see its own remaining
spend until it is nearly gone. On 2026-09-27 three runs in a row started a task they could not
finish — `claude` exits 1 the moment `--max-budget-usd` is hit, wherever it happens to be, and all
three times that was after the code was written and before it was committed, gated, pushed or
reported. The watchdog is 75 minutes for the same reason: one task with a ~10-minute `predeploy`
has to fit inside it.

**A tick that dies no longer wedges the loop.** Guard 2 refuses a dirty tree and a non-`main` HEAD
— rightly, since it cannot tell a died run's leftovers from your work in progress. The loop can:
it holds the lock and its child is gone, so on every ending it runs `Save-UnfinishedWork`
(`scripts/lib/fixall-cleanup.ps1`), which

- commits whatever is uncommitted as `wip: … UNFINISHED, UNVERIFIED`, with `--no-verify` because
  the work has passed no gate and a hook would only put us back where we started;
- puts it on the task's own branch — or a fresh `wip/fixall-windows-…` branch if the run dirtied
  `main` or a detached `HEAD`, so a died run can never commit to `main`;
- pushes the branch so the work is reviewable, and returns the checkout to `main`;
- and names the branch in the `RESULT:` line.

It does this for a **clean** task branch too: `95c7a68f` was committed and then died before it
could push or merge, and sat invisible for eleven ticks. Before any of this, `8aa5732c` cost
seventeen ticks and 8½ hours.

**So a branch whose tip reads `wip: … UNFINISHED, UNVERIFIED` is a resume point** — check it out
and continue from it rather than starting over. It is not verified and must never be shipped.

**The loop also reports on the board.** A died run cannot write its own completion comment, so the
loop comments the failure and the branch on the task the run had taken. It learns which task that
was from `ASTRID_FIXALL_TASK_FILE`: the loop hands the run a path, and the run writes the id there
as it takes the task. Not list chat — that needs a board id, and this board's is deliberately
nowhere in this repo. Not the pre-run queue either, which holds candidates rather than the choice;
a note on the wrong task is worse than none, so with no task file the loop stays quiet.

**Finished work goes to Testing, never to Done** (Jon, 2026-12-10; the rule is astrid-web's
`docs/FIXALL_WORKFLOW.md` → *Work on `main` moves to Testing; only a person moves it to Done*, web
ADEV-783; task `4a33895d`). Once a task is merged into `main`, the gate is green on the merged tree
and `main` is pushed, the run calls `node scripts/land-to-testing.mjs <taskId> --sha <main sha>`.
That moves the task to Testing, removes it as a blocker of every open task waiting on it (which
wakes them), and comments the sha once. It completes only the two exceptions the rule names: a
repeating task, and one closed as not done. A Windows push reaches nobody until a release, which is
manual, so there is no later "it is live" step for the loop: the task waits in Testing until a
person moves it to Done. The loop's after-run release touches Doing only, so it leaves a Testing
task alone. `scripts/tests/land-to-testing.test.mjs` pins the move, and it also scans `scripts/` and
`.claude/commands/` so that nothing else here gains a way to complete a task.

### The start-of-tick sweep

**A cleanup that only runs at death is the wrong shape.** Everything above happens *after* the
`claude` child exits, inside the loop — so a kill that takes the PowerShell process down reaches
none of it. On 2026-09-29 the 06:10 tick took a core task, worked in `../astrid-core` for about ten
minutes and was interrupted (`LastTaskResult 3221225786` = `STATUS_CONTROL_C_EXIT`). It wrote no
`RESULT:` line, made no WIP commit and left no comment; the `finally` that releases the lock is the
only thing PowerShell guarantees on a kill.

And **nothing looked at `astrid-core`.** Guard 2 and the save both read `$RepoRoot` only, so the
Windows tree was clean on `main`, guard 2 passed, and every tick for the next four days reported
`SKIPPED - nothing to do` while 449 uncommitted lines for a task in `Doing` sat in the other
checkout. The asymmetry is the sting: CLAUDE.md sends a task whose fix is a rule, a service, the
Outbox or sync *into* the core, so the checkout nothing checked is the one most likely to hold a
died run's work.

So `Invoke-StartOfTickSweep` (`scripts/lib/fixall-sweep.ps1`) runs at the **start** of a tick,
after guard 1 takes the lock and before guard 2 decides anything, over **both checkouts**. It
survives `kill -9`, a reboot and a closed console, because none of it depends on the dying process
doing anything. It delegates the commit, the push and the unwind to the same `Save-UnfinishedWork`,
and adds only the decision of whether and where.

**Dirty is not the same as stranded,** and that is the whole design. Acting on dirtiness alone would
trade this bug for a worse one, twice over: in this repo guard 2 exists *because* a dirty tree
cannot be told apart from your uncommitted work or a `/fixstuff` session, and `../astrid-core` is a
plain clone shared with the other repos' loops rather than a `git worktree`, where `git add -A` can
swallow a live run's files. So a checkout is swept only when it has work **and is quiet**:

- no **live** `fixall-session` holder (a *stale* holder is the died run itself, and must not protect
  its own remains), and
- nothing touched for `FIXALL_QUIET_MINUTES` — **30** by default, one whole tick interval. "Quiet
  for longer than a tick" is the rule; a long model turn or a `cargo build` is minutes, not thirty,
  and the real incident sat for four days. The asymmetry picks the default: sweeping a live run
  costs work nobody can get back, while waiting costs one skipped tick that says why.

A checkout with work that is *not* quiet is reported, and guard 2 then skips the tick naming it.

**The core is pushed but never returned to `main`.** Pushing a branch touches neither the HEAD nor
the working tree of a shared clone; `git checkout main` moves both, for every run in there — on
2026-09-27 that was nearly another run's work. Which is also why a core sitting on a branch is not a
reason to skip: it is the state the sweep itself leaves behind.

**A surviving task file is how a tick knows to look.** `ASTRID_FIXALL_TASK_FILE` is
`task-<worker>-<pid>.txt` and the loop deletes it in its `finally`, so a file that outlives its pid
means a run ended without writing a `RESULT:` line. The sweep reads the id, reports the stranded run
on that task — whether or not any code was left behind, because a task in `Doing` with nobody on it
is worth saying either way — and clears the file so no later tick re-reports it. Its own file and
any whose pid is still running are left alone.

### Claim leases and the heartbeat sidecar (task `cbab533d`)

Since astrid-web ADEV-449 (PR #1123) every claim carries a 15-minute lease. The loop starts
astrid-web's `scripts/heartbeat-held-claims.ts --loop --until-pid <loop pid>` just before the
`claude` child, on the board id the preflight resolved by name, and stops it (with its `node` child)
in the `finally`. A long task keeps its claim; a hard-killed loop stops renewing, so its task
returns to Ready by lease expiry rather than after three hours. `scripts/lib/fixall-heartbeat.ps1`.

**One sidecar per board the tick may work** (task `4b03915e`): the script reads only the board in
`--list`, so a spilled Web or Android claim under a Windows-only sidecar lapsed mid-run. The spill
board ids come from the preflight artifact (`snapshot.spill.boards`), and a chained run adds a
sidecar for any board its own queue names for the first time. Each renews only the ids in this
tick's claims file.

The 180-minute stale-`Doing` board sweep now runs **only while the sibling astrid-web checkout
predates leases** (no `scripts/lib/heartbeat-loop.ts`). Before ADEV-449 nothing else returns a
claim that is in no claims file; after it, the lease does. The after-run release of this run's own
claims is unchanged. No worker id is passed: `claim-fixall-task.ts` takes none (ADEV-448).

### Where that state lives, and why it is not in `%TEMP%`

Three records are read by a **later** tick rather than by the tick that writes them: the wake
journal, `ASTRID_FIXALL_TASK_FILE`, and `ASTRID_FIXALL_CLAIMS_FILE` — the claims record being the
only evidence anywhere of which tasks a killed run left in `Doing`, since the queue never takes
`Doing` on purpose. All three sit in `%LOCALAPPDATA%\Astrid\state\fixall-windows`, beside the log,
and `Get-FixallStateDir` is the one function that says so.

They were in `%TEMP%`, which is **swept by Windows** housekeeping and by every disk-cleanup run. A
claims record deleted between two ticks strands its tasks permanently and invisibly: that is what
`f8dfc84e` cost, sitting in `Doing` from 01:25 on 2026-10-18 until a human released it by hand.

A durable directory is shared, though — one per user, for every checkout on the machine, where
`%TEMP%` at least turned over — and a pid is not unique across checkouts. So each record's name
carries a **worker scope**, a short digest of the checkout's own path (`Get-FixallWorkerScope`), and
a scan takes only its own worker's records: a release runs with `--repo` pointed at the sweeping
checkout, so another worktree's record released from this one would name branches from the wrong
repository. Another worker sweeps its own, and nothing deletes a record it does not own.

**The pre-move `%TEMP%` records are drained, not abandoned.** Both start-of-tick passes search the
durable directory *and* `%TEMP%`, match the old `astrid-fixall-windows-{task,claims}-<pid>.txt`
naming as well, and act on it identically. A legacy record carries no scope, so it is drained
whatever this worker's is — which is what the behaviour was before scoping existed. Without the
drain, the tick that moved the location would make every record written before it invisible, which
is the stranding these records exist to prevent.

Whatever the sweep did is appended to this tick's `RESULT:` line. A recovery nobody can see is as
good as the four days of `SKIPPED - nothing to do` it exists to end.

**What the local loop needs on the machine:** the astrid-web checkout beside this one with
`npm ci` run (its `tsx`, its `.env.local`, its OAuth pair), the **astrid-core checkout beside this
one**, the `claude` CLI on `PATH`, and `.claude/settings.json` — committed here, because a
scheduled run has no terminal to answer a permission prompt in, and `--permission-mode acceptEdits`
pre-approves file edits only. Without those grants the run can read the board and change nothing.

**Both sibling checkouts are passed to the session with `--add-dir`, and neither is optional in
practice.** A Claude Code session can open only the directories it was given: astrid-web because
with no astrid MCP server registered its OAuth scripts are the only path to the board, and
astrid-core because that is where a rule, a service, the Outbox and sync live — so a run without it
cannot fix a core-side task, and cannot even *read* the core to decide whether the fix belongs
there. The cargo git checkout under `~/.cargo` is no substitute; it is outside the allowed
directories too. A missing astrid-core only warns rather than failing the tick, since a shell-only
task is still workable, but the warning is loud: on 2026-09-26 all four Ready tasks turned out to
bottom out in core rules and the run could not read one line of them.

## Waking for replies

Until task `18ba8c2e` this loop could not see its inbox. Guard 3 asked `ready-tasks.ts windows
--json`, which answers Ready plus lane work and nothing else, so a comment on a task the loop had
moved to `Doing` — or on one it had finished — woke no tick, ever. The reason the loop's own header
gave was true when it was written: `agent-queue-status.ts` needed a **list id**, and this board's id
is deliberately nowhere in this repo. AWTD-1383 retired it. That script now resolves `--board
windows` by name through `lib/board-by-name.ts`, refusing a duplicate name rather than taking the
first match, so the richer preflight is reachable without an id.

**Waking is two-phase, and both halves matter.**

* **Before the run,** the preflight runs with `--no-write-seen` and writes a version-1 `--output`
  artifact. The wake keys are taken out of that artifact **verbatim** — never recomputed when the
  run ends, because by then the run has answered things, and the difference between the two sets is
  exactly the items that would be muted without anyone having looked at them. An artifact of some
  other version is refused rather than guessed at: the exit code still decides whether to run, but
  no keys are taken from a document whose shape we do not know.
* **After it,** `--mark-seen --seen-keys-file` records exactly those keys, with `--failed` when the
  run died so each key takes a strike and is muted only at `MAX_FAILED_ATTEMPTS`. A file, not an
  argument, because PowerShell 5.1 loses the quotes on a JSON array handed to a native command.

Between the two is a watchdog, a budget cap and a scheduler deadline, any of which can take the tick
down — so the keys go to a **journal** first, under `%LOCALAPPDATA%\Astrid\state\fixall-windows`
rather than `%TEMP%`, since a journal is by definition read by a *later* tick. A tick that finds a
journal whose owning process is gone replays it as the failed run it was; a journal whose owner is
still alive belongs to somebody's live tick and is left strictly alone. **An acknowledgement that
could not be delivered keeps its journal** — the next tick is the retry, and a journal dropped on a
failed delivery is an item muted that nobody ever saw.

The decisions live in `scripts/lib/fixall-wake.ps1` behind injected closures, because the loop
itself cannot run inside the gate; `scripts/tests/fixall-wake.Tests.ps1` exercises them against
scratch files and asserts the loop's **wiring** over the parsed AST.

The task and claims records are durable and checkout-scoped as of task `18ba8c2e`; see *Where that
state lives* above. `.claude/commands/fixall.md` now carries the ordinary instruction to claim
atomically, corrected under task `40e9f77f` and held there by
`scripts/tests/fixall-loop-cleanup.Tests.ps1`, which reads the command file as text and fails the
gate if either half of the old prohibition comes back. That correction needed an interactive
session — nothing under `.claude/` is writable from a scheduled run, which is why the paragraph
outlived by ten days the server fix it described.

## The Copilot path is switched off

`fixall.yml` has failed on every scheduled tick since it was written — about seven seconds in, at
the astrid-web checkout — because the four repository secrets in the table below were never added.
Nothing was lost: the Copilot path has never run, and the local Claude loop above now covers the
board.

**The schedule was removed on 2026-09-26** (Jon), leaving `workflow_dispatch` so the workflow is
still runnable by hand. A schedule that has never once succeeded is a failure notification every
half hour for a path nobody is using, and the board is covered by the local Claude loop above.

To put it back: add the four secrets **first**, then restore the `schedule:` block — the cron line
it used is kept in a comment there, already interleaved with the other loops' clock minutes.

The atomic claim that path depends on now works for this board: `claim-fixall-task.ts` POSTs to
`astrid.cc`, and that allowlist (`astrid-web/lib/fixall-claim.ts`,
`DEFAULT_FIXALL_CLAIM_BOARD_IDS`) has named the Windows board alongside web and iOS since
2026-10-18 — task `db965bb1` on the Astrid Web board, deployed and verified. So a
`CLAIM_CONFLICT` here now means what it means everywhere else, a peer session got there first,
and not the old permanent refusal.

## The queue is astrid-web's, on purpose

No path here decides which tasks are ready. All of them call astrid-web's task
tooling — `scripts/ready-tasks.ts windows`, `scripts/claim-fixall-task.ts`,
`scripts/post-session-link.ts`.

A second implementation of "which tasks are ready" would drift from the other two repos, and the
drift would be silent: a queue that is wrong looks exactly like a quiet day. So there is one
implementation and three boards, and `windows` is a board that repo knows about
(`lib/ready-queue-scope.ts`). A board name it does not recognise is rejected rather than widened
to the whole account.

**The board is resolved by name, never by id.** An id is account data, and a hardcoded one fails
by returning an empty list — which reads exactly like "nothing to do". This is why no list id
belongs in any environment file here.

## Ready is a field, not a list

`Task.statusRole` carries the status. It used to be membership in a `listType: 'status'` list, and
reading the old lists left the queue a shadow of the real state: a task marked Ready in the app
never appeared, and one that had moved on stayed queued. The shared script reads the field.

## The gate runs before any task is handed over

Both workflows run `npm run predeploy` first — the whole gate, not a subset. An agent handed a task
on a red `main` spends its run working out that the breakage was not its own.

## What has to be configured

Repository secrets, in **Settings → Secrets and variables → Actions**:

| Secret | Used by | What it is |
|---|---|---|
| `ASTRID_OAUTH_CLIENT_ID` | fixall | Reads the board. Client-credentials pair from the Astrid account |
| `ASTRID_OAUTH_CLIENT_SECRET` | fixall | The other half of the pair |
| `ASTRID_MCP_TOKEN` | both | Triggers the coding agent. Without it the trigger step fails loudly rather than passing vacuously |
| `ASTRID_WEB_READ_TOKEN` | both | Checks out astrid-web for the task tooling. Already used by `ci.yml` for the contract fixtures — a fine-grained PAT with Contents: read |
| `ASTRID_WEBHOOK_URL` | both | Optional. Defaults to `https://astrid.cc` |

There is **no `.env.local` in this repo, and none is needed.** The scripts that read one run from
the astrid-web checkout and load astrid-web's; in CI the values come from the secrets above. If
`ready-tasks.ts` reports `invalid_client` when run locally, the OAuth pair in astrid-web's
`.env.local` has been rotated or revoked — renew it there, not here.

### The local loop pushes as the coder app, never as Jon (task `fa8fcd84`)

Before every run, `fixall-loop.ps1` mints a one-hour **Astrid Agent Coder** installation token
(`scripts/lib/fixall-identity.ps1`, through astrid-web's `scripts/agent-gh-token.ps1`). It is
scoped to astrid-windows, astrid-core, astrid-web and astrid-android, the repos a run here may push.
The session gets:
- `GH_TOKEN`, so `gh pr create` is authored by `app/astrid-agent-coder`
- its own `GH_CONFIG_DIR` (`~/.config/astrid-agent-gh`), so Jon's `gh auth` is never read
- `GIT_CONFIG_PARAMETERS`, which clears every inherited credential helper (Git Credential Manager
  holds Jon) and sets the token script as the github.com helper, so `git push` mints on demand
- `GIT_AUTHOR_*` and `GIT_COMMITTER_*` as `Astrid Agent (claude-code)` /
  `agent-claude-code@astrid.cc` (task `84cdfa06`). The token decides who *pushes*; git takes the
  *author* from `user.email`, which here is Jon's personal address, so before this every loop commit
  carried it. The environment beats every git config, and an interactive session never sees it.

The trio `GIT_CONFIG_COUNT`/`KEY_n`/`VALUE_n` does not work from PowerShell. The empty value that
clears the helpers would be an empty variable, PowerShell deletes those on assignment, and git then
refuses to run at all. Personal `GITHUB_TOKEN` variables are dropped. **Without a token the tick ends
`RESULT: FAILED`** rather than push as a person, the same rule as the Mac loop. The `IDENTITY:`
line in the log says who the run pushed as.

The key is stored once per machine, in Credential Manager, from the .pem GitHub generates for the
app. It's stored as UTF-8, because as UTF-16 it exceeds Credential Manager's 2,560-byte cap
(astrid-web ADEV-651):

```powershell
pwsh ../astrid-web/scripts/agent-gh-token.ps1 -StoreKey <app.pem> -AppId 6074308
pwsh ../astrid-web/scripts/agent-gh-token.ps1 -Check -Repos astrid-windows,astrid-android,astrid-core
```

### One CONSUMERS pin PR on astrid-core, landed by the ship bot (task `84cdfa06`)

A pin bump also moves this app's row in astrid-core's `CONSUMERS.md`, and core's `main` takes it
only through a PR. Put it up with:

```bash
node scripts/consumers-pin.mjs <new core sha> --task <windows task id>   # --dry-run prints the plan
```

It rebuilds the row change on a fresh `origin/main` with git plumbing under a private index (the
shared core checkout is untouched), force-pushes it to the one branch `consumers/astrid-windows-core`,
updates the open PR there or opens it, and names every other open `CONSUMERS: astrid-windows/core`
PR as `SUPERSEDED`. If `main` already pins the sha it pushes nothing. `--close-superseded` closes
those PRs and deletes their branches. Closing is opt-in because a session that isn't allowed
`gh pr close` must not close PRs through this script either. A scheduled run isn't allowed it, so it
names the PRs in its report instead. Because the script never opens a second PR, only PRs from
before it existed can be superseded.

Before this, each bump opened its own PR off a `main` that had not taken the last one, so each
conflicted with the one before and none landed: five were open on 2026-12-07 and the row was 29 hours
stale. **The branch is deliberately not under `agent/`.** astrid-web's ship bot
(`land-and-deploy.ts`, ADEV-482 `routineCorePullRequest`) lands a same-repo, CONSUMERS.md-only PR
once CI and the `consumer pins` check are green, with no board handoff. An `agent/` branch instead
waits for an `AWAITING-MERGE` handoff on an Astrid Web task, which a Windows task never has, so the
ship bot held #196, #198 and #212 as "cloud handoff is absent" for ever. The script is node so a
scheduled session can run it: nested PowerShell is refused there. Its tests are
`scripts/tests/consumers-pin.test.mjs`, run by predeploy.

## Runners

The local loop runs on this machine, as the logged-on user, at Limited run level — no elevation,
because the Claude CLI reads the user's own credentials and settings. Three Task Scheduler settings
are load-bearing on a laptop, and each is a way the loop would otherwise go quiet while looking
installed and healthy: `AllowStartIfOnBatteries` and `DontStopIfGoingOnBatteries` (a task without
them does not run unplugged), `StartWhenAvailable` (a tick missed while asleep runs once on wake),
and `MultipleInstances = IgnoreNew` with an execution limit **derived from** the loop's own watchdog
(one wedged run must not stack copies, nor outlive its watchdog).

That limit was a literal 55 minutes against a 75-minute watchdog until task `18ba8c2e`, so Task
Scheduler killed every long tick twenty minutes *early* — and a scheduler kill runs none of the
loop's recovery: no WIP commit, no `Doing` release, no wake acknowledgement, no comment on the task
it had taken. Two independently-defaulted numbers is how they drifted apart, so there is now one:
`install-fixall-task.ps1 -WatchdogMinutes` is forwarded to the loop as `-MaxMinutes` **and** is what
the deadline is computed from, plus `-RecoveryMinutes` of headroom for the loop to clean up after
its own watchdog fires. Both are `ValidateRange`d, because neither failure is visible from outside.

#### The registration drifts from the repo, and each tick says so

Fixing that arithmetic changed nothing on this machine for seventeen days, because **a scheduled
task is registered, not read from the repo**: the installer has to be re-run before an edit to it
reaches anything. On 2026-11-14 the entry still read `PT55M` with no `-MaxMinutes` at all, while the
installer in the same checkout would by then compute `max(75, 480) + 10 = 490` — `0216d83c` having
meanwhile landed LONG-RUN support, which gave the gap teeth it did not have when it was written: a
tick legitimately granted eight hours, stopped at fifty-five minutes.

So `scripts/lib/fixall-schedule.ps1` is now the one place the deadline and the loop's argument
string are computed — the installer builds both from it rather than inline — and it can read the
registered entry back. Each tick compares the two and prints one line when they disagree, naming
the deadline, the `-MaxMinutes` the loop is actually handed, the checkout the entry starts, and the
command that fixes all three. `install-fixall-task.ps1 -Status` answers the same question on
demand. It is a **warning and never a stop**: the tick runs fine, it is only bounded wrongly, and a
guard that stopped on it would turn a cosmetic gap into a machine that went quiet. An unreadable or
absent registration — a loop started by hand with `-Force` — says nothing at all.

The GitHub paths use GitHub-hosted `windows-latest`, the same as `ci.yml`. The iOS loops use
self-hosted runners because Xcode has to be there.

### Spill: other boards' work when the Windows board is idle

Since astrid-web ADEV-452 the queue can offer an idle machine Ready work that has waited on a later
board and fits what the machine can do. The loop asks for it with `--spill-board web --capabilities
windows,node,cargo` (task fe3e13a9). The server decides what spills; core work never spills onto or
off the Windows board.

The loop asks only when all three hold, and logs a `SPILL:` line each tick saying which one does not:

- astrid-web's `.env.local` holds **no server secret**: no `*_PROD`, `VERCEL_*`, `NEON_API_KEY` or
  `*PRIVATE_KEY`, and also no `*_SECRET`, `*_TOKEN`, `*_API_KEY`, `ENCRYPTION_KEY`, or any
  `DATABASE_URL*` whose host is not this machine. Names only; values are never read into the log.
  The one secret allowed is the board login, `ASTRID_OAUTH_CLIENT_SECRET`. A spilled Web task is
  worked unattended in that checkout, and an unattended run beside production credentials is what
  astrid-web ADEV-382 exists to prevent. The guard used to check only the production-named families.
  On 2026-12-06 it read "dev-only" while the file still held an encryption key, a blob-store write
  token, an npm publish token, model API keys and the hosted staging database (task fa8fcd84).
  Those were removed that day. The file now holds the board login, public ids and localhost URLs.
- that checkout knows `--spill-board` (astrid-web d24d236b). Its CLI refuses an unknown option,
  which the preflight would read as "could not tell" on every tick.
- `ASTRID_FIXALL_SPILL` is not `0`.

The loop hands the boards to `/fixall` as `ASTRID_FIXALL_SPILL_BOARDS`. `/fixall` then works a
spilled Web task in a worktree of astrid-web, by astrid-web's own workflow, never in the shared
checkout the loop is running.

**The Android board joins after Web once its toolchain is here** (task 60a3af1f). Jon made this PC
the Android worker on 2026-12-06 ("use this PC instead", over a cloud environment for 6d965b67).
When `scripts/android-toolchain.ps1 -Status` passes, the loop asks with `--spill-board web
--spill-board android --capabilities windows,node,cargo,android` and passes `--add-dir` on the
`astrid-android` checkout beside this repo. Until then the `SPILL:` line names what is missing. The
check needs an **x64** JDK 21, because Robolectric has no Windows-ARM64 runtime. It also needs CI's
SDK list (cmdline-tools, platform-tools, `platforms;android-37.0`, `build-tools;36.0.0`,
`ndk;27.2.12479018`), the Rust targets `aarch64-linux-android`, `x86_64-linux-android` and
`x86_64-pc-windows-msvc`, `cargo-ndk`, `cargo-deny`, and the checkout. The root defaults to the
spike's `%LOCALAPPDATA%\astrid-android-spike\`, and `ASTRID_ANDROID_TOOLCHAIN` overrides it.

**`scripts/android-toolchain.ps1 -Install` lays out whatever `-Status` finds missing** (task
c2b5fa83), so a rebuilt machine or a wiped root gets back to Ready with one command. Every archive
is pinned by URL and SHA-256 in `scripts/lib/android-toolchain.ps1` (Temurin 21.0.13.1+2 x64,
cmdline-tools 19.0, prebuilt cargo-deny 0.22.3), and a mismatch is deleted rather than unpacked.
sdkmanager installs the SDK list, `rustup target add` the targets, `cargo install cargo-ndk --locked
--version 4.1.2` the NDK helper, and the checkout is cloned with `core.autocrlf=false` until
astrid-android has a `.gitattributes`. User scope only; nothing touches PATH or the registry. A piece
already present is skipped, so it is safe to re-run, and `-Install -DryRun` prints the plan without
changing anything. The emulator and its system image are not in it; they belong with the
instrumented tests.

A spilled Android task is worked in a worktree of that checkout by astrid-android's own workflow,
with a branch named after the task's identifier and a PR that is never merged by the loop. Because
`-Install` touches no PATH, the loop hands that session `JAVA_HOME` (the x64 JDK), `ANDROID_HOME`,
`ANDROID_SDK_ROOT`, `ANDROID_NDK_HOME` and `GRADLE_USER_HOME` (`Get-AndroidToolchainEnv`) in its
own environment when Android spill is on. `.claude/commands/fixall.md` tells the session the rest:
claim on the Android list by id, run the gate with `bash scripts/predeploy.sh`, and compare against
`origin/main`'s 6 known failures until `392f1505` lands.

### No self-hosted runner, by decision

**Decided (Jon, 2026-12-05, task `fa8fcd84`): this device does not run a self-hosted Actions
runner.** Everything in `ci.yml` runs on GitHub-hosted runners and is right to: fmt, clippy, the FFI
tests, the ARM64 cross-build and the shell build all answer to a compiler, and a hosted runner has
one. What a hosted runner lacks is a desktop session, so the UI smoke suite
(`app/Astrid.App.UITests`, which drives the built app) runs only locally, via
`npm run predeploy:full`, and the fixall loop runs it when a change needs it.

The reason is the keys. A self-hosted runner executes whatever a workflow file says, as the
logged-on user, so anything reachable from that profile is reachable from any change to
`.github/workflows`. On this device that includes astrid-web's `.env.local`, about fifty entries
with production database, deploy and signing secrets. A runner would need those split away first,
and the one job it would run is a suite this device already runs locally.

If that changes, the registration steps (an ARM64 runner package, the `astrid-windows` label, an
elevated service install) are in this file's history at `563aa51`. Point a job at
`[self-hosted, astrid-windows]` only once the runners API lists one `online`: a job written against
a label no runner carries does not fail, it queues forever.

The shell is set to `bash` once at the top of each file rather than on every step: the task tooling
is the same bash the other two repos run, and a Windows runner defaults to PowerShell.

## Two deliberate differences from the iOS loops

- **astrid-web is checked out at its default branch, not a pinned commit.** The Windows board is
  newer than the commit the iOS loop pins, so a pinned checkout fails with "Unknown board". Pin one
  here once this repo's loop has a contract of its own worth freezing.
- **`post-session-link.ts` runs from the astrid-web checkout.** The iOS workflow calls it from its
  own repo, where the script does not exist, so the step can only ever print its warning.
