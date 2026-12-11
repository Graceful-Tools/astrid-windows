#!/usr/bin/env node
// Landed work moves to Testing; only a person moves it to Done. Task 4a33895d, the Windows half of
// web ADEV-783 (the rule: astrid-web docs/FIXALL_WORKFLOW.md -> "Work on `main` moves to Testing").
//
//   node scripts/land-to-testing.mjs <taskId> --sha <the main commit carrying it> [--agent claude]
//        [--dry-run] [--web ../astrid-web]
//
// A Windows run calls this once its task is merged into `main`, the gate is green on the merged
// tree, and `main` is pushed. In place of completing the task, which it must not do any more, it:
//
//   1. moves the task to Testing, and reads it back, so a board that cannot hold it fails loudly;
//   2. removes it as a blocker of every open task waiting on it, which is what wakes them (the
//      server moves a Waiting task back to Ready when its last blocker goes);
//   3. comments once, naming the sha, that the work is on `main` and a person moves it to Done.
//
// The two exceptions complete the task instead, as web's do: a repeating task (it rolls to its next
// date only when completed) and one with a `closedReason` (closed as not done).
//
// A push to this repo's `main` builds nothing that reaches anyone, and a Windows release is a
// manual act, so there is no later "it is live" step for a script to take: the task waits in
// Testing until a person, who has the build in hand, moves it to Done.
//
// Node, not PowerShell, because the agent runs it from a scheduled /fixall session, where nested
// PowerShell is refused (as consumers-pin.mjs). The rule's other implementation is web's
// SweepApi.moveToTesting (scripts/lib/sweep-api.ts); the tests pin these to the same exceptions.
import { existsSync, readFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

export const API = 'https://astrid.cc'
export const TESTING_STATUS_ROLE = 'testing'

/** Web's agentMayComplete (scripts/lib/land-and-deploy.ts): the only tasks an agent completes. */
export function agentMayComplete(task) {
  return Boolean(task.closedReason) || (task.repeating != null && task.repeating !== 'never')
}

/**
 * Web's blockedTasksToWake: the open tasks waiting on this one. `GET /api/v1/tasks/[id]` sends
 * `blocks` as the blocked tasks' ids (web lib/tasks/v1-task-shape.ts), so an entry is a string; an
 * object `{ id, completed }` is still read, and a completed one skipped (found landing ea9b2075).
 */
export function blockedTasksToWake(task) {
  return (task.blocks ?? [])
    .map(blocked => (typeof blocked === 'string' ? { id: blocked } : blocked))
    .filter(blocked => blocked?.id && !blocked.completed)
    .map(blocked => blocked.id)
}

/** The one comment. It must carry no marker line (no `AWAITING-…:` / `BLOCKED-…:` at a line start). */
export function testingComment(sha) {
  return (
    `🧪 On \`main\` at \`${sha.slice(0, 12)}\`, so this task is in Testing. A push to this repo's ` +
    '`main` reaches nobody until a release, which is a manual step; a person moves it to Done. ' +
    'Moved by scripts/land-to-testing.mjs (task 4a33895d).'
  )
}

/**
 * Every way a script here could complete a task, found in `text`. The test scans the repo with it,
 * so a completion cannot creep back in beside this script's own exception.
 */
export function completionCallsIn(text) {
  const patterns = [
    /complete-task-oauth/g,
    /["']?completed["']?\s*:\s*true/g,
    /completed\s*=\s*\$true/gi,
  ]
  return patterns.flatMap(pattern => text.match(pattern) ?? [])
}

export function parseArgs(argv) {
  const args = { taskId: '', sha: '', agent: 'claude', dryRun: false }
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i]
    if (arg === '--sha') args.sha = argv[++i] ?? ''
    else if (arg === '--agent') args.agent = argv[++i] ?? ''
    else if (arg === '--dry-run') args.dryRun = true
    else if (arg === '--web') args.web = argv[++i] ?? ''
    else if (!arg.startsWith('--') && !args.taskId) args.taskId = arg
    else throw new Error(`unexpected argument: ${arg}`)
  }
  if (!args.taskId) throw new Error('a task id is required (the full uuid)')
  if (!args.sha) throw new Error('--sha <the main commit carrying the task> is required')
  if (!/^[0-9a-f]{40}$/.test(args.sha)) throw new Error(`--sha must be a full sha: ${args.sha}`)
  if (!args.agent) throw new Error('--agent needs a mailbox')
  return args
}

/**
 * The move itself. `request(method, path, body)` answers `{ ok, status, json }`; the CLI passes the
 * real API, the tests a fake. Returns `{ outcome: 'testing' | 'completed', woke }`.
 */
export async function landToTesting({ taskId, sha, agentId, request }) {
  const signed = body => (agentId ? { ...body, aiAgentId: agentId } : body)
  const read = async () => {
    const response = await request('GET', `/api/v1/tasks/${taskId}`)
    if (!response.ok) throw new Error(`could not read task ${taskId}: HTTP ${response.status}`)
    // `GET /api/v1/tasks/[id]` answers `{ task, meta }`.
    return response.json.task ?? response.json
  }
  const write = async body => {
    const response = await request('PUT', `/api/v1/tasks/${taskId}`, signed(body))
    if (!response.ok) throw new Error(`could not update task ${taskId}: HTTP ${response.status}`)
  }

  const task = await read()
  if (task.completed) throw new Error(`task ${taskId} is already completed; Done is a person's move and it was made`)

  if (agentMayComplete(task)) {
    await write({ completed: true })
    return { outcome: 'completed', woke: [] }
  }

  if ((task.statusRole ?? '').trim().toLowerCase() !== TESTING_STATUS_ROLE) {
    await write({ statusRole: TESTING_STATUS_ROLE })
    const after = await read()
    if ((after.statusRole ?? '').trim().toLowerCase() !== TESTING_STATUS_ROLE) {
      throw new Error(
        `task ${taskId} did not stay in Testing (it reads ${after.statusRole ?? 'no status'}); ` +
          'does the board have the Testing column? (Manage statuses -> Testing, the board owner adds it)',
      )
    }
  }

  const woke = []
  for (const blockedId of blockedTasksToWake(task)) {
    const response = await request('DELETE', `/api/v1/tasks/${blockedId}/blockers/${taskId}`)
    if (response.ok) woke.push(blockedId)
    else console.warn(`could not remove ${taskId} as a blocker of ${blockedId}: HTTP ${response.status}`)
  }

  const comment = await request('POST', `/api/v1/tasks/${taskId}/comments`, signed({ content: testingComment(sha), type: 'MARKDOWN' }))
  if (!comment.ok) console.warn(`the task moved, but the comment failed: HTTP ${comment.status}`)

  return { outcome: 'testing', woke }
}

/** KEY=VALUE lines of a dotenv file; quotes stripped. Enough for astrid-web's .env.local. */
export function parseEnvFile(text) {
  const env = {}
  for (const line of text.split(/\r?\n/)) {
    const match = /^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?)\s*$/.exec(line)
    if (!match) continue
    env[match[1]] = match[2].replace(/^(['"])(.*)\1$/, '$2')
  }
  return env
}

async function main() {
  const args = parseArgs(process.argv.slice(2))
  const repo = resolve(fileURLToPath(new URL('..', import.meta.url)))
  const envPath = join(resolve(repo, args.web || '../astrid-web'), '.env.local')
  const env = { ...(existsSync(envPath) ? parseEnvFile(readFileSync(envPath, 'utf8')) : {}), ...process.env }
  const clientId = env.ASTRID_OAUTH_CLIENT_ID
  const clientSecret = env.ASTRID_OAUTH_CLIENT_SECRET
  if (!clientId || !clientSecret) throw new Error(`ASTRID_OAUTH_CLIENT_ID / _SECRET are not in ${envPath} or the environment`)
  const agentId = env[`ASTRID_AGENT_ID_${args.agent.toUpperCase()}`] || `ai-agent-${args.agent}`

  const tokenResponse = await fetch(`${API}/api/v1/oauth/token`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ grant_type: 'client_credentials', client_id: clientId, client_secret: clientSecret }),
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

  // A dry run cannot read back a write it did not make, so it reports the plan and stops there.
  const result = await landToTesting({
    taskId: args.taskId,
    sha: args.sha,
    agentId,
    request,
  }).catch(error => {
    if (args.dryRun && /did not stay in Testing/.test(error.message)) return { outcome: 'testing (dry run)', woke: [] }
    throw error
  })
  console.log(`${result.outcome.toUpperCase()} ${args.taskId}${result.woke.length ? `; woke ${result.woke.join(', ')}` : ''}`)
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(error => {
    console.error(`land-to-testing: ${error.message}`)
    process.exit(1)
  })
}
