Check the **Ready** list on the Astrid Windows To-do and autonomously work every task on it to completion. Designed to be safe to re-run on a schedule.

## Take the working-tree lock first — before you read the queue

**This is step one, ahead of the queue, the board and every other thing in this file:**

```
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/fixall-session.ps1 acquire
```

- **Exit `0` — the tree is yours.** Carry on.
- **Exit `2` — another live session is already running `/fixall` in this checkout. Stop, say so,
  and do not read the queue.** Parallel runs are good; sharing a checkout is not. Start again from
  your own worktree if you need to run anyway.
- **Exit `1`** — the lock could not be consulted (usually no `astrid-web` beside this repo). Say
  so and stop; do not proceed unprotected.

Release it when the run ends: the same script with `release`. `status` says who holds the tree and
whether they are still alive.

**If `ASTRID_FIXALL_LOCK_HELD=1`, the scheduled loop that started you already holds the lock** —
the helper detects this and no-ops, so just run it and carry on. Never acquire or release the lock
by hand in that case: the loop holds it under a pid you cannot see, and releasing it mid-tick
invites the next tick into this checkout.

**Why this exists.** The lock is `astrid-web/scripts/fixall-session.ts`, the one shared
implementation, keyed on process liveness rather than a timeout — a run may legitimately sit on a
hard task for an hour, and a lock that expires under a working session is worse than no lock. The
wrapper exists because calling it directly goes wrong here in two silent ways: it keys the lock on
the **current directory's** git dir, so running it from `../astrid-web` locks the wrong repository
while printing `Acquired`, and `$PPID` is `1` in this harness's Bash tool rather than the session,
so the lock would name a meaningless process. **Do not pass `$PPID` on this machine.**

An interactive acquire also stands down every scheduled loop on the machine until the session
exits, which is what keeps the `:10` and `:40` ticks out of your way. A `Ready` → `Doing` claim is
not a substitute: it claims a **task**, and says nothing about which **working tree** is being
edited. On 2026-11-13/14 two runs here interleaved their branches and merges, and one got a green
`predeploy` on a tree that no longer existed — `HEAD` moved under the gate while it ran, so the
files the tests read were not the files it reported on (task `f7ee5e57`).

## Goal

**Drive the Ready list to empty — and clear `RECHECK` / `REVIEW`.** This does not ask which
task to work on — it takes them in priority order and keeps going until nothing is left. The
queue script also sweeps the board's lanes honest (dated Ready work parks in Waiting; met
conditions promote back) and may print `RECHECK` (re-verify an external condition, then promote
or bump its date) and `REVIEW` (Waiting with no recorded condition — give it one or hand it
back) sections: those are part of the run, not commentary. It stops on its own when all three
are clear, so a scheduled re-run that finds nothing is a no-op, not busywork.

**When `ASTRID_FIXALL_TASK_FILE` is set, write the task's id to that path as you take it** (one
line, overwriting). It is how the loop knows which task to report on if this run dies before it
can report for itself — there is no other way for it to tell, and a note on the wrong task is
worse than none.

**If `ASTRID_FIXALL_MAX_TASKS` is set, stop after working that many Ready tasks**, and say so.
`scripts/fixall-loop.ps1` sets it to `1`. `RECHECK` / `REVIEW` do not count toward it.

**`ASTRID_FIXALL_NEXT_TASK` and `ASTRID_FIXALL_DEFER_TASKS` are not advice.** The loop sized this
tick's watchdog and budget for a specific task before starting you, from astrid-web's answer about
the `LONG-RUN` flag (FIXALL_WORKFLOW.md → *Tasks longer than one run*). So:

- `ASTRID_FIXALL_NEXT_TASK` — take that id FIRST, ahead of the queue's own order. The bounds you
  are running under were chosen for it.
- `ASTRID_FIXALL_DEFER_TASKS` — a comma-separated list of ids you must **not** take this tick, even
  though the queue still shows them. They are flagged `LONG-RUN` and the window is shut; a tick
  that takes one anyway is working an eight-hour task under a 75-minute watchdog, which dies
  mid-task and runs none of the recovery. Leave them in Ready, untouched and **without comment** —
  the loop's log already records the deferral, and a comment every half hour is the churn the flag
  exists to stop.

Both are empty when the loop had no plan, which is the ordinary case.

**A branch whose tip reads `wip: … UNFINISHED, UNVERIFIED` is a resume point** — check it out and
continue from it rather than starting over. It has passed no gate; never treat it as done.

## The workflow itself is shared

**Read [`../astrid-web/docs/FIXALL_WORKFLOW.md`](../../../astrid-web/docs/FIXALL_WORKFLOW.md)
— it is the canonical description** of the queue (board ∩ Ready ∩ assignee ∩ due date), the
board etiquette (`Doing` / `Waiting` / handing back), the per-task loop (strategy comment →
branch → RED-GREEN TDD → gates → report), filing the other repo's half, and re-checking after
every task.

That file is shared with astrid-web and astrid-ios because it is one workflow, not three. This
file holds only what is different **here**.

## Finding the board

**The Windows board is resolved by name, never by a hardcoded id** — see
[docs/AUTOMATION.md](../../docs/AUTOMATION.md). A stale id fails by returning an empty list,
which reads exactly like a quiet day. So look it up each run:

```
get_lists {}                       → find the list named "Astrid Windows To-do", take its id
get_agent_queue { agent: "claude", listId: <that id> }
```

Pull the queue with the identity of the harness that is actually running this command:

```bash
# Claude Code
get_agent_queue { agent: "claude", listId: <Astrid Windows To-do id> }

# GitHub Copilot CLI / Copilot app
get_agent_queue { agent: "copilot", listId: <Astrid Windows To-do id> }

# Queue debugging only (never use the DB). There is no .env.local in this repo; the script
# runs from the astrid-web checkout and loads that repo's:
#   cd ../astrid-web && npx tsx scripts/ready-tasks.ts windows --harness claude-code
#   cd ../astrid-web && npx tsx scripts/ready-tasks.ts windows --harness github-copilot
```

`agent` never defaults: identify the current runtime, then pass its matching mailbox. Copilot
must not poll Claude's assignments, and Claude Code must not poll Copilot's. Only tasks assigned
to that selected identity are returned; unassigned Ready tasks are someone's untriaged note.

If the MCP tools are not loaded, they are deferred — load them with
`ToolSearch "select:mcp__astrid__get_lists,mcp__astrid__get_agent_queue,mcp__astrid__get_task,mcp__astrid__get_task_comments,mcp__astrid__add_comment,mcp__astrid__update_task,mcp__astrid__create_task"`.
If only `mcp__astrid__authenticate` exists, the server needs OAuth: call it, give Jon the URL,
and stop until he has authorised — do not fall back to the database.

## Work from other boards when this one is idle (spill)

**When `ASTRID_FIXALL_SPILL_BOARDS` is set** (the scheduled loop sets it, to `web`, once this machine
is dev-only, and to `web,android` once the Android toolchain is here; tasks fe3e13a9, c2b5fa83), read the queue the way the loop's preflight did, so you see what woke
you:

```
cd ../astrid-web && npx tsx scripts/agent-queue-status.ts --agent claude --board windows \
  --include-unassigned --spill-board web --capabilities windows,node,cargo --json
```

Home work always comes first; the server offers a Web task only when the Windows board is idle and
the task has waited. An item whose `board.home` is **false** is astrid-web's work, so:

- **Work it in astrid-web, by astrid-web's own workflow** (`docs/FIXALL_WEB.md`): claim it with
  `npx tsx scripts/claim-fixall-task.ts <id> ready --agent claude`, then branch, RED test, its gate,
  push, and open a PR. Never merge it yourself, and never put it in this repo.
- **Use a worktree, never the `../astrid-web` checkout itself:**
  `git worktree add ../astrid-web-wt-<id> -b agent/claude-code/<IDENTIFIER>-<slug> origin/main`. The
  loop runs that checkout's scripts while you work, so moving its HEAD breaks the tick you are part of.
- **Name every agent branch for the claimed task's identifier** (ADEV-nnn, AWTD-nnn), never a uuid prefix or a parent
  task's key: web, core and android alike. The ship bot reads the task a branch names and lands only
  `agent/claude-code/<IDENTIFIER>-…` (web ADEV-812). A core or android PR also needs its
  `AWAITING-MERGE: Graceful-Tools/<repo>#<n> <full head sha>` handoff on that task, in Doing.
- The report, completion and `ASTRID_FIXALL_TASK_FILE` rules are the same as for a Windows task.

**When `ASTRID_FIXALL_SPILL_BOARDS` includes `android`** (the loop adds it once
`scripts/android-toolchain.ps1 -Status` passes; task c2b5fa83), the preflight also passed
`--spill-board android` and `android` in `--capabilities`. An item from the **Astrid Android To-do**
is astrid-android's work:

- **Work it by astrid-android's own workflow** (its `CLAUDE.md` and `.claude/commands/fixall.md`).
  Two lists share that name, so claim by id: `npx tsx scripts/claim-fixall-task.ts <id> ready
  --agent claude --list 85eef4ce-3d4d-4072-9ca7-bd631ca815b1` (from `../astrid-web`).
- **In a worktree of `../astrid-android`, never the checkout itself:** `git -C ../astrid-android
  worktree add ../astrid-android-wt-<id> -b agent/claude-code/<IDENTIFIER>-<slug> origin/main`. The clone
  has `core.autocrlf=false` (no `.gitattributes` yet; CRLF breaks `wire_schema.rs` and the `.sh`
  scripts), and the worktree inherits it.
- **The gate is `bash scripts/predeploy.sh`**, from that worktree. The loop has already set
  `JAVA_HOME` (the **x64** JDK: Robolectric has no Windows-ARM64 runtime), `ANDROID_HOME`,
  `ANDROID_NDK_HOME` and `GRADLE_USER_HOME` for this session; do not point them anywhere else.
  Until Android task `392f1505` is Done, `origin/main` itself fails 6 of 501 unit tests here, so run
  the gate on `origin/main` first and count only failures that are not in that baseline as yours.
  Say so in the report.
- **Push a branch and open a PR; never merge it.** astrid-android's `main` is behind the same
  `socket_gate` ruleset as this repo's.
- New work found there is filed Ready on the **Android** board, not this one.

When the variable is empty, spill is off for a stated reason (the tick's log has a `SPILL:` line),
and only the Windows board is yours.

## What is different here

- **A push to `main` builds nothing that reaches anyone.** Releases (Microsoft Store, the public
  update feed, signing) are a separate, manually triggered act. So, per CLAUDE.md → *Approvals*,
  local commits and pushing `main` are autonomous. **Push once, at the end of the run**, not per
  task — the same discipline as astrid-ios — and say in the completion report that the work is
  on `main`, never that it shipped.
- **Autonomy follows astrid-web's [`docs/FIXALL_WORKFLOW.md`](../../../astrid-web/docs/FIXALL_WORKFLOW.md)
  → *Autonomy*** (Jon, 2026-11-15), the canonical policy; CLAUDE.md → *Approvals* says what it
  means here. In short:
  - **Always ask before:** publishing to the Store or the update feed, signing a release,
    deleting user data or files outside the repo, and credentials or machine-admin steps only Jon
    can do. Batch these: one task each, with the exact steps.
  - **Cleanup is not a deletion to ask about.** Stale branches, dead code, superseded files and
    merged worktrees: verify, then delete.
  - **New work found while working is filed Ready** on the right board, never parked in Inbox for
    Jon to promote.
  - **A low-risk choice with a recommended option is decided, not handed back.** Record it on the
    task — `Decided (agent, <date>): <choice and why>. Jon can override.` — and carry on.
  - **Visual checks are this loop's job:** build, install, screenshot, compare (`/astridwin`).
    Hand back only when the check genuinely needs a human.
- **A task's work is finished when it is merged into `main` with `npm run predeploy` green.**
  Re-run the gate on the merged tree, not just the branch. Then, once `main` is pushed, **move it
  to Testing, never complete it**: `node scripts/land-to-testing.mjs <taskId> --sha <main sha>
  --agent claude`. Only a person moves a task to Done (astrid-web `docs/FIXALL_WORKFLOW.md` →
  *Work on `main` moves to Testing; only a person moves it to Done*, Jon 2026-12-10; task
  `4a33895d`). The script wakes the tasks waiting on it and comments the sha. It completes only a
  repeating task or one closed as not done.
- **One isolated branch/worktree per task.** In a Copilot app session, use the branch and
  worktree the session already created; do not run raw branch-creation commands inside it.
  Other harnesses should reuse an already-isolated task branch or create one with their native
  session/worktree workflow.
- **Gates:** `npm run predeploy` is the standard gate (fmt, clippy, the FFI crate's tests, the
  ARM64 cross-build, and the shell build/tests; the core's own tests and the contract fixtures
  are astrid-core's gate). `cargo test --workspace` is the
  inner loop; `npm run predeploy:quick` skips the cross-build; `npm run predeploy:full` adds the
  UI smoke tests, which drive the built app and take ~10 minutes — run it in the background.
- **Bug fixes are TDD:** a RED regression test naming the task id, then green, then the gate.
- **Porting from Swift:** read the Swift tests first — they are the specification — write the
  Rust tests RED, port GREEN, refactor. Do not improve behaviour while porting; a divergence
  found on the way goes in [docs/CONTRACTS.md](../../docs/CONTRACTS.md), not into the code.
- **Contracts are fixtures, not prose.** Anything that must match web is locked by a generated
  file in astrid-core's `contracts/fixtures/`. Changing shared behaviour is a cross-repo change:
  web first, then astrid-core (regenerate there), then bump the pin in `crates/astrid-ffi`, then
  astrid-ios. File the other repos' halves as tasks on their boards rather than editing them
  from this run.
- **A rule, a service, the Outbox or sync lives in astrid-core, not here.** A task whose fix is
  in the core is worked in a checkout of that repo beside this one, pushed there, and the pin
  bumped here; say both revisions in the completion report.
- **Critical rules from CLAUDE.md still hold inside the loop:** backend writes go through a
  service; complete a task only via `TaskService::complete_task`; next-occurrence math lives
  only in `astrid_core::repeating`; no business logic in `app/`; everything writes through the
  Outbox; no hardcoded user-facing strings — use the `.resw` resources.
- **Claim with the atomic claim, and read its 409 as "taken".** From the astrid-web checkout:
  `npx tsx scripts/claim-fixall-task.ts <taskId> ready --agent claude`. Leave out `--agent` and
  the task is assigned to Copilot. The server's allowlist (`lib/fixall-claim.ts`,
  `DEFAULT_FIXALL_CLAIM_BOARD_IDS`) has named this board since 2026-10-18 (`db965bb1` on the
  Astrid Web board), so a `CLAIM_CONFLICT` means what FIXALL_WORKFLOW.md says: a peer got there
  first, so move on. Never take a task with `set-task-status.ts <taskId> Doing` instead. That
  moves it without assigning it, and an unassigned task in `Doing` is invisible to both the queue
  and `release-stuck-doing.ts`, which is how task `8d37457b` sat stranded for a full tick.
- **A red predeploy files its own Astrid task.** If it was your own mid-refactor breakage,
  close that task with a one-line explanation rather than leaving a false alarm on the board.
- **If a task is blocked by something outside the repo**, park it in `Waiting` with the right
  condition (FIXALL_WORKFLOW.md → *Waiting carries its condition*): a decision only Jon can
  make (high risk, or no option you can recommend — see *Autonomy* above) → assign to Jon with
  the question; blocked on another task → `BLOCKED-BY: <id>`; blocked
  on an external event → `BLOCKED-ON: <condition>` plus a recheck due date. Do not close it,
  and do not work around the block by breaking users.
- **If every Ready task is blocked, say so in a few lines and stop.** A run that ends with
  "nothing actionable" is a correct run. Do not invent adjacent work to fill it.

## Environment gotchas

- **This machine is ARM64, and the shells lie about it.** Git Bash and PowerShell 5.1 both run
  as emulated x64, so `PROCESSOR_ARCHITECTURE` and `uname -m` say x64. The truth is
  `rustc -vV` (`aarch64-pc-windows-msvc`) or the registry. `scripts/predeploy.ps1` reads the
  registry; any ad-hoc build must too. For the UI smoke tests build
  `dotnet build app/Astrid.App/Astrid.App.csproj -c Debug -r win-arm64 --self-contained false`
  then `dotnet test app/Astrid.App.UITests/Astrid.App.UITests.csproj -c Debug`.
- **"The core did not load"** in a crash log means the wrong `astrid_ffi.dll` landed in `bin/`
  — check which candidate `Astrid.Core.Bindings.csproj` picked, not the P/Invoke. A stale
  `target/release` build can shadow a fresh `target/<triple>/debug` one.
- **WinUI `x:Uid` rules:** every `uid.*` resource is applied to every element with that uid, so
  a uid shared across elements with different property sets throws on page load; and a flat
  resw key cannot coexist with a uid scope of the same name — the PRI compiler fails the build.
  New XAML literals need a unique `x:Uid` per property set.
- `GET /api/v1/tasks/[id]` returns `{ task, meta }` — `body.lists` is undefined.
- **This file must exist on the branch you are working.** If `/fixall` behaves unlike this
  document, check `git ls-files .claude/commands/` first.

See [docs/ASTRID.md](../../docs/ASTRID.md) for architecture, [docs/AUTOMATION.md](../../docs/AUTOMATION.md)
for the scheduled loops and their secrets, and [CLAUDE.md](../../CLAUDE.md) for the approvals and
gate table.
