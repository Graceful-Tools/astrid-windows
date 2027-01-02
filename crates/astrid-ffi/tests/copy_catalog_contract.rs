//! Every key the pinned core can hand this shell has a word here, or a written reason (task b63d8679).
//!
//! Rule 10 is that the core returns keys and never words: a due pick comes back as `picker.tomorrow`
//! and `Strings.Get` says the word. The hole in that rule was that **nothing said what the whole set
//! of keys was**. A key the core started emitting reached the window as the key itself —
//! `repeat.daily` drawn in the filter sheet where "Daily" belongs — which compiles, passes every
//! test, and looks to a reporter like a rendering bug.
//!
//! astrid-core closed its half in task `1bdf84d7`: [`astrid_core::copy_keys`] is **computed** from
//! the same const tables and picker functions that emit the keys, so it cannot fall behind them.
//! This file is the Windows shell's half, and it retires the hand-copied array of fourteen keys in
//! `CorePinFollowsIosTests.cs` that astrid-core's `copy.rs` names by file as the thing the catalog
//! replaces.
//!
//! ## Both places, because they fail differently
//!
//! A word lives twice here. `Strings/en-US/Resources.resw` is what a translator adds a language
//! beside, and the `Fallback` table in `Strings.cs` is what an **unpackaged** build falls back on
//! when its `.pri` did not land next to the executable. A key missing from the first is the key on
//! screen in a packaged build; missing from the second, the key on screen in an unpackaged one.
//! `Strings.Get` ends in `Fallback.TryGetValue(key, out var text) ? text : key`, so a key missing
//! from both is drawn as itself.
//!
//! ## The spelling is the flatten, and that is the point
//!
//! The core's keys cannot be nested — `filter.due` is a filter's own title **and** the parent of
//! `filter.due.today` — and the PRI compiler refuses a flat resource whose name is also a scope. So
//! `Strings.Get` stores them with the dots turned into underscores, and this gate asks for exactly
//! that name. **A Windows-invented name does not satisfy it**: `tradeoff_very_good` held the right
//! word under a spelling no other client could have guessed, and the point of a shared registry is
//! that the four clients agree on what a key is called.
//!
//! ## Partial is fine; accidentally partial is not
//!
//! [`NOT_SAID`] is the same trade `NOT_BOUND` makes next door in `bindings_contract.rs`. This shell
//! does not draw every surface the core can describe, so a key with no word is allowed — but it has
//! to be *said out loud*, with a reason, and a key the core adds tomorrow fails this gate until
//! somebody writes which it is. The second test keeps the register from going stale in either
//! direction.

use std::collections::BTreeSet;

const RESW_EN: &str = include_str!("../../../app/Astrid.App/Strings/en-US/Resources.resw");
const STRINGS_CS: &str = include_str!("../../../app/Astrid.App/Strings.cs");

/// The core's spelling turned into a resource name, the swap `Strings.Get` makes on every lookup.
fn flatten(key: &str) -> String {
    key.replace('.', "_")
}

/// Every `<data name="…">` in the English resources.
fn resource_names() -> BTreeSet<String> {
    let names: BTreeSet<String> = RESW_EN
        .lines()
        .filter_map(|line| line.trim_start().strip_prefix("<data name=\""))
        .filter_map(|rest| rest.split('"').next())
        .map(str::to_string)
        .collect();
    assert!(
        names.len() >= 500,
        "found only {} resources in en-US/Resources.resw; the scan has stopped working",
        names.len()
    );
    names
}

/// Every key in `Strings.cs`'s `Fallback` table, read from its source the way the C# tests do.
///
/// The table is keyed by the core's **dotted** spelling — the flatten happens inside `Strings.Get`,
/// against the resource map only — so these are compared to `copy_keys()` as they come.
fn fallback_keys() -> BTreeSet<String> {
    let keys: BTreeSet<String> = STRINGS_CS
        .lines()
        .filter_map(|line| line.trim_start().strip_prefix("[\""))
        .filter_map(|rest| rest.split_once("\"]").map(|(key, _)| key.to_string()))
        .collect();
    assert!(
        keys.len() >= 100,
        "found only {} fallback keys in Strings.cs; the scan has stopped working",
        keys.len()
    );
    keys
}

/// Keys the pinned core emits that this shell has no word for, and why.
///
/// THE REASONS ARE THE DOCUMENTATION. This register is the only written record of which of the
/// core's words Windows deliberately leaves unsaid, so "not used" is not a reason and will not
/// pass: say what this shell draws instead, or name the task that will say it.
const NOT_SAID: &[(&str, &str)] = &[
    (
        "actions.delete",
        "The list row's swipe, `rowSwipe` (core ADEV-1100), which this shell does not ask for: its \
         rows have no swipe, and a task is deleted from the detail pane or the selection bar, which \
         have their own words. Arrived with the pin bump of task 9d68d1aa.",
    ),
    (
        "comment_attach.camera",
        "The comment bar's attach menu, `commentAttachMenu` (core ADEV-755), which this shell does \
         not ask for: its comment bar has its own attach button and words. Arrived with the pin \
         bump of task ea9b2075; drawing the menu is its own render task.",
    ),
    ("comment_attach.decision", "As `comment_attach.camera`: the attach menu is not drawn here."),
    ("comment_attach.documents", "As `comment_attach.camera`: the attach menu is not drawn here."),
    ("comment_attach.file", "As `comment_attach.camera`: the attach menu is not drawn here."),
    ("comment_attach.photos", "As `comment_attach.camera`: the attach menu is not drawn here."),
    // The agentPolicy editor (core ADEV-593). Tasks 995db69f and 67378cb6 draw the list's layer —
    // the Autonomy preset, the nine actions, routing, escalation and "In effect on this list" —
    // and task 52979461 the project's layer with its headings and "Default (…)"; each gave its
    // words their resw and fallback entries. What follows is what none of them draws.
    (
        "list_settings.agent_policy.help",
        "The section's help. Windows draws the list layer's own help (`scope.list_help`) under \
         the section title instead; the two together repeat each other with one layer drawn.",
    ),
    (
        "list_settings.agent_policy.save_failed",
        "A save that fails says the core's own message (`AgentPolicyViewModel.ErrorMessage`), \
         which names the reason; web falls back to this only when its fetch has no message.",
    ),
    (
        "list_settings.agent_policy.changed_for_list",
        "Not in web's list settings layout today (its OrchestrationPolicySection draws neither), \
         so there is no place it is said.",
    ),
    (
        "list_settings.agent_policy.change_for_list",
        "As `changed_for_list`: not drawn by web's layout either.",
    ),
    // The comment bar's attach menu as a rule (core ADEV-755, ADEV-762), arrived with the pin bump
    // for task d354ed6c.
    (
        "comment_attach.",
        "The attach menu's items (camera, photos, documents, file, decision), from the \
         `commentAttachMenu` rule. This shell's comment bar has one attach button with its own \
         `comment_attach_file` resw word and asks the rule for no menu, so none of these is drawn.",
    ),
    (
        "list_settings.ideas.inherited",
        "How ideas are judged's 'Inherited (…)', for a LIST's own trade-off layer, which web's list \
         scope edits. Task e45ff066 draws the project's layer only, whose unset fields say \
         'Default (…)'; the word is in every resw, but nothing here asks for it.",
    ),
    // Arrived with the pin bump of task 3fb8c8ac.
    (
        "list_settings.part.",
        "The blocks inside Members and AI agent, from the `settingsParts` rule (core ADEV-1686). \
         This shell asks for `listSettings` alone and words those blocks itself.",
    ),
    (
        "list_settings.row.delete_project",
        "A project's settings, `listSettings` with `settingsFor: project` (core ADEV-1686). This \
         shell has no project settings screen and asks for a list's only.",
    ),
    (
        "list_settings.section.project_lists",
        "As `list_settings.row.delete_project`: a section of the project settings screen.",
    ),
    (
        "agents.personal.work_from.everyone_in_project",
        "Who in a whole project may give an agent work (core ADEV-1682). This shell offers the \
         choice list by list; task e17d7db3 adds the project's.",
    ),
    (
        "project_people.agent_here_through_project",
        "An agent on a list through its project (core ADEV-1682). Until task e17d7db3 says it, the \
         refusal uses the sentence for a person, `project_people.here_through_project`.",
    ),
    (
        "project_people.remove.agents_leave",
        "The agents that leave a project with their owner (core ADEV-1682). The confirmation here \
         names the lists only; task e17d7db3 adds the agents.",
    ),
];

/// The Sort & Filters sheet asks for iOS's words now (core ADEV-1053, D81), and every one of them
/// is said here (task 931b3d6d).
///
/// The core's `filterOptions` answers from `filter_picks` itself, so the pin bump of task
/// e629ea50 changed every heading and pick this shell's sheet is handed — `filter.priority.high`
/// became `lists.high_priority` — with no line of the shell changed. Without a word for each, the
/// sheet draws `lists.task_completion` where "Task completion" belongs. `filter_picks::keys()` is
/// the sheet's whole vocabulary, the conditional picks (Policy sort, "Also in", project List
/// sort) included, so none of it may hide in `NOT_SAID` either.
#[test]
fn the_sort_and_filters_sheet_says_every_word_task_931b3d6d() {
    let resources = resource_names();
    let fallback = fallback_keys();
    let unsaid: Vec<String> = astrid_core::rows::filter_picks::keys()
        .into_iter()
        .flat_map(|key| {
            [
                not_said(key).then(|| format!("{key} — registered in NOT_SAID")),
                (!resources.contains(&flatten(key))).then(|| format!("{key} — no resource")),
                (!fallback.contains(key)).then(|| format!("{key} — no fallback")),
            ]
            .into_iter()
            .flatten()
        })
        .collect();
    assert!(
        unsaid.is_empty(),
        "the Sort & Filters sheet would draw these keys as themselves:\n  {}",
        unsaid.join("\n  ")
    );
}

/// Whether `key` is in [`NOT_SAID`], either by name or under a family entry ending in a dot.
fn not_said(key: &str) -> bool {
    NOT_SAID.iter().any(|(entry, _)| {
        if entry.ends_with('.') {
            key.starts_with(entry)
        } else {
            key == *entry
        }
    })
}

/// The key or keys a shell must actually hold a word for.
///
/// For an ordinary key that is the key itself. **For a PLURAL key it is one name per CLDR
/// category** — Windows has no plural resource, so `format.ordinal` is held as
/// `format.ordinal.one` and its siblings, and looking for a bare `format.ordinal` would report a
/// string missing that has already been translated four times (task `b656efce`).
///
/// Which keys pluralise is the core's answer, not a list here: `plurals::PLURAL_KEYS`, which
/// astrid-core holds to `strings/catalog.json` in its own `check-strings`. Which CATEGORIES a
/// language has is also the core's — `plurals::category` — but this test reads only the English
/// resources, and English is the language the fallback table is written in, so the categories
/// wanted here are the ones English can select. `LocalisationTests` asks the same question of
/// every other language, where the answer differs: German has one ordinal form, not four.
fn wanted(key: &str) -> Vec<String> {
    let Some(form) = astrid_core::plurals::form_of(key) else {
        return vec![key.to_string()];
    };
    let mut categories: Vec<&'static str> = (0..=130)
        .chain([1_000, 1_000_000])
        .map(|count| astrid_core::plurals::category("en", form, count))
        .collect();
    categories.sort_unstable();
    categories.dedup();
    categories
        .into_iter()
        .map(|category| format!("{key}.{category}"))
        .collect()
}

/// Every key the pinned core can hand this shell is sayable, or registered as deliberately not.
#[test]
fn every_copy_key_has_a_word_task_b63d8679() {
    let resources = resource_names();
    let fallback = fallback_keys();
    let silent: Vec<String> = astrid_core::copy_keys()
        .into_iter()
        .filter(|key| !not_said(key))
        .flat_map(|key| wanted(&key))
        .filter(|key| !resources.contains(&flatten(key)) || !fallback.contains(key))
        .flat_map(|key| {
            [
                (!resources.contains(&flatten(&key))).then(|| format!("{key} — no resource")),
                (!fallback.contains(&key)).then(|| format!("{key} — no fallback")),
            ]
            .into_iter()
            .flatten()
        })
        .collect();

    assert!(
        silent.is_empty(),
        "the pinned core emits keys this shell draws as the key itself — give each a word under \
         the flattened name, or register it in NOT_SAID with a reason:\n  {}",
        silent.join("\n  ")
    );
}

/// The add-task box says whichever prompt the core's `composer` rule answers (task 1c84c554, core
/// ADEV-943), so every prompt it can answer has its word, in both places. These are
/// `quick_add::PLACEHOLDER_KEYS`, which the rule's `placeholder` is chosen from.
#[test]
fn the_composer_says_every_prompt_task_1c84c554() {
    const PROMPTS: [&str; 5] = [
        "tasks.addNewTask",
        "tasks.addTaskPlaceholder",
        "tasks.addTaskShort",
        "tasks.addTaskToCurrentList",
        "tasks.addTaskToList",
    ];
    let emitted: BTreeSet<String> = astrid_core::copy_keys().into_iter().collect();
    let resources = resource_names();
    let fallback = fallback_keys();
    let silent: Vec<&str> = PROMPTS
        .into_iter()
        .inspect(|key| assert!(emitted.contains(*key), "{key} is no longer the core's"))
        .filter(|key| !resources.contains(&flatten(key)) || !fallback.contains(*key))
        .collect();
    assert!(
        silent.is_empty(),
        "the composer would draw these prompts as keys: {silent:?}"
    );
}

/// And the register cannot go stale, in either direction.
///
/// A `NOT_SAID` entry for a key the core no longer emits is a reason nobody will ever re-read; an
/// entry for a key that has since been given a word is a lie about what this shell draws. Both are
/// how a register of exceptions turns into a list nobody trusts.
#[test]
fn the_not_said_register_is_current_task_b63d8679() {
    let emitted: BTreeSet<String> = astrid_core::copy_keys().into_iter().collect();
    let resources = resource_names();
    let fallback = fallback_keys();

    let stale: Vec<String> = NOT_SAID
        .iter()
        .flat_map(|(key, _)| {
            // A family stands for every emitted key under it; it is stale when none is emitted, or
            // when every one has been given its word.
            let members: Vec<&str> = if key.ends_with('.') {
                emitted
                    .iter()
                    .map(String::as_str)
                    .filter(|k| k.starts_with(key))
                    .collect()
            } else {
                emitted
                    .iter()
                    .map(String::as_str)
                    .filter(|k| k == key)
                    .collect()
            };
            [
                members
                    .is_empty()
                    .then(|| format!("{key} — the pinned core no longer emits it")),
                (!members.is_empty()
                    && members
                        .iter()
                        .all(|k| resources.contains(&flatten(k)) && fallback.contains(*k)))
                .then(|| format!("{key} — it has a word now, so drop it from the register")),
            ]
            .into_iter()
            .flatten()
        })
        .collect();

    assert!(
        stale.is_empty(),
        "NOT_SAID is out of date:\n  {}",
        stale.join("\n  ")
    );

    let reasonless: Vec<&str> = NOT_SAID
        .iter()
        .filter(|(_, reason)| reason.len() < 40)
        .map(|(key, _)| *key)
        .collect();
    assert!(
        reasonless.is_empty(),
        "a NOT_SAID entry is only as good as its reason: {reasonless:?}"
    );
}

/// An empty list says every word the core's `emptyState` rule can answer (task 414a5c4c, core
/// ADEV-945): the `empty.*` namespace is that rule's whole vocabulary (its own test holds every key
/// to it), so none of it may hide in `NOT_SAID`, and each needs a resource and a fallback.
#[test]
fn an_empty_list_says_every_word_the_rule_answers_task_414a5c4c() {
    let resources = resource_names();
    let fallback = fallback_keys();
    let keys: Vec<String> = astrid_core::copy_keys()
        .into_iter()
        .filter(|key| key.starts_with("empty."))
        .collect();
    assert!(
        keys.len() >= 12,
        "the core asks for only {} empty.* keys; the emptyState rule has moved",
        keys.len()
    );
    let unsaid: Vec<String> = keys
        .iter()
        .flat_map(|key| {
            [
                not_said(key).then(|| format!("{key} — registered in NOT_SAID")),
                (!resources.contains(&flatten(key))).then(|| format!("{key} — no resource")),
                (!fallback.contains(key)).then(|| format!("{key} — no fallback")),
            ]
            .into_iter()
            .flatten()
        })
        .collect();
    assert!(
        unsaid.is_empty(),
        "an empty list would draw these keys as themselves:\n  {}",
        unsaid.join("\n  ")
    );
}

/// The board's Done-since menu says every word the core's `viewOptions` asks for (task c8be8a46,
/// core ADEV-1043): the menu's title and its six periods. `view_options::keys()` is the menu's
/// whole vocabulary, so none of it may hide in `NOT_SAID` either.
#[test]
fn the_done_since_menu_says_every_word_task_c8be8a46() {
    let resources = resource_names();
    let fallback = fallback_keys();
    let unsaid: Vec<String> = astrid_core::rows::view_options::keys()
        .into_iter()
        .flat_map(|key| {
            [
                not_said(key).then(|| format!("{key} — registered in NOT_SAID")),
                (!resources.contains(&flatten(key))).then(|| format!("{key} — no resource")),
                (!fallback.contains(key)).then(|| format!("{key} — no fallback")),
            ]
            .into_iter()
            .flatten()
        })
        .collect();
    assert!(
        unsaid.is_empty(),
        "the Done-since menu would draw these keys as themselves:\n  {}",
        unsaid.join("\n  ")
    );
}
