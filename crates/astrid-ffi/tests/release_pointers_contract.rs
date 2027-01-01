//! A release ships two repositories, and each records its own half.
//!
//! `prod` in this repo says which commit the public download was built from (task `3ef3397b`). The
//! other half is `astrid-core`, pinned by revision in `crates/astrid-ffi/Cargo.toml`. astrid-core
//! records that half itself: its `record-windows-releases` workflow reads this repository's
//! published releases and moves `windows-prod` there (ADEV-1545). So a release here needs no key to
//! another repository, and these tests keep it that way while keeping what astrid-core reads true.
//!
//!   git log origin/prod..origin/main                     (here)   what the next release would ship
//!   git log origin/windows-prod..origin/main             (core)   what the core has moved on to
//!
//! Spec of record: astrid-web `docs/specs/PROD_POINTERS_FOR_DEPENDENCIES.md`.
//!
//! These are rules about a workflow file, and this repo has no JS test harness to hold them, so
//! they live here, beside `bindings_contract.rs`: this is the gate that actually runs.

const RELEASE_YML: &str = include_str!("../../../.github/workflows/release.yml");
const FFI_CARGO_TOML: &str = include_str!("../Cargo.toml");

/// The line in `crates/astrid-ffi/Cargo.toml` that pins astrid-core.
fn core_pin_line() -> &'static str {
    FFI_CARGO_TOML
        .lines()
        .find(|line| line.trim_start().starts_with("astrid-core"))
        .expect("crates/astrid-ffi/Cargo.toml pins astrid-core")
}

/// astrid-core can only record what a release shipped if the pin is a real commit. A path dependency
/// — the `[patch]` trick CLAUDE.md allows while iterating beside a local checkout — pins nothing,
/// and committing one would leave astrid-core no revision to record. Cheap to assert, and it fails on the commit that did it.
#[test]
fn astrid_core_is_pinned_by_git_revision() {
    let pin = core_pin_line();
    assert!(
        pin.contains("git = \"https://github.com/Graceful-Tools/astrid-core.git\""),
        "astrid-core must be a git dependency for a release to have a sha to point at, got: {pin}"
    );
    assert!(
        !pin.contains("path ="),
        "a path dependency on astrid-core pins nothing — the local `[patch]` must never be \
         committed (CLAUDE.md, Quick start), got: {pin}"
    );

    let rev = pin
        .split("rev = \"")
        .nth(1)
        .and_then(|rest| rest.split('"').next())
        .expect("the astrid-core dependency carries a rev");
    assert_eq!(
        rev.len(),
        40,
        "the pin must be a full 40-char sha, got {rev:?}"
    );
    assert!(
        rev.chars().all(|c| c.is_ascii_hexdigit()),
        "the pin must be a sha, got {rev:?}"
    );

    // A branch or tag would move under the pin and make it unreproducible.
    for moving in ["branch = ", "tag = "] {
        assert!(
            !pin.contains(moving),
            "astrid-core must be pinned by rev alone, not by {moving:?}: {pin}"
        );
    }
}

/// ADEV-1549: the release holds no credential for another repository and moves nothing there.
#[test]
fn the_release_holds_no_astrid_core_credential() {
    for forbidden in [
        "AGENT_APP_ID",
        "AGENT_APP_PRIVATE_KEY",
        "create-github-app-token",
        "ASTRID_CORE_TOKEN",
        "scripts/advance-prod-branch.sh",
        "astrid-core.git",
    ] {
        assert!(
            !RELEASE_YML.contains(forbidden),
            "ADEV-1549: astrid-core records the core revision itself; release.yml must not carry {forbidden:?}"
        );
    }
}

/// astrid-core reads releases tagged `v<version>` and skips prereleases, so a release that stopped
/// being either would go unrecorded without anything failing.
#[test]
fn a_release_stays_readable_by_astrid_core() {
    assert!(
        RELEASE_YML.contains("tags: ['v*']"),
        "astrid-core reads v<version> tags"
    );
    assert!(
        RELEASE_YML.contains("uses: softprops/action-gh-release@"),
        "astrid-core reads GitHub releases"
    );
    assert!(
        !RELEASE_YML.contains("prerelease: true"),
        "astrid-core skips prereleases, so a marked one would never be recorded"
    );
}
