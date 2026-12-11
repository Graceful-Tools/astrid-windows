// Landed work moves to Testing; only a person moves it to Done. Task 4a33895d (Windows half of
// web ADEV-783). Run by scripts/tests/fixall-land-to-testing.Tests.ps1 (and so by predeploy):
// node --test <this>.
import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { test } from 'node:test'
import { fileURLToPath } from 'node:url'

import {
  agentMayComplete,
  blockedTasksToWake,
  completionCallsIn,
  landToTesting,
  parseArgs,
  testingComment,
} from '../land-to-testing.mjs'

const REPO = resolve(fileURLToPath(new URL('../..', import.meta.url)))
const SHA = '0123456789abcdef0123456789abcdef01234567'

/** A fake v1 API: one task, the requests it was sent, and a server that keeps what it is told. */
function fakeApi(task) {
  const state = { ...task }
  const calls = []
  const request = async (method, path, body) => {
    calls.push({ method, path, body })
    if (method === 'GET' && path === `/api/v1/tasks/${state.id}`) return { ok: true, status: 200, json: { task: { ...state } } }
    if (method === 'PUT' && path === `/api/v1/tasks/${state.id}`) {
      Object.assign(state, body.statusRole ? { statusRole: body.statusRole } : {}, body.completed ? { completed: true } : {})
      return { ok: true, status: 200, json: { task: { ...state } } }
    }
    if (method === 'DELETE' && path.startsWith('/api/v1/tasks/')) return { ok: true, status: 200, json: {} }
    if (method === 'POST' && path === `/api/v1/tasks/${state.id}/comments`) return { ok: true, status: 201, json: {} }
    return { ok: false, status: 404, json: {} }
  }
  return { request, calls, state }
}

const ordinary = () => ({
  id: 'task-1',
  statusRole: 'doing',
  repeating: 'never',
  completed: false,
  blocks: [
    { id: 'waiting-a', completed: false },
    { id: 'done-b', completed: true },
    { id: 'waiting-c', completed: false },
  ],
})

test('4a33895d: landed work moves to Testing', async () => {
  const api = fakeApi(ordinary())
  const result = await landToTesting({ taskId: 'task-1', sha: SHA, agentId: 'ai-agent-claude', request: api.request })

  assert.equal(result.outcome, 'testing')
  assert.equal(api.state.statusRole, 'testing')
  const put = api.calls.find(c => c.method === 'PUT')
  assert.deepEqual(put.body, { statusRole: 'testing', aiAgentId: 'ai-agent-claude' })
})

test('4a33895d: an ordinary task is never completed', async () => {
  const api = fakeApi(ordinary())
  await landToTesting({ taskId: 'task-1', sha: SHA, agentId: 'ai-agent-claude', request: api.request })

  assert.equal(api.state.completed, false)
  assert.ok(!api.calls.some(c => c.body && 'completed' in c.body), 'no request may carry `completed`')
})

test('4a33895d: the open tasks waiting on it wake (it is removed as their blocker)', async () => {
  const api = fakeApi(ordinary())
  const result = await landToTesting({ taskId: 'task-1', sha: SHA, agentId: null, request: api.request })

  const deletes = api.calls.filter(c => c.method === 'DELETE').map(c => c.path)
  assert.deepEqual(deletes, ['/api/v1/tasks/waiting-a/blockers/task-1', '/api/v1/tasks/waiting-c/blockers/task-1'])
  assert.deepEqual(result.woke, ['waiting-a', 'waiting-c'])
})

test('4a33895d: it comments once, naming the sha and that a person moves it to Done', async () => {
  const api = fakeApi(ordinary())
  await landToTesting({ taskId: 'task-1', sha: SHA, agentId: 'ai-agent-claude', request: api.request })

  const posts = api.calls.filter(c => c.method === 'POST')
  assert.equal(posts.length, 1)
  assert.equal(posts[0].body.content, testingComment(SHA))
  assert.equal(posts[0].body.aiAgentId, 'ai-agent-claude')
  assert.match(posts[0].body.content, /0123456789ab/)
  assert.match(posts[0].body.content, /a person moves it to Done/)
})

test('4a33895d: a task already in Testing is not written again, but still wakes and comments', async () => {
  const api = fakeApi({ ...ordinary(), statusRole: 'testing' })
  const result = await landToTesting({ taskId: 'task-1', sha: SHA, agentId: null, request: api.request })

  assert.equal(result.outcome, 'testing')
  assert.ok(!api.calls.some(c => c.method === 'PUT'))
  assert.equal(api.calls.filter(c => c.method === 'DELETE').length, 2)
})

test('4a33895d: a repeating task and a closed-as-not-done task are the only ones completed', async () => {
  for (const exception of [{ repeating: 'weekly' }, { closedReason: 'duplicate' }]) {
    const api = fakeApi({ ...ordinary(), ...exception })
    const result = await landToTesting({ taskId: 'task-1', sha: SHA, agentId: null, request: api.request })
    assert.equal(result.outcome, 'completed')
    assert.equal(api.state.completed, true)
    assert.notEqual(api.state.statusRole, 'testing')
  }
})

test('4a33895d: the same exceptions as web scripts/lib/land-and-deploy.ts agentMayComplete', () => {
  assert.equal(agentMayComplete({ repeating: 'never' }), false)
  assert.equal(agentMayComplete({ repeating: null }), false)
  assert.equal(agentMayComplete({}), false)
  assert.equal(agentMayComplete({ repeating: 'daily' }), true)
  assert.equal(agentMayComplete({ closedReason: 'canceled' }), true)
  assert.deepEqual(blockedTasksToWake({ blocks: [{ id: 'a' }, { id: 'b', completed: true }] }), ['a'])
  assert.deepEqual(blockedTasksToWake({}), [])
})

// Found landing ea9b2075: web's v1 task shape (lib/tasks/v1-task-shape.ts) sends `blocks` as the
// blocked tasks' ids, not objects, so reading `.id` asked to DELETE /tasks/undefined/... (403) and
// woke nothing.
test('ea9b2075: the waiting tasks wake when the API sends `blocks` as ids', async () => {
  const api = fakeApi({ ...ordinary(), blocks: ['waiting-a', 'waiting-c'] })
  const result = await landToTesting({ taskId: 'task-1', sha: SHA, agentId: null, request: api.request })

  const deletes = api.calls.filter(c => c.method === 'DELETE').map(c => c.path)
  assert.deepEqual(deletes, ['/api/v1/tasks/waiting-a/blockers/task-1', '/api/v1/tasks/waiting-c/blockers/task-1'])
  assert.deepEqual(result.woke, ['waiting-a', 'waiting-c'])
})

test('4a33895d: a server that does not keep Testing fails loudly, not silently', async () => {
  const api = fakeApi(ordinary())
  const keepsNothing = async (method, path, body) => {
    const response = await api.request(method, path, body)
    if (method === 'PUT') api.state.statusRole = 'doing'
    return response
  }
  await assert.rejects(
    landToTesting({ taskId: 'task-1', sha: SHA, agentId: null, request: keepsNothing }),
    /Testing/,
  )
})

test('4a33895d: a completed task is refused (Done is a person\'s move, and it was made)', async () => {
  const api = fakeApi({ ...ordinary(), completed: true })
  await assert.rejects(landToTesting({ taskId: 'task-1', sha: SHA, agentId: null, request: api.request }), /completed/)
  assert.ok(!api.calls.some(c => c.method !== 'GET'))
})

test('4a33895d: the arguments need a task id and a full sha', () => {
  assert.deepEqual(parseArgs(['task-1', '--sha', SHA]), { taskId: 'task-1', sha: SHA, agent: 'claude', dryRun: false })
  assert.deepEqual(parseArgs(['task-1', '--sha', SHA, '--agent', 'copilot', '--dry-run']), {
    taskId: 'task-1',
    sha: SHA,
    agent: 'copilot',
    dryRun: true,
  })
  assert.throws(() => parseArgs(['task-1']), /--sha/)
  assert.throws(() => parseArgs(['task-1', '--sha', 'abc123']), /full sha/)
  assert.throws(() => parseArgs([]), /task id/)
})

test('4a33895d: no script here completes a task, except through land-to-testing\'s exception', () => {
  assert.deepEqual(completionCallsIn('npx tsx scripts/complete-task-oauth.ts $id "x"'), ['complete-task-oauth'])
  assert.deepEqual(completionCallsIn('body: JSON.stringify({ completed: true })'), ['completed: true'])
  assert.deepEqual(completionCallsIn("@{ completed = $true }"), ['completed = $true'])
  assert.deepEqual(completionCallsIn('if ($task.completed) { return }'), [])

  const files = execFileSync('git', ['ls-files', 'scripts', '.claude/commands'], { cwd: REPO, encoding: 'utf8' })
    .split('\n')
    .filter(f => /\.(ps1|mjs|js|ts|md)$/.test(f))
    .filter(f => !f.startsWith('scripts/tests/') && f !== 'scripts/land-to-testing.mjs')
  const offenders = files.flatMap(f => completionCallsIn(readFileSync(join(REPO, f), 'utf8')).map(hit => `${f}: ${hit}`))
  assert.deepEqual(offenders, [])
})

test('ADEV-791: the fixall command moves finished work to Testing and never calls it Done', () => {
  const fixall = readFileSync(join(REPO, '.claude/commands/fixall.md'), 'utf8')
  assert.doesNotMatch(fixall, /A task is DONE when/)
  assert.match(fixall, /node scripts\/land-to-testing\.mjs <taskId> --sha <main sha>/)
  assert.match(fixall, /never complete it/)
})
