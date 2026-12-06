# Whether an idle tick may take other boards' work (ADEV-452 spill), and the queue arguments that
# ask for it. Task fe3e13a9. Dot-sourced by fixall-loop.ps1; pinned by
# scripts/tests/fixall-spill.Tests.ps1.
#
# The rule for WHICH work may spill (home first, a 45-minute wait, capabilities, never core onto or
# off the Windows board) is astrid-web's and the server applies it. What is decided here is only
# whether this machine should ask at all.

# Server secrets by NAME. A key that is present but empty does not count. Values are never read
# into anything that is logged. This started as the production families astrid-web's bootstrap
# flags (_PROD, VERCEL_, PRIVATE_KEY), but on 2026-12-06 this PC read "dev-only" while holding an
# encryption key, a blob-store write token, an npm publish token, three model API keys and a hosted
# staging database (task fa8fcd84). So any *_SECRET, *_TOKEN, *_API_KEY and any database URL counts
# too. The one secret a dev-only machine keeps is the board login, ASTRID_OAUTH_CLIENT_SECRET.
$script:FixallProductionKey = '^(?!ASTRID_OAUTH_CLIENT_SECRET=)(DATABASE_URL\w*|\w+_PROD(_\w+)?|VERCEL_\w+|NEON_API_KEY|\w*PRIVATE_KEY|\w+_SECRET|\w+_TOKEN|\w+_API_KEY|ENCRYPTION_KEY)=.'

# A connection string whose HOST is this machine is a dev database, whatever the key is called:
# astrid-web's own setup puts the local Postgres in DATABASE_URL_DIRECT (task 43a4856c). The host is
# what follows the last '@' of the authority (or '//' when there are no credentials), so a password
# that happens to say "localhost" excuses nothing.
$script:FixallLocalDatabaseUrl = '^[A-Za-z0-9_]+=["'']?[a-z][a-z0-9+.-]*://([^/@]*@|(?![^/]*@))(localhost|127\.0\.0\.1|\[::1\])([:/?"'']|$)'

function Get-FixallSpill {
    <#
    .SYNOPSIS
        The spill arguments for this tick's queue preflight, and one line saying why.
    .OUTPUTS
        Args   - extra arguments for agent-queue-status.ts (empty when spill is off)
        Boards - the boards spilled from, comma-separated, for /fixall (empty when off)
        Note   - the reason, for the tick's log; starts with "on" or "off"
    #>
    param(
        [Parameter(Mandatory)][string]$WebRepo,
        [string]$Setting,
        # Get-AndroidToolchainStatus's answer (scripts/lib/android-toolchain.ps1); absent = no Android.
        $Android
    )
    $off = { param($Why) [pscustomobject]@{ Args = @(); Boards = ''; Note = "off: $Why" } }

    if ($Setting -eq '0') { return & $off 'turned off by ASTRID_FIXALL_SPILL=0' }

    # The CLI refuses an option it does not know, which the preflight would read as "could not
    # tell" on every tick. So ask only a checkout that has the flag (astrid-web d24d236b).
    $cli = Join-Path $WebRepo 'packages\astrid-sdk\src\cli.ts'
    if (-not (Test-Path $cli) -or -not (Select-String -Path $cli -Pattern "'--spill-board'" -SimpleMatch -Quiet)) {
        return & $off 'the astrid-web checkout predates --spill-board (d24d236b); bring it to origin/main'
    }

    # A spilled Web task is worked in that checkout with nobody watching, so the machine must hold no
    # production credential first (ADEV-382: an unattended run never sits beside production keys).
    $envFile = Join-Path $WebRepo '.env.local'
    if (Test-Path $envFile) {
        $keys = @(Select-String -Path $envFile -Pattern $script:FixallProductionKey |
                Where-Object { $_.Line -notmatch $script:FixallLocalDatabaseUrl } |
                ForEach-Object { $_.Line.Split('=')[0] } | Select-Object -Unique)
        if ($keys.Count -gt 0) {
            return & $off ("astrid-web/.env.local holds server secrets ($($keys -join ', ')), so this " +
                'machine is not dev-only yet; remove them (tasks 43a4856c, fa8fcd84)')
        }
    }

    $note = 'on: when the Windows board is idle, Web board work that has waited may be offered'
    # Android (task 60a3af1f): Jon made this PC the Android worker on 2026-12-06. It asks for that
    # board only once the toolchain the spike measured is here, or a claimed Android task could not
    # be gated locally. Web comes first: the server stops at the first board that offers work.
    if ($Android -and $Android.Ready) {
        return [pscustomobject]@{
            Args   = @('--spill-board', 'web', '--spill-board', 'android', '--capabilities', 'windows,node,cargo,android')
            Boards = 'web,android'
            Note   = "$note, then Android board work"
        }
    }
    if ($Android) { $note += "; Android off: missing $(@($Android.Missing) -join ', ') (scripts/android-toolchain.ps1 -Status)" }
    return [pscustomobject]@{
        Args   = @('--spill-board', 'web', '--capabilities', 'windows,node,cargo')
        Boards = 'web'
        Note   = $note
    }
}
