#!/usr/bin/env node
// Keep ONE open astrid-core PR for this app's CONSUMERS.md pin row, and land it through the ship
// bot. Task 84cdfa06.
//
//   node scripts/consumers-pin.mjs <newSha> --task <windows task id> [--core ../astrid-core]
//        [--row astrid-windows/core] [--harness claude-code] [--dry-run] [--close-superseded]
//
// WHY. Each pin bump used to open its own row PR, each branched off a main that had not taken the
// last one, so every new PR conflicted with the previous one and none landed (core #193, #196,
// #198, #205, #212 were open at once on 2026-12-07, the pin 29 hours stale). This script:
//
//   1. rebuilds the row change on a fresh origin/main, so the PR is never DIRTY;
//   2. force-pushes it to ONE fixed branch per row, `consumers/astrid-windows-core`, so a new pin
//      updates the open PR instead of opening another;
//   3. names every other open `CONSUMERS: <row>` PR as superseded, and with --close-superseded
//      closes it and deletes its branch. Opt-in: a session not allowed `gh pr close` must not
//      close PRs through this script either. Since it never opens a second PR, only PRs from
//      before it existed can be superseded.
//
// The branch is deliberately NOT under `agent/`. astrid-web's ship bot (land-and-deploy.ts,
// ADEV-482 `routineCorePullRequest`) lands a same-repo, CONSUMERS.md-only PR with green checks and
// a passing `consumer pins` check with no board handoff at all. An `agent/` branch instead needs a
// live AWAITING-MERGE handoff on an Astrid Web task, which a Windows task can never give, so #196,
// #198 and #212 were held for ever as "cloud handoff is absent".
//
// The commit is made with git plumbing under a private index, so the shared core checkout's HEAD,
// index and working tree are never touched (two fixall runs share it), and it is authored by the
// agent identity, never a person's.
import { execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

export const CORE_REPO = 'Graceful-Tools/astrid-core'
export const DEFAULT_ROW = 'astrid-windows/core'

/** The one branch a row's PR lives on: `astrid-windows/core` -> `consumers/astrid-windows-core`. */
export function pinBranch(row) {
  return 'consumers/' + row.replace(/[^A-Za-z0-9._-]+/g, '-')
}

/** The title every row PR starts with; how an older, differently named one is still recognised. */
export function titlePrefix(row) {
  return `CONSUMERS: ${row} `
}

/** The agent commit identity (the 2026-11-24 rule): `agent-<harness>@astrid.cc`, never a person. */
export function agentIdentity(harness = 'claude-code') {
  const name = `Astrid Agent (${harness})`
  const email = `agent-${harness}@astrid.cc`
  return { GIT_AUTHOR_NAME: name, GIT_AUTHOR_EMAIL: email, GIT_COMMITTER_NAME: name, GIT_COMMITTER_EMAIL: email }
}

/**
 * CONSUMERS.md with `row`'s pin set to `sha`. `changed` is false when main already pins it.
 * Line endings are kept as they are.
 */
export function setRowPin(text, row, sha) {
  if (!/^[0-9a-f]{40}$/.test(sha)) throw new Error(`not a full sha: ${sha}`)
  const lines = text.split('\n')
  const at = lines.findIndex(line => line.startsWith(`| \`${row}\` |`))
  if (at < 0) throw new Error(`no CONSUMERS.md row named ${row}`)
  const before = lines[at]
  const after = before.replace(/`[0-9a-f]{40}`(\s*\|\s*\r?)$/, '`' + sha + '`$1')
  if (!/`[0-9a-f]{40}`\s*\|\s*\r?$/.test(before)) throw new Error(`row ${row} ends in no pin: ${before}`)
  lines[at] = after
  return { text: lines.join('\n'), changed: after !== before, before, after }
}

/**
 * What to do with the open PRs, given whether main already has the pin.
 *   update - the open PR on the row's branch, which the force-push has just updated (or null)
 *   create - open a PR, because none is open on the branch
 *   close  - every other open PR for this row, superseded
 * An open PR counts as this row's when it is on the row's branch, or its title starts with the
 * row's prefix and it changes nothing but CONSUMERS.md (so a PR that also changes code is left).
 */
export function planPinPr({ openPrs, row, alreadyOnMain }) {
  const branch = pinBranch(row)
  const ours = openPrs.filter(pr => pr.headRefName === branch ||
    (pr.title.startsWith(titlePrefix(row)) && (pr.files ?? []).length > 0 &&
      pr.files.every(file => file.path === 'CONSUMERS.md')))
  const onBranch = ours.find(pr => pr.headRefName === branch) ?? null
  if (alreadyOnMain) return { update: null, create: false, close: ours.map(pr => pr.number) }
  return {
    update: onBranch,
    create: !onBranch,
    close: ours.filter(pr => pr !== onBranch).map(pr => pr.number),
  }
}

export function prTitle(row, sha, task) {
  return `${titlePrefix(row)}pins ${sha.slice(0, 7)} (Windows task ${task})`
}

export function prBody(row, sha, task) {
  return [
    `${prTitle(row, sha, task)}`,
    '',
    `astrid-windows pins astrid-core at \`${sha}\`. This PR changes only the \`${row}\` row of`,
    '`CONSUMERS.md`, so the ship bot lands it once CI and `consumer pins` are green (ADEV-482).',
    '',
    `It lives on \`${pinBranch(row)}\` for good: the next pin bump force-pushes a fresh commit off`,
    'main here rather than opening another PR (astrid-windows `scripts/consumers-pin.mjs`, task 84cdfa06).',
  ].join('\n') + '\n'
}

/** The whole run, over injected `git(args, opts)` and `gh(args)` so the tests drive it. */
export function publishPin({ sha, task, row = DEFAULT_ROW, harness = 'claude-code', dryRun = false, closeSuperseded = false, git, gh, scratch, log = console.log }) {
  if (!task) throw new Error('--task <windows task id> is required: the PR names it')
  const branch = pinBranch(row)
  git(['fetch', '--quiet', 'origin', 'main'])
  const main = git(['rev-parse', 'origin/main'])
  const pin = setRowPin(git(['show', 'origin/main:CONSUMERS.md'], { raw: true }), row, sha)
  const openPrs = JSON.parse(gh(['pr', 'list', '--repo', CORE_REPO, '--state', 'open', '--limit', '100',
    '--json', 'number,title,headRefName,files']))
  const plan = planPinPr({ openPrs, row, alreadyOnMain: !pin.changed })
  log(`ROW ${row}: ${pin.changed ? `${pin.before.match(/`([0-9a-f]{40})`\s*\|\s*\r?$/)[1].slice(0, 7)} -> ${sha.slice(0, 7)}` : 'main already pins ' + sha.slice(0, 7)}`)
  log(`PLAN ${JSON.stringify({ update: plan.update?.number ?? null, create: plan.create, close: plan.close })}`)
  if (dryRun) return { plan, pr: plan.update?.number ?? null }

  let number = null
  if (pin.changed) {
    const identity = agentIdentity(harness)
    const index = join(scratch, 'consumers-pin.index')
    const blob = git(['hash-object', '-w', '--stdin'], { input: pin.text })
    git(['read-tree', main], { index })
    git(['update-index', '--cacheinfo', `100644,${blob},CONSUMERS.md`], { index })
    const tree = git(['write-tree'], { index })
    const message = join(scratch, 'consumers-pin.msg')
    writeFileSync(message, prBody(row, sha, task))
    const commit = git(['commit-tree', tree, '-p', main, '-F', message], { env: identity })
    git(['push', '--force', 'origin', `${commit}:refs/heads/${branch}`])
    log(`PUSHED ${commit.slice(0, 7)} to ${branch} as ${identity.GIT_AUTHOR_EMAIL}`)

    const body = join(scratch, 'consumers-pin.body.md')
    writeFileSync(body, prBody(row, sha, task))
    if (plan.update) {
      number = plan.update.number
      gh(['pr', 'edit', String(number), '--repo', CORE_REPO, '--title', prTitle(row, sha, task), '--body-file', body])
      log(`UPDATED ${CORE_REPO}#${number}`)
    } else {
      const url = gh(['pr', 'create', '--repo', CORE_REPO, '--base', 'main', '--head', branch,
        '--title', prTitle(row, sha, task), '--body-file', body])
      number = Number(url.trim().split('/').pop())
      log(`OPENED ${url.trim()}`)
    }
  }
  const by = number ? `#${number}` : `main, which already pins ${sha.slice(0, 7)}`
  if (!closeSuperseded) {
    // Opt-in, because a session that may not run `gh pr close` itself must not do it through this
    // script either. Only PRs from before this script can be here: it never opens a second one.
    for (const old of plan.close) log(`SUPERSEDED ${CORE_REPO}#${old} by ${by}: close it, or rerun with --close-superseded`)
    return { plan, pr: number }
  }
  for (const old of plan.close) {
    gh(['pr', 'close', String(old), '--repo', CORE_REPO, '--delete-branch',
      '--comment', `Superseded by ${by}: astrid-windows keeps one CONSUMERS pin PR per row now (task 84cdfa06).`])
    log(`CLOSED ${CORE_REPO}#${old} (superseded by ${by})`)
  }
  return { plan, pr: number }
}

function parseArgs(argv) {
  const out = { sha: null, task: null, core: null, row: DEFAULT_ROW, harness: 'claude-code', dryRun: false, closeSuperseded: false }
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i]
    if (a === '--task') out.task = argv[++i]
    else if (a === '--core') out.core = argv[++i]
    else if (a === '--row') out.row = argv[++i]
    else if (a === '--harness') out.harness = argv[++i]
    else if (a === '--dry-run') out.dryRun = true
    else if (a === '--close-superseded') out.closeSuperseded = true
    else if (!out.sha) out.sha = a
    else throw new Error(`unexpected argument: ${a}`)
  }
  return out
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  try {
    const args = parseArgs(process.argv.slice(2))
    if (!args.sha) throw new Error('usage: node scripts/consumers-pin.mjs <newSha> --task <id> [--core <path>] [--dry-run]')
    const repoRoot = resolve(fileURLToPath(import.meta.url), '..', '..')
    const core = resolve(args.core ?? join(repoRoot, '..', 'astrid-core'))
    if (!existsSync(join(core, 'CONSUMERS.md'))) throw new Error(`no astrid-core checkout at ${core}`)
    const scratch = join(tmpdir(), 'astrid-consumers-pin')
    mkdirSync(scratch, { recursive: true })
    const git = (gitArgs, opts = {}) => {
      const env = { ...process.env, ...(opts.env ?? {}) }
      if (opts.index) env.GIT_INDEX_FILE = opts.index
      const out = execFileSync('git', gitArgs, { cwd: core, encoding: 'utf8', env, input: opts.input, stdio: ['pipe', 'pipe', 'pipe'] })
      return opts.raw ? out : out.trim()
    }
    const gh = ghArgs => execFileSync('gh', ghArgs, { cwd: core, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] })
    publishPin({ ...args, git, gh, scratch })
  } catch (error) {
    console.error(`consumers-pin: ${error.stderr?.toString().trim() || error.message}`)
    process.exit(1)
  }
}
