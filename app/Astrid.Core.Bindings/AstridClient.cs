using System.Runtime.InteropServices;
using System.Text.Json;

namespace Astrid.Core.Bindings;

/// <summary>
/// The core, as something C# can hold: send a command, await an answer.
/// </summary>
/// <remarks>
/// <para>
/// This is the only type the rest of the app uses. It has no pointers in its surface and every
/// call is awaitable, so a view model never blocks the UI thread on a command that might need the
/// network.
/// </para>
/// <para>
/// <b>The callback lifetime problem, and how it is solved here.</b> The core calls back on a pool
/// thread with a pointer we gave it. If the delegate is collected, or the pointer freed, before
/// that happens, the process dies with no stack worth reading. So each in-flight call owns a
/// <see cref="GCHandle"/> to its own completion, and the delegate itself is a static field that
/// lives as long as the type — never a lambda handed to the marshaller and forgotten.
/// </para>
/// </remarks>
public sealed class AstridClient : IAstridCore, IDisposable
{
    /// <summary>
    /// One delegate for every call, held for the life of the type.
    /// </summary>
    /// <remarks>
    /// A per-call delegate would be collected the moment the call returned, which is before the
    /// answer arrives. Keeping one static instance removes the whole class of bug rather than
    /// managing it.
    /// </remarks>
    private static readonly NativeMethods.AstridCallback CompletionCallback = OnCompletion;

    private static readonly NativeMethods.AstridCallback ChangeCallback = OnChange;

    private static readonly IntPtr CompletionCallbackPointer =
        Marshal.GetFunctionPointerForDelegate(CompletionCallback);

    private static readonly IntPtr ChangeCallbackPointer =
        Marshal.GetFunctionPointerForDelegate(ChangeCallback);

    private IntPtr _handle;
    private GCHandle _self;
    private bool _disposed;

    private AstridClient(IntPtr handle)
    {
        _handle = handle;
    }

    /// <summary>Raised when the cache changes underneath the app.</summary>
    /// <remarks>
    /// Arrives on a pool thread. A subscriber that touches the UI has to marshal — which is the
    /// shell's job, and is why this is an event rather than something that pretends to be safe.
    /// </remarks>
    public event Action<ChangeNotification>? Changed;

    /// <summary>
    /// This build's binding version and the revision of the core inside it —
    /// <c>0.1.0 (core a8591a93c022)</c>.
    /// </summary>
    public static string Version => NativeMethods.BorrowString(NativeMethods.Version());

    /// <summary>
    /// Answer one of the core's pure rules, synchronously, without a started client.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The stateless half of the core waits on nothing — repeating rollover, permissions, filters,
    /// smart parsing, the row projections — so asking it needs no handle, no runtime and no
    /// callback. Static for that reason: a caller that only wants arithmetic should not have to
    /// start a client, and a disposed one is no reason to refuse the question (task ab249b76).
    /// </para>
    /// <para>
    /// The request is the core's <c>Rule</c> vocabulary, tagged by <c>kind</c>; the answer is the
    /// same <c>{"ok":…}</c> envelope a command answers with, never null and never empty.
    /// </para>
    /// </remarks>
    public static string Rule(string requestJson) =>
        NativeMethods.TakeString(NativeMethods.Rule(requestJson));

    /// <summary>
    /// What a list's defaults editor may offer, with <paramref name="defaults"/> ticked — the
    /// core's <c>listDefaultPicks</c> rule (task 92830d81).
    /// </summary>
    /// <remarks>
    /// The shell held four tables for this. Asked through the stateless door rather than through a
    /// command because drawing a picker waits on nothing: no cache, no clock, no handle.
    /// </remarks>
    public static ListDefaultPicks ListDefaultPicks(ListDefaults defaults)
    {
        var request = JsonSerializer.Serialize(new ListDefaultPicksRequest
        {
            Priority = defaults.Priority,
            Repeating = defaults.Repeating,
            DueDate = defaults.DueDate,
            DueTime = defaults.DueTime,
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<ListDefaultPicks>() ?? new ListDefaultPicks();
    }

    /// <summary>
    /// Whether a mailbox is a tool somebody can have one of their own of, "Jon's Claude" (task
    /// 72241d08). The core's <c>personalAgentName</c> names the product for a kind it knows, and for
    /// nothing else, so the shell keeps no list of tools.
    /// </summary>
    public static bool IsPersonalAgentKind(string mailbox)
    {
        var request = JsonSerializer.Serialize(new
        {
            kind = "personalAgentName",
            agent = new { id = mailbox, ownerId = string.Empty, kind = mailbox },
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<UserAgentWords>()?.Agent is not null;
    }

    /// <summary>The rows of "Who can give it work" — the core's <c>personalAgentWorkFrom</c> rule.</summary>
    public static WorkFromSetting PersonalAgentWorkFrom(string? chosen)
    {
        var request = JsonSerializer.Serialize(new { kind = "personalAgentWorkFrom", chosen });
        return AstridResponse.Parse(Rule(request)).ValueAs<WorkFromSetting>() ?? new WorkFromSetting();
    }

    /// <summary>
    /// Whether the reader may put this agent on the list whose settings these are — the core's
    /// <c>mayAddAgent</c> rule: their own, where they can edit tasks. The server asks it again.
    /// </summary>
    public static bool MayAddAgent(CustomAgent agent, ListSettings list)
    {
        var request = JsonSerializer.Serialize(new
        {
            kind = "mayAddAgent",
            // The server lists only the reader's own agents; an older one does not say whose.
            agent = new { id = agent.Id, ownerId = agent.OwnerId ?? list.CurrentUserId ?? string.Empty },
            list = new
            {
                ownerId = list.OwnerId ?? string.Empty,
                privacy = list.Privacy ?? "PRIVATE",
                listMembers = list.Members.Select(member => new { userId = member.UserId, role = member.Role }),
            },
            actorId = list.CurrentUserId,
        });
        var answer = AstridResponse.Parse(Rule(request));
        return answer.Ok && answer.Value.TryGetProperty("allowed", out var allowed)
            && allowed.ValueKind == JsonValueKind.True;
    }

    /// <summary>
    /// Which state symbol leads a board column's header — the rules door's
    /// <c>boardColumnSymbol</c> (astrid-core ADEV-512, register DS41; task e7aa0a0c).
    /// </summary>
    /// <remarks>
    /// <paramref name="id"/> and <paramref name="kind"/> are the column's, as the board answer sends
    /// them. The name is the art's: <c>design/assets/board-state/board-state-&lt;name&gt;.svg</c>.
    /// Null is a custom column, which keeps the symbol's slot empty, and also a refusal, because a
    /// header without its symbol is a better failure than a board that will not draw.
    /// <paramref name="name"/> is the column's title: a column someone added whose name reads as
    /// testing or experimenting answers <c>testing</c> (task 2b858676, astrid-core ADEV-818).
    /// </remarks>
    public static string? BoardColumnSymbol(string id, string kind, string? name)
    {
        var request = JsonSerializer.Serialize(new { kind = "boardColumnSymbol", id, columnKind = kind, name });
        var answer = AstridResponse.Parse(Rule(request));
        return answer.Ok ? answer.ValueAs<string>() : null;
    }

    /// <summary>
    /// What a list's Recently completed window picker offers, with <paramref name="window"/> ticked
    /// — the core's <c>recentlyCompletedPicks</c> rule (task abacbc78, astrid-core ADEV-577).
    /// </summary>
    /// <remarks>
    /// Through the stateless door for the same reason as <see cref="ListDefaultPicks"/>. Null is
    /// the list's legacy 24-hour default; an answer that does not decode is no rows, never null.
    /// </remarks>
    public static IReadOnlyList<RecentlyCompletedPick> RecentlyCompletedPicks(RecentlyCompletedWindow? window)
    {
        var request = JsonSerializer.Serialize(
            new RecentlyCompletedPicksRequest { Window = window }, CommandJson.Options);
        return AstridResponse.Parse(Rule(request)).ValueAs<List<RecentlyCompletedPick>>() ?? [];
    }

    /// <summary>
    /// What an empty list says — the core's <c>emptyState</c> rule (task 414a5c4c, astrid-core
    /// ADEV-945): tasks a filter or a search hides, then a featured list, then a system list's own
    /// line, then public, shared, personal, and a list of no known kind by its name.
    /// </summary>
    /// <remarks>
    /// Through the stateless door: which words fit which list is the core's, and the shell only
    /// says what it knows about the list. <paramref name="system"/> is the rule's own name for a
    /// system list (<c>myTasks</c>, <c>today</c>, …) or null; <paramref name="memberCount"/> counts
    /// the owner. <paramref name="canAdd"/> false is a reader who may not add a task, and is never
    /// asked for one (task 17b42e24, core ADEV-1533). <paramref name="filtered"/> means there ARE tasks here and a filter or a search
    /// hides every one (task e0bf2e65, core ADEV-1518), not that a filter is on: a list with no
    /// tasks sends false either way. An answer that does not decode is the nameless default, never
    /// null.
    /// </remarks>
    public static EmptyState EmptyState(
        string? system, bool isPublic, int memberCount, string? listName, bool canAdd = true,
        bool filtered = false)
    {
        var request = JsonSerializer.Serialize(new
        {
            kind = "emptyState",
            surface = "list",
            system,
            @public = isPublic,
            memberCount,
            listName,
            canAdd,
            filtered,
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<EmptyState>() ?? new EmptyState();
    }

    /// <summary>
    /// What a project with no tasks says — the same rule's <c>project</c> surface (task 2a34590c):
    /// tasks a filter hides, then no lists yet, then nothing in it, which asks for a task only
    /// where <paramref name="canAdd"/> says this reader may add one.
    /// </summary>
    /// <remarks>
    /// <paramref name="listCount"/> is how many lists the project holds. <paramref name="filtered"/>
    /// means what it means for a list: there are tasks here and a filter hides every one.
    /// </remarks>
    public static EmptyState ProjectEmptyState(int listCount, bool canAdd, bool filtered)
    {
        var request = JsonSerializer.Serialize(new
        {
            kind = "emptyState",
            surface = "project",
            listCount,
            canAdd,
            filtered,
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<EmptyState>() ?? new EmptyState();
    }

    /// <summary>
    /// The <c>@</c>, <c>#</c> or <c>!</c> the caret is still inside, or null for none — the core's
    /// <c>mentionTrigger</c> rule (task dd6a4d23). Positions are UTF-16 units, as a text box counts.
    /// </summary>
    public static SuggestionTrigger? MentionTrigger(string text, int caret)
    {
        var request = JsonSerializer.Serialize(new { kind = "mentionTrigger", text, caret });
        return AstridResponse.Parse(Rule(request)).ValueAs<SuggestionTrigger>();
    }

    /// <summary>
    /// Who and what to offer for <paramref name="trigger"/> in <paramref name="listId"/>'s
    /// conversation, in order — the core's <c>mentionCandidates</c> rule (task dd6a4d23, astrid-core
    /// ADEV-1041).
    /// </summary>
    /// <remarks>
    /// The rule asks for the task a comment is on, and a message is on none, so it is given one
    /// that says only which list it is in. That makes the people this list's, as they are for a
    /// comment on one of its tasks. <paramref name="lists"/>, <paramref name="tasks"/> and
    /// <paramref name="users"/> are the cache's records in their wire shape.
    /// </remarks>
    public static IReadOnlyList<Suggestion> MentionCandidates(
        SuggestionTrigger trigger, string listId, IReadOnlyList<JsonElement> lists,
        IReadOnlyList<JsonElement> tasks, IReadOnlyList<JsonElement> users, string? me)
    {
        var request = JsonSerializer.Serialize(new
        {
            kind = "mentionCandidates",
            triggerKind = trigger.Kind,
            query = trigger.Query,
            task = new { id = string.Empty, title = string.Empty, listIds = new[] { listId } },
            lists,
            tasks,
            users,
            me,
            selectedListId = listId,
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<List<Suggestion>>() ?? [];
    }

    /// <summary>
    /// The text and caret with a chosen row put in, in the form the server reads — the core's
    /// <c>mentionInsert</c> rule (task dd6a4d23).
    /// </summary>
    public static AppliedSuggestion? MentionInsert(string text, int caret, Suggestion chosen)
    {
        var request = JsonSerializer.Serialize(new
        {
            kind = "mentionInsert",
            text,
            caret,
            triggerKind = chosen.Kind,
            label = chosen.Label,
            id = chosen.Id,
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<AppliedSuggestion>();
    }

    /// <summary>
    /// Who answers a message about to be sent in <paramref name="listId"/>'s conversation as
    /// Astrid — the core's <c>astridReply</c> rule (task b3ac35c9, astrid-core ADEV-1292).
    /// </summary>
    /// <remarks>
    /// Only so "Astrid is working…" can show at once. Asking her is the core's, through
    /// <c>askAstrid</c>. An answer that does not decode is nobody.
    /// </remarks>
    /// <param name="list">
    /// The list as <c>list</c> answered it: with one person in it, every message is hers (task
    /// 9a89d113, astrid-core ADEV-1557). Null when it is not held, which is never a list of one.
    /// </param>
    /// <param name="previous">
    /// The message just before this one, as <c>chatMessages</c> answered it. After a question of
    /// hers, this one is the answer.
    /// </param>
    public static AstridReply AstridReply(
        string content, string listId, JsonElement? list = null, JsonElement? previous = null)
    {
        var request = JsonSerializer.Serialize(new { kind = "astridReply", content, listId, list, previous });
        return AstridResponse.Parse(Rule(request)).ValueAs<AstridReply>() ?? new AstridReply();
    }

    /// <summary>
    /// The header's controls for what is on screen, in order, and what each opens — the core's
    /// <c>surfaceHeader</c> rule (task 4bb4201f, astrid-core ADEV-945/997).
    /// </summary>
    /// <remarks>
    /// Through the stateless door. An answer that does not decode is no controls, never null: the
    /// shell's input is its own to get right, and the tests hold it to that.
    /// </remarks>
    public static IReadOnlyList<HeaderControl> SurfaceHeader(SurfaceHeaderInput input) =>
        AstridResponse.Parse(Rule(JsonSerializer.Serialize(input))).ValueAs<List<HeaderControl>>() ?? [];

    /// <summary>
    /// The board's Done-since menu, with <paramref name="doneSince"/> ticked and each preset's
    /// start counted back from <paramref name="today"/> — the core's <c>viewOptions</c> rule (task
    /// c8be8a46, astrid-core ADEV-1043).
    /// </summary>
    /// <remarks>
    /// Through the stateless door: the periods, where the week starts and the calendar arithmetic
    /// are the core's, and the shell's clock only says what day it is. Null
    /// <paramref name="doneSince"/> is the default, This week; an answer that does not decode is an
    /// empty menu, never null.
    /// </remarks>
    public static ViewOptions ViewOptions(string? doneSince, DateOnly? today)
    {
        var request = JsonSerializer.Serialize(new
        {
            kind = "viewOptions",
            doneSince,
            today = today?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<ViewOptions>() ?? new ViewOptions();
    }

    /// <summary>
    /// What one list's add-task box shows and does — the core's <c>composer</c> rule on the
    /// <c>list</c> surface (task 1c84c554, astrid-core ADEV-943): the gate, the prompt, the
    /// options rows, and whether the new task opens.
    /// </summary>
    /// <remarks>
    /// Through the stateless door: the shell says what it knows about the list and who is reading
    /// it, and the core decides. <paramref name="list"/> is the list in the core's wire shape, or
    /// null for My Tasks and the other synthesised views. <paramref name="widthClass"/> is
    /// <c>regular</c> (the sidebar and the list) or <c>wide</c> (the task pane open too). An
    /// answer that does not decode is the box as it always was. <paramref name="projects"/> is the
    /// list's project, as on the other surfaces.
    /// </remarks>
    public static Composer Composer(object? list, IReadOnlyList<object> projects, string viewerId,
        string widthClass) =>
        Composer("list", list, null, projects, viewerId, widthClass);

    /// <summary>
    /// The composer on any surface (task 6f248704): <c>list</c>, <c>boardColumn</c>,
    /// <c>project</c> or <c>projectBoardColumn</c>.
    /// </summary>
    /// <remarks>
    /// <paramref name="list"/> is the one list a list or board column is on; <paramref name="lists"/>
    /// are a project's destinations, each in the core's wire shape. The core gates a project on any
    /// one of them the viewer may add to, and offers only those in its <c>list</c> row.
    /// <paramref name="projects"/> are the projects those lists are in, with their people: without
    /// them the core refuses somebody who may add only through the project (task d93e8509,
    /// astrid-core ADEV-1514), which is why every caller has to say.
    /// </remarks>
    public static Composer Composer(string surface, object? list, IReadOnlyList<object>? lists,
        IReadOnlyList<object> projects, string viewerId, string widthClass)
    {
        var request = JsonSerializer.Serialize(new
        {
            kind = "composer",
            surface,
            list,
            lists = lists ?? [],
            projects,
            viewer = new { userId = viewerId },
            widthClass,
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<Composer>() ?? new Composer();
    }

    /// <summary>
    /// A list's settings as the core lays them out — its tabs, sections and rows, in order, and
    /// which show — the <c>listSettings</c> rule (task 79a79fa2, astrid-core ADEV-528).
    /// </summary>
    /// <remarks>
    /// Through the stateless door for the same reason as <see cref="ListDefaultPicks"/>: drawing a
    /// tab bar waits on nothing. An answer that does not decode is an empty layout, never null.
    /// </remarks>
    public static ListSettingsLayout ListSettings(ListSettingsInput input)
    {
        var request = JsonSerializer.Serialize(new ListSettingsRequest
        {
            ListKind = input.ListKind,
            InProject = input.InProject,
            HasBoard = input.HasBoard,
            CanEditSettings = input.CanEditSettings,
            FiltersAsTab = input.FiltersAsTab,
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<ListSettingsLayout>() ?? new ListSettingsLayout();
    }

    /// <summary>
    /// What a project may connect in list settings' Connected services, by kind — the rules door's
    /// <c>projectSourceOffering</c> over the capabilities' <c>goalSignals</c> (core ADEV-475, task
    /// 39457485).
    /// </summary>
    /// <remarks>
    /// Which services are offered, that the built-in estimator never is, and when a custom endpoint
    /// is, are the core's. No signals, or an answer that does not decode, offers nothing.
    /// </remarks>
    public static SourcesOffering ProjectSourceOffering(JsonElement? goalSignals)
    {
        var request = goalSignals is { ValueKind: JsonValueKind.Object } signals
            ? JsonSerializer.Serialize(new { kind = "projectSourceOffering", signals })
            : "{\"kind\":\"projectSourceOffering\"}";
        return AstridResponse.Parse(Rule(request)).ValueAs<SourcesOffering>() ?? new SourcesOffering();
    }

    /// <summary>
    /// What connecting <paramref name="serviceKey"/> asks for — the rules door's
    /// <c>projectSourceConnectFields</c> (core ADEV-475, task e45ff066). A custom endpoint asks for
    /// its URL and may take a key; a registry service asks for nothing. An answer that does not
    /// decode asks for nothing.
    /// </summary>
    public static ConnectFields ProjectSourceConnectFields(string serviceKey)
    {
        var request = JsonSerializer.Serialize(new { kind = "projectSourceConnectFields", serviceKey });
        return AstridResponse.Parse(Rule(request)).ValueAs<ConnectFields>() ?? new ConnectFields();
    }

    /// <summary>
    /// Which way a goal's metric is better, <c>up</c> or <c>down</c>, from its target against its
    /// reading — the rules door's <c>projectGoalDirection</c> (core ADEV-595, task c77aec67). Web's
    /// <c>inferDirection</c>, which the goals editor must not work out for itself.
    /// </summary>
    /// <remarks>
    /// No reading, or one equal to the target, keeps <paramref name="previous"/>. A refusal keeps it
    /// too (or <c>up</c>), because a direction is not worth throwing over while a person types.
    /// </remarks>
    public static string GoalDirection(double target, double? current, string? previous)
    {
        var request = JsonSerializer.Serialize(new { kind = "projectGoalDirection", target, current, previous });
        var answer = AstridResponse.Parse(Rule(request));
        return (answer.Ok ? answer.ValueAs<string>() : null) ?? previous ?? "up";
    }

    /// <summary>
    /// Which CLDR category <paramref name="count"/> selects in <paramref name="locale"/> — the row
    /// a plural key's word is read from (task b656efce).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The catalog holds the words and this picks the row, which is the split astrid-core's
    /// <c>strings/README.md</c> describes. The shell used to decide with <c>count == 1</c> and a
    /// <c>% 100</c> suffix rule of its own: right in English, right in German, and wrong in every
    /// language with more than two forms — which is the whole reason the catalog pluralises.
    /// </para>
    /// <para>
    /// <paramref name="form"/> is not inferable from the number. English's <em>cardinal</em> 3 is
    /// <c>other</c> ("3 weeks") while its <em>ordinal</em> 3 is <c>few</c> ("3rd"): genuinely
    /// different CLDR rules, and the caller already knows which question it is asking.
    /// </para>
    /// <para>
    /// A locale this core has never met answers <c>other</c>, the one category every language has,
    /// so a newer Windows language setting costs a less precise word rather than an exception. A
    /// refusal falls back the same way, because a repeat summary is not worth throwing over.
    /// </para>
    /// </remarks>
    public static string PluralCategory(string locale, CountForm form, long count)
    {
        var request = JsonSerializer.Serialize(new PluralCategoryRequest
        {
            Locale = locale,
            Form = form == CountForm.Ordinal ? "ordinal" : "cardinal",
            Count = count,
        });
        var answer = AstridResponse.Parse(Rule(request));
        return answer.Ok ? answer.ValueAs<string>() ?? "other" : "other";
    }

    /// <summary>
    /// The selection after one gesture — the rules door's <c>selection</c>
    /// (<c>astrid_rules::selection::step</c>; task ea9b2075, astrid-core ADEV-696).
    /// </summary>
    /// <remarks>
    /// <paramref name="gesture"/> is the core's tagged <c>Gesture</c>: <c>click</c>, <c>extend</c>
    /// and <c>toggle</c> carry an <c>id</c>, <c>step</c> a <c>direction</c>, <c>clear</c> and
    /// <c>refresh</c> nothing. <paramref name="displayed"/> is the one sequence the gesture happens
    /// in (a range never leaves it); <paramref name="visible"/> is everything on screen. A refusal
    /// keeps the selection as it was: a click that does nothing beats a selection that vanishes.
    /// </remarks>
    public static SelectionState SelectionStep(SelectionState selection, object gesture,
        IReadOnlyList<string> displayed, IReadOnlyList<string>? visible = null)
    {
        var request = JsonSerializer.Serialize(
            new { kind = "selection", selection, gesture, displayed, visible }, CommandJson.Options);
        var answer = AstridResponse.Parse(Rule(request));
        return (answer.Ok ? answer.ValueAs<SelectionState>() : null) ?? selection;
    }

    /// <summary>
    /// Markdown drawn as the core draws a description or a comment — the <c>renderMarkdown</c>
    /// rule (task b0f521c6).
    /// </summary>
    /// <remarks>
    /// For text that is not saved yet: the decision composer's preview. A saved description or
    /// comment arrives already rendered, so nothing else needs this. A refusal draws nothing,
    /// because an empty preview is a better failure than an exception while typing.
    /// </remarks>
    public static IReadOnlyList<MarkdownBlock> RenderMarkdown(string text)
    {
        var request = JsonSerializer.Serialize(new RenderMarkdownRequest { Text = text });
        var answer = AstridResponse.Parse(Rule(request));
        return answer.Ok ? answer.ValueAs<List<MarkdownBlock>>() ?? [] : [];
    }

    /// <summary>
    /// Every rating token and what it means, worst to best — the core's <c>ratingKey</c> rule
    /// (task b0f521c6).
    /// </summary>
    /// <remarks>
    /// The tokens are a contract with web (<c>PRODUCT_CONTRACT.md</c> §8), so a picker offering
    /// them asks rather than lists them.
    /// </remarks>
    public static IReadOnlyList<RatingKeyEntry> RatingKey()
    {
        var answer = AstridResponse.Parse(Rule("{\"kind\":\"ratingKey\"}"));
        return answer.Ok ? answer.ValueAs<List<RatingKeyEntry>>() ?? [] : [];
    }

    /// <summary>
    /// Where a connection is shown on the Agents &amp; Connections page — the core's
    /// <c>agentSection</c> rule (ADEV-441; task f37ae741). Every connection lands in exactly one
    /// place: on an agent's row, under "Can access Astrid", or under "Astrid can access".
    /// </summary>
    /// <remarks>
    /// A refusal would mean this build's core does not know the rule, which the pin makes
    /// impossible; it reads as section 2, where the connection is at least listed once.
    /// </remarks>
    public static AgentSectionAnswer AgentSection(string connectionKind, string? actsAs, string agentDomain)
    {
        var request = JsonSerializer.Serialize(new AgentSectionRequest
        {
            ConnectionKind = connectionKind,
            ActsAs = actsAs,
            AgentDomain = agentDomain,
        });
        return AstridResponse.Parse(Rule(request)).ValueAs<AgentSectionAnswer>()
            ?? new AgentSectionAnswer();
    }

    /// <summary>
    /// The agent rows, in the order the page shows them, and the mailboxes each can author as —
    /// the core's <c>agentRows</c> rule (ADEV-441).
    /// </summary>
    public static IReadOnlyList<AgentRowSpec> AgentRows()
    {
        var answer = AstridResponse.Parse(Rule("{\"kind\":\"agentRows\"}"));
        return answer.Ok ? answer.ValueAs<List<AgentRowSpec>>() ?? [] : [];
    }

    /// <summary>
    /// Connected or not for one agent row, and when it was last seen — the core's
    /// <c>agentRowStatus</c> rule (ADEV-441, ADEV-437; task b0693462). The one rule web's row,
    /// the pickers and the assign check share.
    /// </summary>
    /// <remarks>A refusal reads as Not connected and never seen: claiming a connection is worse.</remarks>
    public static AgentRowStatusAnswer AgentRowStatus(
        string mode,
        bool credentialConfigured,
        IEnumerable<(string Status, string? LastUsedAt)> attached,
        bool webhookActive,
        string? lastWorkedAt,
        DateTimeOffset now)
    {
        var request = JsonSerializer.Serialize(new AgentRowStatusRequest
        {
            Mode = mode,
            CredentialConfigured = credentialConfigured,
            Attached = attached.Select(row => new AttachedConnection { Status = row.Status, LastUsedAt = row.LastUsedAt }).ToList(),
            WebhookActive = webhookActive,
            LastWorkedAt = lastWorkedAt,
            Now = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
        });
        var answer = AstridResponse.Parse(Rule(request));
        return answer.Ok ? answer.ValueAs<AgentRowStatusAnswer>() ?? new AgentRowStatusAnswer() : new AgentRowStatusAnswer();
    }

    /// <summary>
    /// The connection catalog, in the order the pickers show it — the core's
    /// <c>connectionCatalog</c> rule (ADEV-441; task 864ff856). Connect an agent and Add a
    /// connection are both drawn from it, so a tool needs no code here to be offered.
    /// </summary>
    /// <remarks>A refusal reads as an empty catalog: the flows then offer nothing rather than guess.</remarks>
    public static IReadOnlyList<ConnectionCatalogEntry> ConnectionCatalog(string app, string agentDomain)
    {
        var request = JsonSerializer.Serialize(new ConnectionCatalogRequest { App = app, AgentDomain = agentDomain });
        var answer = AstridResponse.Parse(Rule(request));
        return answer.Ok ? answer.ValueAs<List<ConnectionCatalogEntry>>() ?? [] : [];
    }

    private sealed record ConnectionCatalogRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "connectionCatalog";

        [System.Text.Json.Serialization.JsonPropertyName("app")]
        public string App { get; init; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("agentDomain")]
        public string AgentDomain { get; init; } = string.Empty;
    }

    /// <summary>
    /// The mailbox a row shows and answers as in <paramref name="mode"/> — the core's
    /// <c>agentIdentity</c> rule (ADEV-441). The Codex row is <c>codex</c> when polled and
    /// <c>openai</c> otherwise. Null for a row the core does not know.
    /// </summary>
    public static string? AgentIdentity(string rowKey, string mode)
    {
        var request = JsonSerializer.Serialize(new AgentIdentityRequest { RowKey = rowKey, Mode = mode });
        var answer = AstridResponse.Parse(Rule(request));
        return answer.Ok ? answer.ValueAs<string>() : null;
    }

    private sealed record AgentRowStatusRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "agentRowStatus";

        [System.Text.Json.Serialization.JsonPropertyName("mode")]
        public string Mode { get; init; } = "off";

        [System.Text.Json.Serialization.JsonPropertyName("credentialConfigured")]
        public bool CredentialConfigured { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("attached")]
        public List<AttachedConnection> Attached { get; init; } = [];

        [System.Text.Json.Serialization.JsonPropertyName("webhookActive")]
        public bool WebhookActive { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("lastWorkedAt")]
        public string? LastWorkedAt { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("now")]
        public string Now { get; init; } = string.Empty;
    }

    private sealed record AttachedConnection
    {
        [System.Text.Json.Serialization.JsonPropertyName("status")]
        public string Status { get; init; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("lastUsedAt")]
        public string? LastUsedAt { get; init; }
    }

    private sealed record AgentIdentityRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "agentIdentity";

        [System.Text.Json.Serialization.JsonPropertyName("rowKey")]
        public string RowKey { get; init; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("mode")]
        public string Mode { get; init; } = "off";
    }

    private sealed record AgentSectionRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "agentSection";

        [System.Text.Json.Serialization.JsonPropertyName("connectionKind")]
        public string ConnectionKind { get; init; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("actsAs")]
        public string? ActsAs { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("agentDomain")]
        public string AgentDomain { get; init; } = string.Empty;
    }

    private sealed record RenderMarkdownRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "renderMarkdown";

        [System.Text.Json.Serialization.JsonPropertyName("text")]
        public string Text { get; init; } = string.Empty;
    }

    private sealed record PluralCategoryRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "pluralCategory";

        [System.Text.Json.Serialization.JsonPropertyName("locale")]
        public string Locale { get; init; } = "en";

        [System.Text.Json.Serialization.JsonPropertyName("form")]
        public string Form { get; init; } = "cardinal";

        [System.Text.Json.Serialization.JsonPropertyName("count")]
        public long Count { get; init; }
    }

    private sealed record ListDefaultPicksRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "listDefaultPicks";

        [System.Text.Json.Serialization.JsonPropertyName("priority")]
        public int Priority { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("repeating")]
        public string? Repeating { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("dueDate")]
        public string? DueDate { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("dueTime")]
        public string? DueTime { get; init; }
    }

    private sealed record RecentlyCompletedPicksRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "recentlyCompletedPicks";

        /// <summary>Dropped when null, which the core reads as the legacy default.</summary>
        [System.Text.Json.Serialization.JsonPropertyName("window")]
        public RecentlyCompletedWindow? Window { get; init; }
    }

    private sealed record ListSettingsRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "listSettings";

        [System.Text.Json.Serialization.JsonPropertyName("listKind")]
        public string ListKind { get; init; } = "regular";

        [System.Text.Json.Serialization.JsonPropertyName("inProject")]
        public bool InProject { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("hasBoard")]
        public bool HasBoard { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("canEditSettings")]
        public bool CanEditSettings { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("filtersAsTab")]
        public bool FiltersAsTab { get; init; }
    }

    /// <summary>
    /// Where a task callout opens from the row it belongs to, and where its arrow points — the
    /// core's <c>calloutPlacement</c> rule (task eb2684bb, the Windows half of 011080d4).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A multi-column screen has to pick a side and aim an arrow before it can draw a callout, and
    /// both are arithmetic every client would otherwise repeat. The Mac, the iPad and the Android
    /// tablet ask this same rule; this shell asked nothing at all, because its board spliced detail
    /// into the column as another card instead of opening a callout.
    /// </para>
    /// <para>
    /// Logical pixels in the window's space, y increasing downward. Divide by the scale factor
    /// before asking — the rule does not take one, deliberately, because a rule that took a scale
    /// factor is a rule that can get it wrong.
    /// </para>
    /// <para>
    /// The callout's SIZE is the caller's. How big a detail pane wants to be is a design decision
    /// per platform and per density, so the shell measures and then asks. What comes back is that
    /// same size, placed.
    /// </para>
    /// </remarks>
    public static CalloutPlacement CalloutPlacement(
        CalloutRect anchor, CalloutRect viewport, double width, double height)
    {
        var request = JsonSerializer.Serialize(new CalloutPlacementRequest
        {
            Anchor = anchor,
            Viewport = viewport,
            Width = width,
            Height = height,
        });
        var answer = AstridResponse.Parse(Rule(request));
        // A refusal would mean this build's core does not know the rule, which the pin makes
        // impossible — but a callout is not worth throwing over, so an unplaced one falls back to
        // the anchor's own top-left rather than leaving the reader with no detail at all.
        return answer.ValueAs<CalloutPlacement>()
            ?? new CalloutPlacement
            {
                Side = "right",
                Left = anchor.Left + anchor.Width,
                Top = anchor.Top,
                Width = width,
                Height = height,
                ArrowOffset = height / 2,
            };
    }

    private sealed record CalloutPlacementRequest
    {
        [System.Text.Json.Serialization.JsonPropertyName("kind")]
        public string Kind { get; init; } = "calloutPlacement";

        [System.Text.Json.Serialization.JsonPropertyName("anchor")]
        public CalloutRect Anchor { get; init; } = new(0, 0, 0, 0);

        [System.Text.Json.Serialization.JsonPropertyName("viewport")]
        public CalloutRect Viewport { get; init; } = new(0, 0, 0, 0);

        [System.Text.Json.Serialization.JsonPropertyName("width")]
        public double Width { get; init; }

        [System.Text.Json.Serialization.JsonPropertyName("height")]
        public double Height { get; init; }
    }

    /// <summary>
    /// Start the core against a cache at <paramref name="cachePath"/>.
    /// </summary>
    /// <exception cref="AstridStartupException">
    /// The core could not start, with the reason it gave. Thrown rather than returned because
    /// there is nothing the app can do without it, and a null client that fails on every later call
    /// reports the problem in the wrong place.
    /// </exception>
    public static AstridClient Start(string cachePath, string baseUrl, string? urlScheme = null)
    {
        var config = BuildStartConfig(cachePath, baseUrl, urlScheme);

        var handle = NativeMethods.Start(config, out var error);
        if (handle == IntPtr.Zero)
        {
            throw new AstridStartupException(NativeMethods.TakeString(error));
        }

        var client = new AstridClient(handle);
        client._self = GCHandle.Alloc(client, GCHandleType.Normal);
        return client;
    }

    /// <summary>
    /// The JSON the core is started from — what the shell has to tell it before anything else.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A key the shell has nothing to say about is LEFT OUT rather than sent null or empty, because
    /// the core's <c>Config</c> gives each one a default and absence is how a shell asks for it.
    /// For <paramref name="urlScheme"/> that default is <c>astrid</c>, so a build that does not
    /// name a scheme behaves exactly as every client did before the field existed.
    /// </para>
    /// <para>
    /// <paramref name="baseUrl"/> is the exception, and it is required (task <c>7e68a733</c>).
    /// The core's default for it is Astrid's own server, which is the one answer a white-label
    /// build must never give: a partner that left it out sent its sync, its Outbox and its live
    /// stream to astrid.cc while every call the shell made went to the partner's server. There is
    /// deliberately no way to ask for the core's default here, and astrid-core is removing it from
    /// its own side as well — a core built with <c>require-base-url</c> refuses a start without
    /// one, with <c>CONFIG_BASE_URL_REQUIRED</c>. Pass
    /// <c>ServerSelection.Origin(…)</c>, which answers the brand's origin when nothing was chosen;
    /// never <c>ServerSelection.Parse(…)</c>, which answers null for exactly that case.
    /// </para>
    /// <para>
    /// Separate from <see cref="Start"/> so the contract can be asserted without a running core:
    /// the core ignores a key it does not know, which makes a wrong or missing one invisible at the
    /// boundary (task 8cbed184).
    /// </para>
    /// </remarks>
    public static string BuildStartConfig(string cachePath, string baseUrl, string? urlScheme) =>
        JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["cachePath"] = cachePath,
            ["baseUrl"] = baseUrl,
            ["urlScheme"] = urlScheme,
        }.Where(entry => entry.Value is not null).ToDictionary(entry => entry.Key, entry => entry.Value));

    /// <summary>
    /// Send a command and await the answer.
    /// </summary>
    /// <remarks>
    /// Never blocks: the core answers on a pool thread and this completes the task from there.
    /// </remarks>
    public Task<AstridResponse> CallAsync(object command, CancellationToken cancellationToken = default)
        => CallAsync(JsonSerializer.Serialize(command, CommandJson.Options), cancellationToken);

    /// <summary>Send a command already serialised.</summary>
    public Task<AstridResponse> CallAsync(string requestJson, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var completion = new TaskCompletionSource<AstridResponse>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = GCHandle.Alloc(completion, GCHandleType.Normal);

        // Cancellation abandons the wait, not the work. The core has no notion of cancelling a
        // command — a write is already journalled by the time this returns, and "cancelling" it
        // would mean the user's change existed for a moment and then did not.
        if (cancellationToken.CanBeCanceled)
        {
            cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        }

        NativeMethods.Call(_handle, requestJson, CompletionCallbackPointer, GCHandle.ToIntPtr(pending));
        return completion.Task;
    }

    /// <summary>
    /// Send a command and wait. For a first paint, before there is a UI to keep responsive.
    /// </summary>
    public AstridResponse CallBlocking(string requestJson)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return AstridResponse.Parse(NativeMethods.TakeString(NativeMethods.CallBlocking(_handle, requestJson)));
    }

    /// <summary>Start receiving <see cref="Changed"/> notifications.</summary>
    public void Subscribe()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        NativeMethods.Subscribe(_handle, ChangeCallbackPointer, GCHandle.ToIntPtr(_self));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        // Stop first: after it returns the core starts no more callbacks, so the handle below can
        // be released without a race. Doing it the other way round is the crash this ordering
        // exists to prevent.
        var handle = _handle;
        _handle = IntPtr.Zero;
        NativeMethods.Stop(handle);

        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    private static void OnCompletion(IntPtr userData, IntPtr json)
    {
        if (userData == IntPtr.Zero)
        {
            return;
        }

        var pending = GCHandle.FromIntPtr(userData);
        try
        {
            if (pending.Target is TaskCompletionSource<AstridResponse> completion)
            {
                completion.TrySetResult(AstridResponse.Parse(NativeMethods.BorrowString(json)));
            }
        }
        catch (Exception error)
        {
            // A managed exception must not unwind into Rust. Anything thrown here becomes the
            // task's failure, where the caller can see it.
            if (pending.Target is TaskCompletionSource<AstridResponse> completion)
            {
                completion.TrySetException(error);
            }
        }
        finally
        {
            pending.Free();
        }
    }

    private static void OnChange(IntPtr userData, IntPtr json)
    {
        if (userData == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (GCHandle.FromIntPtr(userData).Target is AstridClient client)
            {
                var notification = ChangeNotification.Parse(NativeMethods.BorrowString(json));
                client.Changed?.Invoke(notification);
            }
        }
        catch
        {
            // A subscriber that throws is the shell's bug, and swallowing it here is the only way
            // to keep it from becoming undefined behaviour in the core. It is logged by whoever
            // subscribed; there is nothing useful this frame can do with it.
        }
    }
}

/// <summary>
/// One row of the core's rating key: a token and the rating it means (task b0f521c6).
/// </summary>
/// <param name="Token">As written in a grid cell: <c>++</c>, <c>~</c>, <c>🟢</c>.</param>
/// <param name="LabelKey"><c>veryPoor</c> … <c>veryGood</c>, which names the colour too.</param>
/// <param name="Rank">0 (worst) to 4 (best).</param>
public sealed record RatingKeyEntry(
    [property: System.Text.Json.Serialization.JsonPropertyName("token")] string Token,
    [property: System.Text.Json.Serialization.JsonPropertyName("labelKey")] string LabelKey,
    [property: System.Text.Json.Serialization.JsonPropertyName("rank")] int Rank);

/// <summary>The core would not start.</summary>
public sealed class AstridStartupException(string message) : Exception(message);
