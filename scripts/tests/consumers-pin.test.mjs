// scripts/consumers-pin.mjs keeps one CONSUMERS pin PR per row on astrid-core. Task 84cdfa06.
// Run by scripts/tests/fixall-consumers-pin.Tests.ps1 (and so by predeploy): node --test <this>.
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { mkdtempSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { agentIdentity, pinBranch, planPinPr, publishPin, setRowPin } from '../consumers-pin.mjs'

const SCRATCH = mkdtempSync(join(tmpdir(), 'consumers-pin-test-'))
const ROW = 'astrid-windows/core'
const OLD = 'f5e920289be2204874ac016c2b33f9f02dd49ab2'
const NEW = 'a491645323b38a0c45bd84f973836ba41f8d17a8'
const CONSUMERS = [
  '| Pin | Repo | Takes | Read from | Revision |',
  '|---|---|---|---|---|',
  `| \`${ROW}\` | [astrid-windows](x) | the whole core | \`Cargo.toml\` | \`${OLD}\` |\r`,
  '| `astrid-windows/design` | [astrid-windows](x) | tokens | `design/REVISION` | `58fe8cb7ccc354b351ee33dd93b77a28e0843086` |',
  '',
].join('\n')

const consumersOnly = [{ path: 'CONSUMERS.md' }]
const pr = (number, headRefName, title, files = consumersOnly) => ({ number, headRefName, title, files })

test('the row branch is fixed per row and is not an agent/ branch (the ship bot lands it with no handoff)', () => {
  assert.equal(pinBranch(ROW), 'consumers/astrid-windows-core')
  assert.ok(!pinBranch(ROW).startsWith('agent/'))
})

test('setRowPin changes only that row, keeps its CRLF, and says when main already pins it', () => {
  const set = setRowPin(CONSUMERS, ROW, NEW)
  assert.equal(set.changed, true)
  assert.ok(set.text.includes(`\`${NEW}\` |\r`))
  assert.equal(set.text.replace(NEW, OLD), CONSUMERS)
  assert.equal(setRowPin(set.text, ROW, NEW).changed, false)
  assert.throws(() => setRowPin(CONSUMERS, 'astrid-nope/core', NEW), /no CONSUMERS.md row/)
  assert.throws(() => setRowPin(CONSUMERS, ROW, 'a491645'), /not a full sha/)
})

test('an open PR on the row branch is updated, not duplicated, and older row PRs are closed', () => {
  const plan = planPinPr({
    row: ROW,
    alreadyOnMain: false,
    openPrs: [
      pr(212, 'agent/claude/5cc5862a-consumers-pin', 'CONSUMERS: astrid-windows/core pins a491645 (Windows task 5cc5862a)'),
      pr(220, 'consumers/astrid-windows-core', 'CONSUMERS: astrid-windows/core pins 1111111 (Windows task x)'),
      pr(205, 'consumers/windows-a04faac2', 'CONSUMERS: astrid-windows/core pins a04faac2 (task 52979461)'),
    ],
  })
  assert.equal(plan.update?.number, 220)
  assert.equal(plan.create, false)
  assert.deepEqual(plan.close, [212, 205])
})

test('with none on the row branch it opens one and closes the rest', () => {
  const plan = planPinPr({
    row: ROW,
    alreadyOnMain: false,
    openPrs: [pr(212, 'agent/claude/5cc5862a-consumers-pin', 'CONSUMERS: astrid-windows/core pins a491645 (Windows task 5cc5862a)')],
  })
  assert.equal(plan.update, null)
  assert.equal(plan.create, true)
  assert.deepEqual(plan.close, [212])
})

test('leaves alone a PR for another row, a PR that also changes code, and unrelated PRs', () => {
  const plan = planPinPr({
    row: ROW,
    alreadyOnMain: false,
    openPrs: [
      pr(300, 'consumers/astrid-windows-design', 'CONSUMERS: astrid-windows/design pins 58fe8cb (Windows task y)'),
      pr(301, 'agent/claude/x', 'CONSUMERS: astrid-windows/core pins 1234567 and a fix', [{ path: 'CONSUMERS.md' }, { path: 'src/lib.rs' }]),
      pr(215, 'fix/adev-604-deciding', 'ADEV-604 A custom column shows Astrid deciding', [{ path: 'src/lib.rs' }]),
    ],
  })
  assert.deepEqual(plan.close, [])
  assert.equal(plan.create, true)
})

test('when main already pins the sha, nothing is pushed or opened and every row PR is closed', () => {
  const plan = planPinPr({
    row: ROW,
    alreadyOnMain: true,
    openPrs: [pr(220, 'consumers/astrid-windows-core', 'CONSUMERS: astrid-windows/core pins 1111111 (Windows task x)')],
  })
  assert.deepEqual(plan, { update: null, create: false, close: [220] })
})

function fakeRun({ consumers = CONSUMERS, openPrs }) {
  const calls = { git: [], gh: [] }
  const git = (args, opts = {}) => {
    calls.git.push({ args, opts })
    if (args[0] === 'rev-parse') return 'm'.repeat(40)
    if (args[0] === 'show') return consumers
    if (args[0] === 'hash-object') return 'b'.repeat(40)
    if (args[0] === 'write-tree') return 't'.repeat(40)
    if (args[0] === 'commit-tree') return 'c'.repeat(40)
    return ''
  }
  const gh = args => {
    calls.gh.push(args)
    if (args[1] === 'list') return JSON.stringify(openPrs)
    if (args[1] === 'create') return 'https://github.com/Graceful-Tools/astrid-core/pull/230\n'
    return ''
  }
  return { calls, git, gh }
}

test('publishPin: an existing pin PR is force-pushed and edited in place, never a second create', () => {
  const run = fakeRun({ openPrs: [
    pr(220, 'consumers/astrid-windows-core', 'CONSUMERS: astrid-windows/core pins 1111111 (Windows task x)'),
    pr(212, 'agent/claude/5cc5862a-consumers-pin', 'CONSUMERS: astrid-windows/core pins a491645 (Windows task 5cc5862a)'),
  ] })
  const result = publishPin({ sha: NEW, task: '84cdfa06', closeSuperseded: true, git: run.git, gh: run.gh, scratch: SCRATCH, log: () => {} })
  assert.equal(result.pr, 220)
  const verbs = run.calls.gh.map(args => args.slice(0, 2).join(' '))
  assert.ok(!verbs.includes('pr create'))
  assert.ok(verbs.includes('pr edit'))
  assert.deepEqual(run.calls.gh.filter(a => a[1] === 'close').map(a => a[2]), ['212'])
  const push = run.calls.git.find(c => c.args[0] === 'push')
  assert.deepEqual(push.args, ['push', '--force', 'origin', `${'c'.repeat(40)}:refs/heads/consumers/astrid-windows-core`])
  // The commit is the agent's, never a person's, and is built off origin/main.
  const commit = run.calls.git.find(c => c.args[0] === 'commit-tree')
  assert.deepEqual(commit.opts.env, agentIdentity('claude-code'))
  assert.equal(commit.opts.env.GIT_AUTHOR_EMAIL, 'agent-claude-code@astrid.cc')
  assert.deepEqual(commit.args.slice(0, 4), ['commit-tree', 't'.repeat(40), '-p', 'm'.repeat(40)])
  // A private index: the shared core checkout's own index is never written.
  for (const c of run.calls.git.filter(c => ['read-tree', 'update-index', 'write-tree'].includes(c.args[0]))) {
    assert.match(c.opts.index ?? '', /consumers-pin\.index$/)
  }
})

test('publishPin: with no pin PR open it opens exactly one and closes the stale ones', () => {
  const run = fakeRun({ openPrs: [pr(205, 'consumers/windows-a04faac2', 'CONSUMERS: astrid-windows/core pins a04faac2 (task 52979461)')] })
  const result = publishPin({ sha: NEW, task: '84cdfa06', closeSuperseded: true, git: run.git, gh: run.gh, scratch: SCRATCH, log: () => {} })
  assert.equal(result.pr, 230)
  assert.equal(run.calls.gh.filter(a => a[1] === 'create').length, 1)
  assert.deepEqual(run.calls.gh.filter(a => a[1] === 'close').map(a => a[2]), ['205'])
})

test('publishPin --dry-run reads and plans but writes nothing', () => {
  const run = fakeRun({ openPrs: [] })
  publishPin({ sha: NEW, task: '84cdfa06', dryRun: true, git: run.git, gh: run.gh, scratch: SCRATCH, log: () => {} })
  assert.deepEqual(run.calls.gh.map(a => a[1]), ['list'])
  assert.deepEqual(run.calls.git.map(c => c.args[0]), ['fetch', 'rev-parse', 'show'])
})

test('publishPin without --close-superseded names the stale PRs and closes none', () => {
  const lines = []
  const run = fakeRun({ openPrs: [pr(205, 'consumers/windows-a04faac2', 'CONSUMERS: astrid-windows/core pins a04faac2 (task 52979461)')] })
  publishPin({ sha: NEW, task: '84cdfa06', git: run.git, gh: run.gh, scratch: SCRATCH, log: line => lines.push(line) })
  assert.equal(run.calls.gh.filter(a => a[1] === 'close').length, 0)
  assert.ok(lines.some(line => line.startsWith('SUPERSEDED Graceful-Tools/astrid-core#205 by #230')))
})
