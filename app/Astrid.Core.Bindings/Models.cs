using System.Text.Json;
using System.Text.Json.Serialization;

namespace Astrid.Core.Bindings;

/// <summary>
/// The shapes a screen reads out of a response.
/// </summary>
/// <remarks>
/// Only what the shell draws. The core's models are wider — a task has thirty fields — and
/// mirroring them here would be a second definition to keep in step for no gain: what a row shows
/// is decided in <c>astrid_core::rows</c>, and this is that decision arriving.
/// </remarks>
public sealed record TaskRow
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")] public string Title { get; init; } = string.Empty;

    /// <summary><c>AST-142</c>, when the task has one. Present whenever the task has an id, which is
    /// not the same as being drawn — see <see cref="ShowsIdentifier"/>.</summary>
    [JsonPropertyName("identifier")] public string? Identifier { get; init; }

    /// <summary>
    /// Whether to draw the identifier on this row. Board cards do, list rows never.
    /// </summary>
    /// <remarks>
    /// Read, never computed. "Does this id mean anything where it is being drawn?" is the shared
    /// show-rule in <c>astrid_core::rows::identifier</c>, and a shell that answered it from
    /// <c>Identifier is not null</c> is how every list came to print a key naming a board the reader
    /// has never seen.
    /// </remarks>
    [JsonPropertyName("showsIdentifier")] public bool ShowsIdentifier { get; init; }

    /// <summary>
    /// Whether the row's menu offers "Copy task id" — true whenever there is an id, including on the
    /// rows that do not draw it, because the id goes on resolving in links and search.
    /// </summary>
    [JsonPropertyName("offersCopyIdentifier")] public bool OffersCopyIdentifier { get; init; }

    [JsonPropertyName("completed")] public bool Completed { get; init; }

    /// <summary>
    /// The day the task was finished, <c>YYYY-MM-DD</c> in the reader's own zone; null while it is
    /// open (core PR #93).
    /// </summary>
    /// <remarks>
    /// The core's day rather than a timestamp converted here, so "which day" cannot disagree
    /// between clients at midnight. What a board's Done column draws from it is
    /// <see cref="CompletedPill"/>.
    /// </remarks>
    [JsonPropertyName("completedOn")] public string? CompletedOn { get; init; }

    /// <summary>
    /// The day on the finished-on pill under a Done card's title ("Nov 19"), or null where none is
    /// drawn. The view words it — "✓ on Nov 19", and "Completed Nov 19" for a screen reader.
    /// </summary>
    /// <remarks>
    /// Not a wire field: the board's Done column copies it onto each of its cards, the way the
    /// detail copies <c>canEdit</c> onto each blocker chip — a <c>DataTemplate</c> cannot
    /// <c>x:Bind</c> past its own item to ask which column it is in. Every other surface leaves it
    /// null, so a list row never grows one.
    /// </remarks>
    [JsonIgnore] public string? CompletedPill { get; init; }

    /// <summary>Whether this card draws <see cref="CompletedPill"/>.</summary>
    [JsonIgnore] public bool ShowsCompletedPill => !string.IsNullOrEmpty(CompletedPill);

    [JsonPropertyName("priority")] public int Priority { get; init; }

    [JsonPropertyName("due")] public DueLabel Due { get; init; } = new();

    [JsonPropertyName("isOverdue")] public bool IsOverdue { get; init; }

    [JsonPropertyName("leading")] public LeadingControl Leading { get; init; } = new();

    /// <summary>What clicking the leading control does: <c>complete</c>, <c>copy</c> or
    /// <c>openPicker</c>.</summary>
    [JsonPropertyName("action")] public string Action { get; init; } = "complete";

    /// <summary>
    /// Whether the picker <see cref="OpensPicker"/> opens offers the board column as well as who
    /// and priority (task 3c0dfb73).
    /// </summary>
    /// <remarks>
    /// <c>astrid_rules::rows::LeadingControl::picker_shows_project_state</c>, carried per row. Read,
    /// never computed: the rule weighs the surface, the display mode and whose task it is, and only
    /// the last of those is on the row at all.
    /// </remarks>
    [JsonPropertyName("pickerShowsProjectState")] public bool PickerShowsProjectState { get; init; }

    /// <summary>
    /// Whether completing this task from the picker asks first: someone else's task, or nobody's
    /// (task d02d76e4, web ADEV-71).
    /// </summary>
    /// <remarks>
    /// <c>astrid_rules::rows::LeadingControl::completion_needs_confirmation</c>, carried per row
    /// (ADEV-201). Reopening never asks. Read, never computed.
    /// </remarks>
    [JsonPropertyName("completionNeedsConfirmation")] public bool CompletionNeedsConfirmation { get; init; }

    /// <summary>How far to indent, from the subtask chain.</summary>
    [JsonPropertyName("depth")] public int Depth { get; init; }

    /// <summary>True while this task exists only on this device.</summary>
    [JsonPropertyName("isPending")] public bool IsPending { get; init; }

    [JsonPropertyName("isPrivate")] public bool IsPrivate { get; init; }

    [JsonPropertyName("isRepeating")] public bool IsRepeating { get; init; }

    [JsonPropertyName("hasDescription")] public bool HasDescription { get; init; }

    [JsonPropertyName("commentCount")] public int CommentCount { get; init; }

    [JsonPropertyName("attachmentCount")] public int AttachmentCount { get; init; }

    [JsonPropertyName("subtaskCount")] public int SubtaskCount { get; init; }

    [JsonPropertyName("listChips")] public IReadOnlyList<ListChip> ListChips { get; init; } = [];

    [JsonPropertyName("assignee")] public UserSummary? Assignee { get; init; }

    [JsonPropertyName("statusRole")] public string? StatusRole { get; init; }

    /// <summary>
    /// Why the server put this card in front of a person, or null (task 5d117b30).
    /// </summary>
    /// <remarks>
    /// Read, never computed: <c>astrid_rules::attention::task_attention</c> answers it, and only
    /// for an open Inbox card. The core also orders those cards first.
    /// </remarks>
    [JsonPropertyName("attention")] public TaskAttention? Attention { get; init; }

    /// <summary>Whether a board card draws the reason line.</summary>
    [JsonIgnore] public bool ShowsAttention => Attention?.WordsKey is not null;

    /// <summary>
    /// A task in a public list the reader cannot edit (task f6bc59e8): the mark copies it rather
    /// than completing it, as the web's copy control does.
    /// </summary>
    public bool IsCopyOnly => Action == "copy";

    /// <summary>
    /// The mark opens the picker rather than finishing the task (task 3c0dfb73): somebody else's
    /// task on any surface, any card on a board, and a row nobody owns.
    /// </summary>
    /// <remarks>
    /// The third of the core's three answers, and the one the shell ignored until this task — so a
    /// click finished a task the core had said to ask about, with no way back but hunting it down
    /// in the Done column.
    /// </remarks>
    public bool OpensPicker => Action == "openPicker";

    /// <summary>
    /// What the mark does, for the accessibility tree: the key of "Complete", "Copy" or "Options
    /// for", which the view says with the title in it (task 9d68d1aa).
    /// </summary>
    /// <remarks>
    /// A screen reader was told "Complete" for a control that opens a picker, which is the same
    /// trapdoor as the click, only harder to notice.
    /// </remarks>
    public string LeadingActionKey => Action switch
    {
        "copy" => "action_name.copy",
        "openPicker" => "picker.options_for",
        _ => "action_name.complete",
    };

    public bool LeadingIsCopy => Leading.Kind == "copy";

    /// <summary>
    /// The three answers to "whose task is this?" (PRODUCT_CONTRACT.md §4): yours is the
    /// checkbox; somebody else's is their mark in a priority-coloured square; nobody's is the
    /// unassigned mark in the same square. The core decides; these only say which to draw.
    /// </summary>
    public bool LeadingIsCheckbox => Leading.Kind == "checkbox";

    public bool LeadingIsSquare => Leading.Kind is not "checkbox" and not "copy";

    /// <summary>
    /// A square that says nothing about repeating, because the task does not repeat.
    /// </summary>
    /// <remarks>
    /// <see cref="LeadingIsSquare"/> answers "whose task is this?" and keeps answering only that.
    /// This and <see cref="LeadingIsRepeatSquare"/> split that one answer into the two ways it is
    /// drawn, so a view binds to a single flag per element instead of combining two itself.
    /// </remarks>
    public bool LeadingIsPlainSquare => LeadingIsSquare && !IsRepeating;

    /// <summary>
    /// Somebody else's repeating task, or nobody's: the repeat arrows frame the mark
    /// (task fa63a5dd).
    /// </summary>
    /// <remarks>
    /// Your own task's mark is a single PNG that draws priority, repeating and done at once. The
    /// other two marks are built out of controls and so had nowhere to say "repeats" — a weekly
    /// task assigned to a teammate looked like a one-off. astrid-web closed the same gap in
    /// <c>3aa45e73</c> by making the arrows the border of those marks; this is that decision,
    /// made once here rather than in each view that draws a row.
    /// </remarks>
    public bool LeadingIsRepeatSquare => LeadingIsSquare && IsRepeating;

    /// <summary>
    /// Somebody else's task: their initials on the accent, inside the priority border (DS38,
    /// task 5375ed43). Nobody's square is not this — it keeps the unassigned mark with no fill.
    /// </summary>
    public bool LeadingIsAvatar => Leading.Kind == "avatar";

    /// <summary>
    /// The accent fill under a plain square: somebody else's task that does not repeat. A view
    /// binds one flag per element rather than combining two (see <see cref="LeadingIsPlainSquare"/>).
    /// </summary>
    public bool LeadingIsPlainAvatar => LeadingIsAvatar && !IsRepeating;

    /// <summary>
    /// The initials in somebody else's square: the core's, off the leading control
    /// (<c>User::initials</c>; its neutral mark for a person it holds no record of). The shell
    /// works out no letter of its own (DS38, task 5375ed43).
    /// </summary>
    public string AvatarInitials => Leading.Initials;

    // The mark this row wears used to be here, as one of sixteen PNG paths: `CheckboxAsset` and
    // `RepeatFrameAsset`, picking a picture that said priority, repeating and done at once. Task
    // 82e4ad32 replaced it with the shared `currentColor` art, composed by the shell's
    // `PriorityMark` from `Priority`, `IsRepeating` and `Completed` — the three facts the file name
    // encoded — so that a priority token can colour it. Nothing is computed here any more; the
    // properties the control binds to were always on this record.

    /// <summary>
    /// Whether there is a second line to draw at all.
    /// </summary>
    /// <remarks>
    /// The web only draws it when there is a due date, a list or a label. An empty second line
    /// still takes its gap, which is what turns a tidy list into a loose one. An unsent change is
    /// not on it: no row marks one, as on the Mac (task 0e8dd472).
    /// </remarks>
    public bool HasSecondLine => Due.HasDate || ListChips.Count > 0;

    /// <summary>
    /// The title.
    /// </summary>
    /// <remarks>
    /// Overridden because a <c>ListView</c> names its container from the item's <c>ToString()</c>,
    /// and a record's generated one prints every field — so Narrator reads out an id, a colour and
    /// eight nulls before reaching the task. Setting <c>AutomationProperties.Name</c> inside the
    /// template does not help: the name that is read belongs to the container, not to its content.
    /// </remarks>
    public override string ToString() => Title;
}

/// <summary>Why a board card needs a person (task 5d117b30; stuck-task escalation).</summary>
public sealed record TaskAttention
{
    [JsonPropertyName("reason")] public string Reason { get; init; } = string.Empty;

    /// <summary>When the server escalated it, or null when the task carries no time.</summary>
    [JsonPropertyName("at")] public string? At { get; init; }

    /// <summary>The string the line says, or null for a reason this shell has no words for.</summary>
    [JsonIgnore]
    public string? WordsKey => Reason switch
    {
        "agent_stalled" => "board.card.attention_agent_stalled",
        "agent_wake_capped" => "board.card.attention_agent_wake_capped",
        _ => null,
    };
}

/// <summary>
/// What a due date says, as a key the shell resolves against its own resources.
/// </summary>
/// <remarks>
/// The core does not return English — see <c>astrid_core::rows</c>. <c>Key</c> is one of
/// <c>none</c>, <c>yesterday</c>, <c>today</c>, <c>tomorrow</c> or <c>on</c>; the last carries a
/// date and, for a timed task, a time.
/// </remarks>
public sealed record DueLabel
{
    [JsonPropertyName("key")] public string Key { get; init; } = "none";

    [JsonPropertyName("date")] public string? Date { get; init; }

    [JsonPropertyName("time")] public string? Time { get; init; }

    public bool HasDate => Key != "none";
}

/// <summary>What the control at the leading edge of a row shows.</summary>
public sealed record LeadingControl
{
    /// <summary><c>checkbox</c>, <c>avatar</c> or <c>unassigned</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "unassigned";

    [JsonPropertyName("userId")] public string? UserId { get; init; }

    /// <summary>
    /// An avatar's initials, drawn on the accent while the photo is missing (design register
    /// DS38, task 5375ed43) — the core's <c>User::initials</c>, so no client words its own. Empty
    /// for the other kinds, and from a core older than the field.
    /// </summary>
    [JsonPropertyName("initials")] public string Initials { get; init; } = string.Empty;
}

/// <summary>A list, drawn as a chip on a row.</summary>
public sealed record ListChip
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("color")] public string Color { get; init; } = "#3b82f6";

    /// <summary>A label rather than a place: drawn as a tag, never opened.</summary>
    [JsonPropertyName("isLabel")] public bool IsLabel { get; init; }
}

/// <summary>One board column as the detail's Status menu offers it (task 016ce981).</summary>
public sealed record StatusChoice
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary><c>inbox</c>, <c>status</c> or <c>done</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "status";

    [JsonPropertyName("isCurrent")] public bool IsCurrent { get; init; }
}

/// <summary>One task another task is waiting on, as a chip or a picker row (task 69a840a4).</summary>
/// <remarks>
/// The same shape serves the WAITING ON row and the "Wait on a task…" picker, because the core
/// answers both with <c>astrid_core::services::dependency::Blocker</c>. A blocker the reader may
/// not see arrives as <c>{ id, hidden: true }</c> with no title and no identifier — and it still
/// blocks, so it is counted and drawn rather than filtered out.
/// </remarks>
public sealed record Blocker
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")] public string? Title { get; init; }

    /// <summary>The short id, <c>AWTD-1007</c>, where the task has one.</summary>
    [JsonPropertyName("identifier")] public string? Identifier { get; init; }

    [JsonPropertyName("completed")] public bool Completed { get; init; }

    /// <summary>A task the reader cannot see: neither title nor id is drawn for one.</summary>
    [JsonPropertyName("hidden")] public bool Hidden { get; init; }

    /// <summary>
    /// What the chip says: the short id before the title where there is one. Composed here rather
    /// than in the XAML because it is two data fields joined, not a sentence — the one piece of
    /// copy this row needs, "a task you cannot see", is a <c>x:Uid</c>'d element instead.
    /// </summary>
    [JsonIgnore]
    public string Label => Identifier is { Length: > 0 } identifier
        ? $"{identifier} {Title}".TrimEnd()
        : Title ?? string.Empty;

    /// <summary>The visible half of the chip is drawn only for a blocker the reader can see.</summary>
    [JsonIgnore] public bool IsVisible => !Hidden;

    /// <summary>
    /// Whether this chip offers its ✕. Not the core's wire field but the row's <c>canEdit</c>
    /// copied onto each chip: a <c>DataTemplate</c> cannot <c>x:Bind</c> past its own item, and
    /// one flag per chip is cheaper than a converter that reaches for the page's data context.
    /// </summary>
    [JsonIgnore] public bool CanEdit { get; init; }
}

/// <summary>One list as the detail's list editor draws it (task d3f3b111).</summary>
public sealed record ListPick
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("color")] public string Color { get; init; } = "#3b82f6";
}

/// <summary>What the list editor shows for one task and one search.</summary>
public sealed record ListPicks
{
    /// <summary>The lists the task is in.</summary>
    [JsonPropertyName("selected")] public IReadOnlyList<ListPick> Selected { get; init; } = [];

    /// <summary>The lists it could be added to that match the search.</summary>
    [JsonPropertyName("options")] public IReadOnlyList<ListPick> Options { get; init; } = [];

    /// <summary>The name to offer creating, when what was typed is not a list yet.</summary>
    [JsonPropertyName("createName")] public string? CreateName { get; init; }
}

/// <summary>Enough of a person to draw them.</summary>
public sealed record UserSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string? Name { get; init; }

    [JsonPropertyName("email")] public string? Email { get; init; }

    [JsonPropertyName("image")] public string? Image { get; init; }

    /// <summary>
    /// The account's own state, present only on the signed-in user (task 19fd9289): verified, and
    /// whether through a sign-in provider; a change of address waiting, and what it is; when the
    /// account was made and last touched.
    /// </summary>
    [JsonPropertyName("verified")] public bool? Verified { get; init; }

    [JsonPropertyName("verifiedViaOAuth")] public bool? VerifiedViaOAuth { get; init; }

    [JsonPropertyName("hasPendingChange")] public bool? HasPendingChange { get; init; }

    [JsonPropertyName("pendingEmail")] public string? PendingEmail { get; init; }

    [JsonPropertyName("createdAt")] public string? CreatedAt { get; init; }

    [JsonPropertyName("updatedAt")] public string? UpdatedAt { get; init; }

    /// <summary>
    /// Whose agent this is and whether the reader may give it work (task 72241d08). Null for a
    /// person, for a shared agent, and until the server was asked.
    /// </summary>
    [JsonPropertyName("agent")] public UserAgent? Agent { get; init; }

    /// <summary>
    /// What to show where a name goes. Never empty: somebody we hold only an id for still has to
    /// render as something.
    /// </summary>
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(Name) ? Name!
        : !string.IsNullOrWhiteSpace(Email) ? Email!
        : Id;
}

/// <summary>A personal agent as the server describes it to one reader (task 72241d08).</summary>
public sealed record UserAgent
{
    [JsonPropertyName("canAssign")] public bool? CanAssign { get; init; }

    /// <summary>Why it cannot be given work, when it cannot.</summary>
    [JsonPropertyName("reason")] public UserAgentWords? Reason { get; init; }
}

/// <summary>A key and its arguments, for the shell to say (task 72241d08).</summary>
public sealed record UserAgentWords
{
    [JsonPropertyName("key")] public string? Key { get; init; }

    [JsonPropertyName("owner")] public string? Owner { get; init; }

    [JsonPropertyName("agent")] public string? Agent { get; init; }

    /// <summary>What the pattern takes, in the core's order: the owner, then the agent.</summary>
    [JsonIgnore]
    public object[] Arguments => new[] { Owner, Agent }.OfType<string>().ToArray<object>();
}

/// <summary>A window of rows, with the total behind it.</summary>
public sealed record RowWindow
{
    /// <summary>
    /// How many rows there are to scroll through, after filtering. What a virtualised list sizes
    /// its scrollbar from — not the number of tasks in the account.
    /// </summary>
    [JsonPropertyName("total")] public int Total { get; init; }

    [JsonPropertyName("offset")] public int Offset { get; init; }

    [JsonPropertyName("rows")] public IReadOnlyList<TaskRow> Rows { get; init; } = [];

    /// <summary>
    /// How the rows were sorted — <c>manual</c> when by hand, which is the one order a drag may
    /// change (task 7883f710). Absent for a window that is not a list's, such as search results.
    /// </summary>
    [JsonPropertyName("sortBy")] public string? SortBy { get; init; }

    /// <summary>
    /// Whether the view these rows were filtered by narrows the list, by the same test
    /// <c>filterOptions</c> uses (task 9d154e8d, core ADEV-738). So the Filters button can say so
    /// as soon as a list opens, not only once its flyout has been opened. False for a window that
    /// is not a list's, such as search results.
    /// </summary>
    [JsonPropertyName("isFiltered")] public bool IsFiltered { get; init; }
}

/// <summary>
/// The sidebar, whole: the core's answer to <c>sidebar</c> (task e22621e2).
/// </summary>
/// <remarks>
/// The sections arrive filtered to the places — no board columns, no labels, no GitHub milestones
/// or iterations — in the order they are drawn, each entry's <see cref="ListSummary.TaskCount"/>
/// already the sidebar's number rather than the server's lifetime total. So the shell binds this
/// and sorts nothing: which places, in what order, is a product decision shared with web, iOS and
/// Android, and three shells answering it in three languages is how Android came to offer a
/// milestone as somewhere to file a task.
/// </remarks>
public sealed record SidebarSections
{
    /// <summary>
    /// The sections top to bottom, by the name of the field that holds each one: the core's
    /// <c>SECTION_ORDER</c> (task cba2b772, core ADEV-1042, D80). The shell lays its sections
    /// out by this and does not keep an order of its own. Empty from a core older than ADEV-1042.
    /// </summary>
    [JsonPropertyName("order")] public IReadOnlyList<string> Order { get; init; } = [];

    /// <summary>
    /// My Tasks: what you are holding, wherever it lives. Above the favourites, because it is the
    /// view the app opens on rather than one of the lists.
    /// </summary>
    [JsonPropertyName("myTasks")] public ListSummary? MyTasks { get; init; }

    /// <summary>Favourites, in the order the user arranged them.</summary>
    [JsonPropertyName("favorites")] public IReadOnlyList<ListSummary> Favorites { get; init; } = [];

    /// <summary>Everything else that can hold a task.</summary>
    [JsonPropertyName("lists")] public IReadOnlyList<ListSummary> Lists { get; init; } = [];

    /// <summary>
    /// The projects, each with its lists (task f8b844dd; core AWTD-1681).
    /// </summary>
    /// <remarks>
    /// <c>null</c> when no section is drawn at all — Project Mode is off for this reader, or they
    /// can see no project. The core decides that, not the shell: it reads the <c>project_mode</c>
    /// flag itself and answers with no section rather than an empty one, so a shell that drew a
    /// heading over an empty list would be drawing a heading the core said not to.
    /// </remarks>
    [JsonPropertyName("projects")] public IReadOnlyList<SidebarProject>? Projects { get; init; }

    /// <summary>
    /// Public lists anyone may add to that the reader does not manage (task cba2b772, core
    /// ADEV-1042/ADEV-1076, D80). <c>null</c> when the core has no catalogue yet, nobody is
    /// signed in, or none is left once the reader's own lists are taken out.
    /// </summary>
    [JsonPropertyName("publicSharedLists")] public SidebarPublicSection? PublicSharedLists { get; init; }

    /// <summary>Suggested public lists, copy-only, that the reader does not manage. As above.</summary>
    [JsonPropertyName("publicLists")] public SidebarPublicSection? PublicLists { get; init; }
}

/// <summary>
/// One public section of the sidebar (task cba2b772): the core's <c>PublicSection</c>.
/// </summary>
/// <remarks>
/// Capped by the core (<c>PUBLIC_SECTION_CAP</c>, two rows) with <see cref="SeeAll"/> already
/// decided, so the shell draws what is here and counts nothing.
/// </remarks>
public sealed record SidebarPublicSection
{
    [JsonPropertyName("lists")] public IReadOnlyList<ListSummary> Lists { get; init; } = [];

    /// <summary>How many the reader could see in all.</summary>
    [JsonPropertyName("total")] public int Total { get; init; }

    /// <summary>More than the rows shown, so a "See all" link follows them.</summary>
    [JsonPropertyName("seeAll")] public bool SeeAll { get; init; }
}

/// <summary>
/// One project in the sidebar's Projects section (task f8b844dd; core AWTD-1681).
/// </summary>
/// <remarks>
/// A list that belongs to a project appears BOTH here, under its project, and in
/// <see cref="SidebarSections.Lists"/> — the core is explicit that the Projects section is a
/// second way in and not a move, as it is on the web.
/// </remarks>
public sealed record SidebarProject
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>The project's name, else its key, else empty — the core's own fallback chain.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>Its colour, or the default blue when it has none. Already resolved by the core.</summary>
    [JsonPropertyName("color")] public string Color { get; init; } = string.Empty;

    /// <summary>
    /// The lists whose own <c>projectId</c> is this project, by name, badged like every other
    /// entry. Empty for a project with no lists, which still shows so it can get its first.
    /// </summary>
    [JsonPropertyName("lists")] public IReadOnlyList<ListSummary> Lists { get; init; } = [];
}

/// <summary>
/// One board as <c>projects</c> answers it — the core's <c>model::Project</c>, cut to what list
/// settings' project section reads (task 1b37ff8d) and what the <c>composer</c> rule is told about
/// a list's project (task d93e8509).
/// </summary>
public sealed record ProjectSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>The prefix its task ids carry (<c>AWTD</c> in <c>AWTD-1007</c>); null before ids existed.</summary>
    [JsonPropertyName("key")] public string? Key { get; init; }

    [JsonPropertyName("ownerId")] public string? OwnerId { get; init; }

    /// <summary>
    /// Who is in the project; null when the cache does not say. The core reads these, never the
    /// shell: a project's people may add to its lists with no seat on them (astrid-core ADEV-1514).
    /// </summary>
    [JsonPropertyName("members")] public IReadOnlyList<ProjectPerson>? Members { get; init; }
}

/// <summary>One person in a project, and their role in it (task d93e8509).</summary>
public sealed record ProjectPerson
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = string.Empty;

    [JsonPropertyName("role")] public string Role { get; init; } = string.Empty;
}

/// <summary>
/// What a list's project picker may offer (core <c>listProjectMoves</c>, D68). Ids only; the
/// names come from <see cref="ProjectSummary"/>.
/// </summary>
public sealed record ListProjectMoves
{
    /// <summary>May the list leave the project it is in? False for a list in none.</summary>
    [JsonPropertyName("canLeave")] public bool CanLeave { get; init; }

    /// <summary>The projects it may move into — never its current one — ordered by name.</summary>
    [JsonPropertyName("destinations")] public IReadOnlyList<string> Destinations { get; init; } = [];

    /// <summary>Where this person may create a new list.</summary>
    [JsonPropertyName("creatableIn")] public IReadOnlyList<string> CreatableIn { get; init; } = [];
}

/// <summary>A list, as the sidebar needs it.</summary>
public sealed record ListSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("color")] public string? Color { get; init; }

    [JsonPropertyName("isFavorite")] public bool? IsFavorite { get; init; }

    [JsonPropertyName("favoriteOrder")] public int? FavoriteOrder { get; init; }

    [JsonPropertyName("listType")] public string? ListType { get; init; }

    [JsonPropertyName("projectId")] public string? ProjectId { get; init; }

    [JsonPropertyName("taskCount")] public int? TaskCount { get; init; }

    /// <summary>True for My Tasks, Today and the other views that are a filter rather than a list.</summary>
    [JsonPropertyName("isVirtual")] public bool? IsVirtual { get; init; }

    /// <summary>The list's picture as stored, when it has one (task 3a913e52).</summary>
    [JsonPropertyName("imageUrl")] public string? ImageUrl { get; init; }

    [JsonPropertyName("coverImageUrl")] public string? CoverImageUrl { get; init; }

    /// <summary>
    /// Whose it is, on the responses that carry it — a public list opened by its id does (task
    /// 6fc92134). Null on the sidebar's own lists, which are this account's.
    /// </summary>
    [JsonPropertyName("owner")] public UserSummary? Owner { get; init; }

    /// <summary>Whether there is a picture to ask the core for; the web resolves <c>imageUrl || coverImageUrl</c>.</summary>
    public bool HasImage => !string.IsNullOrEmpty(ImageUrl) || !string.IsNullOrEmpty(CoverImageUrl);

    /// <summary>
    /// True for a board column, which is a state rather than a place. Never offered as somewhere
    /// to file a task.
    /// </summary>
    public bool IsStatusList => ListType == "status";

    /// <summary>
    /// True for a label, which renders as a chip on the tasks that carry it and never as a
    /// destination in the sidebar (the web's <c>lib/list-flavors.ts</c>).
    /// </summary>
    public bool IsLabelList => ListType == "label";

    /// <summary>
    /// Somewhere a person can go and file a task: not a column, and not a tag.
    /// </summary>
    /// <remarks>
    /// A GitHub milestone and a GitHub project iteration are tags too — of which a task has at
    /// most one, and which GitHub owns (core's <c>is_tag_list</c>, AITD-506). Reading them as
    /// places offered them as drop targets and as lists to link a Google list to; Android's copy
    /// of this predicate had the same gap, which is the bug task e22621e2 ends. The sidebar no
    /// longer asks this at all — it binds the core's <c>sidebar</c> answer.
    /// </remarks>
    public bool IsDomainList => !IsStatusList && !IsLabelList
        && ListType != "milestone" && ListType != "iteration";

    /// <summary>
    /// Somewhere a dragged row can be dropped (task 27cae198): a real list. A virtual list is a
    /// filter, and the web's sidebar refuses the drop too (<c>useTaskDragDrop.ts</c>).
    /// </summary>
    public bool IsDropTarget => IsDomainList && IsVirtual != true;

    public string DisplayColor => string.IsNullOrWhiteSpace(Color) ? "#3b82f6" : Color!;

    /// <summary>The name. See <see cref="TaskRow.ToString"/> for why this is overridden.</summary>
    public override string ToString() => Name;
}

/// <summary>
/// This user's feature flags. A null flag is one the server has not been asked about yet, which
/// a surface treats as "show": the web only hides what it has been told to hide.
/// </summary>
public sealed record Features
{
    [JsonPropertyName("projectMode")] public bool? ProjectMode { get; init; }

    [JsonPropertyName("googleTasks")] public bool? GoogleTasks { get; init; }

    [JsonPropertyName("taskCost")] public bool? TaskCost { get; init; }

    /// <summary>
    /// The server's <c>public_lists</c> flag (web ADEV-884; task 01666956). Null before the
    /// first fetch and from a server that sends no such key; both read as on, so null is "show".
    /// </summary>
    [JsonPropertyName("publicLists")] public bool? PublicLists { get; init; }

    /// <summary>
    /// The server's <c>project_members</c> flag (task e46be642). Unlike the others, null is "do not
    /// show": until the server says it is on, a list's people are the list's own members.
    /// </summary>
    [JsonPropertyName("projectMembers")] public bool? ProjectMembers { get; init; }
}

/// <summary>The global quick-add chord, and its parts for the registration.</summary>
public sealed record Hotkey
{
    [JsonPropertyName("chord")] public string Chord { get; init; } = "Ctrl+Shift+A";

    [JsonPropertyName("ctrl")] public bool Ctrl { get; init; }

    [JsonPropertyName("alt")] public bool Alt { get; init; }

    [JsonPropertyName("shift")] public bool Shift { get; init; }

    [JsonPropertyName("win")] public bool Win { get; init; }

    /// <summary>One ASCII letter or digit, upper-cased.</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = "A";
}

/// <summary>One row of the inbox: what happened to work you are involved in.</summary>
public sealed record NotificationItem
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary><c>assigned</c>, <c>mentioned</c>, <c>replied</c>, <c>commented</c>, <c>status_changed</c>, <c>completed</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>The key for the kind's word — <c>notification.assigned</c>. The shell owns the words.</summary>
    [JsonPropertyName("labelKey")] public string LabelKey { get; init; } = string.Empty;

    /// <summary>What the row says, in the server's words; null from an older server (task 3fb8c8ac).</summary>
    [JsonPropertyName("title")] public string? Title { get; init; }

    /// <summary>The line under <see cref="Title"/>, drawn as sent.</summary>
    [JsonPropertyName("body")] public string? Body { get; init; }

    [JsonPropertyName("taskId")] public string? TaskId { get; init; }

    [JsonPropertyName("taskTitle")] public string? TaskTitle { get; init; }

    [JsonPropertyName("taskIdentifier")] public string? TaskIdentifier { get; init; }

    [JsonPropertyName("taskCompleted")] public bool TaskCompleted { get; init; }

    /// <summary>Set instead of the task when the row is a mention in a chat (task 3fb8c8ac).</summary>
    [JsonPropertyName("chatChannelId")] public string? ChatChannelId { get; init; }

    /// <summary>The list whose messages that chat is; null for the person's own chat.</summary>
    [JsonPropertyName("chatListId")] public string? ChatListId { get; init; }

    [JsonPropertyName("isRead")] public bool IsRead { get; init; }

    [JsonPropertyName("createdAt")] public string? CreatedAt { get; init; }

    /// <summary>What the row says about the task, never a bare id.</summary>
    public string TaskText => string.IsNullOrEmpty(TaskTitle) ? string.Empty : TaskTitle;

    public bool HasTask => !string.IsNullOrEmpty(TaskId);

    /// <summary>Whether the server worded this row. If not, the kind and the task say it.</summary>
    public bool HasWords => !string.IsNullOrEmpty(Title);

    public bool HasBody => !string.IsNullOrEmpty(Body);

    /// <summary>Whether another row is about the same task or chat, and so is cleared with this one.</summary>
    public bool IsAboutTheSame(NotificationItem other) =>
        ChatChannelId is not null ? other.ChatChannelId == ChatChannelId
        : TaskId is not null ? other.TaskId == TaskId
        : other.Id == Id;

    /// <summary>What the row is called. See <see cref="TaskRow.ToString"/> for why this is overridden.</summary>
    public override string ToString() =>
        !HasWords ? TaskText : HasBody ? $"{Title}, {Body}" : Title!;
}

/// <summary>The inbox as the bell draws it.</summary>
public sealed record Inbox
{
    [JsonPropertyName("unreadCount")] public int UnreadCount { get; init; }

    [JsonPropertyName("notifications")] public IReadOnlyList<NotificationItem> Notifications { get; init; } = [];
}

/// <summary>One quick due-date or time choice.</summary>
public sealed record DuePick
{
    /// <summary>A resource key. The core never returns words — see <c>astrid_core::rows</c>.</summary>
    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    /// <summary>The instant this choice means, or null for "no due date".</summary>
    [JsonPropertyName("dueDateTime")] public string? DueDateTime { get; init; }

    [JsonPropertyName("hour")] public int? Hour { get; init; }

    /// <summary>Whether the task is already set to this.</summary>
    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }
}

/// <summary>The quick choices for one task.</summary>
public sealed record DueDateOptions
{
    [JsonPropertyName("isAllDay")] public bool IsAllDay { get; init; }

    [JsonPropertyName("dueDateTime")] public string? DueDateTime { get; init; }

    [JsonPropertyName("dates")] public IReadOnlyList<DuePick> Dates { get; init; } = [];

    [JsonPropertyName("times")] public IReadOnlyList<DuePick> Times { get; init; } = [];
}

/// <summary>How this account wants to be reminded. The server's fields, unchanged.</summary>
public sealed record ReminderSettings
{
    [JsonPropertyName("enablePushReminders")] public bool EnablePushReminders { get; init; }

    [JsonPropertyName("enableEmailReminders")] public bool EnableEmailReminders { get; init; }

    /// <summary>Minutes before a task is due. Zero means at the time it is due.</summary>
    [JsonPropertyName("defaultReminderTime")] public int DefaultReminderTime { get; init; }

    [JsonPropertyName("enableDailyDigest")] public bool EnableDailyDigest { get; init; }

    /// <summary><c>HH:MM</c>.</summary>
    [JsonPropertyName("dailyDigestTime")] public string? DailyDigestTime { get; init; }

    [JsonPropertyName("dailyDigestTimezone")] public string? DailyDigestTimezone { get; init; }

    /// <summary>Null when there are no quiet hours at all.</summary>
    [JsonPropertyName("quietHoursStart")] public string? QuietHoursStart { get; init; }

    [JsonPropertyName("quietHoursEnd")] public string? QuietHoursEnd { get; init; }

    /// <summary>Whether the account's tasks are offered to calendar apps (task 28c5c6a9).</summary>
    [JsonPropertyName("enableCalendarSync")] public bool EnableCalendarSync { get; init; }

    /// <summary><c>all</c>, <c>with_due_times</c> or <c>none</c>; null when the server never said, which reads as <c>all</c>.</summary>
    [JsonPropertyName("calendarSyncType")] public string? CalendarSyncType { get; init; }
}

/// <summary>One AI agent, and how it is set to run.</summary>
public sealed record AgentSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string? Description { get; init; }

    /// <summary>The address comments and assignments show for it, when the server said.</summary>
    [JsonPropertyName("email")] public string? Email { get; init; }

    /// <summary>
    /// How it runs, as the core resolved it from the server's answer.
    /// </summary>
    /// <remarks>
    /// <c>api</c> means Astrid runs it; <c>polling</c> and <c>webhook</c> mean the account's own
    /// agent does and needs a credential; <c>off</c> means it does not run.
    /// </remarks>
    [JsonPropertyName("mode")] public string Mode { get; init; } = "off";

    /// <summary>
    /// Whether it has no server-side executor — a CLI the account runs, such as Muse — and so can
    /// only be polled or switched off.
    /// </summary>
    [JsonPropertyName("locked")] public bool Locked { get; init; }

    /// <summary>
    /// The modes a chooser may offer for it. Never one the server would refuse: a locked agent
    /// offers polling and off, and nothing else (task 42349da6).
    /// </summary>
    [JsonPropertyName("modes")]
    public IReadOnlyList<string> Modes { get; init; } = ["api", "polling", "webhook", "off"];

    /// <summary>Whether this mode needs a credential of the account's own.</summary>
    public bool NeedsOwnCredential => Mode is "polling" or "webhook";

    public override string ToString() => Name;
}

/// <summary>A service whose credential the account can hold. Never the credential itself.</summary>
public sealed record AgentCredential
{
    [JsonPropertyName("serviceId")] public string ServiceId { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>Whether a key is stored. The server does not answer with the key.</summary>
    [JsonPropertyName("configured")] public bool Configured { get; init; }

    public override string ToString() => Name.Length > 0 ? Name : ServiceId;
}

/// <summary>The Agent Hub.</summary>
public sealed record AgentHub
{
    [JsonPropertyName("agents")] public IReadOnlyList<AgentSummary> Agents { get; init; } = [];

    /// <summary>Agent id to mode, which the server sends beside the agents rather than on them.</summary>
    [JsonPropertyName("modes")]
    public IReadOnlyDictionary<string, string> Modes { get; init; } =
        new Dictionary<string, string>();

    [JsonPropertyName("credentials")]
    public IReadOnlyList<AgentCredential> Credentials { get; init; } = [];

    /// <summary>Copilot's status, which a deployment can be without entirely.</summary>
    [JsonPropertyName("copilot")] public CopilotStatus Copilot { get; init; } = new();

    /// <summary>
    /// Agent address to the last time a connection of the account worked as it, ISO — web's
    /// <c>/users/me/agent-modes</c> <c>lastWorkedAt</c> (ADEV-437), passed through by the core
    /// since astrid-core c03876a (ADEV-459; tasks 9bbbb8dc, f37ae741). It is the polling row's
    /// "worked in the last 14 days" path to Connected. Empty when the route sends none.
    /// </summary>
    [JsonPropertyName("lastWorkedAt")]
    public IReadOnlyDictionary<string, string> LastWorkedAt { get; init; } =
        new Dictionary<string, string>();
}

/// <summary>
/// One thing that can act as the account (astrid-web #285), as the core projects it.
/// </summary>
/// <remarks>
/// The kind is the path segment a revoke names; the category and owner are what the page groups
/// and badges by. A kind this build has never heard of arrives as <c>unknown</c> and can never be
/// revoked from here, whatever the server said. Decoded leniently: an absent field is a default,
/// not a failure that blanks the list.
/// </remarks>
public sealed record Connection
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary><c>oauthClient</c>, <c>authorizedApp</c>, <c>customAgent</c>, <c>accessToken</c>, <c>webhook</c>, or <c>unknown</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "unknown";

    /// <summary><c>app</c>, <c>token</c>, <c>webhook</c> or <c>unknown</c>; null on a server that predates the facets.</summary>
    [JsonPropertyName("category")] public string? Category { get; init; }

    /// <summary><c>you</c>, <c>thirdParty</c> or <c>agent</c>; null where there is no owner to draw.</summary>
    [JsonPropertyName("owner")] public string? Owner { get; init; }

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>The email this credential authors as; null means the account holder.</summary>
    [JsonPropertyName("actsAs")] public string? ActsAs { get; init; }

    [JsonPropertyName("scopes")] public IReadOnlyList<string> Scopes { get; init; } = [];

    [JsonPropertyName("createdAt")] public string CreatedAt { get; init; } = string.Empty;

    [JsonPropertyName("lastUsedAt")] public string? LastUsedAt { get; init; }

    [JsonPropertyName("expiresAt")] public string? ExpiresAt { get; init; }

    /// <summary><c>active</c>, <c>expired</c>, <c>disabled</c> or <c>unknown</c>.</summary>
    [JsonPropertyName("status")] public string Status { get; init; } = "unknown";

    [JsonPropertyName("revocable")] public bool Revocable { get; init; }

    /// <summary>Which settings page owns further management: <c>agents</c> or <c>connections</c>.</summary>
    [JsonPropertyName("manageIn")] public string? ManageIn { get; init; }

    [JsonPropertyName("detail")] public ConnectionDetail? Detail { get; init; }

    /// <summary>The client this page may edit, when the row is one — the core's rule.</summary>
    [JsonPropertyName("editableClientId")] public string? EditableClientId { get; init; }

    /// <summary>Why it looks unused, when it does.</summary>
    [JsonPropertyName("review")] public ConnectionReview? Review { get; init; }

    public bool HasOwner => !string.IsNullOrEmpty(Owner);

    public bool HasScopes => Scopes.Count > 0;

    public bool HasExpiry => !string.IsNullOrEmpty(ExpiresAt);

    public bool HasReview => Review is not null;

    public bool IsEditable => !string.IsNullOrEmpty(EditableClientId);

    public bool IsActive => Status == "active";

    /// <summary>The scopes as one line, for the row under the name.</summary>
    public string ScopeLabel => string.Join(", ", Scopes);

    public override string ToString() => Name.Length > 0 ? Name : Id;
}

/// <summary>
/// Where the Agents &amp; Connections page shows a connection — the core's <c>agentSection</c>
/// answer (ADEV-441).
/// </summary>
public sealed record AgentSectionAnswer
{
    public const string Agent = "agent";
    public const string AccessAstrid = "access-astrid";
    public const string AstridAccesses = "astrid-accesses";

    /// <summary><c>agent</c>, <c>access-astrid</c> or <c>astrid-accesses</c>.</summary>
    [JsonPropertyName("section")] public string Section { get; init; } = AccessAstrid;

    /// <summary>The agent row it is filed on, when <see cref="Section"/> is <c>agent</c>.</summary>
    [JsonPropertyName("rowKey")] public string? RowKey { get; init; }
}

/// <summary>One agent row of the Agents &amp; Connections page — the core's <c>agentRows</c> (ADEV-441).</summary>
public sealed record AgentRowSpec
{
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    [JsonPropertyName("label")] public string Label { get; init; } = string.Empty;

    /// <summary>Every mailbox the row can author as (Codex has two).</summary>
    [JsonPropertyName("mailboxes")] public IReadOnlyList<string> Mailboxes { get; init; } = [];

    /// <summary>The mailbox whose stored mode this row controls (the Codex row controls <c>openai</c>).</summary>
    [JsonPropertyName("modeMailbox")] public string ModeMailbox { get; init; } = string.Empty;

    /// <summary>The provider whose credential backs "Astrid runs it".</summary>
    [JsonPropertyName("service")] public string Service { get; init; } = string.Empty;

    /// <summary>Copilot signs in with GitHub rather than a pasted key.</summary>
    [JsonPropertyName("oauth")] public bool OAuth { get; init; }

    /// <summary>The identity the polling queue answers to — the one "I run it" connects (task 864ff856).</summary>
    [JsonPropertyName("pollMailbox")] public string PollMailbox { get; init; } = string.Empty;
}

/// <summary>
/// One entry of the connection catalog — the core's <c>connectionCatalog</c> rule (ADEV-441; task
/// 864ff856). Steps and snippets are data; the shell renders them and writes none of its own.
/// </summary>
public sealed record ConnectionCatalogEntry
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    /// <summary><c>inbound</c>: the tool can access the app. <c>outbound</c>: the app can access the tool.</summary>
    [JsonPropertyName("direction")] public string Direction { get; init; } = string.Empty;

    /// <summary><c>sign-in</c>, <c>access-key</c>, <c>provider-key</c> or <c>authorize</c>.</summary>
    [JsonPropertyName("method")] public string Method { get; init; } = string.Empty;

    [JsonPropertyName("worksAs")] public ConnectionWorksAs WorksAs { get; init; } = new();

    /// <summary>At most three; the last is the test.</summary>
    [JsonPropertyName("steps")] public IReadOnlyList<ConnectionStep> Steps { get; init; } = [];

    [JsonPropertyName("snippet")] public ConnectionSnippet? Snippet { get; init; }

    /// <summary>The key an <c>access-key</c> entry mints.</summary>
    [JsonPropertyName("credential")] public ConnectionCredential? Credential { get; init; }

    /// <summary>The <c>ai-credentials</c> service a <c>provider-key</c> entry stores its key under.</summary>
    [JsonPropertyName("service")] public string? Service { get; init; }

    /// <summary>Listed under "Something else": a script, a server, a custom agent or your own app.</summary>
    [JsonPropertyName("somethingElse")] public bool SomethingElse { get; init; }
}

public sealed record ConnectionWorksAs
{
    [JsonPropertyName("agents")] public IReadOnlyList<string> Agents { get; init; } = [];

    [JsonPropertyName("user")] public bool User { get; init; }
}

public sealed record ConnectionStep
{
    /// <summary><c>do</c>, or <c>test</c> for the last.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "do";

    [JsonPropertyName("text")] public string Text { get; init; } = string.Empty;
}

/// <summary>What to paste on the tool's side, as a descriptor the client renders.</summary>
public sealed record ConnectionSnippet
{
    /// <summary><c>loopConnect</c>, <c>mcpUrl</c>, <c>template</c> (fills <c>{origin}</c> and <c>{mailbox}</c>) or <c>literal</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("harness")] public string? Harness { get; init; }

    [JsonPropertyName("text")] public string? Text { get; init; }
}

public sealed record ConnectionCredential
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>The <c>mintTransportCredentials</c> preset: <c>githubActions</c> or <c>webhookServer</c>.</summary>
    [JsonPropertyName("preset")] public string Preset { get; init; } = string.Empty;
}

/// <summary>
/// Connected or not for one agent row, and when it was last seen — the core's
/// <c>agentRowStatus</c> answer (ADEV-441, ADEV-437).
/// </summary>
public sealed record AgentRowStatusAnswer
{
    [JsonPropertyName("connected")] public bool Connected { get; init; }

    /// <summary><c>agents.status.connected</c> or <c>agents.status.not_connected</c>.</summary>
    [JsonPropertyName("statusKey")] public string StatusKey { get; init; } = "agents.status.not_connected";

    /// <summary>The latest use among the row's connections and its work evidence; null when never.</summary>
    [JsonPropertyName("lastSeen")] public string? LastSeen { get; init; }
}

/// <summary>
/// The connections filed on one agent row of the Agents &amp; Connections page (task f37ae741).
/// A custom agent is a row of its own, labelled with its own name.
/// </summary>
public sealed record AgentConnectionGroup
{
    public string RowKey { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    public IReadOnlyList<Connection> Rows { get; init; } = [];
}

/// <summary>What the server knows about a row beyond the common fields. Every field optional.</summary>
public sealed record ConnectionDetail
{
    [JsonPropertyName("clientId")] public string? ClientId { get; init; }

    [JsonPropertyName("grantTypes")] public IReadOnlyList<string>? GrantTypes { get; init; }

    [JsonPropertyName("activeTokens")] public int? ActiveTokens { get; init; }

    [JsonPropertyName("permissions")] public IReadOnlyList<string>? Permissions { get; init; }

    [JsonPropertyName("agentId")] public string? AgentId { get; init; }

    [JsonPropertyName("webhookUrl")] public string? WebhookUrl { get; init; }

    [JsonPropertyName("description")] public string? Description { get; init; }
}

/// <summary>Why a row looks unused enough to be worth revoking: <c>idle</c> or <c>neverUsed</c>, and for how many days.</summary>
public sealed record ConnectionReview
{
    [JsonPropertyName("reason")] public string Reason { get; init; } = "idle";

    [JsonPropertyName("days")] public long Days { get; init; }
}

/// <summary>One heading of the Connections page and the rows under it, in the core's order.</summary>
public sealed record ConnectionSection
{
    /// <summary>The resource the heading is worded from: <c>connections.category.app</c>, <c>connections.kind.webhook</c>.</summary>
    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    /// <summary>Owner badges belong to the category grouping only; under a kind heading the badge would say it twice.</summary>
    [JsonPropertyName("showsOwnerBadges")] public bool ShowsOwnerBadges { get; init; }

    [JsonPropertyName("rows")] public IReadOnlyList<Connection> Rows { get; init; } = [];
}

/// <summary>The Connections page in one answer.</summary>
public sealed record ConnectionsPanel
{
    [JsonPropertyName("connections")] public IReadOnlyList<Connection> Connections { get; init; } = [];

    [JsonPropertyName("sections")] public IReadOnlyList<ConnectionSection> Sections { get; init; } = [];

    /// <summary>How many rows look unused.</summary>
    [JsonPropertyName("reviewCount")] public int ReviewCount { get; init; }
}

/// <summary>One OAuth client as the server describes it — what an editor needs.</summary>
public sealed record OAuthClientSummary
{
    [JsonPropertyName("clientId")] public string ClientId { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string? Description { get; init; }

    [JsonPropertyName("redirectUris")] public IReadOnlyList<string> RedirectUris { get; init; } = [];

    [JsonPropertyName("grantTypes")] public IReadOnlyList<string> GrantTypes { get; init; } = [];

    [JsonPropertyName("scopes")] public IReadOnlyList<string> Scopes { get; init; } = [];

    [JsonPropertyName("isActive")] public bool IsActive { get; init; } = true;
}

/// <summary>What the editor holds while a person is typing. The core judges it; this only carries it.</summary>
public sealed record OAuthClientDraft
{
    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public IReadOnlyList<string> Scopes { get; init; } = [];

    /// <summary>Wire strings: <c>client_credentials</c>, <c>authorization_code</c>, <c>refresh_token</c>.</summary>
    public IReadOnlyList<string> GrantTypes { get; init; } = ["client_credentials"];

    /// <summary>One URI per line, as typed.</summary>
    public string RedirectUriText { get; init; } = string.Empty;
}

/// <summary>Why a draft cannot be sent yet: <c>nameMissing</c>, <c>grantRequired</c>, <c>redirectRequired</c> or <c>redirectInvalid</c> with the URI.</summary>
public sealed record DraftProblem
{
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    [JsonPropertyName("uri")] public string? Uri { get; init; }
}

/// <summary>The core's judgement of a draft as it stands.</summary>
public sealed record OAuthClientDraftCheck
{
    [JsonPropertyName("problem")] public DraftProblem? Problem { get; init; }

    [JsonPropertyName("canSend")] public bool CanSend { get; init; }

    /// <summary>The grants after the pairing, in wire order.</summary>
    [JsonPropertyName("grantTypes")] public IReadOnlyList<string> GrantTypes { get; init; } = [];

    [JsonPropertyName("redirectUris")] public IReadOnlyList<string> RedirectUris { get; init; } = [];

    /// <summary>The scopes a picker may offer.</summary>
    [JsonPropertyName("scopes")] public IReadOnlyList<string> Scopes { get; init; } = [];
}

/// <summary>
/// A credential the server has just made, in the one form it will ever be readable.
/// </summary>
/// <remarks>
/// Never written to disk. The account cannot rotate a secret it does not know is there.
/// </remarks>
public sealed record MintedClient
{
    [JsonPropertyName("clientId")] public string ClientId { get; init; } = string.Empty;

    [JsonPropertyName("clientSecret")] public string ClientSecret { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
}

/// <summary>
/// A user-level access token the server has just made, in the one form it will ever be readable.
/// </summary>
/// <remarks>
/// Never written to disk, for the same reason as <see cref="MintedClient"/>: the account cannot
/// rotate a token it does not know is there. Shown once, then listed and revoked as an access
/// token through the connections panel.
/// </remarks>
public sealed record MintedAccessToken
{
    [JsonPropertyName("token")] public string Token { get; init; } = string.Empty;

    [JsonPropertyName("permissions")] public IReadOnlyList<string> Permissions { get; init; } = [];

    /// <summary>Null for a token that does not expire.</summary>
    [JsonPropertyName("expiresAt")] public string? ExpiresAt { get; init; }

    [JsonPropertyName("description")] public string? Description { get; init; }
}

/// <summary>Where an account's own agent is told about work.</summary>
public sealed record WebhookSettings
{
    [JsonPropertyName("configured")] public bool Configured { get; init; }

    [JsonPropertyName("enabled")] public bool Enabled { get; init; }

    [JsonPropertyName("webhookUrl")] public string WebhookUrl { get; init; } = string.Empty;

    /// <summary>Whether a signing secret exists. Never the secret.</summary>
    /// <remarks>
    /// It signs every delivery, so a server that echoed it would let any reader forge events into
    /// somebody's agent. Reporting that it exists is all a screen needs.
    /// </remarks>
    [JsonPropertyName("hasSecret")] public bool HasSecret { get; init; }

    [JsonPropertyName("events")] public IReadOnlyList<string> Events { get; init; } = [];

    [JsonPropertyName("agents")] public IReadOnlyList<string> Agents { get; init; } = [];

    /// <summary>What a picker is built from, whether or not anything is configured.</summary>
    [JsonPropertyName("availableEvents")]
    public IReadOnlyList<string> AvailableEvents { get; init; } = [];

    [JsonPropertyName("availableAgents")]
    public IReadOnlyList<string> AvailableAgents { get; init; } = [];

    [JsonPropertyName("failureCount")] public int FailureCount { get; init; }
}

/// <summary>One agent this account registered of its own.</summary>
public sealed record CustomAgent
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("email")] public string Email { get; init; } = string.Empty;

    [JsonPropertyName("image")] public string? Image { get; init; }

    /// <summary>Which tool it is: <c>claude</c>, <c>copilot</c>… or <c>custom</c> (task 72241d08).</summary>
    [JsonPropertyName("kind")] public string? Kind { get; init; }

    [JsonPropertyName("ownerId")] public string? OwnerId { get; init; }

    /// <summary>The lists it is on, and who may give it work on each (task 72241d08).</summary>
    [JsonPropertyName("lists")] public IReadOnlyList<CustomAgentList> Lists { get; init; } = [];

    public override string ToString() => Name.Length > 0 ? Name : Email;
}

/// <summary>One list an agent of your own is on.</summary>
public sealed record CustomAgentList
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary><c>onlyMe</c> or <c>everyoneOnList</c>.</summary>
    [JsonPropertyName("workFrom")] public string? WorkFrom { get; init; }
}

/// <summary>"Who can give it work", as the core's <c>personalAgentWorkFrom</c> rule draws it.</summary>
public sealed record WorkFromSetting
{
    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    [JsonPropertyName("choices")] public IReadOnlyList<WorkFromOption> Choices { get; init; } = [];
}

public sealed record WorkFromOption
{
    [JsonPropertyName("value")] public string Value { get; init; } = string.Empty;

    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }
}

/// <summary>Whether the account's Copilot integration is connected.</summary>
public sealed record CopilotStatus
{
    [JsonPropertyName("connected")] public bool Connected { get; init; }
}

/// <summary>A container on the other side: a Google task list, or a repository.</summary>
public sealed record ExternalContainer
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>What a picker shows. See <see cref="TaskRow.ToString"/> for why.</summary>
    public override string ToString() => Name;
}

/// <summary>One list mirrored to one container.</summary>
public sealed record ExternalLink
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("astridListId")] public string AstridListId { get; init; } = string.Empty;

    [JsonPropertyName("remoteContainerId")]
    public string RemoteContainerId { get; init; } = string.Empty;
}

/// <summary>One provider's part of a list's external-sync panel.</summary>
public sealed record ExternalProvider
{
    /// <summary><c>google_tasks</c> or <c>git_hub</c>, as the core spells them.</summary>
    [JsonPropertyName("provider")] public string Provider { get; init; } = string.Empty;

    [JsonPropertyName("connected")] public bool Connected { get; init; }

    /// <summary>Empty until the provider is connected: asking before then can only 401.</summary>
    [JsonPropertyName("containers")]
    public IReadOnlyList<ExternalContainer> Containers { get; init; } = [];

    /// <summary>Null when this list is not mirrored anywhere on this provider.</summary>
    [JsonPropertyName("link")] public ExternalLink? Link { get; init; }

    /// <summary>What to call it on screen.</summary>
    public string Name => Provider == "git_hub" ? "GitHub" : "Google Tasks";

    public bool IsLinked => Link is not null;
}

/// <summary>A list's external sync.</summary>
public sealed record ExternalSync
{
    [JsonPropertyName("listId")] public string ListId { get; init; } = string.Empty;

    [JsonPropertyName("providers")]
    public IReadOnlyList<ExternalProvider> Providers { get; init; } = [];
}

/// <summary>One row of the command palette.</summary>
public sealed record PaletteRow
{
    /// <summary><c>command</c>, <c>list</c> or <c>task</c> — what pressing it does.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>A list id, a task id, or the action name a command dispatches under.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("title")] public string Title { get; init; } = string.Empty;

    /// <summary>The key that would do it, for a command.</summary>
    [JsonPropertyName("keys")] public string? Keys { get; init; }

    /// <summary>Which list a task is in, so two of the same name are told apart.</summary>
    [JsonPropertyName("subtitle")] public string? Subtitle { get; init; }

    /// <summary>What the row shows on its right: the key, or the list.</summary>
    public string Trailing => Keys ?? Subtitle ?? string.Empty;

    /// <summary>
    /// What a screen reader reads.
    /// </summary>
    /// <remarks>
    /// A record's generated ToString prints every field — "PaletteRow { Kind = command, Id = … }" —
    /// and that is exactly what a list item announces when nothing else names it.
    /// </remarks>
    public override string ToString() =>
        Trailing.Length > 0 ? $"{Title}, {Trailing}" : Title;
}

/// <summary>What the palette found.</summary>
public sealed record Palette
{
    [JsonPropertyName("rows")] public IReadOnlyList<PaletteRow> Rows { get; init; } = [];
}

/// <summary>The three numbers on a profile.</summary>
public sealed record ProfileStats
{
    [JsonPropertyName("completed")] public int Completed { get; init; }

    [JsonPropertyName("inspired")] public int Inspired { get; init; }

    [JsonPropertyName("supported")] public int Supported { get; init; }
}

// ── What a list has been doing (task 48c624ad; web AWTD-1329, AWTD-1333) ─────────────────────
//
// Every number here is the server's. The history they are computed from — task events,
// completions, lane moves — lives only there, so these records decode an answer and nothing
// more. A null median means there was nothing to take a median of, which is why `MedianMs` is
// nullable rather than 0: an instantaneous completion and no completion at all are not the
// same reading.

/// <summary>Which window the answer covers, as the server resolved it.</summary>
public sealed record InsightWindow
{
    [JsonPropertyName("days")] public int Days { get; init; }

    [JsonPropertyName("timeZone")] public string TimeZone { get; init; } = "UTC";

    /// <summary>The first day counted, <c>YYYY-MM-DD</c> in <see cref="TimeZone"/>.</summary>
    [JsonPropertyName("start")] public string Start { get; init; } = string.Empty;

    [JsonPropertyName("end")] public string End { get; init; } = string.Empty;
}

/// <summary>One day of the activity chart.</summary>
public sealed record InsightDay
{
    [JsonPropertyName("date")] public string Date { get; init; } = string.Empty;

    [JsonPropertyName("created")] public int Created { get; init; }

    [JsonPropertyName("completed")] public int Completed { get; init; }
}

/// <summary>How many tasks the window saw, in total.</summary>
public sealed record InsightTotals
{
    [JsonPropertyName("created")] public int Created { get; init; }

    [JsonPropertyName("completed")] public int Completed { get; init; }
}

/// <summary>A median stay, and how many measurements it is a median of.</summary>
public sealed record InsightDuration
{
    /// <summary>Null when there was nothing to measure — shown as an em dash, never as zero.</summary>
    [JsonPropertyName("medianMs")] public long? MedianMs { get; init; }

    [JsonPropertyName("sampleSize")] public int SampleSize { get; init; }
}

/// <summary>How long cards stay in one board column.</summary>
public sealed record InsightLane
{
    [JsonPropertyName("role")] public string Role { get; init; } = string.Empty;

    /// <summary>The column's own name, already in the list's language — not a resource key.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("medianMs")] public long? MedianMs { get; init; }

    [JsonPropertyName("sampleSize")] public int SampleSize { get; init; }
}

/// <summary>
/// One person's work on this list in this window: the three profile metrics the ranking uses
/// (AWTD-1333), then the activity that breaks their ties.
/// </summary>
public sealed record InsightContributor
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string? Name { get; init; }

    [JsonPropertyName("image")] public string? Image { get; init; }

    [JsonPropertyName("isAIAgent")] public bool IsAIAgent { get; init; }

    /// <summary>Completions credited to the task's assignee.</summary>
    [JsonPropertyName("completed")] public int Completed { get; init; }

    /// <summary>Completions of tasks they created, where somebody else was the assignee.</summary>
    [JsonPropertyName("inspired")] public int Inspired { get; init; }

    /// <summary>Comments on tasks somebody else created.</summary>
    [JsonPropertyName("supported")] public int Supported { get; init; }

    [JsonPropertyName("created")] public int Created { get; init; }

    [JsonPropertyName("edited")] public int Edited { get; init; }

    [JsonPropertyName("commented")] public int Commented { get; init; }

    /// <summary>Completed + inspired + supported: what the ranking is on.</summary>
    [JsonPropertyName("total")] public int Total { get; init; }
}

/// <summary>What one list has been doing, as <c>GET /api/v1/lists/:id/insights</c> answered.</summary>
public sealed record ListInsights
{
    [JsonPropertyName("window")] public InsightWindow Window { get; init; } = new();

    /// <summary>One entry per day of the window, oldest first.</summary>
    [JsonPropertyName("series")] public IReadOnlyList<InsightDay> Series { get; init; } = [];

    [JsonPropertyName("totals")] public InsightTotals Totals { get; init; } = new();

    [JsonPropertyName("createToComplete")] public InsightDuration CreateToComplete { get; init; } = new();

    /// <summary>Null for a list that is not a board — which is not the same as a board with no columns.</summary>
    [JsonPropertyName("lanes")] public IReadOnlyList<InsightLane>? Lanes { get; init; }

    /// <summary>The top ten, already ranked by the server.</summary>
    [JsonPropertyName("contributors")] public IReadOnlyList<InsightContributor> Contributors { get; init; } = [];
}

/// <summary>One choice for the default reminder offset.</summary>
public sealed record ReminderOffset
{
    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    [JsonPropertyName("minutes")] public int Minutes { get; init; }
}

/// <summary>The account screen.</summary>
public sealed record AccountSettings
{
    [JsonPropertyName("user")] public UserSummary? User { get; init; }

    /// <summary>
    /// The signed-in person's initials, for the account mark drawn while there is no photo (DS38,
    /// task 5375ed43). The core's <c>User::initials</c>; null signed out and from an older core.
    /// </summary>
    [JsonPropertyName("initials")] public string? Initials { get; init; }

    [JsonPropertyName("reminderSettings")]
    public ReminderSettings ReminderSettings { get; init; } = new();

    /// <summary>
    /// The offsets a new task's reminder can default to — the same list the per-task picker uses,
    /// so "15 minutes before" means one thing in this app rather than two.
    /// </summary>
    [JsonPropertyName("offsets")] public IReadOnlyList<ReminderOffset> Offsets { get; init; } = [];

    [JsonPropertyName("timezone")] public string? Timezone { get; init; }

    /// <summary>The address a calendar app subscribes to for this account's tasks (task 28c5c6a9).</summary>
    [JsonPropertyName("calendarFeedUrl")] public string? CalendarFeedUrl { get; init; }

    /// <summary>The task defaults, shaped by the core (task c0f3db19).</summary>
    [JsonPropertyName("smartTasks")] public SmartTaskSettings SmartTasks { get; init; } = new();

    [JsonPropertyName("dueOffsetChoices")]
    public IReadOnlyList<SettingChoice> DueOffsetChoices { get; init; } = [];

    [JsonPropertyName("dueTimeChoices")]
    public IReadOnlyList<SettingChoice> DueTimeChoices { get; init; } = [];

    [JsonPropertyName("subtaskChoices")]
    public IReadOnlyList<SettingChoice> SubtaskChoices { get; init; } = [];
}

/// <summary>
/// The account's task defaults, as the server stores them and the core defaults them (task
/// c0f3db19). The due date and time are for tasks created by email. The task-detail layout is
/// gone: the core dropped the project display mode (ADEV-72) and no longer reads or sends it.
/// </summary>
public sealed record SmartTaskSettings
{
    [JsonPropertyName("emailToTaskEnabled")] public bool EmailToTaskEnabled { get; init; } = true;

    [JsonPropertyName("defaultTaskDueOffset")] public string DefaultTaskDueOffset { get; init; } = "1_week";

    [JsonPropertyName("defaultDueTime")] public string DefaultDueTime { get; init; } = "17:00";

    [JsonPropertyName("subtaskDisplay")] public string SubtaskDisplay { get; init; } = "indented";

    [JsonPropertyName("smartTaskCreationEnabled")] public bool SmartTaskCreationEnabled { get; init; } = true;
}

/// <summary>One passkey, as the Account page lists it (task 19fd9289).</summary>
public sealed record PasskeySummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string? Name { get; init; }

    [JsonPropertyName("createdAt")] public string? CreatedAt { get; init; }

    /// <summary>A synced key (phone, password manager) rather than one bound to a device.</summary>
    [JsonPropertyName("isSynced")] public bool IsSynced { get; init; }

    public string Label => string.IsNullOrWhiteSpace(Name) ? "Passkey" : Name;
}

/// <summary>
/// One list mirrored to one container on the other side, as the Integrations page lists it
/// (task e32f1322).
/// </summary>
/// <remarks>
/// Both ends are named by the core, so nothing here has to resolve an opaque Google tasklist id.
/// </remarks>
public sealed record ExternalAccountLink
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("listId")] public string ListId { get; init; } = string.Empty;

    /// <summary>
    /// The Astrid list's name, absent when the link names a list this device has not cached yet.
    /// </summary>
    [JsonPropertyName("listName")] public string? ListName { get; init; }

    [JsonPropertyName("containerId")] public string ContainerId { get; init; } = string.Empty;

    [JsonPropertyName("containerName")] public string? ContainerName { get; init; }

    /// <summary>
    /// The Astrid side's name for the row. The id when the name has not arrived — a link shown by
    /// id is a link you can still see, which is the point of the core answering it either way.
    /// </summary>
    public string ListLabel => string.IsNullOrWhiteSpace(ListName) ? ListId : ListName;

    /// <summary>The other side's name for the row, by the same rule.</summary>
    public string ContainerLabel =>
        string.IsNullOrWhiteSpace(ContainerName) ? ContainerId : ContainerName;
}

/// <summary>
/// One provider's side of the account, as the Integrations page draws it (task e32f1322).
/// </summary>
public sealed record ExternalAccountProvider
{
    /// <summary><c>google_tasks</c> or <c>git_hub</c> — the core's own name for it.</summary>
    [JsonPropertyName("provider")] public string Provider { get; init; } = string.Empty;

    [JsonPropertyName("connected")] public bool Connected { get; init; }

    /// <summary>The Google email or GitHub login, when the server knows one.</summary>
    [JsonPropertyName("connectedAs")] public string? ConnectedAs { get; init; }

    [JsonPropertyName("links")] public IReadOnlyList<ExternalAccountLink> Links { get; init; } = [];
}

/// <summary>One imported contact, as the Contacts page lists it (task 438494c7).</summary>
public sealed record ContactSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("email")] public string Email { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string? Name { get; init; }

    /// <summary>What to show first: the name when there is one, else the address.</summary>
    public string Label => string.IsNullOrWhiteSpace(Name) ? Email : Name;
}

/// <summary>One entry a settings combo offers: the server's value, and the key to word it by.</summary>
public sealed record SettingChoice
{
    [JsonPropertyName("value")] public string Value { get; init; } = string.Empty;

    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    [JsonPropertyName("descriptionKey")] public string? DescriptionKey { get; init; }
}

/// <summary>What a task's timer is doing.</summary>
public sealed record TimerState
{
    [JsonPropertyName("isRunning")] public bool IsRunning { get; init; }

    /// <summary>
    /// When the running session started.
    /// </summary>
    /// <remarks>
    /// The start rather than the elapsed time, so a screen counting up does the counting and the
    /// core is not asked for a number that is stale the moment it is answered.
    /// </remarks>
    [JsonPropertyName("startedAt")] public string? StartedAt { get; init; }

    /// <summary>Minutes recorded on the task before this session.</summary>
    [JsonPropertyName("loggedMinutes")] public long LoggedMinutes { get; init; }

    /// <summary>What the last session recorded — the caption a task keeps.</summary>
    [JsonPropertyName("lastValue")] public string? LastValue { get; init; }
}

/// <summary>A file on a task.</summary>
public sealed record AttachmentSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("size")] public long Size { get; init; }

    [JsonPropertyName("mimeType")] public string MimeType { get; init; } = string.Empty;

    /// <summary>Whether the bytes are already on this machine.</summary>
    [JsonPropertyName("isCached")] public bool IsCached { get; init; }

    /// <summary>Where the bytes are, or would be.</summary>
    [JsonPropertyName("path")] public string Path { get; init; } = string.Empty;

    /// <summary>The size, in the units somebody reads.</summary>
    public string SizeLabel => Size switch
    {
        < 1024 => $"{Size} B",
        < 1024 * 1024 => $"{Size / 1024} KB",
        _ => $"{Size / (1024 * 1024)} MB",
    };
}

/// <summary>The files on a task.</summary>
public sealed record Attachments
{
    [JsonPropertyName("files")]
    public IReadOnlyList<AttachmentSummary> Files { get; init; } = [];
}

/// <summary>Where a downloaded file landed.</summary>
public sealed record DownloadedFile
{
    [JsonPropertyName("path")] public string Path { get; init; } = string.Empty;
}

/// <summary>One choice in a filter group.</summary>
public sealed record FilterPick
{
    /// <summary>
    /// The field this choice writes.
    /// </summary>
    /// <remarks>
    /// On the pick as well as on the group, because a radio button is drawn one at a time and one
    /// that does not know its group clears the wrong one.
    /// </remarks>
    [JsonPropertyName("field")] public string Field { get; init; } = string.Empty;

    /// <summary>The value to write back, exactly as the core's rules match it.</summary>
    [JsonPropertyName("value")] public string Value { get; init; } = string.Empty;

    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    /// <summary>
    /// The argument <see cref="TitleKey"/> interpolates, when it has one: a list's name for the
    /// in-lists filter's "Also in {list}" picks (core ADEV-736). Null on every static pick, whose
    /// key is the whole title.
    /// </summary>
    [JsonPropertyName("title")] public string? Title { get; init; }

    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }
}

/// <summary>One filter: the field it writes, and the choices for it.</summary>
public sealed record FilterGroup
{
    /// <summary>The field on the list, as the API spells it.</summary>
    [JsonPropertyName("field")] public string Field { get; init; } = string.Empty;

    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    /// <summary>
    /// How it is chosen: <c>single</c>, one of <see cref="Picks"/>, or <c>multi</c>, any number of
    /// <see cref="Multi"/>'s switches (core ADEV-1448). A kind not known here is not drawn.
    /// </summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "single";

    /// <summary>The choices of a <c>single</c> group; empty for a <c>multi</c> one.</summary>
    [JsonPropertyName("picks")] public IReadOnlyList<FilterPick> Picks { get; init; } = [];

    /// <summary>The choices of a <c>multi</c> group, and only of one.</summary>
    [JsonPropertyName("multi")] public FilterToggles? Multi { get; init; }

    /// <summary>Whether this is drawn as switches.</summary>
    [JsonIgnore] public bool IsMulti => Kind == "multi" && Multi is not null;

    /// <summary>Whether this build can draw it at all.</summary>
    [JsonIgnore] public bool IsKnown => Kind == "single" || IsMulti;
}

/// <summary>A multi-select filter's switches, and its way back to everything.</summary>
/// <remarks>
/// The core also answers a <c>summary</c>, the words of a closed control. This sheet draws every
/// group open, so it has no closed control to word (task d5c40949).
/// </remarks>
public sealed record FilterToggles
{
    [JsonPropertyName("toggles")] public IReadOnlyList<FilterToggle> Toggles { get; init; } = [];

    /// <summary>Null while nothing is hidden.</summary>
    [JsonPropertyName("showAll")] public FilterShowAll? ShowAll { get; init; }
}

/// <summary>One switch of a multi-select filter.</summary>
public sealed record FilterToggle
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>The words themselves, not a key: a board column's own name.</summary>
    [JsonPropertyName("title")] public string Title { get; init; } = string.Empty;

    [JsonPropertyName("isShown")] public bool IsShown { get; init; }

    /// <summary>What a tap writes: the filter's whole new value, null to show everything.</summary>
    [JsonPropertyName("value")] public string? Value { get; init; }
}

/// <summary>The row that clears a multi-select filter.</summary>
public sealed record FilterShowAll
{
    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    /// <summary>What it writes, always null.</summary>
    [JsonPropertyName("value")] public string? Value { get; init; }
}

/// <summary>What a list is filtered and sorted by.</summary>
public sealed record FilterOptions
{
    [JsonPropertyName("listId")] public string ListId { get; init; } = string.Empty;

    /// <summary>Whether anything is narrowing what the list shows.</summary>
    [JsonPropertyName("isFiltered")] public bool IsFiltered { get; init; }

    [JsonPropertyName("groups")] public IReadOnlyList<FilterGroup> Groups { get; init; } = [];

    /// <summary>
    /// Whether this person may make their view the list's default (task a10dcdfb, ADEV-694): owner
    /// or admin, as the core's rule says. Never true for My Tasks.
    /// </summary>
    [JsonPropertyName("canSetDefaultView")] public bool CanSetDefaultView { get; init; }

    /// <summary>
    /// True when this person has no view of their own and sees the list's default. False when the
    /// view is theirs, or when the server did not say.
    /// </summary>
    [JsonPropertyName("followsDefaultView")] public bool FollowsDefaultView { get; init; }
}

/// <summary>
/// The project view's Sort &amp; Filters (core ADEV-786, task 4519f4a6): the shape
/// <see cref="FilterOptions"/> has, for a project's saved view rather than a list's.
/// </summary>
public sealed record ProjectViewFilterOptions
{
    [JsonPropertyName("projectId")] public string ProjectId { get; init; } = string.Empty;

    /// <summary>Whether the saved view narrows what the project shows.</summary>
    [JsonPropertyName("isFiltered")] public bool IsFiltered { get; init; }

    [JsonPropertyName("groups")] public IReadOnlyList<FilterGroup> Groups { get; init; } = [];
}

/// <summary>One message in a list's conversation.</summary>
public sealed record MessageRow
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>The text as written. A reply preview, an accessibility name or a copy wants this;
    /// the bubble draws <see cref="Blocks"/>.</summary>
    [JsonPropertyName("content")] public string Content { get; init; } = string.Empty;

    /// <summary>
    /// What the message says, drawn: mentions as pills, links as links, and a task id as a link to
    /// the task (task 5f3453e2).
    /// </summary>
    /// <remarks>
    /// The core decides all of it — which ids link is a rule about what the reader can see, not a
    /// pattern the shell matches. Web has always drawn chat this way.
    /// </remarks>
    [JsonPropertyName("blocks")] public IReadOnlyList<MarkdownBlock> Blocks { get; init; } = [];

    /// <summary>Null for a message the server wrote rather than a person.</summary>
    [JsonPropertyName("authorName")] public string? AuthorName { get; init; }

    [JsonPropertyName("initials")] public string Initials { get; init; } = string.Empty;

    [JsonPropertyName("image")] public string? Image { get; init; }

    /// <summary>Whether this account wrote it. Which side the bubble sits on.</summary>
    [JsonPropertyName("isMine")] public bool IsMine { get; init; }

    /// <summary>Still in the Outbox. Not an error.</summary>
    [JsonPropertyName("isPending")] public bool IsPending { get; init; }

    /// <summary>Written by the server — "Dana joined the list" — rather than by somebody.</summary>
    [JsonPropertyName("isSystem")] public bool IsSystem { get; init; }

    [JsonPropertyName("createdAt")] public string? CreatedAt { get; init; }

}

/// <summary>A list's conversation.</summary>
public sealed record ChatPanel
{
    /// <summary>Null when this deployment has no channel for the list.</summary>
    [JsonPropertyName("channelId")] public string? ChannelId { get; init; }

    [JsonPropertyName("name")] public string? Name { get; init; }

    [JsonPropertyName("messages")] public IReadOnlyList<MessageRow> Messages { get; init; } = [];
}

/// <summary>What <c>sendChatMessage</c> answers, as far as this shell reads it (task 5cfd0ede).</summary>
public sealed record SentChatMessage
{
    /// <summary>
    /// The decision the core queued Astrid's question by. The <c>astridReply</c> rule is not asked
    /// again from here: the core looks up accounts this shell does not hold (astrid-core ADEV-1562).
    /// </summary>
    [JsonPropertyName("astridReply")] public AstridReply? AstridReply { get; init; }
}

/// <summary>Who answers a chat message as Astrid.</summary>
public sealed record AstridReply
{
    /// <summary><c>server</c>, <c>nobody</c>, or <c>onDevice</c>, which this shell never offers.</summary>
    [JsonPropertyName("responder")] public string Responder { get; init; } = "nobody";
}

/// <summary>
/// The person's own computer, when it is the one answering their messages (task b3ac35c9).
/// </summary>
public sealed record ChatComputerStatus
{
    /// <summary>The person chose "I run it" for Messages.</summary>
    [JsonPropertyName("enabled")] public bool Enabled { get; init; }

    [JsonPropertyName("computer")] public ChatComputerSeen Computer { get; init; } = new();

    /// <summary>The one state the conversation shows, picked by the core; null when nothing is open.</summary>
    [JsonPropertyName("status")] public ChatComputerState? Status { get; init; }
}

/// <summary>Whether that computer is on, by when it last checked in.</summary>
public sealed record ChatComputerSeen
{
    [JsonPropertyName("online")] public bool Online { get; init; }

    /// <summary>ISO instant; null until a computer has checked in.</summary>
    [JsonPropertyName("lastSeenAt")] public string? LastSeenAt { get; init; }

    [JsonPropertyName("name")] public string? Name { get; init; }
}

/// <summary>Where a message their computer has yet to answer is.</summary>
public sealed record ChatComputerState
{
    /// <summary><c>waiting</c>, <c>working</c> or <c>offline</c>, as the server says it.</summary>
    [JsonPropertyName("state")] public string State { get; init; } = string.Empty;

    /// <summary>Who is answering. Null when the server did not say.</summary>
    [JsonPropertyName("agentName")] public string? AgentName { get; init; }
}

/// <summary>Somebody a list is shared with.</summary>
public sealed record ListMember
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = string.Empty;

    /// <summary><c>owner</c>, <c>admin</c>, <c>member</c>, <c>viewer</c> — never compared here.</summary>
    [JsonPropertyName("role")] public string Role { get; init; } = string.Empty;

    [JsonPropertyName("user")] public UserSummary? User { get; init; }

    /// <summary>
    /// The letters this person is drawn as when there is no photo (DS38, task 5cc5862a): the core's
    /// <c>User::initials</c> (ADEV-626), never a shell's own rule. Empty when the core sent none.
    /// </summary>
    [JsonPropertyName("initials")] public string Initials { get; init; } = string.Empty;

    /// <summary>
    /// What to show for this person. Never a bare id: a raw UUID where a name goes reads as a bug,
    /// and it was one on the Mac.
    /// </summary>
    public string DisplayName => User?.DisplayName ?? UserId;

    /// <summary>The resource key for this role. The words live in the shell.</summary>
    public string RoleKey => Role.Length == 0 ? string.Empty : $"role.{Role.ToLowerInvariant()}";
}

/// <summary>One list's settings, and who it is shared with.</summary>
public sealed record ListSettings
{
    [JsonPropertyName("listId")] public string ListId { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>
    /// What the list is for, which agents read as their instructions (task 2f92f769); null for none.
    /// </summary>
    [JsonPropertyName("description")] public string? Description { get; init; }

    [JsonPropertyName("ownerId")] public string? OwnerId { get; init; }

    /// <summary>The board this list belongs to, when it belongs to one.</summary>
    [JsonPropertyName("projectId")] public string? ProjectId { get; init; }

    /// <summary>The board's editable columns (task e5214fba); empty for a list with no board.</summary>
    [JsonPropertyName("statuses")] public IReadOnlyList<BoardStatus> Statuses { get; init; } = [];

    /// <summary>Which agent picks this list's tasks up; null for the account's default (task f44b4a0c).</summary>
    [JsonPropertyName("defaultAgentId")] public string? DefaultAgentId { get; init; }

    /// <summary><c>owner/name</c> of the repository a coding agent commits to; null for none.</summary>
    [JsonPropertyName("githubRepositoryId")] public string? GithubRepositoryId { get; init; }

    /// <summary>The colour every screen draws the list in (task 53780e75).</summary>
    [JsonPropertyName("color")] public string Color { get; init; } = "#3b82f6";

    /// <summary>The web's palette, offered as swatches.</summary>
    [JsonPropertyName("colorChoices")] public IReadOnlyList<string> ColorChoices { get; init; } = [];

    /// <summary><c>PRIVATE</c>, <c>SHARED</c> or <c>PUBLIC</c>; null when the server never said.</summary>
    [JsonPropertyName("privacy")] public string? Privacy { get; init; }

    /// <summary>The list's picture as stored (task 3a913e52); null for none. Where to draw it from is <c>listImage</c>.</summary>
    [JsonPropertyName("imageUrl")] public string? ImageUrl { get; init; }

    [JsonPropertyName("isFavorite")] public bool IsFavorite { get; init; }

    /// <summary>What a task added to this list starts as (task c4102c67).</summary>
    [JsonPropertyName("defaults")] public ListDefaults Defaults { get; init; } = new();

    /// <summary>What this list permits, which decides which of the defaults above it is offered (task 897e25c5).</summary>
    [JsonPropertyName("supports")] public ListSupports Supports { get; init; } = new();

    /// <summary>How long completed tasks stay in the default view (task abacbc78); null for the 24-hour default.</summary>
    [JsonPropertyName("recentlyCompletedWindow")] public RecentlyCompletedWindow? RecentlyCompletedWindow { get; init; }

    [JsonPropertyName("canManageMembers")] public bool CanManageMembers { get; init; }

    [JsonPropertyName("canManageList")] public bool CanManageList { get; init; }

    [JsonPropertyName("canDeleteList")] public bool CanDeleteList { get; init; }

    [JsonPropertyName("canLeave")] public bool CanLeave { get; init; }

    /// <summary>The owner is offered a handover where a member is offered Leave (Apple AITD-392).</summary>
    [JsonPropertyName("canTransferOwnership")] public bool CanTransferOwnership { get; init; }

    [JsonPropertyName("currentUserId")] public string? CurrentUserId { get; init; }

    [JsonPropertyName("members")] public IReadOnlyList<ListMember> Members { get; init; } = [];

    /// <summary>
    /// Everybody on the list, once each, in the Membership tab's two groups (task 4842c482).
    /// <see cref="Members"/> stays the list's own seats.
    /// </summary>
    [JsonPropertyName("roster")] public ListRoster? Roster { get; init; }
}

/// <summary>
/// Who is on a list: those there through its project, then those only on this list (task 4842c482,
/// astrid-web's PROJECT_MEMBERSHIP.md). The groups, the roles and what the reader may do are the core's.
/// </summary>
public sealed record ListRoster
{
    [JsonPropertyName("projectName")] public string? ProjectName { get; init; }

    [JsonPropertyName("fromProject")] public IReadOnlyList<RosterPerson> FromProject { get; init; } = [];

    [JsonPropertyName("onlyOnList")] public IReadOnlyList<RosterPerson> OnlyOnList { get; init; } = [];

    [JsonPropertyName("canAddToList")] public bool CanAddToList { get; init; }

    [JsonPropertyName("canAddToProject")] public bool CanAddToProject { get; init; }

    /// <summary>What Leave means for the reader: <c>list</c>, <c>project</c>, or null for neither.</summary>
    [JsonPropertyName("leave")] public string? Leave { get; init; }
}

/// <summary>One person on a list, and what the reader may do to them.</summary>
public sealed record RosterPerson
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = string.Empty;

    /// <summary>What they can do on this list: the higher of the two below.</summary>
    [JsonPropertyName("role")] public string? Role { get; init; }

    [JsonPropertyName("projectRole")] public string? ProjectRole { get; init; }

    /// <summary>The role of their own seat on this list, when they have one.</summary>
    [JsonPropertyName("listRole")] public string? ListRole { get; init; }

    /// <summary>Their own seat gives them more than the project does.</summary>
    [JsonPropertyName("adminOnList")] public bool AdminOnList { get; init; }

    [JsonPropertyName("listRoleChoices")] public IReadOnlyList<ListRoleChoice> ListRoleChoices { get; init; } = [];

    /// <summary>May the reader take them off this list? Never somebody here through the project.</summary>
    [JsonPropertyName("canRemove")] public bool CanRemove { get; init; }

    [JsonPropertyName("projectRoleChoices")] public IReadOnlyList<string> ProjectRoleChoices { get; init; } = [];

    [JsonPropertyName("canRemoveFromProject")] public bool CanRemoveFromProject { get; init; }

    /// <summary>The core leaves the address out where the reader may not see it.</summary>
    [JsonPropertyName("user")] public UserSummary? User { get; init; }

    [JsonPropertyName("initials")] public string Initials { get; init; } = string.Empty;
}

/// <summary>A role somebody can be given on one list, and the seat that gives it; null for no seat.</summary>
public sealed record ListRoleChoice
{
    [JsonPropertyName("role")] public string Role { get; init; } = string.Empty;

    [JsonPropertyName("seat")] public string? Seat { get; init; }
}

/// <summary>A project's people as <c>projectMembers</c> answers them, as far as this shell draws them.</summary>
public sealed record ProjectPeople
{
    [JsonPropertyName("projectId")] public string ProjectId { get; init; } = string.Empty;

    [JsonPropertyName("canManage")] public bool CanManage { get; init; }

    /// <summary>Not accepted yet; empty for a reader who may not manage the project.</summary>
    [JsonPropertyName("invitations")] public IReadOnlyList<ProjectInvitation> Invitations { get; init; } = [];
}

/// <summary>An invitation to a project, waiting to be accepted.</summary>
public sealed record ProjectInvitation
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("email")] public string Email { get; init; } = string.Empty;

    [JsonPropertyName("role")] public string Role { get; init; } = string.Empty;
}

/// <summary>Who gains and who loses access when a list changes project.</summary>
public sealed record AccessChange
{
    [JsonPropertyName("gains")] public IReadOnlyList<AccessPerson> Gains { get; init; } = [];

    [JsonPropertyName("loses")] public IReadOnlyList<AccessPerson> Loses { get; init; } = [];

    /// <summary>How many to name before counting the rest.</summary>
    [JsonPropertyName("namesShown")] public int NamesShown { get; init; }
}

public sealed record AccessPerson
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = string.Empty;

    [JsonPropertyName("user")] public UserSummary? User { get; init; }
}

/// <summary>What somebody going out of a project loses and keeps, by list.</summary>
public sealed record ProjectDeparture
{
    [JsonPropertyName("loses")] public IReadOnlyList<DepartureList> Loses { get; init; } = [];

    [JsonPropertyName("stillOnLists")] public IReadOnlyList<DepartureList> StillOnLists { get; init; } = [];

    /// <summary>Of those, the ones "Remove from those too" covers.</summary>
    [JsonPropertyName("alsoRemovable")] public IReadOnlyList<DepartureList> AlsoRemovable { get; init; } = [];

    [JsonPropertyName("notRemovable")] public IReadOnlyList<DepartureList> NotRemovable { get; init; } = [];
}

public sealed record DepartureList
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
}

/// <summary>
/// What a list permits, as the core answers it on both the task detail and the list settings
/// (task 897e25c5, astrid-web's GITHUB_PROJECTS_WHITELABEL §11.2).
/// </summary>
/// <remarks>
/// Every default here is the CLASSIC value, which is what makes a missing block safe: a core older
/// than these keys, or one that could not resolve a task's list, leaves every control exactly
/// where it was. The one key that defaults false is multiple assignees, because a classic list
/// holds at most one.
/// </remarks>
public sealed record ListSupports
{
    [JsonPropertyName("priority")] public bool Priority { get; init; } = true;

    [JsonPropertyName("dueDate")] public bool DueDate { get; init; } = true;

    [JsonPropertyName("comments")] public bool Comments { get; init; } = true;

    [JsonPropertyName("privateTasks")] public bool PrivateTasks { get; init; } = true;

    [JsonPropertyName("multipleAssignees")] public bool MultipleAssignees { get; init; }

    /// <summary><c>delete</c>, or <c>remove_from_list</c> where the item comes off a project and the issue stays.</summary>
    [JsonPropertyName("deleteTask")] public string DeleteTask { get; init; } = "delete";
}

/// <summary>What a list's coding-agent settings can be set to (task f44b4a0c).</summary>
public sealed record ListAgentOptions
{
    [JsonPropertyName("defaultAgentId")] public string? DefaultAgentId { get; init; }

    [JsonPropertyName("githubRepositoryId")] public string? GithubRepositoryId { get; init; }

    [JsonPropertyName("agents")] public IReadOnlyList<AgentChoice> Agents { get; init; } = [];

    [JsonPropertyName("repositories")] public IReadOnlyList<RepositoryChoice> Repositories { get; init; } = [];

    /// <summary>False means the repositories are empty because GitHub is not connected, not because there are none.</summary>
    [JsonPropertyName("githubConnected")] public bool GithubConnected { get; init; }
}

public sealed record AgentChoice
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
}

public sealed record RepositoryChoice
{
    [JsonPropertyName("fullName")] public string FullName { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
}

/// <summary>What the comment box's popup shows (task 3271a0c5).</summary>
public sealed record CommentSuggestions
{
    /// <summary>The trigger the caret is inside, or null when there is nothing to offer.</summary>
    [JsonPropertyName("trigger")] public SuggestionTrigger? Trigger { get; init; }

    [JsonPropertyName("items")] public IReadOnlyList<Suggestion> Items { get; init; } = [];
}

public sealed record SuggestionTrigger
{
    /// <summary><c>mention</c>, <c>list</c> or <c>task</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("start")] public int Start { get; init; }

    [JsonPropertyName("query")] public string Query { get; init; } = string.Empty;
}

/// <summary>One row of the comment box's popup.</summary>
public sealed record Suggestion
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("label")] public string Label { get; init; } = string.Empty;

    /// <summary>A person's email, a list's sharing, a task's first list.</summary>
    [JsonPropertyName("secondary")] public string? Secondary { get; init; }

    [JsonPropertyName("isAgent")] public bool IsAgent { get; init; }

    [JsonPropertyName("completed")] public bool Completed { get; init; }

    /// <summary>The sigil the row was typed with, for the glyph beside it.</summary>
    public string Sigil => Kind switch { "mention" => "@", "list" => "#", _ => "!" };

    public bool HasSecondary => !string.IsNullOrEmpty(Secondary);

    public override string ToString() => Label;
}

/// <summary>Where a chosen suggestion left the text and the caret.</summary>
public sealed record AppliedSuggestion
{
    [JsonPropertyName("text")] public string Text { get; init; } = string.Empty;

    [JsonPropertyName("caret")] public int Caret { get; init; }
}

/// <summary>One editable column of a board (task e5214fba).</summary>
public sealed record BoardStatus
{
    /// <summary>The role, which a task points at; kept across a rename.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>One of the three every board shares: renameable, but neither moved nor removed.</summary>
    [JsonPropertyName("isDefault")] public bool IsDefault { get; init; }

    public bool IsCustom => !IsDefault;
}

/// <summary>
/// A list's defaults for new tasks, as the list stores them (task c4102c67).
/// </summary>
public sealed record ListDefaults
{
    /// <summary>Null for the task's creator, <c>unassigned</c> for nobody, or a member's id.</summary>
    [JsonPropertyName("assigneeId")] public string? AssigneeId { get; init; }

    [JsonPropertyName("priority")] public int Priority { get; init; }

    /// <summary><c>never</c>, <c>daily</c>, <c>weekly</c>, <c>monthly</c>, <c>yearly</c> or <c>custom</c>.</summary>
    [JsonPropertyName("repeating")] public string Repeating { get; init; } = "never";

    /// <summary><c>none</c>, <c>today</c>, <c>tomorrow</c> or <c>next_week</c>.</summary>
    [JsonPropertyName("dueDate")] public string DueDate { get; init; } = "none";

    /// <summary><c>HH:MM</c>, or null for all day.</summary>
    [JsonPropertyName("dueTime")] public string? DueTime { get; init; }
}

/// <summary>
/// One row of one picker in a list's defaults editor (task 92830d81).
/// </summary>
public sealed record DefaultPick
{
    /// <summary>
    /// What choosing this stores. Null is a real choice rather than an absence: no priority is
    /// <c>"0"</c>, but all day is the <em>lack</em> of a time.
    /// </summary>
    [JsonPropertyName("value")] public string? Value { get; init; }

    /// <summary>
    /// The resource key for its label, or null when the value is its own label — an hour, which
    /// only the reader's clock can spell, so the shell formats it.
    /// </summary>
    [JsonPropertyName("key")] public string? Key { get; init; }

    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }
}

/// <summary>
/// What a list's defaults editor may offer, with the list's own defaults ticked — the core's
/// <c>listDefaultPicks</c> rule (task 92830d81).
/// </summary>
/// <remarks>
/// These four tables used to be written here, under a comment saying the core had no command for
/// them, while iOS and Android held their own copies. The rule is
/// <c>astrid_rules::rows::list_default_picks</c> and the fixture is
/// <c>contracts/fixtures/list-default-picks.json</c>.
/// </remarks>
public sealed record ListDefaultPicks
{
    [JsonPropertyName("priority")] public IReadOnlyList<DefaultPick> Priority { get; init; } = [];

    [JsonPropertyName("repeating")] public IReadOnlyList<DefaultPick> Repeating { get; init; } = [];

    [JsonPropertyName("dueDate")] public IReadOnlyList<DefaultPick> DueDate { get; init; } = [];

    /// <summary>All day first, then the hours offered, in clock order.</summary>
    [JsonPropertyName("dueTime")] public IReadOnlyList<DefaultPick> DueTime { get; init; } = [];
}

/// <summary>
/// How far back a list's "Recently completed" reaches (task abacbc78) — the core's
/// <c>RecentlyCompletedWindow</c>, one record for its four <c>kind</c>s with the unused fields null.
/// </summary>
/// <remarks>
/// <c>duration</c> carries <see cref="Amount"/> and <see cref="Unit"/>; <c>since-weekday</c>
/// <see cref="Weekday"/> (0 is Sunday); <c>since-day-of-month</c> <see cref="Day"/>;
/// <c>since-date</c> <see cref="Date"/>, as <c>YYYY-MM-DD</c>. Null on the list is the legacy
/// 24-hour default. The nulls are dropped when it is written back (<c>CommandJson.Options</c>).
/// </remarks>
public sealed record RecentlyCompletedWindow
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("amount")] public long? Amount { get; init; }

    /// <summary><c>hour</c>, <c>day</c>, <c>week</c> or <c>month</c>.</summary>
    [JsonPropertyName("unit")] public string? Unit { get; init; }

    [JsonPropertyName("weekday")] public long? Weekday { get; init; }

    [JsonPropertyName("day")] public long? Day { get; init; }

    [JsonPropertyName("date")] public string? Date { get; init; }
}

/// <summary>
/// What an empty list says — the core's <c>emptyState</c> answer (task 414a5c4c, astrid-core
/// ADEV-945). The default is the nameless line, which is what this shell said for every list
/// before it asked.
/// </summary>
public sealed record EmptyState
{
    /// <summary>The resource key to say: <c>empty.*</c>.</summary>
    [JsonPropertyName("messageKey")] public string MessageKey { get; init; } = "empty.default_no_name";

    /// <summary>The name <c>empty.default</c> says, when that is the key; otherwise null.</summary>
    [JsonPropertyName("listName")] public string? ListName { get; init; }

    /// <summary>What is drawn beside the words: <c>astrid</c>, the character, everywhere today.</summary>
    [JsonPropertyName("art")] public string Art { get; init; } = "astrid";

    /// <summary>Whether the add-a-task prompt stays under the words.</summary>
    [JsonPropertyName("showAddPrompt")] public bool ShowAddPrompt { get; init; } = true;
}

/// <summary>
/// What the add-task input shows and does on one surface — the core's <c>composer</c> answer
/// (task 1c84c554, astrid-core ADEV-943).
/// </summary>
/// <remarks>
/// The defaults are what this shell's box did before it asked: always drawn, the short prompt, and
/// staying put for the next title. So an answer that does not decode changes nothing.
/// </remarks>
public sealed record Composer
{
    /// <summary>Whether this reader may add here at all.</summary>
    [JsonPropertyName("canAdd")] public bool CanAdd { get; init; } = true;

    /// <summary>Cannot add, but may copy the list's tasks into their own: a public list.</summary>
    [JsonPropertyName("copyOnly")] public bool CopyOnly { get; init; }

    /// <summary><c>inline</c> or <c>fixedBottom</c>.</summary>
    [JsonPropertyName("placement")] public string Placement { get; init; } = "inline";

    /// <summary><c>oneColumn</c>, <c>twoColumn</c> or <c>threeColumn</c>.</summary>
    [JsonPropertyName("layout")] public string Layout { get; init; } = "twoColumn";

    [JsonPropertyName("placeholder")] public ComposerPrompt Placeholder { get; init; } = new();

    /// <summary>The options sheet's rows, in order: <c>list</c>, <c>who</c>, <c>priority</c>, <c>due</c>.</summary>
    [JsonPropertyName("rows")] public IReadOnlyList<ComposerRow> Rows { get; init; } = [];

    /// <summary><c>openTask</c> or <c>stay</c>.</summary>
    [JsonPropertyName("afterCreate")] public string AfterCreate { get; init; } = "stay";

    /// <summary>Which list's defaults a new task takes, and whether the picked list replaces it.</summary>
    [JsonPropertyName("defaults")] public ComposerDefaults Defaults { get; init; } = new();

    /// <summary>Whether the new task opens once it exists.</summary>
    public bool OpensCreatedTask => AfterCreate == "openTask";

    /// <summary>
    /// The <c>list</c> row's choices — the destinations this reader may add to — or null when the
    /// sheet has no such row: a list, or a project with one list to add to (task 6f248704).
    /// </summary>
    public IReadOnlyList<ListPick>? ListChoices => Rows.FirstOrDefault(row => row.Id == "list")?.Choices;
}

/// <summary>What a new task starts as — the composer's <c>defaults</c> (task 6f248704).</summary>
public sealed record ComposerDefaults
{
    /// <summary>The one list the task lands in, or null when it is chosen (or My Tasks).</summary>
    [JsonPropertyName("listId")] public string? ListId { get; init; }

    /// <summary>The board column's status role, on a column surface.</summary>
    [JsonPropertyName("statusRole")] public string? StatusRole { get; init; }

    /// <summary>The <c>list</c> row replaces <see cref="ListId"/>.</summary>
    [JsonPropertyName("followsPickedList")] public bool FollowsPickedList { get; init; }
}

/// <summary>The composer's prompt: a key, and the list's name for the prompt that names it.</summary>
public sealed record ComposerPrompt
{
    [JsonPropertyName("key")] public string Key { get; init; } = "tasks.addTaskShort";

    [JsonPropertyName("listName")] public string? ListName { get; init; }
}

/// <summary>One row of the composer's options sheet. Ids are stable.</summary>
public sealed record ComposerRow
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>The <c>list</c> row's choices; absent on the others.</summary>
    [JsonPropertyName("choices")] public IReadOnlyList<ListPick>? Choices { get; init; }
}

/// <summary>
/// One row of a list's Recently completed window picker — the core's <c>recentlyCompletedPicks</c>
/// rule (task abacbc78, astrid-core ADEV-577), web's presets in web's order.
/// </summary>
public sealed record RecentlyCompletedPick
{
    /// <summary>The resource key for its label.</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    /// <summary>
    /// What choosing it stores. Null for the default, which stores no window, and for "since a
    /// specific date", whose window the shell builds from the date it collects.
    /// </summary>
    [JsonPropertyName("window")] public RecentlyCompletedWindow? Window { get; init; }

    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }
}

/// <summary>
/// What a header's controls depend on — the input of the core's <c>surfaceHeader</c> rule (task
/// 4bb4201f, astrid-core ADEV-945/997).
/// </summary>
/// <remarks>
/// No <c>width</c>: this window has one layout, the core's <c>regular</c> (EXCEPTIONS.md X13). No
/// <c>featured</c>: the public catalogue is a screen of its own here, not this header.
/// </remarks>
public sealed record SurfaceHeaderInput
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = "surfaceHeader";

    /// <summary><c>list</c>, <c>systemList</c>, <c>savedView</c> or <c>project</c>.</summary>
    [JsonPropertyName("surface")] public string Surface { get; init; } = "list";

    /// <summary><c>list</c> or <c>board</c>.</summary>
    [JsonPropertyName("view")] public string View { get; init; } = "list";

    [JsonPropertyName("canManage")] public bool CanManage { get; init; }

    [JsonPropertyName("member")] public bool Member { get; init; }

    [JsonPropertyName("public")] public bool Public { get; init; }

    [JsonPropertyName("sidebarCollapsed")] public bool SidebarCollapsed { get; init; }

    /// <summary>The list's messages are not in their own pane beside it.</summary>
    [JsonPropertyName("chatPaneHidden")] public bool ChatPaneHidden { get; init; }

    [JsonPropertyName("hasBoard")] public bool HasBoard { get; init; }

    [JsonPropertyName("projectModeOffered")] public bool ProjectModeOffered { get; init; } = true;
}

/// <summary>One control of a header (task 4bb4201f). Ids are stable.</summary>
public sealed record HeaderControl
{
    /// <summary>
    /// <c>sidebarToggle</c>, <c>title</c>, <c>copy</c>, <c>viewSwitch</c>, <c>fullScreen</c>,
    /// <c>funnel</c> or <c>gear</c>.
    /// </summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>What it opens; null for the title.</summary>
    [JsonPropertyName("opens")] public string? Opens { get; init; }
}

/// <summary>
/// The board's Done-since menu and the week it counts in — the core's <c>viewOptions</c> rule
/// (task c8be8a46, astrid-core ADEV-1043), web's and iOS's periods in their order.
/// </summary>
public sealed record ViewOptions
{
    /// <summary>The first day of the week, <c>0</c> Sunday … <c>6</c> Saturday. Monday, everywhere.</summary>
    [JsonPropertyName("weekStart")] public long WeekStart { get; init; } = 1;

    /// <summary>The resource key for the menu's title.</summary>
    [JsonPropertyName("menuTitleKey")] public string MenuTitleKey { get; init; } = string.Empty;

    /// <summary>The periods, in menu order, the saved one ticked.</summary>
    [JsonPropertyName("doneSince")] public IReadOnlyList<DoneSincePick> DoneSince { get; init; } = [];
}

/// <summary>One row of the board's Done-since menu (task c8be8a46, astrid-core ADEV-1043).</summary>
public sealed record DoneSincePick
{
    /// <summary><c>today</c>, <c>this_week</c>, <c>this_month</c>, <c>this_year</c>, <c>date</c> or <c>all_time</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>The resource key for its label.</summary>
    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }

    /// <summary>
    /// The local day the period reaches back to, <c>YYYY-MM-DD</c>. Null for <c>date</c> (the
    /// person picks the day) and <c>all_time</c> (no start), and when no day was given.
    /// </summary>
    [JsonPropertyName("start")] public string? Start { get; init; }
}

/// <summary>
/// What a list's settings layout depends on — the input of the core's <c>listSettings</c> rule
/// (task 79a79fa2, astrid-core ADEV-528).
/// </summary>
public sealed record ListSettingsInput
{
    /// <summary><c>regular</c>, <c>savedFilter</c> or <c>status</c>.</summary>
    public string ListKind { get; init; } = "regular";

    public bool InProject { get; init; }

    /// <summary>Whether the list's project shows a board. The core ignores it outside a project.</summary>
    public bool HasBoard { get; init; }

    /// <summary>The permissions answer for this reader: without it, no Admin and no Project &amp; Agents.</summary>
    public bool CanEditSettings { get; init; }

    /// <summary>The platform's choice. Windows filters from its toolbar, as web does.</summary>
    public bool FiltersAsTab { get; init; }
}

/// <summary>
/// A list's settings as tabs, sections and rows, in the order every client draws them — the core's
/// <c>listSettings</c> rule (task 79a79fa2, astrid-core ADEV-528).
/// </summary>
/// <remarks>
/// No English comes back: every title is a <c>list_settings.*</c> catalog key that
/// <c>Strings.Get</c> says, and every row's <c>kind</c> is a control the shell knows how to draw.
/// </remarks>
public sealed record ListSettingsLayout
{
    [JsonPropertyName("tabs")] public IReadOnlyList<SettingsTab> Tabs { get; init; } = [];
}

/// <summary>One tab of a list's settings.</summary>
public sealed record SettingsTab
{
    /// <summary>Stable id the shell switches on, such as <c>admin</c>. Never shown.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    [JsonPropertyName("sections")] public IReadOnlyList<SettingsSection> Sections { get; init; } = [];
}

/// <summary>One section of a settings tab.</summary>
public sealed record SettingsSection
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>Null for a tab that is one editor, whose tab title already says it all.</summary>
    [JsonPropertyName("titleKey")] public string? TitleKey { get; init; }

    [JsonPropertyName("rows")] public IReadOnlyList<SettingsRow> Rows { get; init; } = [];
}

/// <summary>One row of a settings section.</summary>
public sealed record SettingsRow
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>
    /// <c>text</c>, <c>multilineText</c>, <c>image</c>, <c>color</c>, <c>toggle</c>, <c>picker</c>,
    /// <c>copyValue</c>, <c>action</c>, <c>destructiveAction</c> or <c>editor</c>.
    /// </summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>Null when the section's title already labels the row.</summary>
    [JsonPropertyName("titleKey")] public string? TitleKey { get; init; }

    /// <summary>What an editor must let the reader do, in the order it offers them.</summary>
    [JsonPropertyName("operations")] public IReadOnlyList<string> Operations { get; init; } = [];

    /// <summary>The fields an editor edits for each item, in order.</summary>
    [JsonPropertyName("fields")] public IReadOnlyList<string> Fields { get; init; } = [];
}

/// <summary>One column of a project board, and the cards in it.</summary>
public sealed record BoardColumn
{
    /// <summary>A status role, or one of the two virtual ids for Inbox and Done.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    /// <summary><c>inbox</c>, <c>status</c> or <c>done</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>How many cards the column holds, not how many crossed the boundary.</summary>
    [JsonPropertyName("total")] public int Total { get; init; }

    [JsonPropertyName("cards")] public IReadOnlyList<TaskRow> Cards { get; init; } = [];

    /// <summary>
    /// The catalog key of what the column says when it is empty (<c>board.empty.*</c>, astrid-core
    /// ADEV-221): chosen by the column's id and kind, never its name, so a rename keeps it.
    /// </summary>
    [JsonPropertyName("emptyMessageKey")] public string EmptyMessageKey { get; init; } = string.Empty;

    /// <summary>
    /// The local file of the empathy frame an empty column shows (astrid-core ADEV-347). Null for a
    /// column holding cards, and while the art is not in this installation's cache.
    /// </summary>
    [JsonPropertyName("emptyFramePath")] public string? EmptyFramePath { get; init; }

}

/// <summary>A project board.</summary>
public sealed record Board
{
    /// <summary>Null when the list belongs to no board.</summary>
    [JsonPropertyName("projectId")] public string? ProjectId { get; init; }

    [JsonPropertyName("columns")] public IReadOnlyList<BoardColumn> Columns { get; init; } = [];

    /// <summary>
    /// Whether the list's view, which the board's cards follow (D76), narrows the list (task
    /// 9d154e8d, core ADEV-738). False for a row of a project's multi-list board.
    /// </summary>
    [JsonPropertyName("isFiltered")] public bool IsFiltered { get; init; }
}

/// <summary>
/// Which lists a project's multi-list board draws as rows, and which could be added
/// (task f8b844dd; core AWTD-1676).
/// </summary>
/// <remarks>
/// <para>
/// The answer to <c>projectBoardRows</c> and to every <c>saveProjectBoardRows</c>, so a write
/// returns the new state and nothing has to be guessed at from what was sent.
/// </para>
/// <para>
/// <see cref="SavedListIds"/> and <see cref="RowListIds"/> are two different facts and the shell
/// needs both. The core is careful to distinguish nothing saved from an empty set, and a shell
/// that kept only the rows would collapse them: both draw no swimlanes, but one is a board waiting
/// to be set up and the other is one somebody emptied deliberately.
/// </para>
/// </remarks>
public sealed record ProjectBoardRowsAnswer
{
    [JsonPropertyName("projectId")] public string ProjectId { get; init; } = string.Empty;

    /// <summary>
    /// What the server holds — <c>null</c> when nothing has ever been saved for this person and
    /// project, which is why this is a nullable list rather than an empty one.
    /// </summary>
    [JsonPropertyName("savedListIds")]
    public IReadOnlyList<string>? SavedListIds { get; init; }

    /// <summary>The lists to draw as rows, in order: the core's <c>resolve</c>.</summary>
    [JsonPropertyName("rowListIds")] public IReadOnlyList<string> RowListIds { get; init; } = [];

    /// <summary>What "Add list" offers, already ordered by name.</summary>
    [JsonPropertyName("candidateListIds")]
    public IReadOnlyList<string> CandidateListIds { get; init; } = [];

    /// <summary>Whether another row would fit — the core's hundred-row ceiling.</summary>
    [JsonPropertyName("canAddRow")] public bool CanAddRow { get; init; }

    /// <summary>Whether this is the last answer rather than the server's, read offline.</summary>
    [JsonPropertyName("fromCache")] public bool FromCache { get; init; }
}

/// <summary>
/// The project view: a project opened like a list whose tasks are the tasks of its lists (core
/// ADEV-782, astrid-web spec PROJECT_VIEW.md; task d354ed6c).
/// </summary>
/// <remarks>
/// The arrangement is the core's: whether it is grouped by list, which tasks each group holds in
/// list order and in each column, and which list chips each task draws. The shell turns ids into
/// rows from <see cref="Rows"/> and draws.
/// </remarks>
public sealed record ProjectViewAnswer
{
    /// <summary><c>list</c> or <c>board</c>: what is saved, else the screen's default.</summary>
    [JsonPropertyName("viewMode")] public string ViewMode { get; init; } = "board";

    /// <summary>The sort in force; <c>list</c> groups by list.</summary>
    [JsonPropertyName("sortBy")] public string? SortBy { get; init; }

    /// <summary>Whether the groups are lists. A flat view has one group with no list.</summary>
    [JsonPropertyName("grouped")] public bool Grouped { get; init; }

    [JsonPropertyName("groups")] public IReadOnlyList<ProjectViewGroup> Groups { get; init; } = [];

    /// <summary>The list a task added with no group and no single-list filter goes to.</summary>
    [JsonPropertyName("defaultListId")] public string? DefaultListId { get; init; }

    /// <summary>Each drawn task's row once, in <c>rowsForList</c>'s shape.</summary>
    [JsonPropertyName("rows")] public IReadOnlyList<TaskRow> Rows { get; init; } = [];

    /// <summary>Whether the saved filters narrow the view.</summary>
    [JsonPropertyName("isFiltered")] public bool IsFiltered { get; init; }
}

/// <summary>A lane or a section of the project view: one list's tasks, or the flat view's all.</summary>
public sealed record ProjectViewGroup
{
    /// <summary>Null for the one group of a flat view.</summary>
    [JsonPropertyName("listId")] public string? ListId { get; init; }

    /// <summary>The group's tasks in list order.</summary>
    [JsonPropertyName("taskIds")] public IReadOnlyList<string> TaskIds { get; init; } = [];

    /// <summary>The group's cards on the project's columns, in board order.</summary>
    [JsonPropertyName("columns")] public IReadOnlyList<ProjectViewColumn> Columns { get; init; } = [];

    /// <summary>For each task, the list ids to draw as chips; a group drops its own list's.</summary>
    [JsonPropertyName("chips")]
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Chips { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>();
}

/// <summary>One column of one project-view group: the column and its cards' ids.</summary>
public sealed record ProjectViewColumn
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string Description { get; init; } = string.Empty;

    /// <summary><c>inbox</c>, <c>status</c> or <c>done</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("taskIds")] public IReadOnlyList<string> TaskIds { get; init; } = [];
}

/// <summary>One choice in the reminder picker, and the instant it means.</summary>
public sealed record ReminderPick
{
    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    /// <summary>The instant to store, or null for "no reminder".</summary>
    [JsonPropertyName("reminderTime")] public string? ReminderTime { get; init; }

    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }
}

/// <summary>The reminder picker's choices, and the one the task holds.</summary>
public sealed record ReminderOptions
{
    [JsonPropertyName("reminderTime")] public string? ReminderTime { get; init; }

    [JsonPropertyName("picks")] public IReadOnlyList<ReminderPick> Picks { get; init; } = [];
}

/// <summary>A task asking to be remembered.</summary>
public sealed record Reminder
{
    [JsonPropertyName("taskId")] public string TaskId { get; init; } = string.Empty;

    [JsonPropertyName("title")] public string Title { get; init; } = string.Empty;

    /// <summary>
    /// When the reminder was for — not "now", so a banner that waited can say what it waited for.
    /// </summary>
    [JsonPropertyName("reminderTime")] public string ReminderTime { get; init; } = string.Empty;

    [JsonPropertyName("dueDateTime")] public string? DueDateTime { get; init; }
}

/// <summary>What is outstanding.</summary>
public sealed record RemindersDue
{
    [JsonPropertyName("reminders")] public IReadOnlyList<Reminder> Reminders { get; init; } = [];
}

/// <summary>One fragment of a repeat's description: a key, and what it interpolates.</summary>
public sealed record SummaryPart
{
    /// <summary>A resource key. The core never returns words.</summary>
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    /// <summary>The number the key's plural form and its placeholder refer to.</summary>
    [JsonPropertyName("count")] public long? Count { get; init; }

    /// <summary>Weekdays as the wire spells them, for the shell to translate itself.</summary>
    [JsonPropertyName("values")] public IReadOnlyList<string> Values { get; init; } = [];

    [JsonPropertyName("date")] public string? Date { get; init; }
}

/// <summary>One choice in the repeat picker.</summary>
public sealed record RepeatPreset
{
    /// <summary>What to write back, as the wire spells it: <c>never</c>, <c>daily</c>, …</summary>
    [JsonPropertyName("value")] public string Value { get; init; } = string.Empty;

    [JsonPropertyName("titleKey")] public string TitleKey { get; init; } = string.Empty;

    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }
}

/// <summary>The repeat picker's rows, and how the current repeat reads.</summary>
public sealed record RepeatChoices
{
    [JsonPropertyName("repeating")] public string? Repeating { get; init; }

    [JsonPropertyName("repeatFrom")] public string? RepeatFrom { get; init; }

    [JsonPropertyName("presets")] public IReadOnlyList<RepeatPreset> Presets { get; init; } = [];

    [JsonPropertyName("summary")] public IReadOnlyList<SummaryPart> Summary { get; init; } = [];
}

/// <summary>One row of the assignee picker. A null <see cref="UserId"/> is "no one".</summary>
public sealed record AssigneeOption
{
    /// <summary>Null for the unassigned row.</summary>
    [JsonPropertyName("userId")] public string? UserId { get; init; }

    /// <summary>Null for the unassigned row, which the shell names from its resources.</summary>
    [JsonPropertyName("name")] public string? Name { get; init; }

    [JsonPropertyName("initials")] public string Initials { get; init; } = string.Empty;

    [JsonPropertyName("image")] public string? Image { get; init; }

    [JsonPropertyName("isCurrentUser")] public bool IsCurrentUser { get; init; }

    [JsonPropertyName("isAgent")] public bool IsAgent { get; init; }

    /// <summary>
    /// False for an agent with no connection, or a personal agent whose owner takes no work for it
    /// from this person: the row is drawn and cannot be picked (tasks 576681f3, 72241d08). True when
    /// the answer does not say.
    /// </summary>
    [JsonPropertyName("isAssignable")] public bool IsAssignable { get; init; } = true;

    /// <summary>The person's own record, which is where a personal agent's answer is.</summary>
    [JsonPropertyName("user")] public UserSummary? User { get; init; }

    /// <summary>Why this personal agent cannot be given work, or null (task 72241d08).</summary>
    [JsonIgnore]
    public UserAgentWords? Refusal => !IsAssignable && User?.Agent is { CanAssign: false } agent
        ? agent.Reason is { Key: not null } reason ? reason : new UserAgentWords { Key = "agents.personal.only_owner_no_name" }
        : null;

    /// <summary>
    /// The row cannot be picked for want of a connection, so it offers one. A refused agent does
    /// not: connecting it is its owner's business.
    /// </summary>
    [JsonIgnore] public bool NeedsConnection => !IsAssignable && Refusal is null;

    /// <summary>The kind's icon, for an agent.</summary>
    [JsonIgnore] public string? AgentImage => IsAgent ? Image : null;

    /// <summary>
    /// What a row that <see cref="NeedsConnection"/> says, in web's words: the link to the page
    /// where the agent gets a connection (task dc2985af).
    /// </summary>
    [JsonIgnore] public string UnassignableKey => "tasks.agent_connect_to_use";

    /// <summary>
    /// What to put on the row: the person's name, or the key the unassigned word lives under.
    /// </summary>
    /// <remarks>
    /// <c>assignee.unassigned</c> is the key both Apple clients use. The Mac passed its own English
    /// "No one" to the localiser as a key, no such key existed, and all twelve translations fell
    /// back to English — user-facing strings are a cross-platform contract, not a per-platform
    /// choice.
    /// </remarks>
    [JsonIgnore] public string TitleKey => Name ?? "assignee.unassigned";

    /// <summary>Its own glyph: "unassigned" is a state, not an empty person.</summary>
    [JsonIgnore] public string Glyph => UserId is null ? "\u2014" : Initials;
}

/// <summary>
/// What quick-add's leading control shows before anything is typed (task 8aa5732c).
/// </summary>
/// <remarks>
/// A preview of the task <c>createTask</c> would make: the core produced it from the same
/// <c>list_defaults</c> pass, so the control cannot show one thing and the created task be another.
/// The three states are read the same way a row's are — see <see cref="TaskRow.LeadingIsCheckbox"/>
/// — because they are the same rule, not a lookalike.
/// </remarks>
public sealed record QuickAddDefaults
{
    [JsonPropertyName("priority")] public int Priority { get; init; }

    [JsonPropertyName("assigneeId")] public string? AssigneeId { get; init; }

    [JsonPropertyName("leading")] public LeadingControl Leading { get; init; } = new();

    [JsonPropertyName("options")] public IReadOnlyList<AssigneeOption> Options { get; init; } = [];
}

/// <summary>The picker's rows, and which of them the task currently holds.</summary>
public sealed record AssigneeChoices
{
    [JsonPropertyName("assigneeId")] public string? AssigneeId { get; init; }

    [JsonPropertyName("options")] public IReadOnlyList<AssigneeOption> Options { get; init; } = [];
}

/// <summary>What the Outbox is holding, for the "not synced yet" indicator.</summary>
/// <remarks>
/// <see cref="Failed"/> and <see cref="HasUnsentWork"/> are two different states, not one fact and
/// its detail: the core's <c>has_unsent_work()</c> is <c>pending &gt; 0 || running &gt; 0</c>, so a
/// write the server refused is counted here and in nothing else. The window has to draw both or a
/// refused write disappears at the moment it starts needing a person (task 84e077ca).
/// </remarks>
public sealed record OutboxStats
{
    [JsonPropertyName("pending")] public int Pending { get; init; }

    [JsonPropertyName("running")] public int Running { get; init; }

    /// <summary>Writes the server refused for good. Retried with <c>retryDeadLetters</c>.</summary>
    [JsonPropertyName("failed")] public int Failed { get; init; }

    /// <summary>
    /// How many of <see cref="Failed"/> a <c>retryDeadLetters</c> would actually give another go
    /// (task 22e9bc7b).
    /// </summary>
    /// <remarks>
    /// Fewer than <see cref="Failed"/>, and sometimes zero while it is not: the core never replays
    /// a refused <c>deleteTask</c>, <c>deleteList</c> or <c>deleteComment</c> — a replayed delete
    /// removes what the person has since gone back to — nor anything refused more than a week ago,
    /// because a replayed full-field edit overwrites what changed elsewhere since. This is the
    /// number to put a retry beside; <see cref="Failed"/> is the number that were refused at all.
    /// </remarks>
    [JsonPropertyName("retryable")] public int Retryable { get; init; }

    [JsonPropertyName("hasUnsentWork")] public bool HasUnsentWork { get; init; }

    /// <summary>The five most recently refused, newest first.</summary>
    [JsonPropertyName("deadLetters")] public IReadOnlyList<DeadLetter> DeadLetters { get; init; } = [];
}

/// <summary>One write the server refused: what it was, and what it said.</summary>
/// <remarks>
/// The error is the server's own words and can be absent — the core sends <c>last_error</c> as it
/// has it, and an entry dead-lettered without one carries null.
/// </remarks>
public sealed record DeadLetter
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("error")] public string? Error { get; init; }
}

/// <summary>Whether the live stream is connected, asked once when the window opens.</summary>
/// <remarks>
/// The <c>stream</c> changes are edges, so they describe every transition and no starting point.
/// This is the starting point (task 1e4c959e).
/// </remarks>
public sealed record StreamState
{
    [JsonPropertyName("live")] public bool Live { get; init; }
}

/// <summary>How many refused writes were given another go (task 84e077ca).</summary>
public sealed record DeadLettersRevived
{
    [JsonPropertyName("revived")] public int Revived { get; init; }
}

/// <summary>
/// One block of a rendered description, comment or message, as <c>astrid_core::markdown</c>
/// renders it (task 11cfaf6d).
/// </summary>
/// <remarks>
/// One flat record for every kind rather than a class per kind: the shell switches on
/// <see cref="Kind"/> and reads the fields that kind carries — <c>paragraph</c> and
/// <c>heading</c> their <see cref="Inlines"/>, <c>code</c> its <see cref="Text"/>, <c>list</c>
/// its <see cref="Items"/>, <c>quote</c> its <see cref="Blocks"/>, <c>table</c> its
/// <see cref="Header"/> and <see cref="Rows"/>. A <c>rule</c> carries nothing.
/// </remarks>
public sealed record MarkdownBlock
{
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("inlines")] public IReadOnlyList<MarkdownInline> Inlines { get; init; } = [];

    /// <summary>A heading's level, 1 through 6.</summary>
    [JsonPropertyName("level")] public int Level { get; init; }

    /// <summary>A code block's language, when the fence named one.</summary>
    [JsonPropertyName("language")] public string? Language { get; init; }

    /// <summary>A code block's text.</summary>
    [JsonPropertyName("text")] public string Text { get; init; } = string.Empty;

    [JsonPropertyName("ordered")] public bool Ordered { get; init; }

    /// <summary>The first number of an ordered list.</summary>
    [JsonPropertyName("start")] public long Start { get; init; } = 1;

    [JsonPropertyName("items")] public IReadOnlyList<MarkdownListItem> Items { get; init; } = [];

    /// <summary>A quote's own blocks.</summary>
    [JsonPropertyName("blocks")] public IReadOnlyList<MarkdownBlock> Blocks { get; init; } = [];

    /// <summary>A table's column alignments: <c>left</c>, <c>center</c>, <c>right</c> or <c>none</c>.</summary>
    [JsonPropertyName("alignments")] public IReadOnlyList<string> Alignments { get; init; } = [];

    /// <summary>
    /// A table's column headings, or a trade-off grid's: the option column's heading first, then
    /// one per criterion.
    /// </summary>
    [JsonPropertyName("header")] public IReadOnlyList<IReadOnlyList<MarkdownInline>> Header { get; init; } = [];

    /// <summary>
    /// A table's rows, or a trade-off grid's options — the core sends both under this one key, in
    /// two shapes. See <see cref="MarkdownRow"/>.
    /// </summary>
    [JsonPropertyName("rows")] public IReadOnlyList<MarkdownRow> Rows { get; init; } = [];

    /// <summary>
    /// A trade-off grid's key: the label keys it shows, worst to best, each rating it uses once
    /// (task <c>cca2483d</c>). Empty for every other kind of block.
    /// </summary>
    [JsonPropertyName("key")] public IReadOnlyList<string> Key { get; init; } = [];
}

/// <summary>
/// One row of a table, or one option of a trade-off grid (task <c>cca2483d</c>).
/// </summary>
/// <remarks>
/// <para>
/// The core sends both under the block's <c>rows</c> key, in two shapes: a table's row is an
/// array of cells, and a grid's row is an object carrying the option's <c>name</c> and its
/// <c>cells</c>. One key cannot be two properties, so one type reads both and
/// <see cref="MarkdownRowConverter"/> tells them apart by the token it finds.
/// </para>
/// <para>
/// A table row's cells have no rating, so the drawing code can treat every row the same way and
/// ask about <see cref="MarkdownCell.Rating"/> only where a rating is possible.
/// </para>
/// </remarks>
[JsonConverter(typeof(MarkdownRowConverter))]
public sealed record MarkdownRow
{
    /// <summary>The option's name, for a trade-off grid. Null for a plain table row.</summary>
    /// <remarks>
    /// The writer's own marker — the "A." of "A. Lisbon" — has already been dropped by the core,
    /// because the number a row is drawn with comes from its position rather than from what the
    /// writer typed.
    /// </remarks>
    public IReadOnlyList<MarkdownInline>? Name { get; init; }

    /// <summary>The row's cells, left to right, the option column excluded.</summary>
    public IReadOnlyList<MarkdownCell> Cells { get; init; } = [];
}

/// <summary>One cell of a table or a trade-off grid (task <c>cca2483d</c>).</summary>
public sealed record MarkdownCell
{
    /// <summary>
    /// <c>veryPoor</c>, <c>poor</c>, <c>mixed</c>, <c>good</c> or <c>veryGood</c>; null for a cell
    /// with no rating, and for every cell of a plain table.
    /// </summary>
    /// <remarks>
    /// Null means the option has nothing recorded against this criterion, which is not the same as
    /// a rated cell whose reason happens to be empty — so the two are drawn differently.
    /// </remarks>
    [JsonPropertyName("rating")] public string? Rating { get; init; }

    /// <summary>The cell's text. A cell with only a rating already carries its word here.</summary>
    [JsonPropertyName("inlines")] public IReadOnlyList<MarkdownInline> Inlines { get; init; } = [];
}

/// <summary>
/// Reads a <see cref="MarkdownRow"/> from either of the two shapes the <c>rows</c> key carries
/// (task <c>cca2483d</c>).
/// </summary>
/// <remarks>
/// An array is a plain table's row, each element being one cell's inlines; an object is a grid's
/// option. Anything else is a shape this client does not know, and is read as an empty row rather
/// than thrown on — a block kind added to the core later should cost the paragraph around it
/// nothing, which is exactly the failure this task was filed for.
/// </remarks>
public sealed class MarkdownRowConverter : JsonConverter<MarkdownRow>
{
    public override MarkdownRow Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Array)
        {
            var tableCells = root
                .EnumerateArray()
                .Select(cell => new MarkdownCell
                {
                    Inlines = cell.Deserialize<IReadOnlyList<MarkdownInline>>(options) ?? [],
                })
                .ToList();
            return new MarkdownRow { Cells = tableCells };
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return new MarkdownRow();
        }

        return new MarkdownRow
        {
            Name = root.TryGetProperty("name", out var name)
                ? name.Deserialize<IReadOnlyList<MarkdownInline>>(options)
                : null,
            Cells = root.TryGetProperty("cells", out var cells)
                ? cells.Deserialize<IReadOnlyList<MarkdownCell>>(options) ?? []
                : [],
        };
    }

    /// <summary>
    /// Written in the grid's shape, which is the only one anything here writes: these models are
    /// read from the core, and a round trip is a test asking whether what it read survives.
    /// </summary>
    public override void Write(Utf8JsonWriter writer, MarkdownRow value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        if (value.Name is not null)
        {
            writer.WritePropertyName("name");
            JsonSerializer.Serialize(writer, value.Name, options);
        }
        writer.WritePropertyName("cells");
        JsonSerializer.Serialize(writer, value.Cells, options);
        writer.WriteEndObject();
    }
}

/// <summary>One item of a rendered list.</summary>
public sealed record MarkdownListItem
{
    /// <summary>Set for a task-list item; null for an ordinary one.</summary>
    [JsonPropertyName("checked")] public bool? Checked { get; init; }

    [JsonPropertyName("blocks")] public IReadOnlyList<MarkdownBlock> Blocks { get; init; } = [];
}

/// <summary>One run of a rendered block: text in a style, a reference pill, or a line break.</summary>
public sealed record MarkdownInline
{
    /// <summary><c>text</c>, <c>reference</c> or <c>lineBreak</c>.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    [JsonPropertyName("text")] public string Text { get; init; } = string.Empty;

    [JsonPropertyName("bold")] public bool Bold { get; init; }

    [JsonPropertyName("italic")] public bool Italic { get; init; }

    [JsonPropertyName("strike")] public bool Strike { get; init; }

    /// <summary>An inline code span.</summary>
    [JsonPropertyName("code")] public bool Code { get; init; }

    /// <summary>Where the run goes when clicked, when the core kept an address for it.</summary>
    [JsonPropertyName("link")] public string? Link { get; init; }

    /// <summary>A pill's kind: <c>user</c>, <c>list</c> or <c>task</c>.</summary>
    [JsonPropertyName("reference")] public string? Reference { get; init; }

    /// <summary>A pill's label — the name as it was typed.</summary>
    [JsonPropertyName("label")] public string Label { get; init; } = string.Empty;

    /// <summary>A pill's id.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;
}

/// <summary>Reading a response into one of the shapes above.</summary>
public static class ResponseReader
{
    public static IReadOnlyList<T> ReadArray<T>(this AstridResponse response)
    {
        if (!response.Ok || response.Value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        return response.Value.Deserialize<List<T>>(CommandJson.Options) ?? [];
    }

    public static T? Read<T>(this AstridResponse response) where T : class
        => response.Ok ? response.ValueAs<T>() : null;

    /// <summary>
    /// A value that is an object of numbers keyed by id — the core's counts per list.
    /// </summary>
    /// <remarks>
    /// Empty for anything else, including a failure: a caller that wants to tell "nothing to
    /// count" from "could not count" asks <see cref="AstridResponse.Ok"/> first.
    /// </remarks>
    public static IReadOnlyDictionary<string, int> ReadCounts(this AstridResponse response)
    {
        if (!response.Ok || response.Value.ValueKind != JsonValueKind.Object)
        {
            return new Dictionary<string, int>(StringComparer.Ordinal);
        }
        return response.Value.Deserialize<Dictionary<string, int>>(CommandJson.Options)
            ?? new Dictionary<string, int>(StringComparer.Ordinal);
    }
}

/// <summary>
/// What one step of the editing session asks the shell to do (PRODUCT_CONTRACT.md §6): which
/// editor is open now, and which one — if any — to commit or to revert.
/// </summary>
public sealed record EditingTransition
{
    [JsonPropertyName("active")] public string? Active { get; init; }

    [JsonPropertyName("commit")] public string? Commit { get; init; }

    [JsonPropertyName("cancel")] public string? Cancel { get; init; }
}

/// <summary>Where a list's picture can be drawn from (task 3a913e52).</summary>
public sealed record ListImage
{
    /// <summary>A local path when the core fetched a secure file into its cache, otherwise an absolute address.</summary>
    [JsonPropertyName("source")] public string Source { get; init; } = string.Empty;

    [JsonPropertyName("isLocal")] public bool IsLocal { get; init; }
}

/// <summary>One of the public lists anybody may browse and copy (task f6bc59e8).</summary>
public sealed record PublicListSummary
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("description")] public string? Description { get; init; }

    [JsonPropertyName("color")] public string? Color { get; init; }

    [JsonPropertyName("imageUrl")] public string? ImageUrl { get; init; }

    [JsonPropertyName("owner")] public PublicListOwner? Owner { get; init; }

    [JsonPropertyName("taskCount")] public int TaskCount { get; init; }

    [JsonPropertyName("memberCount")] public int MemberCount { get; init; }

    /// <summary>Whose it is, by name or, failing that, address.</summary>
    public string OwnerName => Owner?.Name is { Length: > 0 } name ? name : Owner?.Email ?? string.Empty;
}

/// <summary>
/// One public list opened by its id, and what the reader may do in it (core task c5f7d870, read
/// here for task 6fc92134).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CanAddTask"/> and <see cref="CanComment"/> are <em>read</em>, never worked out from
/// <c>publicListType</c>: that rule lives in the core and is pinned by
/// <c>contracts/fixtures/permissions.json</c>, and answering it in <c>app/</c> would be the one
/// kind of logic the shell does not hold.
/// </para>
/// <para>
/// <see cref="List"/> stays as JSON as well as being read into a <see cref="ListSummary"/>,
/// because it has to go back to the core unchanged for <c>featuredRows</c> — the core has not
/// cached this list, so the shell is the only thing holding it, and a round trip through a model
/// that knows a dozen of its thirty fields would quietly drop the rest.
/// </para>
/// </remarks>
public sealed record OpenedPublicList
{
    [JsonPropertyName("list")] public JsonElement List { get; init; }

    /// <summary>What this reader is to the list — <c>viewer</c> for a stranger.</summary>
    [JsonPropertyName("role")] public string? Role { get; init; }

    /// <summary>Whether this reader may file a task in it. False for a <c>copy_only</c> list.</summary>
    [JsonPropertyName("canAddTask")] public bool CanAddTask { get; init; }

    [JsonPropertyName("canComment")] public bool CanComment { get; init; }

    /// <summary>The list as the shell draws it. Empty if the core answered without one.</summary>
    public ListSummary Summary => List.ValueKind == JsonValueKind.Object
        ? List.Deserialize<ListSummary>(CommandJson.Options) ?? new ListSummary()
        : new ListSummary();
}

/// <summary>Who a public list belongs to.</summary>
public sealed record PublicListOwner
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string? Name { get; init; }

    [JsonPropertyName("email")] public string? Email { get; init; }
}

/// <summary>The agents that could power @astrid, and which one does (task 810e1876).</summary>
public sealed record AstridModelChoices
{
    [JsonPropertyName("options")] public IReadOnlyList<AstridModelOption> Options { get; init; } = [];

    /// <summary>The chosen agent's id; null leaves the server to pick.</summary>
    [JsonPropertyName("selected")] public string? Selected { get; init; }
}

/// <summary>One agent that could power @astrid.</summary>
public sealed record AstridModelOption
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    [JsonPropertyName("service")] public string Service { get; init; } = string.Empty;

    /// <summary>The service as the web labels it, for the "Powered by" line.</summary>
    [JsonPropertyName("serviceLabel")] public string ServiceLabel { get; init; } = string.Empty;

    [JsonPropertyName("isSelected")] public bool IsSelected { get; init; }
}

/// <summary>
/// What the Transfer control may offer right now: <c>available</c> with the people, <c>noEligibleOwners</c>,
/// <c>notPermitted</c>, or <c>unavailable</c> — the route not deployed, or the network gone.
/// </summary>
public sealed record TransferAvailability
{
    [JsonPropertyName("availability")] public string Availability { get; init; } = "unavailable";

    [JsonPropertyName("owners")] public IReadOnlyList<UserSummary> Owners { get; init; } = [];
}

/// <summary>
/// A rectangle in the window's coordinates, y increasing downward (task eb2684bb).
/// </summary>
/// <remarks>
/// Logical pixels, already divided by the scale factor. Deliberately not WinUI's <c>Rect</c>: this
/// assembly is the bindings and has no XAML reference, and the two are the same four numbers.
/// </remarks>
public sealed record CalloutRect(
    [property: JsonPropertyName("left")] double Left,
    [property: JsonPropertyName("top")] double Top,
    [property: JsonPropertyName("width")] double Width,
    [property: JsonPropertyName("height")] double Height);

/// <summary>
/// Where the core says a task callout goes, and where its arrow points (task eb2684bb).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Left"/>, <see cref="Top"/>, <see cref="Width"/> and <see cref="Height"/> are the
/// callout's own box, already clamped into the viewport — a callout allowed to hang off the window
/// is one the reader cannot finish, which is worse than one overlapping the column it came from.
/// </para>
/// <para>
/// <see cref="ArrowOffset"/> is how far DOWN the anchored edge to draw the arrow, measured from
/// <see cref="Top"/>. It points at the ROW's middle wherever the callout ended up, which after
/// clamping is usually not the callout's own middle — drawing the arrow at the midpoint is the
/// mistake the rule exists to stop.
/// </para>
/// </remarks>
public sealed record CalloutPlacement
{
    /// <summary><c>left</c> or <c>right</c> — which side of the anchor it opened on.</summary>
    [JsonPropertyName("side")]
    public string Side { get; init; } = "right";

    [JsonPropertyName("left")]
    public double Left { get; init; }

    [JsonPropertyName("top")]
    public double Top { get; init; }

    [JsonPropertyName("width")]
    public double Width { get; init; }

    [JsonPropertyName("height")]
    public double Height { get; init; }

    [JsonPropertyName("arrowOffset")]
    public double ArrowOffset { get; init; }

    /// <summary>Whether the callout opened to the left of its anchor.</summary>
    /// <remarks>
    /// The arrow is on the side facing the anchor, so this is what decides which edge it is drawn
    /// on. A string comparison spelled once here rather than at each call site.
    /// </remarks>
    [JsonIgnore]
    public bool OpensLeft => Side == "left";
}

/// <summary>
/// A board's goals and guardrails: what <c>getProjectGoals</c> and <c>getListGoals</c> answer
/// (core ADEV-187, web ADEV-179).
/// </summary>
/// <remarks>
/// Both lists empty means draw nothing. <see cref="ProjectId"/> is null for a list on no board.
/// <see cref="CanEdit"/> is the server's answer (owner or admin, and not an agent); this shell
/// offers the editor on it and decides nothing else.
/// </remarks>
public sealed record ProjectGoals
{
    [JsonPropertyName("listId")] public string? ListId { get; init; }

    [JsonPropertyName("projectId")] public string? ProjectId { get; init; }

    [JsonPropertyName("projectName")] public string? ProjectName { get; init; }

    [JsonPropertyName("goals")] public IReadOnlyList<Goal> Goals { get; init; } = [];

    [JsonPropertyName("guardrails")] public IReadOnlyList<Guardrail> Guardrails { get; init; } = [];

    [JsonPropertyName("canEdit")] public bool CanEdit { get; init; }
}

/// <summary>One goal, as the server answers it: a statement, and optionally how it is measured.</summary>
public sealed record Goal
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("statement")] public string Statement { get; init; } = string.Empty;

    /// <summary>What is measured, e.g. "IRR".</summary>
    [JsonPropertyName("measure")] public string? Measure { get; init; }

    /// <summary>Where it should get to, e.g. "8%".</summary>
    [JsonPropertyName("target")] public string? Target { get; init; }

    /// <summary>Where it is now, e.g. "6.1%".</summary>
    [JsonPropertyName("current")] public string? Current { get; init; }

    /// <summary>The day the target should be hit, <c>YYYY-MM-DD</c> (web ADEV-359, core ADEV-588).</summary>
    [JsonPropertyName("targetDate")] public string? TargetDate { get; init; }

    /// <summary>The typed number behind the free text; null on a prose goal (core <c>GoalMetric</c>).</summary>
    [JsonPropertyName("metric")] public GoalMetric? Metric { get; init; }
}

/// <summary>
/// A goal's measure as numbers (core <c>GoalMetric</c>, web ADEV-270). <c>current</c>,
/// <c>measuredAt</c> and <c>state</c> are the server's; an editor sends the block back whole.
/// </summary>
public sealed record GoalMetric
{
    [JsonPropertyName("unit")] public string? Unit { get; init; }

    /// <summary><c>up</c> or <c>down</c>: which way is better. Required on the wire, so never null.</summary>
    [JsonPropertyName("direction")] public string Direction { get; init; } = "up";

    [JsonPropertyName("target")] public double? Target { get; init; }

    [JsonPropertyName("baseline")] public double? Baseline { get; init; }

    [JsonPropertyName("current")] public double? Current { get; init; }

    [JsonPropertyName("measuredAt")] public string? MeasuredAt { get; init; }

    [JsonPropertyName("source")] public MetricSource? Source { get; init; }

    [JsonPropertyName("staleAfterHours")] public double? StaleAfterHours { get; init; }

    [JsonPropertyName("state")] public string? State { get; init; }
}

/// <summary>Where a goal's or a guardrail's number is read from: a connector and the metric's key.</summary>
public sealed record MetricSource(string ConnectorId, string MetricKey)
{
    [JsonPropertyName("connectorId")] public string ConnectorId { get; init; } = ConnectorId;

    [JsonPropertyName("metricKey")] public string MetricKey { get; init; } = MetricKey;
}

/// <summary>One guardrail: what must not happen, and whether a person or a program checks it.</summary>
public sealed record Guardrail
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("statement")] public string Statement { get; init; } = string.Empty;

    /// <summary><c>stated</c> (people and agents judge it) or <c>enforced</c> (a program checks it).</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = "stated";

    /// <summary>
    /// What a program evaluates for an enforced guardrail, kept as the server sent it so a save
    /// sends it back (task a2174b80).
    /// </summary>
    [JsonPropertyName("check")] public JsonElement? Check { get; init; }

    [JsonIgnore] public bool IsEnforced => Kind == "enforced";
}

// ── A project's connected services and how its ideas are judged (core ADEV-590, task 39457485) ──

/// <summary>A project's connectors, as <c>getProjectConnectors</c> and a remove answer them.</summary>
public sealed record ProjectConnectors
{
    [JsonPropertyName("projectId")] public string ProjectId { get; init; } = string.Empty;

    [JsonPropertyName("connectors")] public IReadOnlyList<Connector> Connectors { get; init; } = [];
}

/// <summary>One connector to an outside service. It never carries its credential.</summary>
public sealed record Connector
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("projectId")] public string ProjectId { get; init; } = string.Empty;

    /// <summary><c>metric</c>, <c>experiment</c> or <c>estimator</c>, as the server sent it.</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>A service the deployment defines, or <c>custom</c>.</summary>
    [JsonPropertyName("serviceKey")] public string ServiceKey { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;

    /// <summary>Only a custom connector has one.</summary>
    [JsonPropertyName("endpointUrl")] public string? EndpointUrl { get; init; }

    /// <summary>A credential is stored. The credential itself is never returned.</summary>
    [JsonPropertyName("hasCredential")] public bool HasCredential { get; init; }

    /// <summary>How the last call went — <c>ok</c>, <c>error</c>, or not yet called — as the server words it.</summary>
    [JsonPropertyName("state")] public string State { get; init; } = string.Empty;

    [JsonPropertyName("lastOkAt")] public string? LastOkAt { get; init; }

    /// <summary>Why the last call failed, in the server's words.</summary>
    [JsonPropertyName("lastError")] public string? LastError { get; init; }

    [JsonPropertyName("createdAt")] public string? CreatedAt { get; init; }

    /// <summary>What reads this source. Only the list read fills it.</summary>
    [JsonPropertyName("usedBy")] public ConnectorUsage? UsedBy { get; init; }

    /// <summary>The last call to the service worked.</summary>
    [JsonIgnore] public bool IsOk => State == "ok";

    /// <summary>The last call to the service failed; <see cref="LastError"/> says why.</summary>
    [JsonIgnore] public bool IsFailing => State == "error";
}

/// <summary>How many goals, enforced guardrails and task experiments read one connector.</summary>
public sealed record ConnectorUsage
{
    [JsonPropertyName("goals")] public int Goals { get; init; }

    [JsonPropertyName("guardrails")] public int Guardrails { get; init; }

    [JsonPropertyName("tasks")] public int Tasks { get; init; }
}

/// <summary>
/// What a test answers. A service that did not answer is <see cref="Ok"/> false with the reason in
/// <see cref="Error"/>: the request worked, so it is not a failed command.
/// </summary>
public sealed record ConnectorTest
{
    [JsonPropertyName("ok")] public bool Ok { get; init; }

    [JsonPropertyName("error")] public string? Error { get; init; }

    [JsonPropertyName("reading")] public ConnectorReading? Reading { get; init; }

    /// <summary>The connector with this call recorded on it.</summary>
    [JsonPropertyName("connector")] public Connector Connector { get; init; } = new();
}

/// <summary>A reading a test asked for with a metric key.</summary>
public sealed record ConnectorReading
{
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    [JsonPropertyName("status")] public string Status { get; init; } = string.Empty;

    [JsonPropertyName("value")] public double? Value { get; init; }

    [JsonPropertyName("unit")] public string? Unit { get; init; }

    [JsonPropertyName("at")] public string? At { get; init; }
}

/// <summary>
/// A list's orchestration policy: both stored layers and the one agents on the list run under.
/// </summary>
/// <remarks>
/// The layers are kept as the server sent them. Their shape is <c>astrid_rules::orchestration</c>'s;
/// list settings' agent policy reads and edits the <c>autonomy</c> keys of <see cref="List"/> and
/// <see cref="Effective"/> (task 995db69f); "How ideas are judged" reads the <c>tradeoff</c> keys
/// of <see cref="Project"/> and <see cref="Effective"/> (task e45ff066).
/// </remarks>
public sealed record ListOrchestrationPolicy
{
    [JsonPropertyName("listId")] public string ListId { get; init; } = string.Empty;

    /// <summary>Null for a list in no project.</summary>
    [JsonPropertyName("projectId")] public string? ProjectId { get; init; }

    /// <summary>The list's own override; null inherits everything.</summary>
    [JsonPropertyName("list")] public JsonElement? List { get; init; }

    /// <summary>The project's override; null is the default, or no project.</summary>
    [JsonPropertyName("project")] public JsonElement? Project { get; init; }

    /// <summary>The default, then the project's layer, then the list's — the server's resolution.</summary>
    [JsonPropertyName("effective")] public JsonElement Effective { get; init; }

    /// <summary>
    /// What the Autonomy control shows for <see cref="Effective"/>: <c>person</c>, <c>ask</c>,
    /// <c>own</c>, or <c>custom</c> when the nine values match none. Derived by the core
    /// (<c>preset_of</c>, ADEV-593), never worked out here.
    /// </summary>
    [JsonPropertyName("preset")] public string Preset { get; init; } = "custom";

    /// <summary>
    /// The default then the project's layer, before the list's (core ADEV-597). Derived by the
    /// core, never read from the server.
    /// </summary>
    [JsonPropertyName("projectEffective")] public JsonElement ProjectEffective { get; init; }

    /// <summary>
    /// What the project's own Autonomy picker shows: the preset of <see cref="ProjectEffective"/>
    /// (core ADEV-599, task 52979461). Derived by the core.
    /// </summary>
    [JsonPropertyName("projectPreset")] public string ProjectPreset { get; init; } = "custom";

    /// <summary>What an unset field of each layer falls back to (core ADEV-599, task 52979461).</summary>
    [JsonPropertyName("inherited")] public InheritedPolicies Inherited { get; init; } = new();

    /// <summary>Which engine resolved it on the server.</summary>
    [JsonPropertyName("engine")] public string Engine { get; init; } = string.Empty;

    [JsonPropertyName("canEdit")] public PolicyCanEdit CanEdit { get; init; } = new();

    /// <summary>The project's <c>tradeoff</c> layer, or null when the project states none.</summary>
    [JsonIgnore]
    public JsonElement? ProjectTradeoff =>
        Project is { ValueKind: JsonValueKind.Object } project
        && project.TryGetProperty("tradeoff", out var tradeoff)
        && tradeoff.ValueKind == JsonValueKind.Object
            ? tradeoff
            : null;
}

/// <summary>
/// The policy a layer's unset field falls back to (core ADEV-599): the project's is the default,
/// the list's is the project's layer over the default. Both whole policies, in the shape of
/// <see cref="ListOrchestrationPolicy.Effective"/>.
/// </summary>
public sealed record InheritedPolicies
{
    [JsonPropertyName("project")] public JsonElement Project { get; init; }

    [JsonPropertyName("list")] public JsonElement List { get; init; }
}

/// <summary>Who may change which layer of a list's policy, as the server decides for this caller.</summary>
public sealed record PolicyCanEdit
{
    [JsonPropertyName("list")] public bool List { get; init; }

    [JsonPropertyName("project")] public bool Project { get; init; }
}

/// <summary>A project's policy after a trade-off save: its layer and its layer over the default.</summary>
public sealed record ProjectOrchestrationPolicy
{
    [JsonPropertyName("projectId")] public string ProjectId { get; init; } = string.Empty;

    [JsonPropertyName("project")] public JsonElement? Project { get; init; }

    [JsonPropertyName("effective")] public JsonElement Effective { get; init; }

    /// <summary>The Autonomy preset <see cref="Effective"/> shows, as the core derives it (ADEV-593).</summary>
    [JsonPropertyName("preset")] public string Preset { get; init; } = "custom";

    [JsonPropertyName("engine")] public string Engine { get; init; } = string.Empty;

    [JsonPropertyName("canEdit")] public bool CanEdit { get; init; }
}

/// <summary>
/// What a project may connect, by kind — the rules door's <c>projectSourceOffering</c> over the
/// capabilities' <c>goalSignals</c>.
/// </summary>
public sealed record SourcesOffering
{
    [JsonPropertyName("metric")] public IReadOnlyList<SourceService> Metric { get; init; } = [];

    [JsonPropertyName("experiment")] public IReadOnlyList<SourceService> Experiment { get; init; } = [];

    [JsonPropertyName("estimator")] public IReadOnlyList<SourceService> Estimator { get; init; } = [];

    [JsonPropertyName("customEndpoints")] public bool CustomEndpoints { get; init; }
}

/// <summary>
/// What connecting a service asks for — the rules door's <c>projectSourceConnectFields</c>:
/// <c>endpointUrl</c> and <c>credential</c> are the field names.
/// </summary>
public sealed record ConnectFields
{
    /// <summary>Fields that must be filled before connecting.</summary>
    [JsonPropertyName("required")] public IReadOnlyList<string> Required { get; init; } = [];

    /// <summary>Fields that may be left empty. A credential is sent once and never read back.</summary>
    [JsonPropertyName("optional")] public IReadOnlyList<string> Optional { get; init; } = [];
}

/// <summary>
/// The selected tasks — <c>astrid_rules::selection::Selection</c> (task ea9b2075, ADEV-696).
/// </summary>
/// <remarks>
/// By task id, so a re-sort changes nothing. <see cref="Focus"/> is the task last selected, which
/// the detail pane keeps showing; <see cref="Anchor"/> is where a Shift range measures from.
/// </remarks>
public sealed record SelectionState
{
    [JsonPropertyName("ids")] public IReadOnlyList<string> Ids { get; init; } = [];

    [JsonPropertyName("anchor")] public string? Anchor { get; init; }

    [JsonPropertyName("focus")] public string? Focus { get; init; }

    public static SelectionState Only(string id) => new() { Ids = [id], Anchor = id, Focus = id };
}

/// <summary>What <c>applySelection</c> did: which tasks it reached, which it skipped and why.</summary>
public sealed record SelectionOutcome
{
    [JsonPropertyName("applied")] public IReadOnlyList<string> Applied { get; init; } = [];

    [JsonPropertyName("skipped")] public IReadOnlyList<SelectionSkip> Skipped { get; init; } = [];

    [JsonPropertyName("failed")] public IReadOnlyList<SelectionFailure> Failed { get; init; } = [];

    /// <summary>The data for the one line that says what was skipped; null when nothing was.</summary>
    [JsonPropertyName("notice")] public SelectionNotice? Notice { get; init; }
}

/// <summary>A task an action skipped: <c>cannotEdit</c>, <c>needsWaitCondition</c> or <c>notFound</c>.</summary>
public sealed record SelectionSkip
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    [JsonPropertyName("reason")] public string Reason { get; init; } = string.Empty;
}

/// <summary>A write the server refused for one task; the others still went.</summary>
public sealed record SelectionFailure
{
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;
}

/// <summary>How many were skipped, and how many for each reason, in the core's order.</summary>
public sealed record SelectionNotice
{
    [JsonPropertyName("skipped")] public int Skipped { get; init; }

    [JsonPropertyName("reasons")] public IReadOnlyList<SkipReasonCount> Reasons { get; init; } = [];
}

public sealed record SkipReasonCount
{
    [JsonPropertyName("reason")] public string Reason { get; init; } = string.Empty;

    [JsonPropertyName("count")] public int Count { get; init; }
}

/// <summary>A service a source may be connected to, as the server names it.</summary>
public sealed record SourceService
{
    [JsonPropertyName("key")] public string Key { get; init; } = string.Empty;

    [JsonPropertyName("name")] public string Name { get; init; } = string.Empty;
}
