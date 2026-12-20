// scripts/report-skip-streak.mjs: one board task carries a repeated SKIPPED (task 0e0e7017).
import { test } from 'node:test'
import assert from 'node:assert/strict'
import { ALERT_TITLE, BOARD_NAME, alertText, findOpenAlert, parseArgs, reportSkipStreak } from '../report-skip-streak.mjs'

function fakeBoard({ tasks = [] } = {}) {
  const calls = []
  const request = async (method, path, body) => {
    calls.push({ method, path, body })
    if (method === 'GET' && path === '/api/v1/lists') {
      return { ok: true, status: 200, json: { lists: [{ id: 'other', name: 'Astrid Web To-do' }, { id: 'win', name: BOARD_NAME, ownerId: 'jon' }] } }
    }
    if (method === 'GET' && path.startsWith('/api/v1/tasks?listId=win')) return { ok: true, status: 200, json: { tasks } }
    if (method === 'POST' && path === '/api/v1/tasks') return { ok: true, status: 201, json: { task: { id: 'new-task' } } }
    if (method === 'POST' && path.endsWith('/comments')) return { ok: true, status: 201, json: {} }
    return { ok: false, status: 404, json: {} }
  }
  return { calls, request }
}

const streak = { reason: 'astrid-core is dirty, leaving it alone', count: 6, since: '2026-12-13T10:10:00' }

test('the first alert files one task on the Windows board, assigned to its owner (task 0e0e7017)', async () => {
  const board = fakeBoard()
  const result = await reportSkipStreak({ ...streak, request: board.request })
  assert.equal(result.outcome, 'filed')
  const post = board.calls.find(c => c.method === 'POST' && c.path === '/api/v1/tasks')
  assert.deepEqual(post.body.listIds, ['win'])
  assert.equal(post.body.assigneeId, 'jon')
  assert.ok(post.body.title.startsWith(ALERT_TITLE))
  assert.match(post.body.title, /astrid-core is dirty/)
  assert.match(post.body.description, /6 ticks in a row/)
})

test('a later alert refreshes the open task instead of filing another (task 0e0e7017)', async () => {
  const board = fakeBoard({ tasks: [{ id: 'old', title: `${ALERT_TITLE}: astrid-core is dirty`, completed: false }] })
  const result = await reportSkipStreak({ ...streak, count: 54, request: board.request })
  assert.deepEqual(result, { outcome: 'commented', taskId: 'old' })
  assert.equal(board.calls.filter(c => c.method === 'POST' && c.path === '/api/v1/tasks').length, 0)
  assert.match(board.calls.find(c => c.path === '/api/v1/tasks/old/comments').body.content, /54 ticks/)
})

test('only an open task with the exact title prefix counts as the alert', () => {
  assert.equal(findOpenAlert([{ id: 'a', title: `${ALERT_TITLE}: x`, completed: true }]), null)
  assert.equal(findOpenAlert([{ id: 'b', title: 'Why does the Windows loop keep skipping?' }]), null)
  assert.equal(findOpenAlert([{ id: 'c', title: `${ALERT_TITLE}: x` }]).id, 'c')
})

test('the text quotes the RESULT line the log shows', () => {
  assert.match(alertText(streak), /RESULT: SKIPPED - astrid-core is dirty, leaving it alone/)
})

test('arguments are checked', () => {
  assert.throws(() => parseArgs(['--count', '6']), /--reason/)
  assert.throws(() => parseArgs(['--reason', 'x', '--count', '0']), /--count/)
  assert.equal(parseArgs(['--reason', 'x', '--count', '7', '--since', 's']).count, 7)
})
