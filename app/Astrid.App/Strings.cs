using System.Collections.Generic;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Astrid.App;

/// <summary>
/// Every word this app puts on screen.
/// </summary>
/// <remarks>
/// <para>
/// The core returns keys, never words — <c>picker.today</c>, <c>filter.due.overdue</c> — so the
/// date arithmetic and the filter rules live in one place and the language lives here, where it
/// can be translated. This class is the only thing in the shell that turns a key into text.
/// </para>
/// <para>
/// The strings come from <c>Strings/en-US/Resources.resw</c>, which is what a translator adds a
/// language beside. The table below is the fallback, and it exists for one specific failure: an
/// unpackaged build whose <c>.pri</c> file did not make it next to the executable loses every
/// string at once, and an app whose every label is blank is much harder to diagnose than one that
/// is merely not translated. It is also what the tests read, so they do not need a resource
/// context.
/// </para>
/// <para>
/// A key with no string anywhere comes back as itself. Ugly on screen and obvious in a screenshot,
/// which is the point — blank would be invisible.
/// </para>
/// </remarks>
internal static class Strings
{
    private static readonly ResourceMap? Map = Load();

    /// <summary>
    /// The context every lookup uses when the app chose a language; null means the map's own
    /// default, which is the machine's.
    /// </summary>
    private static readonly ResourceContext? Context = App.ChosenLanguage;

    /// <summary>The word for a key, in the reader's language when there is one.</summary>
    internal static string Get(string key)
    {
        if (Map is not null)
        {
            try
            {
                // A resource name cannot contain a dot, and a slash makes a scope — which would
                // make filter.button both a value and the parent of filter.button.active, and the
                // resource compiler refuses that. So the keys are stored flat, with underscores.
                var name = key.Replace('.', '_');
                var candidate = (Context is null ? Map.TryGetValue(name) : Map.TryGetValue(name, Context))
                    ?.ValueAsString;
                if (!string.IsNullOrEmpty(candidate))
                {
                    return candidate;
                }
            }
            catch (Exception)
            {
                // A missing subtree throws rather than returning null. Fall through to the table.
            }
        }
        return Fallback.TryGetValue(key, out var text) ? text : key;
    }

    /// <summary>The word for a key with a number in it — "Every 2 weeks".</summary>
    internal static string Get(string key, params object[] values) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, Get(key), values);

    private static ResourceMap? Load()
    {
        try
        {
            // The app's manager; a fresh one only when this is asked before the app has opened
            // its resources.
            var manager = App.ResourceStore ?? new ResourceManager();
            return manager.MainResourceMap.TryGetSubtree("Resources");
        }
        catch (Exception)
        {
            // No resource file beside the executable. English, from the table below.
            return null;
        }
    }

    private static readonly Dictionary<string, string> Fallback = new(StringComparer.Ordinal)
    {
        ["picker.no_due_date"] = "No due date",
        ["picker.today"] = "Today",
        ["picker.tomorrow"] = "Tomorrow",
        ["picker.in_3_days"] = "In 3 days",
        ["picker.next_week"] = "Next week",
        ["picker.morning"] = "Morning",
        ["picker.afternoon"] = "Afternoon",
        ["picker.evening"] = "Evening",
        ["picker.night"] = "Night",
        ["assignee.unassigned"] = "Unassigned",
        // The popover a leading mark opens when the core says to ask rather than to finish
        // (task 3c0dfb73). The board state is only in it when `pickerShowsProjectState` says so.
        ["picker.priority"] = "Priority",
        ["picker.assignee"] = "Assigned to",
        ["picker.status"] = "Status",
        ["tasks.markAsDone"] = "Mark as done",
        ["tasks.markAsTodo"] = "Mark as to-do",
        ["picker.options_for"] = "Options for {0}",
        ["defaults.task_creator"] = "Task creator",
        ["detail.copy_link"] = "Copy link",
        ["detail.copy_task_id"] = "Copy task id",
        ["detail.share"] = "Share",
        ["detail.status"] = "Status",
        ["detail.wont_do"] = "Won't do",
        ["detail.reopen"] = "Reopen",
        ["detail.wont_do_chip"] = "Won't do",
        ["detail.share_copied"] = "Share link copied",
        ["account.profile"] = "Profile",
        ["account.change_photo"] = "Change photo",
        ["account.photo_hint"] = "PNG, JPEG, GIF or WebP, up to 10 MB",
        ["account.display_name"] = "Display name",
        ["account.save"] = "Save",
        ["account.verification"] = "Email verification",
        ["account.verified"] = "Verified",
        ["account.verified_via_provider"] = "Verified through your sign-in provider",
        ["account.not_verified"] = "Not verified",
        ["account.resend"] = "Resend verification email",
        ["account.verification_sent"] = "Verification email sent. Check your inbox and click the link.",
        ["account.waiting_for"] = "Waiting for verification: ",
        // Changing the address (task e61a3e60). The sentence is careful on purpose: the address
        // above does not move until the link in the mail is followed.
        ["account.new_email"] = "New email address",
        ["account.change_email"] = "Change email",
        ["account.email_change_sent"] = "Check the new address for the confirmation link. The address above changes once you follow it.",
        ["account.information"] = "Account information",
        ["account.created"] = "Account created",
        ["account.last_updated"] = "Last updated",
        ["account.account_id"] = "Account ID",
        ["account.passkeys"] = "Passkeys",
        ["account.delete_title"] = "Delete account",
        ["account.delete_warning"] = "This permanently removes your tasks, lists, comments, files, integrations and settings, and your access to shared lists. It cannot be undone. Consider exporting your data first, under Your data.",
        ["account.type_to_confirm"] = "Type DELETE MY ACCOUNT to confirm",
        ["account.delete_button"] = "Permanently delete account",
        // The Integrations page's account panel (task e32f1322). "Connected as " ends in a space
        // because the address follows it in the same line.
        ["integrations.google"] = "Google Tasks",
        ["integrations.github"] = "GitHub",
        ["integrations.connected_as"] = "Connected as ",
        ["integrations.google_not_connected"] = "No Google account connected.",
        ["integrations.github_not_connected"] = "No GitHub account connected.",
        ["integrations.no_links"] = "No lists linked yet.",
        ["integrations.new_list"] = "New List",
        ["smart.title"] = "Tasks",
        ["smart.email_to_task"] = "Email-to-Task",
        ["smart.email_to_task_hint"] = "Create tasks by sending email to",
        // The address itself is not a word: it comes from the build, through BrandCopy.
        ["smart.default_due_date"] = "Default due date",
        ["smart.default_due_date_hint"] = "Tasks created by email are due this long after they are sent.",
        ["smart.default_due_time"] = "Default due time",
        ["smart.default_due_time_hint"] = "The time of day for tasks created by email.",
        ["smart.offset.none"] = "No due date",
        ["smart.offset.1_day"] = "1 day",
        ["smart.offset.3_days"] = "3 days",
        ["smart.offset.1_week"] = "1 week",
        ["smart.time.09_00"] = "9:00 AM",
        ["smart.time.12_00"] = "12:00 PM (noon)",
        ["smart.time.17_00"] = "5:00 PM",
        ["smart.time.20_00"] = "8:00 PM",
        ["smart.parsing"] = "Smart task creation",
        ["smart.parsing_hint"] = "Read list hashtags out of what you type in the add box: \"Pushups #health\" files the task in Health and calls it Pushups. Synced across your devices.",
        ["smart.subtasks"] = "Sub tasks",
        ["smart.subtasks_hint"] = "How sub tasks appear in your lists. Synced across your devices.",
        ["smart.subtasks.indented"] = "In lists, indented",
        ["smart.subtasks.under_parent"] = "Inside parent task only",
        ["quickadd.added"] = "Added ",
        ["contacts.title"] = "Contacts",
        ["contacts.description"] = "People imported to suggest as collaborators when you share a list. Windows has no address book to import from; import on the web or from your phone, and they appear here.",
        ["contacts.empty"] = "No contacts imported yet.",
        ["contacts.count_suffix"] = " contacts",
        ["contacts.clear"] = "Clear all contacts",
        ["contacts.clear_confirm"] = "Remove every imported contact? This cannot be undone.",
        ["contacts.clear_yes"] = "Clear contacts",
        ["help.title"] = "Help & Support",
        ["feedback.title"] = "Report an Issue",
        ["privacy.title"] = "Privacy Policy",
        ["terms.title"] = "Terms of Service",
        ["passkeys.note"] = "Passkeys sign you in without a password. Windows Hello can add one here, with your face, fingerprint or PIN.",
        ["passkeys.none"] = "No passkeys registered yet.",
        ["passkeys.add"] = "Add a passkey",
        ["passkeys.manage_on_the_web"] = "Manage on the web",
        // What Windows Hello said when the ceremony did not finish (task e61a3e60). Closing the
        // prompt is not one of these: that is a choice, and nothing is shown for it.
        ["passkeys.hello_failed"] = "Windows Hello could not add a passkey: {0}",
        ["passkeys.hello_options"] = "This server's passkey challenge could not be read: {0}",
        ["passkeys.added"] = "Added ",
        // A Done card's pill (Jon, 2026-11-19): a plain U+2713 check — never U+2714, which can draw
        // as an emoji — then the day. The check is part of the words so it takes the pill's ink.
        // The screen reader hears board.card.completed_on instead, so the glyph is never read.
        ["board.card.completed_pill"] = "\u2713 on {0}",
        ["board.card.completed_on"] = "Completed {0}",
        // What an empty column says, by which column it is (astrid-core ADEV-221, task 4ac294ab).
        ["board.empty.custom"] = "Nothing here yet! Drag a task in to move it along.",
        ["board.empty.doing"] = "Nothing in progress. Pick something from Ready and get going!",
        ["board.empty.done"] = "No finished tasks yet. Complete one and celebrate it here!",
        ["board.empty.inbox"] = "Nothing new to sort! Tasks without a status land here.",
        ["board.empty.ready"] = "Nothing queued up! Move a task here when it's ready to start.",
        ["board.empty.waiting"] = "Nothing on hold! Tasks waiting on a date or another task show up here.",
        ["passkeys.synced"] = "Synced",
        ["passkeys.rename"] = "Rename",
        ["passkeys.revoke"] = "Revoke",
        ["passkeys.rename_prompt"] = "Name this passkey",
        ["passkeys.revoke_confirm"] = "Revoke this passkey? You will no longer be able to sign in with it.",
        ["passkeys.revoke_yes"] = "Revoke it",
        ["defaults.account_agent"] = "Account default",
        ["defaults.no_repository"] = "None",
        ["defaults.all_day"] = "All day",
        ["user.unknown"] = "Unknown user",
        ["due.today"] = "Today",
        ["due.tomorrow"] = "Tomorrow",
        ["due.yesterday"] = "Yesterday",
        ["due.none"] = "No due date",
        // The preset keys are iOS's since the core followed it (D49). The qualifiers below — the
        // parts of a summary — kept the older spelling, so the two prefixes live side by side.
        ["repeating.one_time_only"] = "Never",
        ["repeating.daily"] = "Daily",
        ["repeating.weekly"] = "Weekly",
        ["repeating.monthly"] = "Monthly",
        ["repeating.yearly"] = "Yearly",
        ["repeating.custom"] = "Custom…",
        ["repeat.none"] = "Does not repeat",
        // One word per CLDR category, which `astrid_rules::plurals::category` picks between
        // (task b656efce). The shell asked `count == 1 ? "every_day" : "every_n_days"` until
        // then — right in English and in German, wrong in every language with more than two
        // forms, which is what the catalog's plural keys exist to fix.
        ["repeat.every_n_days.one"] = "Every day",
        ["repeat.every_n_days.other"] = "Every {0} days",
        ["repeat.every_n_weeks.one"] = "Every week",
        ["repeat.every_n_weeks.other"] = "Every {0} weeks",
        ["repeat.every_n_months.one"] = "Every month",
        ["repeat.every_n_months.other"] = "Every {0} months",
        ["repeat.every_n_years.one"] = "Every year",
        ["repeat.every_n_years.other"] = "Every {0} years",
        ["repeat.on_weekdays"] = "on {0}",
        ["repeat.on_day_of_month"] = "on the {0}",
        ["repeat.on_nth_weekday"] = "on the {0} {1}",
        ["repeat.on_last_weekday"] = "on the last {0}",
        ["repeat.on_month_and_day"] = "on {0} {1}",
        ["repeat.ends_after"] = "({0}x)",
        ["repeat.ends_on"] = "until {0}",
        ["repeat.from_due_date"] = "from due date",
        ["reminder.none"] = "No reminder",
        ["reminder.set"] = "Reminder set",
        ["reminder.at_due_time"] = "At the time it is due",
        // What an empty list says, by the core's emptyState rule (task 414a5c4c, astrid-core
        // ADEV-945): the words are the core's, copied from its generated Windows resw.
        ["empty.featured"] = "This list is empty right now! Copy it to make it your own and start adding tasks.",
        ["empty.filtered"] = "No matching tasks! Try changing your filters or search.",
        ["empty.today"] = "Nothing scheduled for today! Enjoy the free time, or add something new.",
        ["empty.my_tasks"] = "You're all caught up! No tasks assigned to you right now. Time to relax!",
        ["empty.assigned"] = "No tasks assigned yet! Check back later or create tasks for your team.",
        ["empty.not_in_list"] = "No orphaned tasks! All your tasks are organized in lists.",
        ["empty.shared"] = "Start collaborating! Add a task to get this shared list going.",
        ["empty.public"] = "Share your ideas with the world! Add tasks - anyone can see this public list.",
        ["empty.personal"] = "Ready to capture your thoughts? Tap add a task to create your first task!",
        ["empty.default"] = "Let's fill up \"{0}\"! Add your first task to get started.",
        ["empty.default_no_name"] = "Time to get organized! Add your first task to get started.",
        ["empty.no_lists"] = "No lists yet. Create your first list to get started!",
        ["empty.project"] = "Nothing in this project yet! Add a task to get it going.",
        ["empty.read_only"] = "No tasks here yet! When someone adds one, it will show up here.",
        // The settings hub's line under each card, and under each page's title (task 3f5834ed).
        ["settings.account_line"] = "Profile, email verification, and access settings",
        ["settings.reminders_line"] = "Reminders, push notifications, and calendar sync",
        ["settings.tasks_line"] = "Default task behaviour and email-to-task preferences",
        ["settings.agents_line"] = "AI assistants and coding agents, with your API keys",
        ["settings.api_access_line"] = "OAuth applications and API integrations",
        ["settings.contacts_line"] = "Import contacts for collaborator suggestions",
        ["settings.appearance_line"] = "Theme, colours, and the quick-add shortcut",
        ["settings.integrations_line"] = "Google lists, the webhook, and Copilot",
        ["settings.data_line"] = "Download all your tasks, lists, and account data",
        ["settings.help_line"] = "Troubleshooting guides and contact support",
        ["settings.feedback_line"] = "Tell us what went wrong, or what is missing",
        ["settings.privacy_line"] = "How your data is handled",
        ["settings.terms_line"] = "The terms you agreed to",
        // The calendar feed (task 28c5c6a9): the web's three choices and its line under each.
        ["calendar.all"] = "All tasks",
        ["calendar.with_due_times"] = "Only tasks with due dates or times",
        ["calendar.none"] = "None",
        ["calendar.all_desc"] = "All tasks will appear in your calendar, including those without due dates.",
        ["calendar.with_due_times_desc"] = "Only tasks with due dates or times will appear in your calendar.",
        ["calendar.none_desc"] = "No tasks will be synced to your calendar.",
        ["reminder.5_minutes_before"] = "5 minutes before",
        ["reminder.15_minutes_before"] = "15 minutes before",
        ["reminder.30_minutes_before"] = "30 minutes before",
        ["reminder.hour_before"] = "An hour before",
        ["reminder.2_hours_before"] = "2 hours before",
        ["reminder.day_before"] = "A day before",
        ["reminder.week_before"] = "A week before",
        ["filter.button"] = "Filter",
        ["filter.button.active"] = "Filtered",
        // The Sort & Filters sheet in iOS's words, from the core's `filter_picks` (ADEV-1053, D81;
        // task 931b3d6d). The words are the core's generated en-US resw. The sheet's own
        // `filter.*` / `sort.*` words went with the pin bump to ae37d71, and
        // `CorePinFollowsIosTests.RetiredKeys` holds them gone; the repeat cadences say the repeat
        // picker's `repeating.*` words (D49, D60).
        ["filter.lists.also_in"] = "Also in {0}",
        ["filter.lists.also_in_unavailable"] = "Also in a list you can't see",
        ["filter.lists.public"] = "In a public list",
        ["filter.states.title"] = "Board state filter",
        ["filter.states.all"] = "All states",
        ["filter.states.shown"] = "{0} of {1} states",
        ["filter.states.show_all"] = "Show all states",
        ["lists.highest_priority"] = "Highest",
        ["lists.high_priority"] = "High",
        ["lists.medium_priority"] = "Medium",
        ["lists.low_priority"] = "Low",
        ["lists.task_completion"] = "Task Completion",
        ["lists.incomplete_completed_recently"] = "To-do + Done recently",
        ["lists.all"] = "All",
        ["tasks.completed"] = "Done",
        ["tasks.incomplete"] = "To-do",
        ["tasks.assignee"] = "Who",
        ["lists.me"] = "Me",
        ["lists.not_me"] = "Not Me (Others)",
        ["tasks.due_date"] = "Date",
        ["lists.overdue"] = "Overdue",
        ["time.today"] = "Today",
        ["lists.this_week"] = "This Week",
        ["lists.this_month"] = "This Month",
        ["lists.no_date"] = "No Date",
        ["tasks.priority"] = "Priority",
        ["lists.all_priorities"] = "All Priorities",
        ["lists.assigned_by"] = "Assigned By",
        ["lists.repeating"] = "Repeating",
        ["lists.not_repeating"] = "Not Repeating",
        ["lists.list_membership"] = "List Membership",
        ["lists.all_tasks"] = "All Tasks",
        ["lists.in_any_list"] = "In Any List",
        ["lists.not_in_any_list"] = "Not in Any List",
        ["lists.sort_by"] = "Sort By",
        ["lists.auto"] = "Auto",
        ["lists.manual"] = "Manual",
        ["lists.due_date"] = "Due Date",
        ["lists.created_date"] = "Created Date",
        ["lists.recently_completed"] = "Recently completed",
        ["lists.sort_policy"] = "Policy",
        ["priority.none"] = "No priority",
        ["priority.low"] = "Low",
        ["priority.medium"] = "Medium",
        ["priority.high"] = "High",
        // The project view's List sort and its composer (core ADEV-786, task 4519f4a6).
        ["sort.list"] = "Grouped by list",
        ["tasks.addTaskToList"] = "Add a task to {0}",
        // The list's add-task box says the core composer's prompt (core ADEV-943, task 1c84c554).
        ["tasks.addNewTask"] = "Add a new task",
        ["tasks.addTaskPlaceholder"] = "Add a task...",
        ["tasks.addTaskShort"] = "Add task",
        ["tasks.addTaskToCurrentList"] = "Add a task to this list",
        ["chat.sending"] = "{0} · sending",
        ["role.owner"] = "Owner",
        ["role.admin"] = "Admin",
        ["role.member"] = "Member",
        ["role.viewer"] = "Viewer",
        ["timer.start"] = "Start timer",
        ["timer.stop"] = "Stop timer",
        ["timer.logged"] = "{0} logged",
        ["stats.completed"] = "{0} finished",
        ["stats.inspired"] = "{0} inspired",
        ["stats.supported"] = "{0} supported",
        // What a list has been doing (task 48c624ad). The spellings are web's own, under
        // `listInsights` in lib/i18n/locales/*.json, so the two clients read the same.
        ["listInsights.days7"] = "7 days",
        ["listInsights.days30"] = "30 days",
        ["listInsights.days90"] = "90 days",
        ["listInsights.createdTotal"] = "{0} new",
        ["listInsights.completedTotal"] = "{0} completed",
        ["listInsights.sampleSize"] = "from {0}",
        ["listInsights.profileCounts"] = "{0} completed · {1} inspired · {2} supported",
        ["listInsights.activityCounts"] = "{0} created · {1} edits · {2} comments",
        ["listInsights.duration.minutes"] = "{0} min",
        ["listInsights.duration.hours"] = "{0} h",
        ["listInsights.duration.days"] = "{0} d",
        // The core's one list-settings layout (astrid-core ADEV-528, task 79a79fa2): every tab, section
        // and row name it can return. The words are the core's generated Windows resw, word for word.
        ["list_settings.row.board"] = "Show as a board",
        ["list_settings.row.color"] = "Color",
        ["list_settings.row.create_project"] = "Create a project",
        ["list_settings.row.delete_list"] = "Delete list",
        // The agentPolicy editor's words (task 995db69f, astrid-core ADEV-593).
        ["list_settings.agent_policy.scope.list_help"] = "Set a field here to change it for this list only. Unset fields follow the project, or the default.",
        ["list_settings.agent_policy.preset.label"] = "Autonomy",
        ["list_settings.agent_policy.preset.help"] = "A shortcut for the nine settings below. Edit any one and this shows Custom. On their own still never lets agents run destructive migrations or spend money.",
        ["list_settings.agent_policy.preset.person"] = "A person does it",
        ["list_settings.agent_policy.preset.ask"] = "Ask first",
        ["list_settings.agent_policy.preset.own"] = "On their own",
        ["list_settings.agent_policy.preset.custom"] = "Custom",
        ["list_settings.agent_policy.follows_project"] = "Follows the project",
        ["list_settings.agent_policy.inherit"] = "Inherited ({0})",
        ["list_settings.agent_policy.autonomy.allowed"] = "Allowed",
        ["list_settings.agent_policy.autonomy.ask"] = "Ask first",
        ["list_settings.agent_policy.autonomy.never"] = "Never (a person does it)",
        ["list_settings.agent_policy.action.merge"] = "Merge pull requests",
        ["list_settings.agent_policy.action.deploy"] = "Deploy",
        ["list_settings.agent_policy.action.migrate_additive"] = "Additive migrations",
        ["list_settings.agent_policy.action.migrate_destructive"] = "Destructive migrations",
        ["list_settings.agent_policy.action.release"] = "Store releases",
        ["list_settings.agent_policy.action.spend"] = "Spending money",
        ["list_settings.agent_policy.action.promote_idea"] = "Moving a do-now idea to Ready",
        ["list_settings.agent_policy.action.experiment_start"] = "Starting experiments",
        ["list_settings.agent_policy.action.experiment_stop"] = "Stopping experiments",
        ["list_settings.agent_policy.routing.label"] = "Unassigned Ready tasks go to",
        ["list_settings.agent_policy.routing.any_agent"] = "Any agent (first claim wins)",
        ["list_settings.agent_policy.escalation.label"] = "Questions go to",
        ["list_settings.agent_policy.escalation.list_owner"] = "The list owner",
        ["list_settings.agent_policy.escalation.task_creator"] = "Whoever created the task",
        ["list_settings.agent_policy.effective"] = "In effect on this list",
        ["list_settings.agent_policy.line"] = "{0}: {1}",
        // The project's own layer (task 52979461, astrid-core ADEV-599).
        ["list_settings.agent_policy.scope.project"] = "This project",
        ["list_settings.agent_policy.scope.project_help"] = "Every list on the project follows this unless the list sets its own.",
        ["list_settings.agent_policy.scope.list"] = "This list",
        ["list_settings.agent_policy.default"] = "Default ({0})",
        // How ideas are judged and a custom connector (task e45ff066, astrid-core ADEV-591).
        ["list_settings.ideas.switch"] = "State a trade-off policy",
        ["list_settings.ideas.help"] = "Labels each estimated idea (do now, experiment first, needs review, don't) and orders the Policy sort. With none stated, nothing is labelled and there is no Policy sort.",
        ["list_settings.ideas.risk_review_at"] = "Review when risk is at least",
        ["list_settings.ideas.risk_refuse_at"] = "Don't when risk is at least",
        ["list_settings.ideas.guardrail_review_at"] = "Review at breach probability",
        ["list_settings.ideas.guardrail_refuse_at"] = "Don't at breach probability",
        ["list_settings.ideas.confidence_below"] = "Experiment first when confidence is below",
        ["list_settings.ideas.experiment_risk_at_least"] = "…and risk is at least",
        ["list_settings.ideas.min_confidence_to_act"] = "An agent may promote at confidence of at least",
        ["list_settings.ideas.goal_order"] = "Goal priority",
        ["list_settings.ideas.goal_order_help"] = "Ideas that tie on everything above are ordered by how they affect these goals, most important first.",
        ["list_settings.ideas.goal_order_reset"] = "Use the default order",
        ["list_settings.ideas.move_up"] = "Move {0} up",
        ["list_settings.ideas.move_down"] = "Move {0} down",
        ["list_settings.ideas.default"] = "Default ({0})",
        ["list_settings.services.custom"] = "Custom endpoint",
        ["list_settings.services.endpoint_url"] = "Endpoint URL (https)",
        ["list_settings.services.credential"] = "Key (stored encrypted, never shown again)",
        ["list_settings.services.kind.metric"] = "Metrics",
        ["list_settings.services.kind.experiment"] = "Experiments",
        ["list_settings.services.kind.estimator"] = "Estimates",
        ["low"] = "Low",
        ["medium"] = "Medium",
        ["high"] = "High",
        ["list_settings.row.description"] = "Description",
        ["list_settings.row.image"] = "Image",
        ["list_settings.row.model"] = "Model",
        ["list_settings.row.name"] = "Name",
        ["list_settings.row.project"] = "Project",
        ["list_settings.row.project_key"] = "Project key",
        ["list_settings.row.repository"] = "Repository",
        ["list_settings.section.agent_policy"] = "Agent policy",
        ["list_settings.section.ai_agent"] = "AI agent",
        ["list_settings.section.appearance"] = "Appearance",
        ["list_settings.section.board_columns"] = "Board columns",
        ["list_settings.section.board_rows"] = "Board rows",
        ["list_settings.section.connected_services"] = "Connected services",
        ["list_settings.section.danger_zone"] = "Danger zone",
        ["list_settings.section.default_task_settings"] = "Default task settings",
        ["list_settings.section.external_sync"] = "External sync",
        ["list_settings.section.goals"] = "Goals & guardrails",
        ["list_settings.section.ideas"] = "How ideas are judged",
        ["list_settings.section.list_id"] = "List ID",
        ["actions.copy"] = "Copy",
        // The Recently completed window picker (task abacbc78, astrid-core ADEV-577).
        ["recently_completed.label"] = "Advanced — Recently completed window",
        ["recently_completed.description"] = "How long completed tasks stay visible in the default view (and in the Done column on boards). Older completed tasks are filtered out; switch the list to “Completed” or “All” to see them.",
        ["recently_completed.preset.default_24h"] = "Last 24 hours (default)",
        ["recently_completed.preset.last_7_days"] = "Last 7 days",
        ["recently_completed.preset.last_14_days"] = "Last 14 days",
        ["recently_completed.preset.last_28_days"] = "Last 28 days",
        ["recently_completed.preset.last_30_days"] = "Last 30 days",
        ["recently_completed.preset.since_last_sunday"] = "Since last Sunday (this week)",
        ["recently_completed.preset.since_last_monday"] = "Since last Monday (this week)",
        ["recently_completed.preset.since_first_of_month"] = "Since the 1st of the month",
        ["recently_completed.preset.since_specific_date"] = "Since a specific date…",
        ["done_since.menu_title"] = "Show Done since",
        ["done_since.today"] = "Today",
        ["done_since.this_week"] = "This week",
        ["done_since.this_month"] = "This month",
        ["done_since.this_year"] = "This year",
        ["done_since.pick_date"] = "Pick a date…",
        ["done_since.all_time"] = "All time",
        ["list_settings.section.name_and_description"] = "Name and description",
        ["list_settings.section.project"] = "Project",
        ["list_settings.section.recently_completed"] = "Recently completed",
        ["list_settings.tab.admin"] = "Admin",
        ["list_settings.tab.filters"] = "Filters",
        ["list_settings.tab.insights"] = "Insights",
        ["list_settings.tab.members"] = "Members",
        ["list_settings.tab.project_agents"] = "Project & Agents",
        ["agents.key_set"] = "Set up",
        ["agents.secret_title"] = "Copy this now — it is not shown again",
        ["dialog.close"] = "Close",
        ["agents.no_key"] = "No key",
        // The core's row status words (ADEV-441), for the Agents & Connections page (task f37ae741).
        ["agents.status.connected"] = "Connected",
        ["agents.status.not_connected"] = "Not connected",
        ["agents.personal.cannot_edit_list"] = "You can't change tasks in this list",
        ["agents.personal.name"] = "{0}'s {1}",
        ["agents.personal.name_custom"] = "{0}'s agent",
        ["agents.personal.name_custom_no_owner"] = "Personal agent",
        ["agents.personal.name_no_owner"] = "Personal {0}",
        ["agents.personal.not_your_agent"] = "You can only add your own agent",
        ["agents.personal.only_owner"] = "Only {0} can give work to this agent",
        ["agents.personal.only_owner_no_name"] = "Only its owner can give work to this agent",
        ["agents.personal.setup.add_to_list"] = "To use it on a list, add it in that list's settings, under Members.",
        ["agents.personal.setup.mine"] = "Just mine",
        ["agents.personal.setup.mine_hint"] = "Named after you. Only you give it work, unless you open it to a list.",
        ["agents.personal.setup.shared"] = "Shared {0}",
        ["agents.personal.setup.shared_hint"] = "One {0} for everyone, as {1}.",
        ["agents.personal.work_from.everyone_on_list"] = "Everyone on this list",
        ["agents.personal.work_from.only_me"] = "Only me",
        ["agents.personal.work_from.title"] = "Who can give it work",
        // The people in a project (task 4842c482), the core's words.
        ["actions.move"] = "Move",
        ["actions.remove"] = "Remove",
        ["project_people.add.only_this_list"] = "Only this list",
        ["project_people.add.whole_project"] = "The whole project",
        ["project_people.add.whole_project_note"] = "They'll see every list in {0}, including lists added later.",
        ["project_people.admin_on_list"] = "Admin on this list",
        ["project_people.delete.lose_access"] = "People who will lose access to its lists: {0}",
        ["project_people.group.from_project"] = "From {0}",
        ["project_people.group.only_on_list"] = "Only on this list",
        ["project_people.here_through_project"] = "This person is here through the project. Remove them from the project instead.",
        ["project_people.leave.action"] = "Leave project",
        ["project_people.leave.still_on"] = "You'll still be on: {0}",
        ["project_people.move.gain_access"] = "Will get access: {0}",
        ["project_people.move.lose_access"] = "Will lose access: {0}",
        ["project_people.names_and_more"] = "{0} and {1} more",
        ["project_people.refused.agent_role"] = "An agent is always a member of a project, never an admin",
        ["project_people.refused.forbidden"] = "Only the project's owner or an admin can change who is in it",
        ["project_people.refused.goals_only"] = "This project only holds a list's goals, so people can't be added to it",
        ["project_people.refused.on_github"] = "GitHub decides who is on this board",
        ["project_people.refused.owner_fixed"] = "The project's owner can't be changed or removed, and can't leave",
        ["project_people.remove.action"] = "Remove from {0}",
        ["project_people.remove.also_from_lists"] = "Remove from those too",
        ["project_people.remove.loses_lists"] = "They'll lose access to: {0}",
        ["project_people.remove.not_removed"] = "Still on: {0}. Only an admin of a list can remove them there.",
        ["project_people.remove.still_on"] = "They'll still be on: {0}",
        ["agents.personal.your_agents"] = "Your agents",
        // The agent row (task b0693462). Its sentences (agents.last_seen, agents.never_seen,
        // agents.how.*) are in Resources.resw only: the design budget holds C# prose down.
        ["agents.connect"] = "Connect",
        ["agents.manage"] = "Manage",
        ["settings.account"] = "Account",
        ["settings.reminders"] = "Reminders",
        ["settings.appearance"] = "Appearance",
        ["settings.agents"] = "AI agents",
        ["settings.api_access"] = "API access",
        ["settings.integrations"] = "Integrations",
        ["settings.data"] = "Your data",
        ["comments.delete_confirm"] = "Delete this comment?",
        ["comments.delete_yes"] = "Delete it",
        ["comments.voice"] = "Comment by voice",
        ["comments.voice_stop"] = "Stop listening",
        ["reminder.toast_complete"] = "Complete",
        ["reminder.toast_snooze"] = "Snooze {0} min",
        ["timer.hours_minutes"] = "{0}h {1}m",
        ["timer.minutes"] = "{0}m",
        // The ORDINAL categories, not the cardinal ones: English's ordinal 1 is `one`, 2 is
        // `two`, 3 is `few` and everything else `other`, which is the same four suffixes the
        // shell used to pick with a `% 100` rule of its own. German has one form and says
        // "{0}." to all of them, which is why its .resw carries only `format_ordinal_other`.
        ["format.ordinal.one"] = "{0}st",
        ["format.ordinal.two"] = "{0}nd",
        ["format.ordinal.few"] = "{0}rd",
        ["format.ordinal.other"] = "{0}th",
        ["notification.assigned"] = "Assigned to you",
        ["notification.mentioned"] = "Mentioned you",
        ["notification.replied"] = "Replied to you",
        ["notification.commented"] = "Commented",
        ["notification.status_changed"] = "Status changed",
        ["notification.completed"] = "Completed",
        ["notifications.title"] = "Notifications",
        ["notifications.empty"] = "Nothing new.",
        ["notifications.mark_all_read"] = "Mark all read",
        ["copy.title"] = "Copy to a list",
        ["copy.same_list"] = "The same lists",
        ["copy.include_comments"] = "Include comments",
        ["copy.button"] = "Copy",
        ["copy.done"] = "Copied",
        // The trade-off grid's rating words, under the core's own spelling — the registry's, which
        // `Strings.Get` flattens to `tasks_tradeoffRatings_veryGood`. This shell had them under an
        // invented `tradeoff_very_good` until task b63d8679, and no fallback at all.
        ["tasks.tradeoffRatings.veryPoor"] = "Disqualifying",
        ["tasks.tradeoffRatings.poor"] = "Poor",
        ["tasks.tradeoffRatings.mixed"] = "Mixed",
        ["tasks.tradeoffRatings.good"] = "Good",
        ["tasks.tradeoffRatings.veryGood"] = "Decisive",
        // The first letter of the reader's word for "unassigned": U here, 未 in Japanese, Н in
        // Russian (PRODUCT_CONTRACT.md §4). A translator changes this, not the code.
        ["tasks.unassigned_mark"] = "U",
        // The Outbox's refused writes, and what pressing "Try again" did (task 84e077ca). The
        // retry's word is deliberately about what was attempted: the core revives the entries and
        // drains without waiting to see, so a sentence claiming they were sent would be a guess.
        ["outbox.refused"] = "{0} refused",
        ["outbox.retry_sent"] = "{0} sent again",
        ["outbox.retry_none"] = "Nothing to retry",
        ["appearance.hotkey"] = "Quick-add shortcut",
        ["appearance.apply"] = "Apply",
        // The lines that have to name the brand (task 8d241526). {0} is filled in by BrandCopy
        // from the build's own profile, so a translator owns the sentence and the packager owns
        // the noun — and hosted Astrid reads exactly as it always did.
        ["appearance.hotkey_hint"] = "Brings {0} forward from anywhere, ready for a new task. Ctrl, Alt or Win, plus one letter or digit.",
        // Said "astrid.app" until task 8d241526, which is not a host this product has ever been on.
        ["brand.board_turn_one_on"] = "Turn one on for this list in {0}, and its columns show up here.",
        ["brand.connections_web_session"] = "The server wants a signed-in browser for this. Open Settings, then Connections, at {0}.",
        ["brand.tour_hotkey"] = "Ctrl+Shift+A brings {0} forward from anywhere, ready for a new task.",
        ["brand.agent_model_heading"] = "The model behind @{0}",
        ["brand.agent_model_none"] = "Add an API key or register a custom agent below to power {0}.",
        ["brand.agent_model_auto"] = "Let {0} choose",
        ["brand.agent_model_hint"] = "Choose the model that powers {0} for My Tasks and your private lists.",
        // The sign-in card's promise, composed from the brand's own methods (task 28348df8). The
        // method names are lower case because they are read in the middle of a list; the first one
        // in a given build is capitalised by AuthMethods.List, which is the only thing that knows
        // which it is.
        ["brand.sign_in_methods"] = "{0} all work there. You stay signed in here afterwards.",
        ["auth.method_github"] = "GitHub",
        ["auth.method_google"] = "Google",
        ["auth.method_apple"] = "Apple",
        ["auth.method_passkey"] = "passkeys",
        ["auth.method_sso"] = "your organisation's single sign-on",
        ["auth.method_magic_link"] = "magic links",
        // How this language joins a list. Separate from the sentence so the sentence does not have
        // to be rewritten per number of methods, and a resource rather than a literal because
        // German joins with "und" and the next language may not use a comma at all.
        ["list.separator"] = ", ",
        ["list.conjunction"] = "{0} and {1}",

        // What a screen reader calls a button on one named thing (task 9d68d1aa): `ActionNames`.
        ["action_name.complete"] = "Complete {0}",
        ["action_name.copy"] = "Copy {0}",
        ["action_name.remove"] = "Remove {0}",
        ["action_name.remove_from"] = "Remove from {0}",
        ["action_name.rename"] = "Rename {0}",

        // The failures the core words itself, by their copyKey (task 367f6a97).
        ["failure.cache"] = "Something went wrong saving on this device.",
        ["failure.not_found"] = "That item couldn't be found.",
        ["failure.offline"] = "You're offline. This will go through when you reconnect.",
        ["failure.timeout"] = "The request timed out. Try again.",
        ["failure.unauthorized"] = "Your session has expired. Sign in again.",
        ["failure.unreadable"] = "The server's answer couldn't be read. Try again.",

        // What a view model says went wrong, by key (task 56baf980): `Messages`.
        ["message.colour_swatch"] = "Colour {0}",
        ["message.invite_needs_connection"] = "This needs a connection. Nobody has been invited yet.",
        ["message.linked_lists_load_failed"] = "Your linked lists could not be loaded.",
        ["message.list_unreadable"] = "That list could not be read.",
        ["message.needs_connection"] = "This needs a connection. Try again when you're online.",
        ["message.passkey_needs_hello"] = "This device cannot add a passkey yet. Set up Windows Hello first.",
        ["message.passkey_no_challenge"] = "This server did not offer a passkey challenge.",
        ["message.passkey_start_failed"] = "A passkey could not be started.",
        ["message.passkeys_load_failed"] = "Your passkeys could not be loaded.",
        ["message.sign_in_start_failed"] = "Sign-in could not be started.",
        ["message.voice_no_microphone"] = "The microphone couldn't be used. Check that one is connected and that Windows lets apps use it.",
        ["message.webhook_not_sent"] = "The test was not sent.",
        ["message.webhook_sent"] = "Test sent.",
    };

    /// <summary>The fallback table, for the tests that check every key has a string.</summary>
    internal static IReadOnlyDictionary<string, string> All => Fallback;
}
