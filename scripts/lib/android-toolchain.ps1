# Is the Android toolchain on this PC, so that the loop may take Android Ready work? Task 60a3af1f.
# Dot-sourced by fixall-loop.ps1 and scripts/android-toolchain.ps1; pinned by
# scripts/tests/fixall-android-toolchain.Tests.ps1.
#
# Jon decided on 2026-12-06 that this Windows ARM64 PC is the Android worker. The pieces below are
# the ones the spike on 60a3af1f found to run astrid-android's gate here. The check only reads what
# is present; Invoke-AndroidToolchainInstall (below, task c2b5fa83) lays out what is missing.
# Presence is checked, not versions run:
# the loop asks once per tick, and spawning a JVM or sdkmanager every half hour costs more than the
# check is worth.

# Pieces under the toolchain root: name -> a file that is there only when the piece is installed.
# CI's sdkmanager list (astrid-android .github/workflows) is what fixes these versions.
$script:AndroidToolchainSdkPieces = [ordered]@{
    'cmdline-tools'          = 'sdk\cmdline-tools\latest\bin\sdkmanager.bat'
    'platform-tools'         = 'sdk\platform-tools\adb.exe'
    'platforms;android-37.0' = 'sdk\platforms\android-37.0\android.jar'
    'build-tools;36.0.0'     = 'sdk\build-tools\36.0.0'
    'ndk;27.2.12479018'      = 'sdk\ndk\27.2.12479018\source.properties'
}
$script:AndroidToolchainCargoTools = @('cargo-ndk', 'cargo-deny')
# Both Android triples for the NDK build, and the Windows x64 host DLL that an x64 JVM loads in the
# JVM tests (an arm64 DLL fails there with UnsatisfiedLinkError).
$script:AndroidToolchainRustTargets = @('aarch64-linux-android', 'x86_64-linux-android', 'x86_64-pc-windows-msvc')

# What -Install downloads (task c2b5fa83). Each SHA-256 was checked against the publisher, not only
# against one download: Temurin's and cargo-deny's against the .sha256 file on their GitHub
# releases, cmdline-tools' by matching the zip's SHA-1 to Google's repository2-3.xml. The JDK is
# the one the spike on 60a3af1f ran 495 of 501 tests on.
$script:AndroidToolchainDownloads = [ordered]@{
    'jdk'           = @{
        Url    = 'https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.13.1%2B2/OpenJDK21U-jdk_x64_windows_hotspot_21.0.13.1_2.zip'
        Sha256 = 'bbebea1469996b276683c9299c227b294f85c847039c82633218186a4ad4fbf2'
        File   = 'OpenJDK21U-jdk_x64_windows_hotspot_21.0.13.1_2.zip'
    }
    'cmdline-tools' = @{
        # cmdline-tools 19.0
        Url    = 'https://dl.google.com/android/repository/commandlinetools-win-13114758_latest.zip'
        Sha256 = '98b565cb657b012dae6794cefc0f66ae1efb4690c699b78a614b4a6a3505b003'
        File   = 'commandlinetools-win-13114758_latest.zip'
    }
    'cargo-deny'    = @{
        # The prebuilt x64 binary: building it needs clang, which this machine does not have.
        Url    = 'https://github.com/EmbarkStudios/cargo-deny/releases/download/0.22.3/cargo-deny-0.22.3-x86_64-pc-windows-msvc.tar.gz'
        Sha256 = '244ce1116e926a0c16dec32fffcaac92f6580c14768c8609c3be6861291d724c'
        File   = 'cargo-deny-0.22.3-x86_64-pc-windows-msvc.tar.gz'
    }
}
# Decided (agent, 2026-12-06, task c2b5fa83): the version the spike built with. Unpinned, a rebuilt
# machine would get whatever is newest, which is not "reproducible".
$script:AndroidToolchainCargoNdkVersion = '4.1.2'
$script:AndroidRepoUrl = 'https://github.com/Graceful-Tools/astrid-android'

function Get-AndroidToolchainJava([string]$Root) {
    # The x64 java.exe under jdk-x64, either directly or one folder down as the Temurin zip unpacks.
    # $null when there is none. The machine is read from the PE header, because a folder called
    # jdk-x64 says nothing about what was unzipped into it.
    $jdkDir = Join-Path $Root 'jdk-x64'
    if (-not (Test-Path $jdkDir)) { return $null }
    $javas = @((Join-Path $jdkDir 'bin\java.exe'), (Get-ChildItem $jdkDir -Directory -ErrorAction SilentlyContinue |
                ForEach-Object { Join-Path $_.FullName 'bin\java.exe' })) | Where-Object { Test-Path $_ }
    return $javas | Where-Object { (Get-PeMachine $_) -eq 0x8664 } | Select-Object -First 1
}

function Get-AndroidToolchainEnv([string]$Root) {
    # The variables a spilled Android session needs for astrid-android's gate (task c2b5fa83).
    # -Install deliberately touches no PATH or registry, so nothing points at the toolchain until
    # the loop hands these to the session it starts. JAVA_HOME is left out when there is no x64 JDK:
    # an arm64 one fails 125 of the 501 unit tests, so falling back to whatever Java is on PATH is
    # better than naming the wrong one here.
    $sdk = Join-Path $Root 'sdk'
    $vars = [ordered]@{}
    $java = Get-AndroidToolchainJava $Root
    if ($java) { $vars['JAVA_HOME'] = Split-Path -Parent (Split-Path -Parent $java) }
    $vars['ANDROID_HOME'] = $sdk
    $vars['ANDROID_SDK_ROOT'] = $sdk
    $vars['ANDROID_NDK_HOME'] = Join-Path $sdk 'ndk\27.2.12479018'
    # The spike's warm cache, so a spilled run does not download every dependency again.
    $vars['GRADLE_USER_HOME'] = Join-Path $Root 'gradle-home'
    return $vars
}

function Get-PeMachine([string]$Path) {
    # The COFF machine field of a PE file: 0x8664 x64, 0xAA64 ARM64, 0x14C x86. 0 if unreadable.
    try {
        $stream = [System.IO.File]::OpenRead($Path)
        try {
            $reader = New-Object System.IO.BinaryReader($stream)
            if ($stream.Length -lt 0x40 -or $reader.ReadUInt16() -ne 0x5A4D) { return 0 }
            $stream.Position = 0x3C
            $peOffset = $reader.ReadInt32()
            if ($peOffset -lt 0 -or $peOffset + 6 -gt $stream.Length) { return 0 }
            $stream.Position = $peOffset
            if ($reader.ReadUInt32() -ne 0x00004550) { return 0 }
            return [int]$reader.ReadUInt16()
        }
        finally { $stream.Dispose() }
    }
    catch { return 0 }
}

function Get-AndroidToolchainDefaults {
    <#
    .SYNOPSIS
        Where the pieces live on this machine, as a hashtable to splat into Get-AndroidToolchainStatus.
    #>
    param([Parameter(Mandatory)][string]$RepoRoot)
    # Decided (agent, 2026-12-06, task 60a3af1f): the spike's warm folder is the default root, so
    # nothing is downloaded twice. ASTRID_ANDROID_TOOLCHAIN overrides it.
    $root = if ($env:ASTRID_ANDROID_TOOLCHAIN) { $env:ASTRID_ANDROID_TOOLCHAIN } else { Join-Path $env:LOCALAPPDATA 'astrid-android-spike' }
    $cargoHome = if ($env:CARGO_HOME) { $env:CARGO_HOME } else { Join-Path $env:USERPROFILE '.cargo' }
    $rustupHome = if ($env:RUSTUP_HOME) { $env:RUSTUP_HOME } else { Join-Path $env:USERPROFILE '.rustup' }
    return @{
        Root        = $root
        CargoBin    = Join-Path $cargoHome 'bin'
        RustupHome  = $rustupHome
        # Beside this repo, like astrid-web and astrid-core: a spilled Android task is worked there.
        AndroidRepo = Join-Path (Split-Path -Parent $RepoRoot) 'astrid-android'
    }
}

function Get-AndroidToolchainStatus {
    <#
    .SYNOPSIS
        Whether every piece of the Android toolchain is present, and the names of any that are not.
    .OUTPUTS
        Ready, Missing (names), Root, AndroidRepo
    #>
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$CargoBin,
        [Parameter(Mandatory)][string]$RustupHome,
        [Parameter(Mandatory)][string]$AndroidRepo
    )
    $missing = New-Object System.Collections.Generic.List[string]

    # The JDK must be x64: Robolectric ships no Windows-ARM64 native runtime, and on an aarch64 JDK
    # 125 of astrid-android's 501 unit tests fail.
    if (-not (Get-AndroidToolchainJava $Root)) { $missing.Add('JDK 21 x64') }

    foreach ($piece in $script:AndroidToolchainSdkPieces.GetEnumerator()) {
        if (-not (Test-Path (Join-Path $Root $piece.Value))) { $missing.Add($piece.Key) }
    }
    foreach ($tool in $script:AndroidToolchainCargoTools) {
        if (-not (Test-Path (Join-Path $CargoBin "$tool.exe"))) { $missing.Add($tool) }
    }
    $toolchains = Join-Path $RustupHome 'toolchains'
    foreach ($target in $script:AndroidToolchainRustTargets) {
        if (-not (Test-Path (Join-Path $toolchains "*\lib\rustlib\$target"))) { $missing.Add($target) }
    }
    # A worktree's .git is a file, a clone's a directory; either is a checkout.
    if (-not (Test-Path (Join-Path $AndroidRepo '.git'))) { $missing.Add('astrid-android checkout') }

    return [pscustomobject]@{
        Ready       = ($missing.Count -eq 0)
        Missing     = $missing.ToArray()
        Root        = $Root
        AndroidRepo = $AndroidRepo
    }
}

# ---- -Install (task c2b5fa83) -----------------------------------------------------------------
# User scope only: everything lands under the toolchain root, the cargo bin and the rustup home, and
# nothing touches PATH or the registry. The plan is worked out from Get-AndroidToolchainStatus, so a
# step whose piece is already there is skipped and a second run does nothing.

function New-AndroidToolchainStep([string]$Name, [string[]]$Covers, [hashtable]$More = @{}) {
    $step = [ordered]@{ Name = $Name; Covers = $Covers; Download = $null; Packages = @(); Command = @() }
    foreach ($key in $More.Keys) { $step[$key] = $More[$key] }
    return [pscustomobject]$step
}

function Get-AndroidToolchainInstallPlan {
    <#
    .SYNOPSIS
        The steps that would lay out the missing pieces, in the order each needs the one before it:
        sdkmanager runs on the JDK, the SDK packages come from sdkmanager.
    .OUTPUTS
        Steps with Name, Covers (the -Status names they fix), and one of Download (a pinned
        archive), Packages (sdkmanager) or Command (an external command line).
    #>
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$CargoBin,
        [Parameter(Mandatory)][string]$RustupHome,
        [Parameter(Mandatory)][string]$AndroidRepo
    )
    $missing = @((Get-AndroidToolchainStatus @PSBoundParameters).Missing)
    $steps = New-Object System.Collections.Generic.List[object]

    if ($missing -contains 'JDK 21 x64') {
        $steps.Add((New-AndroidToolchainStep 'jdk' @('JDK 21 x64') @{ Download = $script:AndroidToolchainDownloads['jdk'] }))
    }
    if ($missing -contains 'cmdline-tools') {
        $steps.Add((New-AndroidToolchainStep 'cmdline-tools' @('cmdline-tools') @{ Download = $script:AndroidToolchainDownloads['cmdline-tools'] }))
    }
    $packages = @($script:AndroidToolchainSdkPieces.Keys | Where-Object { $_ -ne 'cmdline-tools' -and $missing -contains $_ })
    if ($packages.Count) {
        $steps.Add((New-AndroidToolchainStep 'sdk-packages' $packages @{ Packages = $packages }))
    }
    $targets = @($script:AndroidToolchainRustTargets | Where-Object { $missing -contains $_ })
    if ($targets.Count) {
        $steps.Add((New-AndroidToolchainStep 'rust-targets' $targets @{ Command = @('rustup', 'target', 'add') + $targets }))
    }
    if ($missing -contains 'cargo-ndk') {
        # --root is the folder above bin, so the binary lands in the CargoBin that -Status checks.
        $command = @('cargo', 'install', 'cargo-ndk', '--locked', '--version', $script:AndroidToolchainCargoNdkVersion,
            '--root', (Split-Path -Parent $CargoBin))
        $steps.Add((New-AndroidToolchainStep 'cargo-ndk' @('cargo-ndk') @{ Command = $command }))
    }
    if ($missing -contains 'cargo-deny') {
        $steps.Add((New-AndroidToolchainStep 'cargo-deny' @('cargo-deny') @{ Download = $script:AndroidToolchainDownloads['cargo-deny'] }))
    }
    if ($missing -contains 'astrid-android checkout') {
        # astrid-android has no .gitattributes yet, and CRLF breaks its wire_schema.rs and .sh
        # scripts, so the clone keeps the files as committed (60a3af1f).
        $command = @('git', 'clone', '-c', 'core.autocrlf=false', $script:AndroidRepoUrl, $AndroidRepo)
        $steps.Add((New-AndroidToolchainStep 'astrid-android' @('astrid-android checkout') @{ Command = $command }))
    }
    return $steps.ToArray()
}

function Assert-AndroidToolchainSha256 {
    # Throw, and delete the file, unless its SHA-256 is the pinned one: a half-download or a
    # replaced archive must not be unpacked, nor kept to be trusted by the next run.
    param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Sha256)
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash
    if ($actual -ne $Sha256) {
        Remove-Item -LiteralPath $Path -Force
        throw "checksum mismatch for $(Split-Path -Leaf $Path): expected $Sha256, got $($actual.ToLowerInvariant())"
    }
}

function Save-AndroidToolchainDownload($Download, [string]$Dir) {
    # The archive in $Dir, downloaded only when it is absent or not the pinned one.
    New-Item -ItemType Directory -Force -Path $Dir | Out-Null
    $file = Join-Path $Dir $Download.File
    if ((Test-Path $file) -and (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash -eq $Download.Sha256) { return $file }
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $progress = $ProgressPreference
    $ProgressPreference = 'SilentlyContinue'   # PS 5.1's progress bar makes a 200 MB download crawl
    try { Invoke-WebRequest -Uri $Download.Url -OutFile $file -UseBasicParsing }
    finally { $ProgressPreference = $progress }
    Assert-AndroidToolchainSha256 -Path $file -Sha256 $Download.Sha256
    return $file
}

function Expand-AndroidToolchainArchive([string]$Archive, [string]$Destination) {
    # Windows' own bsdtar reads both .zip and .tar.gz, and is far faster than Expand-Archive.
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $Archive -C $Destination
    if ($LASTEXITCODE -ne 0) { throw "tar could not unpack $(Split-Path -Leaf $Archive) (exit $LASTEXITCODE)" }
}

function Invoke-AndroidToolchainCommand([string[]]$Command) {
    $rest = @($Command | Select-Object -Skip 1)
    & $Command[0] @rest | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$($Command -join ' ') failed (exit $LASTEXITCODE)" }
}

function Invoke-AndroidToolchainStep {
    <#
    .SYNOPSIS
        Do one step of the plan for real: download and unpack, run sdkmanager, or run a command.
    #>
    param(
        [Parameter(Mandatory)]$Step,
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$CargoBin,
        [Parameter(Mandatory)][string]$RustupHome,
        [Parameter(Mandatory)][string]$AndroidRepo
    )
    $downloads = Join-Path $Root 'downloads'
    switch ($Step.Name) {
        'jdk' {
            # The zip holds jdk-21.0.13.1+2\, which is where Get-AndroidToolchainJava looks.
            Expand-AndroidToolchainArchive (Save-AndroidToolchainDownload $Step.Download $downloads) (Join-Path $Root 'jdk-x64')
        }
        'cmdline-tools' {
            # The zip holds cmdline-tools\; sdkmanager insists on living in cmdline-tools\latest\.
            $zip = Save-AndroidToolchainDownload $Step.Download $downloads
            $parent = Join-Path $Root 'sdk\cmdline-tools'
            $staging = Join-Path $parent '.staging'
            $latest = Join-Path $parent 'latest'
            foreach ($stale in @($staging, $latest)) { if (Test-Path $stale) { Remove-Item $stale -Recurse -Force } }
            Expand-AndroidToolchainArchive $zip $staging
            Move-Item (Join-Path $staging 'cmdline-tools') $latest
            Remove-Item $staging -Recurse -Force
        }
        'sdk-packages' {
            $java = Get-AndroidToolchainJava $Root
            if (-not $java) { throw 'sdkmanager needs the x64 JDK, and there is none under jdk-x64' }
            $sdk = Join-Path $Root 'sdk'
            $manager = Join-Path $sdk 'cmdline-tools\latest\bin\sdkmanager.bat'
            $javaHome = $env:JAVA_HOME
            $env:JAVA_HOME = Split-Path -Parent (Split-Path -Parent $java)   # this process only
            try {
                # sdkmanager checks each package's own checksum. The licences are Google's SDK terms,
                # the same ones CI accepts.
                @('y') * 50 | & $manager "--sdk_root=$sdk" --licenses | Out-Null
                & $manager "--sdk_root=$sdk" --install @($Step.Packages) | Out-Host
                if ($LASTEXITCODE -ne 0) { throw "sdkmanager --install failed (exit $LASTEXITCODE)" }
            }
            finally { $env:JAVA_HOME = $javaHome }
        }
        'cargo-deny' {
            $archive = Save-AndroidToolchainDownload $Step.Download $downloads
            $staging = Join-Path $downloads 'cargo-deny'
            if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
            Expand-AndroidToolchainArchive $archive $staging
            $exe = Get-ChildItem $staging -Recurse -Filter 'cargo-deny.exe' | Select-Object -First 1
            if (-not $exe) { throw "no cargo-deny.exe in $($Step.Download.File)" }
            New-Item -ItemType Directory -Force -Path $CargoBin | Out-Null
            Copy-Item $exe.FullName (Join-Path $CargoBin 'cargo-deny.exe') -Force
            Remove-Item $staging -Recurse -Force
        }
        'rust-targets' {
            $rustupHome = $env:RUSTUP_HOME
            $env:RUSTUP_HOME = $RustupHome   # the home -Status checks; this process only
            try { Invoke-AndroidToolchainCommand $Step.Command }
            finally { $env:RUSTUP_HOME = $rustupHome }
        }
        default { Invoke-AndroidToolchainCommand $Step.Command }
    }
}

function Invoke-AndroidToolchainInstall {
    <#
    .SYNOPSIS
        Lay out every missing piece, then report the status. -Runner replaces the real step, which
        is how the gate tests this with fake roots and no network.
    .OUTPUTS
        Ran (step names), Status (Get-AndroidToolchainStatus after the run)
    #>
    param(
        [Parameter(Mandatory)][string]$Root,
        [Parameter(Mandatory)][string]$CargoBin,
        [Parameter(Mandatory)][string]$RustupHome,
        [Parameter(Mandatory)][string]$AndroidRepo,
        [scriptblock]$Runner
    )
    $paths = @{ Root = $Root; CargoBin = $CargoBin; RustupHome = $RustupHome; AndroidRepo = $AndroidRepo }
    if (-not $Runner) { $Runner = { param($Step, $Paths) Invoke-AndroidToolchainStep -Step $Step @Paths } }
    $done = New-Object System.Collections.Generic.List[string]
    foreach ($step in @(Get-AndroidToolchainInstallPlan @paths)) {
        Write-Host "INSTALL: $($step.Name) - $($step.Covers -join ', ')"
        & $Runner $step $paths
        $done.Add($step.Name)
    }
    return [pscustomobject]@{ Ran = $done.ToArray(); Status = (Get-AndroidToolchainStatus @paths) }
}
