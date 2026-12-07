# The GitHub identity an unattended /fixall run pushes as: the Astrid Agent Coder app, never a
# person (astrid-web ADEV-563; task fa8fcd84). Dot-sourced by fixall-loop.ps1; pinned by
# scripts/tests/fixall-identity.Tests.ps1.
#
# The token comes from astrid-web's scripts/agent-gh-token.ps1, which reads the app's key from
# Credential Manager (stored once per machine with -StoreKey, ADEV-651). It is an installation
# token, valid for an hour and scoped to $Repos. Git also gets a credential helper that mints on
# demand, so a push late in a long run still authenticates as the app.

function Get-FixallCoderIdentity {
    <#
    .SYNOPSIS
        Mint a coder-app token and return the environment a run's session gets.
    .OUTPUTS
        Ok   - whether a token was minted
        Env  - ordered name/value pairs to set for the child (empty when not Ok)
        Note - one line for the log; never contains the token
    #>
    param(
        [Parameter(Mandatory)][string]$WebRepo,
        [string]$Pwsh,
        [Parameter(Mandatory)][string]$Repos,
        [Parameter(Mandatory)][string]$GhConfigDir,
        # The harness the loop runs; names the commit identity, agent-<harness>@astrid.cc.
        [string]$Harness = 'claude-code',
        # Injected by the tests; the default runs agent-gh-token.ps1 for real.
        [scriptblock]$Mint
    )
    $script = Join-Path $WebRepo 'scripts\agent-gh-token.ps1'
    $fail = { param($Why) [pscustomobject]@{ Ok = $false; Env = [ordered]@{}; Note = $Why } }
    $how = "store the key once: pwsh $script -StoreKey <app.pem> -AppId <id>"

    if (-not $Pwsh) { return & $fail "no pwsh (PowerShell 7), which runs agent-gh-token.ps1: winget install Microsoft.PowerShell" }

    if (-not $Mint) {
        $Mint = {
            param($Script, $Pwsh)
            $err = [System.IO.Path]::GetTempFileName()
            try {
                # The scope travels in the environment, so the helper git runs later sees it too.
                $out = & $Pwsh -NoProfile -File $Script 2> $err
                [pscustomobject]@{ ExitCode = $LASTEXITCODE; Out = (@($out) -join "`n"); Err = (Get-Content $err -Raw) }
            }
            finally { Remove-Item $err -Force -ErrorAction SilentlyContinue }
        }
    }

    $previous = $env:ASTRID_AGENT_GH_REPOS
    $env:ASTRID_AGENT_GH_REPOS = $Repos
    try { $result = & $Mint $script $Pwsh }
    finally { $env:ASTRID_AGENT_GH_REPOS = $previous }

    $token = ([string]$result.Out).Trim()
    if ($result.ExitCode -ne 0 -or -not $token -or $token -match '\s') {
        $why = ([string]$result.Err).Trim() -replace '\s+', ' '
        if (-not $why) { $why = "agent-gh-token.ps1 exited $($result.ExitCode) without a token" }
        return & $fail "cannot mint the coder-app token ($why); $how"
    }

    # git runs a helper that starts with '!' through sh and appends the operation ("get"):
    # forward slashes, and quotes around paths that may hold spaces.
    $helper = '!"' + ($Pwsh -replace '\\', '/') + '" -NoProfile -File "' + ($script -replace '\\', '/') + '" -GitCredential'
    # GIT_CONFIG_PARAMETERS is how git passes `-c key=value` to its children. Not the
    # GIT_CONFIG_COUNT/KEY_n/VALUE_n trio: the empty `credential.helper=` that clears every inherited
    # helper (Git Credential Manager, which holds Jon) would be an EMPTY variable, which PowerShell
    # deletes on assignment, and git then refuses to run at all ("missing config value
    # GIT_CONFIG_VALUE_0"). Each entry is single-quoted the way git's sq_quote does it.
    $quote = { param($s) "'" + ($s -replace "'", "'\''") + "'" }
    $gitParams = (& $quote 'credential.helper=') + ' ' + (& $quote "credential.https://github.com.helper=$helper")
    # The commits themselves are the agent's too (task 84cdfa06): the token decides who PUSHES, but
    # git takes the AUTHOR from user.email, which on this PC is Jon's personal address, so every
    # loop commit carried it. `agent-<harness>@astrid.cc` is the agent identity rule (2026-11-24).
    # The environment wins over every git config, and a person's interactive session never sees it.
    $agentName = "Astrid Agent ($Harness)"
    $agentEmail = "agent-$Harness@astrid.cc"
    $vars = [ordered]@{
        GH_TOKEN              = $token
        GH_CONFIG_DIR         = $GhConfigDir
        ASTRID_AGENT_GH_REPOS = $Repos
        GIT_CONFIG_PARAMETERS = $gitParams
        GIT_AUTHOR_NAME       = $agentName
        GIT_AUTHOR_EMAIL      = $agentEmail
        GIT_COMMITTER_NAME    = $agentName
        GIT_COMMITTER_EMAIL   = $agentEmail
    }
    return [pscustomobject]@{ Ok = $true; Env = $vars; Note = "pushing as app/astrid-agent-coder ($Repos), committing as $agentEmail" }
}
