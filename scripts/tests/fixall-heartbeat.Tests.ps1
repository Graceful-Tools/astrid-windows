#Requires -Version 5.1
<#
.SYNOPSIS
    The loop renews its claim leases for the life of the run. Task cbab533d.

.DESCRIPTION
    WHAT CHANGED UPSTREAM. astrid-web ADEV-449 (PR #1123, production 2026-11-29) makes every claim
    `claim-fixall-task.ts` takes carry a 15-minute lease, and adds a sidecar that renews it:

        npx tsx scripts/heartbeat-held-claims.ts --loop --agent claude --list <board> --until-pid <pid>

    Nothing here renewed it, so once this machine's astrid-web checkout reached that revision a task
    longer than 15 minutes would go back to Ready under a live run, and the next tick could take it
    again. And a dead run still held its task for the 180 minutes of the stale-Doing board sweep.

    WHAT THIS FILE PINS.
      * The sidecar is astrid-web's, started with the board id the preflight resolved BY NAME (no id
        in this repo) and `--until-pid` the LOOP's pid - the launcher, as the Mac loop's `$$` is. The
        loop outlives its claude child, releases that child's claims after it, and only then exits;
        a hard-killed loop stops the sidecar, and the task returns to Ready by lease expiry.
      * It is started BEFORE the claude child: it renews only leases taken after it started.
      * It is stopped in the main `finally`, however the tick ends.
      * The 180-minute board sweep runs only while the sibling checkout PREDATES leases. With leases,
        a dead run's task comes back by lease expiry, and the sweep would be a second, slower answer.
        Without them (this machine's checkout on 2026-11-29 was a week behind), dropping it would
        strand an interactive session's claim for ever - so the sweep is a transition fallback,
        gated on the checkout, not deleted.
      * One sidecar per board this tick may work, spill boards included (task 4b03915e): the script
        reads only the board in `--list`, so a Web claim under a Windows-only sidecar lapsed.
      * No worker id is passed (ADEV-448): `claim-fixall-task.ts` takes none, so the claims carry
        none, and a heartbeat under a worker id skips a claim that does not carry it.

    The renewal itself (which leases, the HTTP call, stopping on the pid) is astrid-web's and is
    tested there. This file asserts the delegation, the gating, and that a stop really stops.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-heartbeat.Tests.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$LoopPath = Join-Path $RepoRoot 'scripts\fixall-loop.ps1'
$Lib = Join-Path $RepoRoot 'scripts\lib\fixall-heartbeat.ps1'
foreach ($required in @($LoopPath, $Lib)) {
    if (-not (Test-Path $required)) {
        Write-Host "FAIL: missing $required" -ForegroundColor Red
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

function New-WebCheckout([bool]$WithLeases) {
    $path = Join-Path ([System.IO.Path]::GetTempPath()) ('fixall-heartbeat-test-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path (Join-Path $path 'scripts\lib') -Force | Out-Null
    Set-Content -Path (Join-Path $path 'scripts\heartbeat-held-claims.ts') -Value '// tick' -Encoding utf8
    if ($WithLeases) {
        Set-Content -Path (Join-Path $path 'scripts\lib\heartbeat-loop.ts') -Value '// loop' -Encoding utf8
    }
    return $path
}

Write-Host ''
Write-Host 'the heartbeat sidecar (task cbab533d)' -ForegroundColor Cyan

Invoke-Case 'a checkout with the sidecar loop has leases; one without does not' {
    $new = New-WebCheckout $true
    $old = New-WebCheckout $false
    try {
        Assert-True 'ADEV-449 checkout' (Test-WebClaimLeases -WebRepo $new)
        Assert-False 'pre-ADEV-449 checkout' (Test-WebClaimLeases -WebRepo $old)
        Assert-False 'no checkout at all' (Test-WebClaimLeases -WebRepo (Join-Path $old 'missing'))
    }
    finally { Remove-Item $new, $old -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'the sidecar is astrid-web''s, in loop mode, watching the given pid' {
    $argv = @(Get-HeartbeatArgs -ListId 'list-1' -UntilPid 4242)
    $text = $argv -join ' '
    Assert-Equal 'the script' 'scripts/heartbeat-held-claims.ts' $argv[0]
    Assert-Match 'loop mode' '(^| )--loop( |$)' $text
    Assert-Match 'as this harness' '--agent claude( |$)' $text
    Assert-Match 'on the resolved board' '--list list-1( |$)' $text
    Assert-Match 'until the launcher exits' '--until-pid 4242( |$)' $text
    # The claims carry no worker id, so a heartbeat under one would skip them all.
    Assert-False 'no worker id' ($text -match '--worker')
}

Invoke-Case 'no board id means no sidecar, and says why' {
    $web = New-WebCheckout $true
    try {
        $script:asked = 0
        $result = Start-FixallHeartbeat -Tsx 'tsx.cmd' -WebRepo $web -ListId '' -UntilPid 1 `
            -OutFile 'o' -ErrFile 'e' -Starter { param($File, $ArgList, $Dir, $Out, $Err) $script:asked++ }
        Assert-Equal 'nothing started' 0 $script:asked
        Assert-True 'no process' ($null -eq $result.Process)
        Assert-Match 'the reason names the board' 'board' $result.Note
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a checkout without leases starts nothing - there is nothing to renew' {
    $web = New-WebCheckout $false
    try {
        $script:asked = 0
        $result = Start-FixallHeartbeat -Tsx 'tsx.cmd' -WebRepo $web -ListId 'list-1' -UntilPid 1 `
            -OutFile 'o' -ErrFile 'e' -Starter { param($File, $ArgList, $Dir, $Out, $Err) $script:asked++ }
        Assert-Equal 'nothing started' 0 $script:asked
        Assert-True 'no process' ($null -eq $result.Process)
        Assert-Match 'the reason says the checkout predates leases' 'lease' $result.Note
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a checkout with leases starts the sidecar from astrid-web''s directory' {
    $web = New-WebCheckout $true
    try {
        $script:seen = $null
        $result = Start-FixallHeartbeat -Tsx 'C:\x\tsx.cmd' -WebRepo $web -ListId 'list-1' -UntilPid 77 `
            -OutFile 'o.txt' -ErrFile 'e.txt' -Starter {
            param($File, $ArgList, $Dir, $Out, $Err)
            $script:seen = [pscustomobject]@{ File = $File; Args = ($ArgList -join ' '); Dir = $Dir; Out = $Out }
            return 'a-process'
        }
        Assert-True 'started' ($null -ne $script:seen)
        if (-not $script:seen) { return }
        Assert-Equal 'with tsx' 'C:\x\tsx.cmd' $script:seen.File
        Assert-Match 'running the sidecar' 'heartbeat-held-claims\.ts --loop' $script:seen.Args
        Assert-Match 'watching the pid' '--until-pid 77' $script:seen.Args
        # Its .env.local and OAuth pair are astrid-web's.
        Assert-Equal 'from astrid-web' $web $script:seen.Dir
        Assert-Equal 'output kept for the log' 'o.txt' $script:seen.Out
        Assert-Equal 'the process is handed back' 'a-process' $result.Process
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a starter that throws is a note, not a dead tick' {
    $web = New-WebCheckout $true
    try {
        $result = Start-FixallHeartbeat -Tsx 'tsx.cmd' -WebRepo $web -ListId 'list-1' -UntilPid 1 `
            -OutFile 'o' -ErrFile 'e' -Starter { param($File, $ArgList, $Dir, $Out, $Err) throw 'no node' }
        Assert-True 'no process' ($null -eq $result.Process)
        Assert-Match 'the failure is said' 'no node' $result.Note
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

# Records every start, and hands back a stand-in process naming the board it was given.
$RecordStart = {
    param($File, $ArgList, $Dir, $Out, $Err)
    $board = $ArgList[[array]::IndexOf($ArgList, '--list') + 1]
    $script:started += [pscustomobject]@{ Board = $board; Out = $Out; Err = $Err }
    return "process-for-$board"
}

Invoke-Case 'with spill on, the heartbeat covers the spill boards too (task 4b03915e)' {
    $web = New-WebCheckout $true
    try {
        $script:started = @()
        $running = @{}
        $notes = @(Start-FixallHeartbeats -Running $running -Tsx 'tsx.cmd' -WebRepo $web -UntilPid 7 `
                -ListIds @('windows-board', 'web-board', 'android-board', 'web-board', '') -LogBase 'hb' -Starter $RecordStart)
        Assert-Equal 'one sidecar per board, home first' 'windows-board,web-board,android-board' (@($script:started.Board) -join ',')
        # Start-Process truncates its redirect targets, so a shared file would lose the others' lines.
        Assert-Equal 'each with its own output' 6 @(@($script:started.Out) + @($script:started.Err) | Select-Object -Unique).Count
        Assert-Equal 'all kept, to be stopped' 3 $running.Count
        Assert-Equal 'the process is kept' 'process-for-web-board' $running['web-board'].Process
        Assert-Equal 'its output file is kept for the log' $script:started[1].Out $running['web-board'].OutFile
        Assert-Equal 'a note each' 3 $notes.Count
        Assert-Match 'naming the board' 'web-board' $notes[1]
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a chained run adds only the boards nothing covers yet' {
    # The server lists spill boards only as far as the first that offers work, so a later run's
    # queue can name a board the first run's did not.
    $web = New-WebCheckout $true
    try {
        $script:started = @()
        $running = @{}
        $common = @{ Running = $running; Tsx = 'tsx.cmd'; WebRepo = $web; UntilPid = 7; LogBase = 'hb'; Starter = $RecordStart }
        $null = Start-FixallHeartbeats @common -ListIds @('windows-board', 'web-board')
        $notes = @(Start-FixallHeartbeats @common -ListIds @('windows-board', 'web-board', 'android-board'))
        Assert-Equal 'no board twice' 'windows-board,web-board,android-board' (@($script:started.Board) -join ',')
        Assert-Equal 'only the new one is noted' 1 $notes.Count
        Assert-Equal 'nothing new is quiet' 0 @(Start-FixallHeartbeats @common -ListIds @('windows-board')).Count
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'no board at all is said once, not per run' {
    $web = New-WebCheckout $true
    try {
        $script:started = @()
        $running = @{}
        $common = @{ Running = $running; Tsx = 'tsx.cmd'; WebRepo = $web; UntilPid = 7; LogBase = 'hb'; Starter = $RecordStart }
        Assert-Match 'the reason names the board' 'no board id' (@(Start-FixallHeartbeats @common -ListIds @('')) -join ' ')
        Assert-Equal 'nothing started' 0 $script:started.Count
        Assert-Equal 'and not repeated' 0 @(Start-FixallHeartbeats @common -ListIds @()).Count
    }
    finally { Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'stopping kills the sidecar AND its child, as tsx.cmd -> node is' {
    # cmd.exe running ping stands in for tsx.cmd running node: killing only the cmd leaves the
    # child renewing leases for a run that has ended.
    $proc = Start-Process -FilePath $env:ComSpec -ArgumentList '/c ping -n 60 127.0.0.1 >nul' `
        -WindowStyle Hidden -PassThru
    Start-Sleep -Milliseconds 800
    $child = Get-CimInstance Win32_Process -Filter "ParentProcessId = $($proc.Id)" -ErrorAction SilentlyContinue |
        Select-Object -First 1
    Stop-FixallHeartbeat -Process $proc
    Start-Sleep -Milliseconds 500
    Assert-True 'the wrapper is gone' ($null -eq (Get-Process -Id $proc.Id -ErrorAction SilentlyContinue))
    Assert-True 'the child existed' ($null -ne $child)
    if ($child) {
        Assert-True 'and is gone too' ($null -eq (Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue))
    }
}

Invoke-Case 'stopping nothing is quiet' {
    Stop-FixallHeartbeat -Process $null
    Assert-True 'no throw' $true
}

# ── The wiring, over the parsed loop ──────────────────────────────────────────────────────────
$tokens = $null
$errors = $null
$Ast = [System.Management.Automation.Language.Parser]::ParseFile($LoopPath, [ref]$tokens, [ref]$errors)
$Commands = @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true))
function Find-LoopCommand([string[]]$AllOf) {
    foreach ($cmd in $Commands) {
        $ok = $true
        foreach ($needle in $AllOf) { if ($cmd.Extent.Text -notmatch $needle) { $ok = $false; break } }
        if ($ok) { return $cmd }
    }
    return $null
}
$StartSidecar = Find-LoopCommand @('^Start-FixallHeartbeats\b')
$StartRun = Find-LoopCommand @('^Start-Process', 'ClaudeCmd')
$BoardRelease = Find-LoopCommand @('^Invoke-DoingRelease\b', '-Board')
$MainTry = @($Ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.TryStatementAst] }, $true) |
    Where-Object { $_.Finally -and $_.Finally.Extent.Text -match 'releaseLock' }) | Select-Object -First 1

Write-Host ''
Write-Host 'the loop runs the sidecar for the life of the run' -ForegroundColor Cyan

Invoke-Case 'the loop loads the library and starts the sidecar' {
    Assert-True 'dot-sources it' ((Get-Content $LoopPath -Raw) -match 'lib\\fixall-heartbeat\.ps1')
    Assert-True 'starts it' ($null -ne $StartSidecar)
    if (-not $StartSidecar) { return }
    # The loop is the launcher - the Mac loop passes its own $$ for the same reason.
    Assert-Match 'until THIS loop exits' '-UntilPid \$PID\b' $StartSidecar.Extent.Text
    # The ids the preflight resolved by name; never one written down here. This run's own queue, so
    # a chained run covers a board the first run's preflight did not list.
    Assert-Match 'on the board the preflight resolved' '-ListIds [^\r\n]*\$Queue\.ListId' $StartSidecar.Extent.Text
    Assert-Match 'and on the spill boards it named (task 4b03915e)' '-ListIds [^\r\n]*\$Queue\.SpillListIds' $StartSidecar.Extent.Text
}

Invoke-Case 'started before the claude child, which is what claims' {
    if (-not $StartSidecar -or -not $StartRun) { Assert-True 'both found' $false; return }
    Assert-True 'before Start-Process' ($StartSidecar.Extent.StartOffset -lt $StartRun.Extent.StartOffset)
}

Invoke-Case 'stopped in the finally, however the tick ends' {
    Assert-True 'the main try is there' ($null -ne $MainTry)
    if ($MainTry) { Assert-Match 'its finally stops the sidecar' 'Stop-FixallHeartbeat' $MainTry.Finally.Extent.Text }
}

Invoke-Case 'the 180-minute board sweep runs only while the checkout predates leases' {
    Assert-True 'the fallback call is still there' ($null -ne $BoardRelease)
    if (-not $BoardRelease) { return }
    $guard = $BoardRelease.Parent
    while ($guard -and -not ($guard -is [System.Management.Automation.Language.IfStatementAst])) { $guard = $guard.Parent }
    Assert-True 'inside an if' ($null -ne $guard)
    if ($guard) { Assert-Match 'gated on lease support' '-not \$WebHasLeases' $guard.Clauses[0].Item1.Extent.Text }
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "RESULT: FAILED - $($script:Failures) failure(s) in $($script:Ran) case(s)" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: OK - $($script:Ran) case(s), $($script:Checks) assertion(s)" -ForegroundColor Green
exit 0
