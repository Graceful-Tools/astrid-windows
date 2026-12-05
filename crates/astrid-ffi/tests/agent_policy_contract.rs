//! List settings' agent policy draws the core's nine actions, in the core's order, under the core's
//! keys (task 995db69f).
//!
//! The editor's fields are `astrid_rules::rows::list_settings::AGENT_POLICY_ACTIONS` (astrid-core
//! ADEV-593). The core's layout hands the shell an `agentPolicy` editor with no rows, so the WinUI
//! side holds its own copy of the table in `AgentPolicyViewModel.Actions`, the same way it holds
//! `Commands.cs`. This keeps that copy the core's: a field the core adds, drops, renames or
//! reorders fails here at the pin bump rather than going missing from the flyout.

const VIEW_MODEL_CS: &str =
    include_str!("../../../app/Astrid.App.ViewModels/AgentPolicyViewModel.cs");

/// The `("id", "key")` pairs of the C# `Actions` table, in order.
fn csharp_actions() -> Vec<(String, String)> {
    let start = VIEW_MODEL_CS
        .find("Actions =")
        .expect("AgentPolicyViewModel.cs declares an Actions table");
    let body = &VIEW_MODEL_CS[start..];
    let end = body.find("];").expect("the Actions table ends with `];`");
    body[..end]
        .lines()
        .filter_map(|line| {
            let line = line.trim().strip_prefix("(\"")?;
            let (id, rest) = line.split_once("\", \"")?;
            let (key, _) = rest.split_once("\")")?;
            Some((id.to_string(), key.to_string()))
        })
        .collect()
}

#[test]
fn the_agent_policy_actions_are_the_core_s_task_995db69f() {
    let core: Vec<(String, String)> = astrid_core::rows::list_settings::AGENT_POLICY_ACTIONS
        .iter()
        .map(|(id, key)| (id.to_string(), key.to_string()))
        .collect();
    assert_eq!(core.len(), 9, "the core's editor has nine actions");
    assert_eq!(
        csharp_actions(),
        core,
        "AgentPolicyViewModel.Actions must be the pinned core's AGENT_POLICY_ACTIONS, in order"
    );
}
