//! The ARM64 job is a gate, not a weather report (task `197acbdb`).
//!
//! This machine is ARM64 and the shell ships ARM64, but for most of this repo's life CI's only
//! *blocking* ARM64 signal was `cross-build`, which compiles for `aarch64-pc-windows-msvc` and
//! never runs a test. `ffi over the pinned core (arm64)` does run them, on a native
//! `windows-11-arm` runner — and it carried `continue-on-error`, so a test that passes on x64 and
//! fails on aarch64 (pointer width, `isize`, SQLite alignment, a `#[cfg(target_arch)]` arm)
//! reached `main` under a green tick.
//!
//! That excuse was written when native ARM64 runners were rolling out, and it outlived its reason:
//! measured over every non-scheduled `ci.yml` run from 2026-11-15 14:32 to 2026-11-16 21:38, the
//! job was **14 success, 0 failure** at about 159s, across 11 pushes and 3 pull requests.
//!
//! These are rules about a workflow file, and this repo has no JS test harness to hold them, so
//! they live here — beside `release_pointers_contract.rs`, which reads `release.yml` with
//! `include_str!` for exactly the same reason: this is the gate that actually runs.
//!
//! The point of the test, rather than just the edit: the next person to meet a flaky ARM64 run can
//! still excuse the job, but they have to delete a test that says why it was not excused, instead
//! of adding one quiet line that nothing objects to.

const CI_YML: &str = include_str!("../../../.github/workflows/ci.yml");

/// Is this the start of a top-level job — exactly two spaces, then a key?
///
/// Spelled out rather than `starts_with("  ")`, which is also true of every nested line in the
/// job and would end the body at `name:` on the line after the key. That bug made
/// [`the_arm64_job_is_not_excused_from_the_gate`] pass against a two-line slice, which is the
/// failure mode this whole file exists to prevent, so it is worth a named function.
fn is_job_key(line: &str) -> bool {
    line.starts_with("  ")
        && !line.starts_with("   ")
        && line.trim_end().ends_with(':')
        && !line.trim_start().starts_with('#')
}

/// The body of one job — from its key to the next job key at the same indentation — so the
/// assertions below read one job and cannot be satisfied or defeated by another job's text.
fn job(name: &str) -> Vec<&'static str> {
    let wanted = format!("  {name}:");
    let mut lines = CI_YML.lines().skip_while(|line| line.trim_end() != wanted);
    let key = lines
        .next()
        .unwrap_or_else(|| panic!("ci.yml defines a `{name}:` job"));
    let body: Vec<&str> = std::iter::once(key)
        .chain(lines.take_while(|line| !is_job_key(line)))
        .collect();
    assert!(
        body.len() > 5,
        "parsed the `{name}:` job as {} line(s) — the slice is wrong, not the workflow:\n{}",
        body.len(),
        body.join("\n")
    );
    body
}

fn core_job_code() -> String {
    job_code("core")
}

/// The lines of one job that are not comments, so a rule cannot be satisfied by prose.
fn job_code(name: &str) -> String {
    job(name)
        .into_iter()
        .filter(|line| !line.trim_start().starts_with('#'))
        .collect::<Vec<_>>()
        .join("\n")
}

/// The job still has to *run* on ARM64 for any of this to mean anything. If the matrix entry goes
/// away, the assertion below about `continue-on-error` would pass vacuously — a gate deleted reads
/// exactly like a gate honoured.
#[test]
fn the_core_job_runs_natively_on_arm64() {
    let code = core_job_code();
    assert!(
        code.contains("runner: windows-11-arm"),
        "ci.yml's `core` job must still run a native ARM64 runner, or there is no ARM64 test \
         signal at all; `cross-build` compiles and never runs a test. Job body:\n{code}"
    );
    assert!(
        code.contains("target: aarch64-pc-windows-msvc"),
        "the ARM64 matrix entry must build for aarch64-pc-windows-msvc. Job body:\n{code}"
    );
}

/// The rule this task exists for. `continue-on-error` on the ARM64 entry means a red ARM64 job
/// leaves the run green, which is indistinguishable from the job having passed.
#[test]
fn the_arm64_job_is_not_excused_from_the_gate() {
    let code = core_job_code();
    assert!(
        !code.contains("continue-on-error"),
        "ci.yml's `core` job must not carry `continue-on-error`: the ARM64 half is the only CI \
         job that RUNS the tests on aarch64, so excusing it means a target-specific failure \
         reaches `main` under a green tick. It passed 14/14 over 2026-11-15..16 when this was \
         removed (task `197acbdb`). If it has genuinely become flaky, delete this test in the \
         same commit and say which runs failed. Job body:\n{code}"
    );
}

/// The cross-build is not a substitute, and a later tidy-up might think it is. It belongs to the
/// *cross* toolchain `npm run predeploy` uses, which is a different thing from running the suite
/// on the hardware — so both jobs stay.
#[test]
fn the_cross_build_still_runs_as_well() {
    assert!(
        CI_YML.contains("\n  cross-build:\n"),
        "ci.yml must keep the ARM64 cross-build job: it checks the cross toolchain that \
         `predeploy` uses on an x64 host, which the native job does not exercise"
    );
    assert!(
        CI_YML.contains("cargo build --workspace --target aarch64-pc-windows-msvc"),
        "the cross-build job must still cross-compile the workspace for aarch64"
    );
}

/// Every script test that is about what this repo SHIPS. The `fixall-*` ones are about the
/// scheduled loop on one machine, so they stay with `predeploy`.
fn shipping_script_tests() -> Vec<String> {
    let dir = concat!(env!("CARGO_MANIFEST_DIR"), "/../../scripts/tests");
    let mut names: Vec<String> = std::fs::read_dir(dir)
        .expect("scripts/tests is in the checkout")
        .map(|entry| entry.unwrap().file_name().into_string().unwrap())
        .filter(|name| name.ends_with(".Tests.ps1") && !name.starts_with("fixall-"))
        .collect();
    names.sort();
    names
}

/// Task `f4ba3395`: dependabot moved the Windows App SDK, nothing in CI compared it with
/// `packaging/AppxManifest.xml`, and it merged green over a manifest that no longer matched.
///
/// Enumerated from the directory, so a new packaging test is in CI or this is red.
#[test]
fn ci_runs_the_packaging_script_tests_f4ba3395() {
    let code = job_code("shell");
    let tests = shipping_script_tests();
    assert!(
        tests.iter().any(|t| t == "packaging-manifest.Tests.ps1"),
        "the scan must see the manifest test, or it is checking nothing: {tests:?}"
    );
    for test in tests {
        assert!(
            code.contains(&format!("-File scripts/tests/{test}")),
            "ci.yml's `shell` job must run scripts/tests/{test}: `predeploy` is local, and a \
             dependabot PR never sees it. Job body:\n{code}"
        );
    }
    assert!(
        !code.contains("continue-on-error"),
        "a script test that cannot fail the job is documentation. Job body:\n{code}"
    );
}

/// The manifest test SKIPS its SDK comparison on a checkout that has not restored, which is right
/// for `predeploy` (it runs first) and would make the CI step green over the very bug it is for.
/// So CI runs it after the builds have restored, and tells it that a skip is a failure.
#[test]
fn the_manifest_test_cannot_skip_in_ci_f4ba3395() {
    let code = job_code("shell");
    let step = code
        .find("-File scripts/tests/packaging-manifest.Tests.ps1 -RequireRestored")
        .expect("CI must pass -RequireRestored, or an unrestored checkout passes by skipping");
    let build = code
        .find("dotnet build app/Astrid.App/Astrid.App.csproj")
        .expect("the shell job builds the app");
    assert!(
        build < step,
        "the manifest test reads the restored SDK, so it runs after the build that restores it"
    );
}
