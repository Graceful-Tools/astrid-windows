# The standard gate. Run it before pushing; CI runs the same steps.
#
#   npm run predeploy         format, lint, test, cross-build
#   npm run predeploy:quick   skip the ARM64 cross-build (fast inner loop)
#   npm run predeploy:full    adds the packaged-app build and UI smoke tests
#   npm run predeploy:scripts only the PowerShell script tests (seconds)
#
# Every step prints its own heading and the script stops at the first failure, so the last heading
# on screen names what broke.

[CmdletBinding()]
param(
    [switch]$Quick,
    [switch]$Full,
    [switch]$ScriptsOnly
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

$script:StepNumber = 0

function Invoke-Step {
    param(
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][scriptblock]$Action
    )
    $script:StepNumber++
    Write-Host ""
    Write-Host "[$script:StepNumber] $Name" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -ne 0) {
        Write-Host ""
        Write-Host "RESULT: FAILED - $Name" -ForegroundColor Red
        exit 1
    }
}

# FIRST, and seconds long, because the thing it guards is the scheduled loop that runs everything
# below. A broken fixall-loop.ps1 does not fail a build - it quietly stops working the board, which
# is how three tasks were stranded on 2026-09-27 (task 6392dfdb).
# One step per file, so a red one names which behaviour broke rather than just "script tests".
foreach ($scriptTest in @('tests/fixall-loop-cleanup.Tests.ps1', 'tests/fixall-sweep.Tests.ps1',
        'tests/fixall-loop-guards.Tests.ps1', 'tests/fixall-session-guard.Tests.ps1',
        'tests/fixall-wake.Tests.ps1',
        'tests/fixall-loop-doing.Tests.ps1', 'tests/fixall-state.Tests.ps1',
        'tests/fixall-disk.Tests.ps1', 'tests/fixall-longrun.Tests.ps1',
        'tests/fixall-schedule.Tests.ps1', 'tests/fixall-heartbeat.Tests.ps1',
        'tests/fixall-machine.Tests.ps1', 'tests/fixall-spill.Tests.ps1',
        'tests/fixall-chain.Tests.ps1', 'tests/fixall-android-toolchain.Tests.ps1',
        'tests/fixall-identity.Tests.ps1', 'tests/fixall-consumers-pin.Tests.ps1',
        'tests/fixall-land-to-testing.Tests.ps1', 'tests/fixall-skipstreak.Tests.ps1',
        'tests/packaging-manifest.Tests.ps1', 'tests/packaging-scripts.Tests.ps1',
        'tests/store-listing.Tests.ps1')) {
    $testPath = Join-Path $PSScriptRoot $scriptTest
    Invoke-Step "script tests - $(Split-Path -Leaf $scriptTest)" {
        & powershell -NoProfile -ExecutionPolicy Bypass -File $testPath
    }
}
if ($ScriptsOnly) {
    Write-Host ""
    Write-Host "RESULT: OK" -ForegroundColor Green
    exit 0
}

Invoke-Step 'rustfmt' { cargo fmt --all -- --check }
Invoke-Step 'clippy' { cargo clippy --all-targets --all-features -- -D warnings }
Invoke-Step 'core tests' { cargo test --workspace }

# The contract fixtures are generated from astrid-web. This fails when web has moved and the
# fixtures here have not, which is the moment to make it a cross-repo change rather than a
# surprise in production.
# The cross-platform contract check moved with the core to astrid-core, whose CI runs it
# against astrid-web on every push. What this repo pins is a revision that passed it.

if (-not $Quick) {
    # BOTH shipping architectures are built by name on every run, rather than trusting that the
    # host covers one of them. The machine this was written on is ARM64, where a bare
    # `cargo build` and an "ARM64 cross-build" are the same command twice and x64 — the
    # architecture most users are on — is never compiled at all. A dependency that cannot target
    # one of them is caught the day it lands, whichever machine lands it.
    Invoke-Step 'x64 build' { cargo build --workspace --target x86_64-pc-windows-msvc }
    Invoke-Step 'ARM64 build' { cargo build --workspace --target aarch64-pc-windows-msvc }
}

# The shell. It links against the DLL the Rust steps above produce, which is why they come first:
# a shell built against a stale core is a build that passes and an app that does not run.
#
# Architecture is chosen with a RID rather than a Platform, because that is what an SDK-style
# project with a WinUI target understands; `-p:Platform=x64` is silently ignored here and builds
# the host architecture twice.
$appSolution = Join-Path $repoRoot 'app/Astrid.sln'
if (Test-Path $appSolution) {
    # Per project, not per solution: a solution cannot be built with a RuntimeIdentifier, and
    # asking it to is an error rather than something it quietly ignores.
    $appProject = Join-Path $repoRoot 'app/Astrid.App/Astrid.App.csproj'
    Invoke-Step 'shell build (x64)' {
        dotnet build $appProject -c Release -r win-x64 --self-contained false
    }
    Invoke-Step 'shell build (ARM64)' {
        dotnet build $appProject -c Release -r win-arm64 --self-contained false
    }
    # The tests are plain net10.0 and run on the host, so they are built and run without a RID.
    # They include the C#-to-Rust boundary tests, which need the DLL the Rust steps built.
    Invoke-Step 'shell tests' { dotnet test $appSolution -c Release }
} else {
    Write-Host ""
    Write-Host "[-] shell build skipped - app/Astrid.sln does not exist yet" -ForegroundColor DarkGray
}

if ($Full) {
    # The UI smoke tests launch the built app and drive it through UI Automation. They need a
    # desktop session, they take about a minute, and they run one at a time — which is why they are
    # here rather than in the ordinary gate.
    #
    # An UNLOCKED session, specifically. Two of these tests drive a real mouse, and a real mouse goes
    # to whatever window is in front: on a locked machine that is the lock screen, nothing can be
    # activated past it, and the app never receives a click. UI Automation reads the window
    # regardless, so the tests used to report "the row did not stay where it was dropped" and look
    # exactly like a drag regression — which is what task f850514f turned out to be.
    #
    # A HINT and not a failure: LockApp keeps running, suspended, after an unlock, so its presence
    # does not prove the session is locked and failing the gate on it would be a false red. The tests
    # themselves are the judge — AstridApp.Activate names whatever is in front and says it could not
    # get past it. This only puts the reason in front of whoever reads the log. See docs/TESTING.md.
    if (Get-Process -Name LockApp -ErrorAction SilentlyContinue) {
        Write-Host "[!] LockApp is running. If the mouse-driven UI tests fail, check whether this" -ForegroundColor Yellow
        Write-Host "    session is locked - they cannot reach the app past a lock screen (docs/TESTING.md)." -ForegroundColor Yellow
    }
    #
    # The Release build above is for x64 and ARM64; these run the host's, so the app is built once
    # more for the host RID in Debug, which is what the tests look for first.
    #
    # The MACHINE's architecture, read from the registry, not the environment's. Run from an x64
    # shell emulated on an ARM64 machine — Git Bash, an x64 PowerShell — PROCESSOR_ARCHITECTURE
    # says AMD64 and even .NET Framework's OSArchitecture says X64, because emulation hides the
    # machine from the process. The registry value is the machine's own, whoever asks.
    $machine = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Environment' -ErrorAction SilentlyContinue).PROCESSOR_ARCHITECTURE
    if (-not $machine) { $machine = $env:PROCESSOR_ARCHITECTURE }
    $hostRid = if ($machine -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
    $uiTests = Join-Path $repoRoot 'app/Astrid.App.UITests/Astrid.App.UITests.csproj'
    Invoke-Step "shell build for the UI tests ($hostRid)" {
        dotnet build (Join-Path $repoRoot 'app/Astrid.App/Astrid.App.csproj') -c Debug -r $hostRid --self-contained false
    }
    Invoke-Step 'UI smoke tests' { dotnet test $uiTests -c Debug }
}

Write-Host ""
Write-Host "RESULT: OK" -ForegroundColor Green
