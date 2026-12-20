<#
.SYNOPSIS
    Count identical SKIPPED ticks, and say when a person has to hear about them (task 0e0e7017).

.DESCRIPTION
    WHAT HAPPENED. From 2026-12-13 to 12-20 the loop ended 356 ticks in a row with
    `RESULT: SKIPPED - astrid-core is dirty, leaving it alone`. A SKIPPED tick is exit 0 and one log
    line, so nothing reached the board and the week read exactly like a quiet one.

    SO the loop records each tick's result here. The same SKIPPED reason $Threshold times running
    (6 = three hours of ticks) raises an alert, and so does every $RepeatEvery further ticks of it
    (48 = once a day), which is when scripts/report-skip-streak.mjs files or refreshes its one task.

    IDLE SKIPS DO NOT COUNT, AND DO NOT RESET. "Nothing to do", a dry run, a person's session holding
    the tree or the machine, and another loop holding the machine are the loop working as designed,
    and an interactive session can last for hours. The call site marks those (Finish -Idle). They
    leave the streak where it was, because they interleave with a real stall: a dirty core is only
    reached on the ticks nobody else is using the machine. Any OK or FAILED tick, or a different
    SKIPPED reason, starts over.

    NEVER FATAL. An unreadable or unwritable state file starts the count again rather than stopping a
    tick that is already ending.
#>

function Get-SkipReason([string]$Result) {
    if ($Result -notmatch '^RESULT: SKIPPED - (.*)$') { return '' }
    # The sweep's note is appended after ' | ' and changes from tick to tick; the reason does not.
    return (($Matches[1] -split ' \| ', 2)[0]).Trim()
}

<#
.OUTPUTS
    @{ Count = [int]; Reason = [string]; Since = [string] (ISO); Alert = [bool] }
#>
function Update-SkipStreak {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][AllowEmptyString()][string]$Result,
        [switch]$Idle,
        [int]$Threshold = 6,
        [int]$RepeatEvery = 48,
        [datetime]$Now = (Get-Date)
    )

    $state = $null
    if (Test-Path -LiteralPath $Path) {
        try { $state = Get-Content -LiteralPath $Path -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop }
        catch { $state = $null }
    }
    $count = 0
    $reason = ''
    $since = ''
    if ($state) {
        $count = [int]$state.count
        $reason = [string]$state.reason
        $since = [string]$state.since
    }

    if ($Idle) {
        return [pscustomobject]@{ Count = $count; Reason = $reason; Since = $since; Alert = $false }
    }

    # NOT $now: PowerShell names are case-insensitive, and that would overwrite -Now.
    $current = Get-SkipReason $Result
    if (-not $current) {
        Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
        return [pscustomobject]@{ Count = 0; Reason = ''; Since = ''; Alert = $false }
    }

    if ($current -eq $reason) { $count++ }
    else {
        $count = 1
        $reason = $current
        $since = $Now.ToString('yyyy-MM-ddTHH:mm:ss')
    }
    try {
        $dir = Split-Path -Parent $Path
        if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
        [pscustomobject]@{ reason = $reason; count = $count; since = $since } | ConvertTo-Json -Compress |
            Set-Content -LiteralPath $Path -Encoding utf8
    }
    catch { }

    $alert = ($count -eq $Threshold) -or ($count -gt $Threshold -and $RepeatEvery -gt 0 -and (($count - $Threshold) % $RepeatEvery) -eq 0)
    return [pscustomobject]@{ Count = $count; Reason = $reason; Since = $since; Alert = [bool]$alert }
}
