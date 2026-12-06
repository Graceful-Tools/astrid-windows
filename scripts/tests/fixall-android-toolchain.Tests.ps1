#Requires -Version 5.1
<#
.SYNOPSIS
    This PC takes Android Ready work only when the Android toolchain is really here. Task 60a3af1f.

.DESCRIPTION
    Jon decided on 2026-12-06 that this Windows ARM64 PC is the Android worker. The spike on task
    60a3af1f found which toolchain runs astrid-android's gate here. One detail matters most: the JDK
    has to be **x64**. Robolectric ships no Windows-ARM64 native runtime, so on a native aarch64 JDK
    125 of 501 unit tests fail.

    WHAT THIS FILE PINS.
      * `Get-AndroidToolchainStatus` is Ready only when every piece is present: an x64 JDK (read
        from the PE header of java.exe, not from the folder name), cmdline-tools, platform-tools,
        CI's platform, build-tools and NDK, the Rust targets (both Android triples and
        x86_64-pc-windows-msvc for the host DLL an x64 JVM loads), cargo-ndk and cargo-deny, and
        an astrid-android checkout beside this repo, which is where a spilled task is worked.
      * Whatever is missing is NAMED, so the tick's SPILL line says what to install.
      * An arm64 java.exe does not count.
      * The Android board joins the spill only when that status is Ready: `--spill-board android`
        after web, and `android` added to `--capabilities`. Without it, the Web spill is unchanged
        and the note says why Android is off.
      * The production-key guard still turns ALL spill off.
      * The loop computes the status once per tick, hands it to Get-FixallSpill, and gives the
        session `--add-dir` on the astrid-android checkout when it exists.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/fixall-android-toolchain.Tests.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

$RepoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$LoopPath = Join-Path $RepoRoot 'scripts\fixall-loop.ps1'
$Lib = Join-Path $RepoRoot 'scripts\lib\android-toolchain.ps1'
$SpillLib = Join-Path $RepoRoot 'scripts\lib\fixall-spill.ps1'
$Cli = Join-Path $RepoRoot 'scripts\android-toolchain.ps1'
foreach ($required in @($LoopPath, $Lib, $SpillLib, $Cli)) {
    if (-not (Test-Path $required)) {
        Write-Host "FAIL: missing $required" -ForegroundColor Red
        Write-Host 'RESULT: FAILED - the Android toolchain check is not there' -ForegroundColor Red
        exit 1
    }
}

. $Lib
. $SpillLib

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

# A file whose PE header names the given machine: 0x8664 is x64, 0xAA64 is ARM64.
function New-FakeExe([string]$Path, [int]$Machine) {
    New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force | Out-Null
    $bytes = New-Object byte[] 512
    $bytes[0] = 0x4D; $bytes[1] = 0x5A                      # MZ
    $bytes[0x3C] = 0x80                                     # e_lfanew = 0x80
    $bytes[0x80] = 0x50; $bytes[0x81] = 0x45                # PE\0\0
    $bytes[0x84] = $Machine -band 0xFF
    $bytes[0x85] = ($Machine -shr 8) -band 0xFF
    [System.IO.File]::WriteAllBytes($Path, $bytes)
}

function New-Touch([string]$Path) {
    New-Item -ItemType Directory -Path (Split-Path -Parent $Path) -Force | Out-Null
    Set-Content -Path $Path -Value '' -Encoding ascii
}

# A complete fake toolchain, laid out the way the spike left it. -Omit drops one piece by name.
function New-FakeToolchain([string]$Omit = '', [int]$JdkMachine = 0x8664) {
    $base = Join-Path ([System.IO.Path]::GetTempPath()) ('android-toolchain-test-' + [guid]::NewGuid().ToString('N'))
    $root = Join-Path $base 'toolchain'
    $cargo = Join-Path $base 'cargo-bin'
    $rustup = Join-Path $base 'rustup'
    $repo = Join-Path $base 'astrid-android'
    if ($Omit -ne 'jdk') { New-FakeExe (Join-Path $root 'jdk-x64\jdk-21.0.13.1+2\bin\java.exe') $JdkMachine }
    if ($Omit -ne 'cmdline-tools') { New-Touch (Join-Path $root 'sdk\cmdline-tools\latest\bin\sdkmanager.bat') }
    if ($Omit -ne 'platform-tools') { New-Touch (Join-Path $root 'sdk\platform-tools\adb.exe') }
    if ($Omit -ne 'platform') { New-Touch (Join-Path $root 'sdk\platforms\android-37.0\android.jar') }
    if ($Omit -ne 'build-tools') { New-Touch (Join-Path $root 'sdk\build-tools\36.0.0\source.properties') }
    if ($Omit -ne 'ndk') { New-Touch (Join-Path $root 'sdk\ndk\27.2.12479018\source.properties') }
    if ($Omit -ne 'cargo-ndk') { New-Touch (Join-Path $cargo 'cargo-ndk.exe') }
    if ($Omit -ne 'cargo-deny') { New-Touch (Join-Path $cargo 'cargo-deny.exe') }
    foreach ($target in @('aarch64-linux-android', 'x86_64-linux-android', 'x86_64-pc-windows-msvc')) {
        if ($Omit -ne $target) { New-Item -ItemType Directory -Force -Path (Join-Path $rustup "toolchains\1.98.1-aarch64-pc-windows-msvc\lib\rustlib\$target") | Out-Null }
    }
    if ($Omit -ne 'astrid-android') { New-Item -ItemType Directory -Force -Path (Join-Path $repo '.git') | Out-Null }
    return [pscustomobject]@{ Base = $base; Root = $root; CargoBin = $cargo; RustupHome = $rustup; AndroidRepo = $repo }
}

function Get-FakeStatus($Fake) {
    Get-AndroidToolchainStatus -Root $Fake.Root -CargoBin $Fake.CargoBin -RustupHome $Fake.RustupHome -AndroidRepo $Fake.AndroidRepo
}

# A fake astrid-web checkout that knows --spill-board, with a dev-only .env.local.
function New-WebCheckout([string[]]$EnvLines) {
    $path = Join-Path ([System.IO.Path]::GetTempPath()) ('android-spill-test-' + [guid]::NewGuid().ToString('N'))
    $sdk = Join-Path $path 'packages\astrid-sdk\src'
    New-Item -ItemType Directory -Path $sdk -Force | Out-Null
    Set-Content -Path (Join-Path $sdk 'cli.ts') -Value "const VALUED = new Set([`n  '--spill-list', '--spill-board', '--capabilities',`n])" -Encoding utf8
    Set-Content -Path (Join-Path $path '.env.local') -Value $EnvLines -Encoding utf8
    return $path
}
$Dev = @('ASTRID_OAUTH_CLIENT_ID=abc', 'DATABASE_URL=postgres://localhost/astrid')

Write-Host ''
Write-Host 'Android toolchain and spill (task 60a3af1f)' -ForegroundColor Cyan

Invoke-Case 'a complete toolchain with an x64 JDK and an astrid-android checkout is Ready' {
    $fake = New-FakeToolchain
    try {
        $status = Get-FakeStatus $fake
        Assert-True 'ready' $status.Ready
        Assert-Equal 'nothing missing' 0 @($status.Missing).Count
    }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'each missing piece makes it not Ready, and is named' {
    $expect = [ordered]@{
        'jdk' = 'JDK 21 x64'; 'cmdline-tools' = 'cmdline-tools'; 'platform-tools' = 'platform-tools'
        'platform' = 'platforms;android-37.0'; 'build-tools' = 'build-tools;36.0.0'; 'ndk' = 'ndk;27.2.12479018'
        'cargo-ndk' = 'cargo-ndk'; 'cargo-deny' = 'cargo-deny'
        'aarch64-linux-android' = 'aarch64-linux-android'; 'x86_64-linux-android' = 'x86_64-linux-android'
        'x86_64-pc-windows-msvc' = 'x86_64-pc-windows-msvc'; 'astrid-android' = 'astrid-android checkout'
    }
    foreach ($omit in $expect.Keys) {
        $fake = New-FakeToolchain -Omit $omit
        try {
            $status = Get-FakeStatus $fake
            Assert-False "not ready without $omit" $status.Ready
            Assert-Equal "only $omit is missing" 1 @($status.Missing).Count
            Assert-Match "names $omit" ([regex]::Escape($expect[$omit])) (@($status.Missing) -join ', ')
        }
        finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

Invoke-Case 'an ARM64 java.exe is not the JDK this needs: Robolectric has no Windows-ARM64 runtime' {
    $fake = New-FakeToolchain -JdkMachine 0xAA64
    try {
        $status = Get-FakeStatus $fake
        Assert-False 'not ready on an arm64 JDK' $status.Ready
        Assert-Match 'says x64' 'JDK 21 x64' (@($status.Missing) -join ', ')
    }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'a Ready toolchain adds the Android board after web, and android to the capabilities' {
    $fake = New-FakeToolchain
    $web = New-WebCheckout $Dev
    try {
        $spill = Get-FixallSpill -WebRepo $web -Setting '' -Android (Get-FakeStatus $fake)
        $text = @($spill.Args) -join ' '
        Assert-Match 'web first, then android' '--spill-board web --spill-board android( |$)' $text
        Assert-Match 'android capability' '--capabilities windows,node,cargo,android( |$)' $text
        Assert-Equal 'the boards /fixall is told' 'web,android' $spill.Boards
        Assert-Match 'the note says on' '^on' $spill.Note
        Assert-Match 'the note mentions Android' 'Android' $spill.Note
    }
    finally {
        Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Invoke-Case 'without the toolchain the Web spill is unchanged and the note names what is missing' {
    $fake = New-FakeToolchain -Omit 'astrid-android'
    $web = New-WebCheckout $Dev
    try {
        $spill = Get-FixallSpill -WebRepo $web -Setting '' -Android (Get-FakeStatus $fake)
        $text = @($spill.Args) -join ' '
        Assert-False 'no android board' ($text -match 'android')
        Assert-Match 'web is still asked' '--spill-board web --capabilities windows,node,cargo$' $text
        Assert-Equal 'only web' 'web' $spill.Boards
        Assert-Match 'says Android is off and why' 'Android off.*astrid-android checkout' $spill.Note
    }
    finally {
        Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Invoke-Case 'a production key still turns all spill off, Android included' {
    $fake = New-FakeToolchain
    $web = New-WebCheckout ($Dev + @('DATABASE_URL_PROD=postgres://x/prod'))
    try {
        $spill = Get-FixallSpill -WebRepo $web -Setting '' -Android (Get-FakeStatus $fake)
        Assert-Equal 'no spill arguments' 0 @($spill.Args).Count
        Assert-Equal 'no boards' '' $spill.Boards
    }
    finally {
        Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item $web -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Invoke-Case 'the -Status command exits 1 and names what is missing, 0 when Ready' {
    $fake = New-FakeToolchain -Omit 'cargo-deny'
    try {
        $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $Cli -Status -Root $fake.Root `
            -CargoBin $fake.CargoBin -RustupHome $fake.RustupHome -AndroidRepo $fake.AndroidRepo 2>&1
        Assert-Equal 'exit 1 when incomplete' 1 $LASTEXITCODE
        Assert-Match 'names it' 'cargo-deny' ($out -join "`n")
        New-Touch (Join-Path $fake.CargoBin 'cargo-deny.exe')
        $null = & powershell -NoProfile -ExecutionPolicy Bypass -File $Cli -Status -Root $fake.Root `
            -CargoBin $fake.CargoBin -RustupHome $fake.RustupHome -AndroidRepo $fake.AndroidRepo 2>&1
        Assert-Equal 'exit 0 when ready' 0 $LASTEXITCODE
    }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host ''
Write-Host 'Android toolchain -Install (task c2b5fa83)' -ForegroundColor Cyan

function Get-FakePlan($Fake) {
    @(Get-AndroidToolchainInstallPlan -Root $Fake.Root -CargoBin $Fake.CargoBin -RustupHome $Fake.RustupHome -AndroidRepo $Fake.AndroidRepo)
}

# What a real step would leave behind, laid out in the fake roots so -Status sees it.
function Complete-FakeStep($Fake, $Step) {
    switch ($Step.Name) {
        'jdk' { New-FakeExe (Join-Path $Fake.Root 'jdk-x64\jdk-21.0.13.1+2\bin\java.exe') 0x8664 }
        'cmdline-tools' { New-Touch (Join-Path $Fake.Root 'sdk\cmdline-tools\latest\bin\sdkmanager.bat') }
        'sdk-packages' {
            foreach ($package in $Step.Packages) { New-Touch (Join-Path $Fake.Root ($script:AndroidToolchainSdkPieces[$package] + '\x')) }
        }
        'rust-targets' {
            foreach ($target in $Step.Command[3..($Step.Command.Count - 1)]) {
                New-Item -ItemType Directory -Force -Path (Join-Path $Fake.RustupHome "toolchains\1.98.1-aarch64-pc-windows-msvc\lib\rustlib\$target") | Out-Null
            }
        }
        'cargo-ndk' { New-Touch (Join-Path $Fake.CargoBin 'cargo-ndk.exe') }
        'cargo-deny' { New-Touch (Join-Path $Fake.CargoBin 'cargo-deny.exe') }
        'astrid-android' { New-Item -ItemType Directory -Force -Path (Join-Path $Fake.AndroidRepo '.git') | Out-Null }
    }
}

Invoke-Case 'every download -Install makes is pinned: an https URL and a SHA-256' {
    Assert-Equal 'the three archives' 'jdk,cmdline-tools,cargo-deny' (@($script:AndroidToolchainDownloads.Keys) -join ',')
    foreach ($entry in $script:AndroidToolchainDownloads.GetEnumerator()) {
        Assert-Match "$($entry.Key) is https" '^https://' $entry.Value.Url
        Assert-Match "$($entry.Key) has a SHA-256" '^[0-9a-f]{64}$' $entry.Value.Sha256
        Assert-Match "$($entry.Key) names its file" '^[^\\/]+\.(zip|tar\.gz)$' $entry.Value.File
    }
    Assert-Match 'the JDK is x64 Windows Temurin 21' 'jdk_x64_windows_hotspot_21\.' $script:AndroidToolchainDownloads['jdk'].Url
    Assert-Match 'cargo-deny is the prebuilt x64 0.22.3' 'cargo-deny-0\.22\.3-x86_64-pc-windows-msvc' $script:AndroidToolchainDownloads['cargo-deny'].Url
}

Invoke-Case 'a complete toolchain plans nothing' {
    $fake = New-FakeToolchain
    try { Assert-Equal 'no steps' 0 (Get-FakePlan $fake).Count }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'an empty machine plans every step, in the order each one needs the last' {
    $fake = New-FakeToolchain
    Remove-Item $fake.Base -Recurse -Force
    $plan = Get-FakePlan $fake
    Assert-Equal 'order' 'jdk,cmdline-tools,sdk-packages,rust-targets,cargo-ndk,cargo-deny,astrid-android' (($plan | ForEach-Object { $_.Name }) -join ',')
    $sdk = $plan | Where-Object { $_.Name -eq 'sdk-packages' }
    Assert-Equal 'CI sdkmanager list' 'platform-tools,platforms;android-37.0,build-tools;36.0.0,ndk;27.2.12479018' ($sdk.Packages -join ',')
}

Invoke-Case 'one missing piece plans one step, and only for that piece' {
    $expect = [ordered]@{
        'jdk' = 'jdk'; 'cmdline-tools' = 'cmdline-tools'; 'platform' = 'sdk-packages'; 'ndk' = 'sdk-packages'
        'x86_64-pc-windows-msvc' = 'rust-targets'; 'cargo-ndk' = 'cargo-ndk'; 'cargo-deny' = 'cargo-deny'; 'astrid-android' = 'astrid-android'
    }
    foreach ($omit in $expect.Keys) {
        $fake = New-FakeToolchain -Omit $omit
        try {
            $plan = @(Get-FakePlan $fake)
            Assert-Equal "one step without $omit" 1 $plan.Count
            Assert-Equal "the step for $omit" $expect[$omit] $plan[0].Name
        }
        finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
    }
    $fake = New-FakeToolchain -Omit 'platform'
    try { Assert-Equal 'only the missing package' 'platforms;android-37.0' ((Get-FakePlan $fake)[0].Packages -join ',') }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
    $fake = New-FakeToolchain -Omit 'x86_64-linux-android'
    try { Assert-Equal 'only the missing target' 'rustup target add x86_64-linux-android' ((Get-FakePlan $fake)[0].Command -join ' ') }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'cargo-ndk is pinned and lands in the checked bin; the clone keeps LF line endings' {
    $fake = New-FakeToolchain
    Remove-Item $fake.Base -Recurse -Force
    $plan = Get-FakePlan $fake
    $ndk = ($plan | Where-Object { $_.Name -eq 'cargo-ndk' }).Command -join ' '
    Assert-Equal 'cargo install, locked, pinned, rooted above the bin' ("cargo install cargo-ndk --locked --version 4.1.2 --root " + (Split-Path -Parent $fake.CargoBin)) $ndk
    $clone = ($plan | Where-Object { $_.Name -eq 'astrid-android' }).Command -join ' '
    Assert-Equal 'git clone without autocrlf' ("git clone -c core.autocrlf=false https://github.com/Graceful-Tools/astrid-android " + $fake.AndroidRepo) $clone
}

Invoke-Case 'a download whose checksum does not match is refused and deleted' {
    $file = Join-Path ([System.IO.Path]::GetTempPath()) ('android-toolchain-sha-' + [guid]::NewGuid().ToString('N') + '.zip')
    [System.IO.File]::WriteAllText($file, 'not the archive')
    $good = (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash.ToLowerInvariant()
    try {
        Assert-AndroidToolchainSha256 -Path $file -Sha256 $good
        Assert-True 'a matching file is kept' (Test-Path $file)
        $threw = $false
        try { Assert-AndroidToolchainSha256 -Path $file -Sha256 ('0' * 64) } catch { $threw = $true; $message = $_.Exception.Message }
        Assert-True 'a mismatch throws' $threw
        Assert-Match 'and says so' 'checksum' $message
        Assert-False 'and the file is gone' (Test-Path $file)
    }
    finally { Remove-Item $file -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'install runs only the missing steps, ends Ready, and a second run does nothing' {
    $fake = New-FakeToolchain -Omit 'cargo-deny'
    Remove-Item (Join-Path $fake.AndroidRepo '.git') -Recurse -Force
    try {
        $ran = New-Object System.Collections.Generic.List[string]
        $runner = { param($Step, $Paths) $ran.Add($Step.Name); Complete-FakeStep $fake $Step }
        $first = Invoke-AndroidToolchainInstall -Root $fake.Root -CargoBin $fake.CargoBin -RustupHome $fake.RustupHome -AndroidRepo $fake.AndroidRepo -Runner $runner
        Assert-Equal 'ran the two missing steps' 'cargo-deny,astrid-android' ($ran -join ',')
        Assert-True 'ready after' $first.Status.Ready
        $ran.Clear()
        $second = Invoke-AndroidToolchainInstall -Root $fake.Root -CargoBin $fake.CargoBin -RustupHome $fake.RustupHome -AndroidRepo $fake.AndroidRepo -Runner $runner
        Assert-Equal 'nothing on the second run' '' ($ran -join ',')
        Assert-True 'still ready' $second.Status.Ready
    }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case '-Install -DryRun names the steps and downloads nothing; -Install on a complete toolchain exits 0' {
    $fake = New-FakeToolchain -Omit 'jdk'
    try {
        $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $Cli -Install -DryRun -Root $fake.Root `
            -CargoBin $fake.CargoBin -RustupHome $fake.RustupHome -AndroidRepo $fake.AndroidRepo 2>&1
        Assert-Equal 'dry run exits 0' 0 $LASTEXITCODE
        Assert-Match 'names the JDK step and its URL' 'jdk.*OpenJDK21U-jdk_x64_windows' ($out -join "`n")
        Assert-False 'downloaded nothing' (Test-Path (Join-Path $fake.Root 'downloads'))
        New-FakeExe (Join-Path $fake.Root 'jdk-x64\jdk-21.0.13.1+2\bin\java.exe') 0x8664
        $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $Cli -Install -Root $fake.Root `
            -CargoBin $fake.CargoBin -RustupHome $fake.RustupHome -AndroidRepo $fake.AndroidRepo 2>&1
        Assert-Equal 'complete install exits 0' 0 $LASTEXITCODE
        Assert-Match 'says nothing to do' 'nothing to install' ($out -join "`n")
    }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
}

Invoke-Case 'c2b5fa83: the toolchain environment points a spilled session at the x64 JDK, the SDK, the NDK and the warm Gradle cache' {
    $fake = New-FakeToolchain
    try {
        $env = Get-AndroidToolchainEnv -Root $fake.Root
        Assert-Equal 'JAVA_HOME is the x64 JDK, one folder down as Temurin unpacks' (Join-Path $fake.Root 'jdk-x64\jdk-21.0.13.1+2') $env['JAVA_HOME']
        Assert-Equal 'ANDROID_HOME' (Join-Path $fake.Root 'sdk') $env['ANDROID_HOME']
        Assert-Equal 'ANDROID_SDK_ROOT, for tools that still read it' (Join-Path $fake.Root 'sdk') $env['ANDROID_SDK_ROOT']
        Assert-Equal 'ANDROID_NDK_HOME is the pinned NDK' (Join-Path $fake.Root 'sdk\ndk\27.2.12479018') $env['ANDROID_NDK_HOME']
        Assert-Equal 'GRADLE_USER_HOME is the warm cache' (Join-Path $fake.Root 'gradle-home') $env['GRADLE_USER_HOME']
    }
    finally { Remove-Item $fake.Base -Recurse -Force -ErrorAction SilentlyContinue }
    # An arm64 JDK is not JAVA_HOME: Robolectric would fail 125 tests on it.
    $arm = New-FakeToolchain -JdkMachine 0xAA64
    try { Assert-False 'no JAVA_HOME from an arm64 JDK' ((Get-AndroidToolchainEnv -Root $arm.Root).Contains('JAVA_HOME')) }
    finally { Remove-Item $arm.Base -Recurse -Force -ErrorAction SilentlyContinue }
}

# The loop's wiring, over its parsed AST: the loop cannot run inside the gate.
$tokens = $null; $errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($LoopPath, [ref]$tokens, [ref]$errors)
$loopText = $ast.Extent.Text

Invoke-Case 'the loop checks the toolchain once per tick, passes it to the spill, and reaches the checkout' {
    Assert-Match 'dot-sources the library' 'lib\\android-toolchain\.ps1' $loopText
    Assert-Match 'reads the defaults' '\$androidPaths = Get-AndroidToolchainDefaults -RepoRoot \$RepoRoot' $loopText
    Assert-Match 'reads the status from them' '\$android = Get-AndroidToolchainStatus @androidPaths' $loopText
    Assert-Match 'hands it to the spill' 'Get-FixallSpill -WebRepo \$WebRepo -Setting \$env:ASTRID_FIXALL_SPILL -Android \$android' $loopText
    Assert-Match 'add-dir on the checkout only when it exists' "(?s)if \(Test-Path \`$android\.AndroidRepo\) \{\s*\`$claudeArgs \+= @\('--add-dir', \`$android\.AndroidRepo\)" $loopText
}

Invoke-Case 'c2b5fa83: the loop hands the session the toolchain only when Android spill is on' {
    Assert-Match 'gated on the Android board being spilled' "(?s)if \(\`$spill\.Boards -match 'android'\) \{\s*\`$androidEnv = Get-AndroidToolchainEnv -Root \`$android\.Root" $loopText
    Assert-Match 'sets each variable for the child' "(?s)foreach \(\`$kv in \`$androidEnv\.GetEnumerator\(\)\) \{\s*Set-Item -Path \(`"env:`" \+ \`$kv\.Key\) -Value \`$kv\.Value" $loopText
}

Write-Host ''
if ($script:Failures -gt 0) {
    Write-Host "RESULT: FAILED - $($script:Failures) failure(s) in $($script:Ran) case(s)" -ForegroundColor Red
    exit 1
}
Write-Host "RESULT: OK - $($script:Ran) case(s), $($script:Checks) assertion(s)" -ForegroundColor Green
exit 0
