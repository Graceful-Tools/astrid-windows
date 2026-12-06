# Is the Android toolchain on this PC, so that the loop may take Android Ready work? Task 60a3af1f.
# Dot-sourced by fixall-loop.ps1 and scripts/android-toolchain.ps1; pinned by
# scripts/tests/fixall-android-toolchain.Tests.ps1.
#
# Jon decided on 2026-12-06 that this Windows ARM64 PC is the Android worker. The pieces below are
# the ones the spike on 60a3af1f found to run astrid-android's gate here. The check only reads what
# is present; laying the pieces out is the -Install follow-up. Presence is checked, not versions run:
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
    # 125 of astrid-android's 501 unit tests fail. Read the machine from java.exe itself, because a
    # folder called jdk-x64 says nothing about what was unzipped into it.
    $jdkDir = Join-Path $Root 'jdk-x64'
    $javas = @()
    if (Test-Path $jdkDir) {
        $javas = @((Join-Path $jdkDir 'bin\java.exe'), (Get-ChildItem $jdkDir -Directory -ErrorAction SilentlyContinue |
                    ForEach-Object { Join-Path $_.FullName 'bin\java.exe' })) | Where-Object { Test-Path $_ }
    }
    if (-not ($javas | Where-Object { (Get-PeMachine $_) -eq 0x8664 })) { $missing.Add('JDK 21 x64') }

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
