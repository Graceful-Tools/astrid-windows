#Requires -Version 5.1
<#
.SYNOPSIS
    An idle tick takes other boards' work, but only once this machine is dev-only. Task fe3e13a9.

.DESCRIPTION
    Since astrid-web ADEV-452 a loop can pass later boards and its capabilities to the queue. When
    its home board is idle it is then offered Ready work that has waited on those boards and fits
    what the machine can do. The Windows loop passed neither, so this device sat idle whenever the
    Windows board was empty.

    WHAT THIS FILE PINS.
      * The loop asks with `--spill-board web --capabilities windows,node,cargo`. The board is named,
        never carried as an id (astrid-web d24d236b added the flag). Core work never spills onto or
        off the Windows board; the server enforces that, so nothing here re-implements it.
      * Spill is OFF while astrid-web's `.env.local` holds a production key or any other server
        secret (*_SECRET, *_TOKEN, *_API_KEY, ENCRYPTION_KEY, a non-local DATABASE_URL*; task
        fa8fcd84), the board login excepted. A spilled Web task is worked in that checkout,
        unattended, and an unattended run beside production credentials is what ADEV-382 exists to
        prevent. Names only: no value is read or logged.
      * Spill is OFF while the astrid-web checkout predates `--spill-board`. Its CLI refuses an
        unknown option, and the preflight would then read "could not tell" on every tick.
      * `ASTRID_FIXALL_SPILL=0` turns it off.
      * One SPILL: line per tick says which, and the loop tells /fixall the boards through
        ASTRID_FIXALL_SPILL_BOARDS.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-spill.Tests.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$LoopPath = Join-Path $RepoRoot 'scripts\fixall-loop.ps1'
$Lib = Join-Path $RepoRoot 'scripts\lib\fixall-spill.ps1'
foreach ($required in @($LoopPath, $Lib)) {
    if (-not (Test-Path $required)) {
        Write-Host "FAIL: missing $required" -ForegroundColor Red
        Write-Host 'RESULT: FAILED - the spill library is not there' -ForegroundColor Red
        exit 1
    }
}

. $Lib

$script:Failures = 0
$script:Ran = 0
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
function Assert-False([string]$What, $Actual) { Assert-Equal $What 'False' ([bool]$Actual) }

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

# A fake astrid-web checkout: its CLI knows --spill-board or not, and its .env.local holds the
# given lines (or there is none).
function New-WebCheckout([bool]$KnowsSpillBoard, [string[]]$EnvLines) {
    $path = Join-Path ([System.IO.Path]::GetTempPath()) ('fixall-spill-test-' + [guid]::NewGuid().ToString('N'))
    $sdk = Join-Path $path 'packages\astrid-sdk\src'
    New-Item -ItemType Directory -Path $sdk -Force | Out-Null
    $flags = if ($KnowsSpillBoard) { "'--spill-list', '--spill-board', '--capabilities'," } else { "'--spill-list', '--capabilities'," }
    Set-Content -Path (Join-Path $sdk 'cli.ts') -Value "const VALUED = new Set([`n  $flags`n])" -Encoding utf8
    if ($null -ne $EnvLines) { Set-Content -Path (Join-Path $path '.env.local') -Value $EnvLines -Encoding utf8 }
    return $path
}

$Dev = @('ASTRID_OAUTH_CLIENT_ID=abc', 'ASTRID_OAUTH_CLIENT_SECRET=def', 'DATABASE_URL=postgres://localhost/astrid')

Write-Host ''
Write-Host 'board spill (task fe3e13a9)' -ForegroundColor Cyan

Invoke-Case 'a dev-only machine with a current checkout asks for the Web board by name' {
    $web = New-WebCheckout $true $Dev
    try {
        $spill = Get-FixallSpill -WebRepo $web -Setting ''
        $text = @($spill.Args) -join ' '
        Assert-Match 'the Web board, by name' '(^| )--spill-board web( |$)' $text
        Assert-Match 'what this machine can do' '--capabilities windows,node,cargo( |$)' $text
        Assert-False 'no board id' ($text -match '--spill-list')
        Assert-Equal 'the boards /fixall is told' 'web' $spill.Boards
        Assert-Match 'the note says on' '^on' $spill.Note
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a production key in .env.local turns spill off, naming the key and never its value' {
    $web = New-WebCheckout $true ($Dev + @('DATABASE_URL_PROD=postgres://secret-host/prod', 'VERCEL_TOKEN=vt_123'))
    try {
        $spill = Get-FixallSpill -WebRepo $web -Setting ''
        Assert-Equal 'no spill arguments' 0 @($spill.Args).Count
        Assert-Equal 'no boards' '' $spill.Boards
        Assert-Match 'names the key' 'DATABASE_URL_PROD' $spill.Note
        Assert-Match 'names the other key' 'VERCEL_TOKEN' $spill.Note
        Assert-False 'never the value' ($spill.Note -match 'secret-host|vt_123')
        Assert-Match 'says what to do' '43a4856c' $spill.Note
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'every family of production key counts: _PROD, DATABASE_URL_DIRECT, VERCEL_, NEON, private keys' {
    foreach ($line in @('DATABASE_URL_DIRECT_PROD=x', 'DATABASE_URL_DIRECT=x', 'VERCEL_PROD=x', 'NEON_API_KEY=x',
            'GITHUB_APP_PRIVATE_KEY=x', 'STRIPE_SECRET_PROD=x')) {
        $web = New-WebCheckout $true ($Dev + @($line))
        try { Assert-Equal "off for $line" 0 @((Get-FixallSpill -WebRepo $web -Setting '').Args).Count }
        finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

Invoke-Case '43a4856c: a database URL on this machine (localhost, 127.0.0.1) is a dev value, not a production key' {
    foreach ($line in @('DATABASE_URL_DIRECT=postgresql://astrid:pw@localhost:5432/astrid',
            'DATABASE_URL_DIRECT="postgres://u:p@127.0.0.1/astrid?sslmode=disable"',
            'DATABASE_URL_DIRECT_TEST=postgres://u:p@[::1]:5432/t')) {
        $web = New-WebCheckout $true ($Dev + @($line))
        try { Assert-Match "still on for $($line.Split('=')[0]) at a local host" '^on' (Get-FixallSpill -WebRepo $web -Setting '').Note }
        finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
    }
    # ...but the same name pointing anywhere else still counts, and a local-looking word elsewhere
    # in the URL does not excuse it.
    foreach ($line in @('DATABASE_URL_DIRECT=postgres://u:p@ep-x.neon.tech/db',
            'DATABASE_URL_DIRECT=postgres://localhost:p@db.example.com/db')) {
        $web = New-WebCheckout $true ($Dev + @($line))
        try { Assert-Equal "off for a remote $($line.Split('=')[0])" 0 @((Get-FixallSpill -WebRepo $web -Setting '').Args).Count }
        finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

Invoke-Case 'fa8fcd84: any server secret counts, not only the production-named families' {
    # What this PC's .env.local actually held on 2026-12-06 with spill reading "on": none of these
    # matched the _PROD / VERCEL_ / PRIVATE_KEY families, and every one reaches a live service.
    foreach ($line in @('ENCRYPTION_KEY=x', 'NEXTAUTH_SECRET=x', 'GITHUB_CLIENT_SECRET=x', 'GITHUB_WEBHOOK_SECRET=x',
            'CLAUDE_REMOTE_WEBHOOK_SECRET=x', 'BLOB_READ_WRITE_TOKEN=x', 'UPSTASH_REDIS_REST_TOKEN=x', 'NPM_TOKEN=x',
            'GITHUB_TOKEN=x', 'ANTHROPIC_API_KEY=x', 'OPENAI_API_KEY=x', 'GEMINI_API_KEY=x', 'RESEND_API_KEY=x',
            'DATABASE_URL_STAGING=postgres://u:p@ep-x.neon.tech/db', 'DATABASE_URL=postgres://u:p@ep-x.neon.tech/db')) {
        $web = New-WebCheckout $true ($Dev + @($line))
        try {
            $spill = Get-FixallSpill -WebRepo $web -Setting ''
            Assert-Equal "off for $($line.Split('=')[0])" 0 @($spill.Args).Count
            Assert-Match "names $($line.Split('=')[0])" ([regex]::Escape($line.Split('=')[0])) $spill.Note
        }
        finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

Invoke-Case 'fa8fcd84: what a dev-only machine keeps is not a secret' {
    # The board login, public ids, and local URLs: the dev-only .env.local this PC was left with.
    $kept = $Dev + @('ASTRID_AGENT_ID_CLAUDE=u', 'ASTRID_OAUTH_LIST_ID=l', 'GOOGLE_CLIENT_ID=g', 'GITHUB_APP_ID=1',
        'GITHUB_CLIENT_ID=c', 'NEXT_PUBLIC_POSTHOG_KEY=phc_x', 'VAPID_PUBLIC_KEY=v', 'REDIS_URL=', 'UPSTASH_REDIS_REST_URL=',
        'DATABASE_URL_DIRECT=postgresql://u:p@localhost:5432/astrid', 'NEXTAUTH_URL=http://localhost:3000', 'NODE_ENV=development')
    $web = New-WebCheckout $true $kept
    try { Assert-Match 'still on' '^on' (Get-FixallSpill -WebRepo $web -Setting '').Note }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a production key left empty is not a key' {
    $web = New-WebCheckout $true ($Dev + @('DATABASE_URL_PROD=', '# VERCEL_TOKEN=commented'))
    try { Assert-Match 'still on' '^on' (Get-FixallSpill -WebRepo $web -Setting '').Note }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a checkout that predates --spill-board gets no spill, because its CLI would refuse it' {
    $web = New-WebCheckout $false $Dev
    try {
        $spill = Get-FixallSpill -WebRepo $web -Setting ''
        Assert-Equal 'no spill arguments' 0 @($spill.Args).Count
        Assert-Match 'says why' 'predates' $spill.Note
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'ASTRID_FIXALL_SPILL=0 turns it off' {
    $web = New-WebCheckout $true $Dev
    try {
        $spill = Get-FixallSpill -WebRepo $web -Setting '0'
        Assert-Equal 'no spill arguments' 0 @($spill.Args).Count
        Assert-Match 'says why' 'ASTRID_FIXALL_SPILL=0' $spill.Note
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

# The loop's wiring, over its parsed AST: the loop cannot run inside the gate (it takes a
# machine-wide lock and starts a session).
$tokens = $null; $errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($LoopPath, [ref]$tokens, [ref]$errors)
$loopText = $ast.Extent.Text

Invoke-Case 'the loop asks once per tick, logs it, and passes it to the preflight' {
    Assert-Match 'dot-sources the library' "lib\\fixall-spill\.ps1" $loopText
    Assert-Match 'asks with the setting' 'Get-FixallSpill -WebRepo \$WebRepo -Setting \$env:ASTRID_FIXALL_SPILL' $loopText
    Assert-Match 'one SPILL: line' 'Say "  SPILL: \$\(\$spill\.Note\)"' $loopText
    $preflight = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] -and
            $n.Extent.Text -match "(?s)agent-queue-status\.ts'.*'--board', 'windows'" }, $true) | Select-Object -First 1
    Assert-True 'the preflight is found' ($null -ne $preflight)
    if ($preflight) { Assert-Match 'carries the spill arguments' '\$spill\.Args' $preflight.Extent.Text }
    Assert-Match 'tells /fixall which boards' '\$env:ASTRID_FIXALL_SPILL_BOARDS = \$spill\.Boards' $loopText
}

Invoke-Case 'ADEV-814: a spill worktree branch is keyed to the claimed task''s identifier, never a uuid' {
    # The ship bot lands only agent/claude-code/<IDENTIFIER>-... branches (web ADEV-812): a branch
    # named for a uuid prefix or a parent task sits green and never merges.
    $commandText = Get-Content -Raw -Encoding UTF8 (Join-Path $RepoRoot '.claude\commands\fixall.md')
    Assert-False 'no uuid-keyed web branch' ($commandText -match 'agent/claude/<id>')
    Assert-False 'no agent/claude/ prefix for an android branch' ($commandText -match '-b agent/claude/<identifier>')
    Assert-Match 'the web worktree names the identifier' 'astrid-web-wt-<id> -b agent/claude-code/<IDENTIFIER>-<slug>' $commandText
    Assert-Match 'says why' 'never a uuid prefix or a parent' $commandText
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "RESULT: FAILED - $($script:Failures) failure(s) in $($script:Ran) case(s)" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: OK - $($script:Ran) case(s), $($script:Checks) assertion(s)" -ForegroundColor Green
exit 0
