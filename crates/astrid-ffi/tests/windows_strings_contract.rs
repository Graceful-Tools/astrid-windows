//! Every language the core translates Windows into ships, word for word (task b63d8679).
//!
//! astrid-core's catalog carries every Windows string since ADEV-554 (task `938f4f4e`), and its
//! `cargo xtask gen-strings` writes one `strings/generated/windows/<tag>/Resources.resw` per
//! language. Those files are where a Windows word is translated; `app/Astrid.App/Strings/` is a
//! copy of them, cut down to the names `en-US` has, in `en-US`'s order. This gate is what keeps it a
//! copy:
//!
//! 1. the app ships exactly the languages the core generates, and the MSIX manifest declares
//!    exactly those, since a folder the manifest does not list is a language Windows never offers;
//! 2. every word in every folder is the core's word for that name at the pinned revision;
//! 3. the words this shell keeps on purpose are listed in [`OVERRIDES`] with a reason, and each one
//!    still differs from the core's, so the list cannot outlive the core fix that empties it.
//!
//! So **a word is changed in astrid-core, not here**: edit `strings/windows/` (or the shared or
//! core section) there, regenerate, bump the pin, and copy the folder over. A new Windows string
//! goes the same way — `LocalisationTests` already wants it in all twelve languages, and the core
//! is where the twelve live.
//!
//! The core's checkout is found through `cargo metadata`, because the generated files are data in
//! that repository rather than anything the crate exports. A git dependency is checked out whole,
//! so `strings/` sits beside the `crates/astrid-core` manifest cargo reports.

use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::OnceLock;

use serde_json::Value;

/// Words this shell keeps where the core's generated word is wrong for it: `(tag, name, reason)`,
/// with `*` for every language.
///
/// Each is a defect in the core's generated Windows resw, filed there; when the fix lands and the
/// pin follows, [`every_override_still_differs_from_the_core_task_b63d8679`] fails until the row is
/// deleted here.
const OVERRIDES: &[(&str, &str, &str)] = &[
    (
        "*",
        "stats_completed",
        "a count — `{0} finished` under the profile's numbers (Converters.cs StatConverter). The \
         core's shared `stats.completed` is the bare label `Completed`, and ADEV-554's hoist skips \
         any Windows name the shared section already generates, so the count was lost. Filed on \
         the Astrid Web To-do (core) from task b63d8679.",
    ),
    (
        "*",
        "stats_inspired",
        "as stats_completed: `{0} inspired`, a count, not the label.",
    ),
    (
        "*",
        "stats_supported",
        "as stats_completed: `{0} supported`, a count, not the label.",
    ),
    (
        "de-DE",
        "repeat_on_month_and_day",
        "{0} is the month and {1} the ordinal (Converters.cs), and German puts the day first: `am \
         5. März` is `am {1} {0}`. The core's German comes from web's shared `am {month} \
         {ordinal}`, which reads `am März 5.`. Same filing as stats_completed.",
    ),
];

fn repo_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("../..")
}

/// `strings/generated/windows` in the astrid-core revision `crates/astrid-ffi/Cargo.toml` pins.
fn generated_dir() -> &'static PathBuf {
    static DIR: OnceLock<PathBuf> = OnceLock::new();
    DIR.get_or_init(|| {
        let cargo = std::env::var("CARGO").unwrap_or_else(|_| "cargo".into());
        let out = Command::new(&cargo)
            .args(["metadata", "--format-version", "1"])
            .arg("--manifest-path")
            .arg(repo_root().join("Cargo.toml"))
            .output()
            .unwrap_or_else(|e| panic!("`{cargo} metadata` must run: {e}"));
        assert!(
            out.status.success(),
            "`cargo metadata` failed:\n{}",
            String::from_utf8_lossy(&out.stderr)
        );
        let meta: Value = serde_json::from_slice(&out.stdout).expect("cargo metadata emits JSON");
        let manifest = meta["packages"]
            .as_array()
            .expect("cargo metadata lists packages")
            .iter()
            .find(|p| p["name"] == "astrid-core")
            .and_then(|p| p["manifest_path"].as_str())
            .expect("astrid-core is in the graph")
            .to_string();
        // <checkout>/crates/astrid-core/Cargo.toml -> <checkout>/strings/generated/windows
        let dir = Path::new(&manifest)
            .ancestors()
            .nth(3)
            .expect("the core manifest sits two directories into its checkout")
            .join("strings/generated/windows");
        assert!(dir.is_dir(), "the pinned core has no {dir:?}");
        dir
    })
}

fn app_strings() -> PathBuf {
    repo_root().join("app/Astrid.App/Strings")
}

/// Every `<data name="…"><value>…</value>` in a resw, the value as written (entities and all), in
/// file order. Comments are dropped first, since the headers talk about `<data>` elements.
fn words(path: &Path) -> Vec<(String, String)> {
    let text = std::fs::read_to_string(path).unwrap_or_else(|e| panic!("{path:?}: {e}"));
    let mut bare = String::with_capacity(text.len());
    let mut rest = text.as_str();
    while let Some(start) = rest.find("<!--") {
        bare.push_str(&rest[..start]);
        let end = rest[start..].find("-->").expect("a comment closes");
        rest = &rest[start + end + 3..];
    }
    bare.push_str(rest);

    let mut found = Vec::new();
    let mut rest = bare.as_str();
    while let Some(at) = rest.find("<data name=\"") {
        rest = &rest[at + "<data name=\"".len()..];
        let (name, tail) = rest.split_once('"').expect("a name closes");
        let open = tail.find("<value>").expect("a data element has a value") + "<value>".len();
        let close = tail[open..].find("</value>").expect("a value closes");
        found.push((name.to_string(), tail[open..open + close].to_string()));
        rest = &tail[open + close..];
    }
    assert!(
        found.len() >= 500,
        "only {} words read from {path:?}; the scan has stopped working",
        found.len()
    );
    found
}

fn folders(dir: &Path) -> BTreeSet<String> {
    std::fs::read_dir(dir)
        .unwrap_or_else(|e| panic!("{dir:?}: {e}"))
        .filter_map(Result::ok)
        .filter(|entry| entry.path().join("Resources.resw").is_file())
        .map(|entry| entry.file_name().to_string_lossy().into_owned())
        .collect()
}

fn override_for(tag: &str, name: &str) -> bool {
    OVERRIDES
        .iter()
        .any(|(t, n, _)| (*t == "*" || *t == tag) && *n == name)
}

#[test]
fn every_language_the_core_generates_ships_task_b63d8679() {
    let generated = folders(generated_dir());
    assert_eq!(generated.len(), 12, "the core generated {generated:?}");
    let shipped = folders(&app_strings());
    assert_eq!(
        shipped,
        generated,
        "app/Astrid.App/Strings must hold exactly the languages the pinned core generates for \
         Windows. Copy the missing ones from {:?}, cut to en-US's names.",
        generated_dir()
    );

    let manifest = std::fs::read_to_string(repo_root().join("packaging/AppxManifest.xml"))
        .expect("packaging/AppxManifest.xml");
    let declared: BTreeSet<String> = manifest
        .lines()
        .filter_map(|line| line.trim().strip_prefix("<Resource Language=\""))
        .filter_map(|rest| rest.split('"').next())
        .map(str::to_string)
        .collect();
    assert_eq!(
        declared, shipped,
        "packaging/AppxManifest.xml's <Resources> must declare every language Strings/ ships, or \
         Windows never offers it"
    );
}

#[test]
fn every_word_is_the_cores_word_task_b63d8679() {
    let mut wrong = Vec::new();
    for tag in folders(&app_strings()) {
        let core: BTreeMap<String, String> =
            words(&generated_dir().join(&tag).join("Resources.resw"))
                .into_iter()
                .collect();
        for (name, value) in words(&app_strings().join(&tag).join("Resources.resw")) {
            if override_for(&tag, &name) {
                continue;
            }
            match core.get(&name) {
                None => wrong.push(format!(
                    "{tag}/{name}: the core has no such name — carry it in astrid-core's \
                     strings/windows/ first"
                )),
                Some(theirs) if *theirs != value => {
                    wrong.push(format!("{tag}/{name}: here {value:?}, the core {theirs:?}"))
                }
                Some(_) => {}
            }
        }
    }
    assert!(
        wrong.is_empty(),
        "{} word(s) differ from the pinned core's generated Windows resw. Change the word in \
         astrid-core and copy it here, or add an OVERRIDES row saying why this shell keeps its \
         own:\n  {}",
        wrong.len(),
        wrong.join("\n  ")
    );
}

#[test]
fn every_override_still_differs_from_the_core_task_b63d8679() {
    let mut stale = Vec::new();
    for (tag, name, reason) in OVERRIDES {
        assert!(reason.len() > 20, "{tag}/{name} needs a reason");
        let tags: Vec<String> = if *tag == "*" {
            folders(&app_strings()).into_iter().collect()
        } else {
            vec![tag.to_string()]
        };
        for tag in tags {
            let ours: BTreeMap<_, _> = words(&app_strings().join(&tag).join("Resources.resw"))
                .into_iter()
                .collect();
            let core: BTreeMap<_, _> = words(&generated_dir().join(&tag).join("Resources.resw"))
                .into_iter()
                .collect();
            match (ours.get(*name), core.get(*name)) {
                (Some(a), Some(b)) if a != b => {}
                (a, b) => stale.push(format!("{tag}/{name}: here {a:?}, the core {b:?}")),
            }
        }
    }
    assert!(
        stale.is_empty(),
        "these OVERRIDES no longer override anything — the core agrees, or the name is gone. \
         Delete the row:\n  {}",
        stale.join("\n  ")
    );
}
