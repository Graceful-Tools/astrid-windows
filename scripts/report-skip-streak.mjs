#!/usr/bin/env node
/**
 * Tell a person that the scheduled loop keeps skipping for the same reason (task 0e0e7017).
 *
 *   node scripts/report-skip-streak.mjs --reason "<text>" --count <n> --since <iso> [--web <dir>] [--dry-run]
 *
 * WHY. From 2026-12-13 to 12-20 every tick ended `RESULT: SKIPPED - astrid-core is dirty, leaving it
 * alone` - 356 of them - and nothing reached the board, because a SKIPPED line is only ever logged.
 * scripts/lib/fixall-skipstreak.ps1 counts identical SKIPPED results and calls this at the threshold
 * (and once a day after it). ONE task carries the alarm: an open one whose title starts with
 * ALERT_TITLE gets a comment, otherwise one is filed on the Windows board, assigned to the board's
 * owner - the person who can clear a checkout the loop will not touch.
 *
 * Node rather than PowerShell for the same reason as land-to-testing.mjs: a scheduled /fixall
 * session can run node, and can therefore test this. The board is found by NAME, never by id
 * (docs/AUTOMATION.md).
 */

import { existsSync, readFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { API, parseEnvFile } from './land-to-testing.mjs'

export const BOARD_NAME = 'Astrid Windows To-do'
export const ALERT_TITLE = 'The Windows loop keeps skipping'

export function parseArgs(argv) {
  const args = { reason: '', count: 0, since: '', web: '', dryRun: false }
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i]
    if (a === '--reason') args.reason = argv[++i] ?? ''
    else if (a === '--count') args.count = Number(argv[++i])
    else if (a === '--since') args.since = argv[++i] ?? ''
    else if (a === '--web') args.web = argv[++i] ?? ''
    else if (a === '--dry-run') args.dryRun = true
    else throw new Error(`unknown argument ${a}`)
  }
  if (!args.reason) throw new Error('--reason is required')
  if (!Number.isFinite(args.count) || args.count < 1) throw new Error('--count must be a positive number')
  return args
}

/** The open alert task, if there is one. Only an exact title prefix counts. */
export function findOpenAlert(tasks) {
  return (tasks ?? []).find(t => !t.completed && typeof t.title === 'string' && t.title.startsWith(ALERT_TITLE)) ?? null
}

export function alertText({ reason, count, since }) {
  const hours = Math.round((count * 30) / 60)
  return [
    `The scheduled /fixall loop on the Windows machine has ended **${count} ticks in a row** (about ${hours} h${since ? `, since ${since}` : ''}) with:`,
    '',
    `    RESULT: SKIPPED - ${reason}`,
    '',
    'A SKIPPED tick does no work and is otherwise only logged, so the board looks quiet while the loop is stuck. ' +
      'Clear whatever the reason names (the log is `%LOCALAPPDATA%\\Astrid\\logs\\fixall-windows.log`), and the next tick runs. ' +
      'This task is refreshed once a day while the streak lasts.',
    '',
    'Filed by scripts/report-skip-streak.mjs (task 0e0e7017).',
  ].join('\n')
}

/**
 * Comment on the open alert, or file one. `request(method, path, body)` answers { ok, status, json }.
 * Returns { outcome: 'commented' | 'filed', taskId }.
 */
export async function reportSkipStreak({ reason, count, since, request }) {
  const lists = await request('GET', '/api/v1/lists')
  if (!lists.ok) throw new Error(`GET /api/v1/lists answered HTTP ${lists.status}`)
  const board = (lists.json.lists ?? []).find(l => l.name === BOARD_NAME)
  if (!board) throw new Error(`no list named "${BOARD_NAME}" is visible to this client`)

  const open = await request('GET', `/api/v1/tasks?listId=${board.id}&completed=false&limit=500&omit=description,listMembers`)
  if (!open.ok) throw new Error(`GET /api/v1/tasks answered HTTP ${open.status}`)
  const text = alertText({ reason, count, since })
  const existing = findOpenAlert(open.json.tasks)

  if (existing) {
    const posted = await request('POST', `/api/v1/tasks/${existing.id}/comments`, { content: text, type: 'MARKDOWN' })
    if (!posted.ok) throw new Error(`commenting on ${existing.id} answered HTTP ${posted.status}`)
    return { outcome: 'commented', taskId: existing.id }
  }

  const body = { title: `${ALERT_TITLE}: ${reason}`.slice(0, 200), description: text, listIds: [board.id], priority: 2 }
  if (board.ownerId) body.assigneeId = board.ownerId
  const created = await request('POST', '/api/v1/tasks', body)
  if (!created.ok) throw new Error(`filing the alert answered HTTP ${created.status}`)
  return { outcome: 'filed', taskId: created.json?.task?.id ?? '' }
}

async function main() {
  const args = parseArgs(process.argv.slice(2))
  const repo = resolve(fileURLToPath(new URL('..', import.meta.url)))
  const envPath = join(resolve(repo, args.web || '../astrid-web'), '.env.local')
  const env = { ...(existsSync(envPath) ? parseEnvFile(readFileSync(envPath, 'utf8')) : {}), ...process.env }
  if (!env.ASTRID_OAUTH_CLIENT_ID || !env.ASTRID_OAUTH_CLIENT_SECRET) {
    throw new Error(`ASTRID_OAUTH_CLIENT_ID / _SECRET are not in ${envPath} or the environment`)
  }
  const tokenResponse = await fetch(`${API}/api/v1/oauth/token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ grant_type: 'client_credentials', client_id: env.ASTRID_OAUTH_CLIENT_ID, client_secret: env.ASTRID_OAUTH_CLIENT_SECRET }),
  })
  if (!tokenResponse.ok) throw new Error(`OAuth failed: HTTP ${tokenResponse.status}`)
  const { access_token: token } = await tokenResponse.json()

  const request = async (method, path, body) => {
    if (args.dryRun && method !== 'GET') {
      console.log(`would ${method} ${path} ${body ? JSON.stringify(body) : ''}`)
      return { ok: true, status: 200, json: {} }
    }
    const response = await fetch(`${API}${path}`, {
      method,
      headers: { 'X-OAuth-Token': token, 'Content-Type': 'application/json' },
      body: body ? JSON.stringify(body) : undefined,
    })
    const json = await response.json().catch(() => ({}))
    return { ok: response.ok, status: response.status, json }
  }

  const result = await reportSkipStreak({ reason: args.reason, count: args.count, since: args.since, request })
  console.log(`SKIP-STREAK: ${result.outcome.toUpperCase()} ${result.taskId}`)
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(error => {
    console.error(`report-skip-streak: ${error.message}`)
    process.exit(1)
  })
}
