#Requires -Version 5.1
<#
.SYNOPSIS
    The unattended loop pushes as the Astrid Agent Coder app, never as Jon. Task fa8fcd84.

.DESCRIPTION
    astrid-web ADEV-563 made the unattended machines push as the coder app. The Mac loop has done
    it since; this one kept using whatever `gh auth` and Git Credential Manager held, which on this
    PC is Jon's personal login with repo and workflow scopes. ADEV-651 made the key storable on
    Windows (2026-12-06), so the loop can follow the Mac's rule now.

    WHAT THIS FILE PINS.
      * Get-FixallCoderIdentity mints a token and returns the environment the session gets:
        GH_TOKEN, a gh config directory of its own (a person's `gh auth` is never read), a git
        credential helper that mints on demand (so `git push` uses the app too, after the token's
        hour), and the repos the token is scoped to.
      * The token is never in the note that goes to the log.
      * A failed mint is not Ok, and the note says how to store the key. The loop then stops
        rather than fall back to a person's login, the same rule as the Mac loop.
      * The loop clears personal tokens, applies the environment before EVERY run (a chained run
        may start after the first token's hour), and fails the tick without one.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-identity.Tests.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$LoopPath = Join-Path $RepoRoot 'scripts\fixall-loop.ps1'
$Lib = Join-Path $RepoRoot 'scripts\lib\fixall-identity.ps1'
foreach ($required in @($LoopPath, $Lib)) {
    if (-not (Test-Path $required)) {
        Write-Host "FAIL: missing $required" -ForegroundColor Red
        Write-Host 'RESULT: FAILED - the coder identity is not there' -ForegroundColor Red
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

$Web = 'C:\work\astrid-web'
$Pwsh = 'C:\Program Files\PowerShell\7\pwsh.exe'
$Repos = 'astrid-windows,astrid-core,astrid-web,astrid-android'

Write-Host ''
Write-Host 'coder-app identity for the unattended loop (task fa8fcd84)' -ForegroundColor Cyan

Invoke-Case 'a minted token becomes GH_TOKEN, with its own gh config and a git helper that mints on demand' {
    $id = Get-FixallCoderIdentity -WebRepo $Web -Pwsh $Pwsh -Repos $Repos -GhConfigDir 'C:\h\.config\astrid-agent-gh' `
        -Mint { param($Script, $Pwsh) [pscustomobject]@{ ExitCode = 0; Out = 'ghs_faketoken123'; Err = '' } }
    Assert-True 'ok' $id.Ok
    Assert-Equal 'GH_TOKEN' 'ghs_faketoken123' $id.Env['GH_TOKEN']
    Assert-Equal 'its own gh config, never a person''s' 'C:\h\.config\astrid-agent-gh' $id.Env['GH_CONFIG_DIR']
    Assert-Equal 'the scope, for the token and the helper alike' $Repos $id.Env['ASTRID_AGENT_GH_REPOS']
    # First an empty helper, which clears every inherited one (Git Credential Manager holds Jon), then
    # the token script in credential-helper mode for github.com. git runs a helper that starts with !
    # through sh, appending "get": forward slashes, quoted paths.
    Assert-Equal 'git -c entries: clear, then the app helper' `
        ("'credential.helper=' 'credential.https://github.com.helper=!" + '"C:/Program Files/PowerShell/7/pwsh.exe" -NoProfile -File "C:/work/astrid-web/scripts/agent-gh-token.ps1" -GitCredential' + "'") `
        $id.Env['GIT_CONFIG_PARAMETERS']
    # The trap the trio fell into: PowerShell deletes a variable assigned ''. git then refuses to run.
    foreach ($name in $id.Env.Keys) { Assert-True "$name is not empty, so assigning it cannot delete it" ([string]$id.Env[$name]).Length }
    Assert-False 'not the COUNT/KEY/VALUE trio' $id.Env.Contains('GIT_CONFIG_COUNT')
    Assert-False 'the note never carries the token' ($id.Note -match 'ghs_faketoken123')
    Assert-Match 'the note says who pushes' 'astrid-agent-coder' $id.Note
}

Invoke-Case 'commits are authored and committed by the agent, never the person in git config (task 84cdfa06)' {
    $id = Get-FixallCoderIdentity -WebRepo $Web -Pwsh $Pwsh -Repos $Repos -GhConfigDir 'C:\h\g' `
        -Mint { param($Script, $Pwsh) [pscustomobject]@{ ExitCode = 0; Out = 'ghs_faketoken123'; Err = '' } }
    Assert-Equal 'author email' 'agent-claude-code@astrid.cc' $id.Env['GIT_AUTHOR_EMAIL']
    Assert-Equal 'committer email' 'agent-claude-code@astrid.cc' $id.Env['GIT_COMMITTER_EMAIL']
    Assert-Equal 'author name' 'Astrid Agent (claude-code)' $id.Env['GIT_AUTHOR_NAME']
    Assert-Equal 'committer name' 'Astrid Agent (claude-code)' $id.Env['GIT_COMMITTER_NAME']
    Assert-Match 'the note says who commits' 'committing as agent-claude-code@astrid\.cc' $id.Note
    $codex = Get-FixallCoderIdentity -WebRepo $Web -Pwsh $Pwsh -Repos $Repos -GhConfigDir 'C:\h\g' -Harness 'codex' `
        -Mint { param($Script, $Pwsh) [pscustomobject]@{ ExitCode = 0; Out = 'ghs_x'; Err = '' } }
    Assert-Equal 'the harness names the address' 'agent-codex@astrid.cc' $codex.Env['GIT_AUTHOR_EMAIL']
}

Invoke-Case 'a failed mint is not Ok, says how to store the key, and sets nothing' {
    $id = Get-FixallCoderIdentity -WebRepo $Web -Pwsh $Pwsh -Repos $Repos -GhConfigDir 'C:\h\g' `
        -Mint { param($Script, $Pwsh) [pscustomobject]@{ ExitCode = 1; Out = ''; Err = 'agent-gh-token: no coder key in Credential Manager' } }
    Assert-False 'not ok' $id.Ok
    Assert-Equal 'no environment' 0 $id.Env.Count
    Assert-Match 'passes on why' 'no coder key' $id.Note
    Assert-Match 'says how to store it' '-StoreKey' $id.Note
}

Invoke-Case 'an exit 0 that printed no token is a failure, not an empty GH_TOKEN' {
    $id = Get-FixallCoderIdentity -WebRepo $Web -Pwsh $Pwsh -Repos $Repos -GhConfigDir 'C:\h\g' `
        -Mint { param($Script, $Pwsh) [pscustomobject]@{ ExitCode = 0; Out = ''; Err = '' } }
    Assert-False 'not ok' $id.Ok
    Assert-Equal 'no environment' 0 $id.Env.Count
}

Invoke-Case 'no pwsh is a failure that names it: agent-gh-token.ps1 is run by PowerShell 7' {
    $id = Get-FixallCoderIdentity -WebRepo $Web -Pwsh '' -Repos $Repos -GhConfigDir 'C:\h\g' `
        -Mint { param($Script, $Pwsh) throw 'must not be called' }
    Assert-False 'not ok' $id.Ok
    Assert-Match 'names pwsh' 'pwsh' $id.Note
}

# The loop's wiring, over its parsed AST: the loop cannot run inside the gate.
$tokens = $null; $errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($LoopPath, [ref]$tokens, [ref]$errors)
$loopText = $ast.Extent.Text

Invoke-Case 'the loop takes the identity before every run, drops personal tokens, and fails without one' {
    Assert-Match 'dot-sources the library' 'lib\\fixall-identity\.ps1' $loopText
    Assert-Match 'drops personal tokens first' "Remove-Item -Path 'Env:GITHUB_TOKEN', 'Env:GH_ENTERPRISE_TOKEN', 'Env:GITHUB_ENTERPRISE_TOKEN'" $loopText
    Assert-Match 'mints for this run' '\$identity = Get-FixallCoderIdentity -WebRepo \$WebRepo' $loopText
    # Returned from the run, not Finish: a Finish mid-chain would exit past the chain's bookkeeping.
    Assert-Match 'stops rather than push as a person' "(?s)if \(-not \`$identity\.Ok\) \{\s*return `"RESULT: FAILED - " $loopText
    Assert-Match 'applies every variable for the child' "(?s)foreach \(\`$kv in \`$identity\.Env\.GetEnumerator\(\)\) \{\s*Set-Item -Path \(`"env:`" \+ \`$kv\.Key\) -Value \`$kv\.Value" $loopText
    # Before the child starts, inside the run loop: the mint must come before Start-Process.
    $mintAt = $loopText.IndexOf('$identity = Get-FixallCoderIdentity')
    $startAt = $loopText.IndexOf('$proc = Start-Process -FilePath $ClaudeCmd')
    Assert-True 'minted before the child starts' ($mintAt -gt 0 -and $startAt -gt $mintAt)
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "RESULT: FAILED - $($script:Failures) failure(s) in $($script:Ran) case(s)" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: OK - $($script:Ran) case(s), $($script:Checks) assertion(s)" -ForegroundColor Green
exit 0
