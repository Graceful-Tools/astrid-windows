using System.Text.Json;
using System.Text.Json.Serialization;

namespace Astrid.Core.Bindings;

/// <summary>
/// The commands the core understands, as C# records.
/// </summary>
/// <remarks>
/// <para>
/// A thin, typed front for the JSON in <c>astrid_core::app::Command</c>. Typed rather than raw
/// strings so a misspelled field is a compile error here instead of a "bad request" the user sees
/// as a button that does nothing.
/// </para>
/// <para>
/// Not exhaustive, and not meant to be: a command with no caller yet has no record. The core is
/// the list of what exists; this is the list of what the shell uses.
/// </para>
/// </remarks>
public static class Commands
{
    // ── Reads ────────────────────────────────────────────────────────────────────────────────

    public static object Lists() => new KindOnly("lists");

    public static object List(string listId) => new WithListId("list", listId);

    /// <summary>Every cached task in its wire shape, to hand to a rule that chooses among them.</summary>
    public static object Tasks() => new KindOnly("tasks");

    /// <summary>
    /// The number beside each list in the sidebar, as iOS's <c>ListTaskCount</c> draws it
    /// (AATD-39): a list's <em>open</em> tasks, a saved filter what its filters keep, a public
    /// list the server's count, and My Tasks the open tasks assigned to the reader.
    /// </summary>
    /// <param name="lists">
    /// The lists exactly as <see cref="Lists"/> answered them, passed through rather than rebuilt
    /// from <see cref="ListSummary"/>. What a list counts depends on fields the sidebar never
    /// draws — its privacy, and its saved filters — so a shell that reassembled the payload would
    /// be deciding what counts.
    /// </param>
    /// <param name="myTasksId">
    /// My Tasks' id. It has no row on the server, so nothing in the lists identifies it, and
    /// without it My Tasks is the one entry the core cannot count.
    /// </param>
    /// <remarks>
    /// Answers an object of list id to count. <c>listCounts</c> is the older, narrower command
    /// this supersedes: it answers only what a saved filter keeps.
    /// </remarks>
    public static object ListBadges(JsonElement lists, string? myTasksId) =>
        new ListBadgesRequest("listBadges", lists, myTasksId);

    /// <summary>
    /// The sidebar, whole (task e22621e2): My Tasks, the favourites and the rest of the places,
    /// each in the order it is drawn and carrying the number <see cref="ListBadges"/> would give
    /// it. Answers <see cref="SidebarSections"/>.
    /// </summary>
    /// <remarks>
    /// This replaces <c>lists</c> + <c>myTasksList</c> + <c>listBadges</c> and the filter and two
    /// sorts the shell ran over them. Not a saving of three calls so much as of three opinions:
    /// which lists are somewhere to go, and in what order, is one product answer, and Android's
    /// copy of it had already drifted into offering GitHub milestones as lists.
    /// </remarks>
    /// <param name="currentUserId">
    /// The signed-in reader. The core needs it for the public sections and the Lists rule
    /// (ADEV-1076, D80; task cba2b772): without it both sections are null. Null sends no id.
    /// </param>
    public static object Sidebar(string? currentUserId = null) =>
        new SidebarRequest("sidebar", currentUserId);

    /// <summary>
    /// The rows to draw for a list — filtered, sorted, subtask-spliced and projected by the core.
    /// </summary>
    /// <param name="offset">Where the window starts. Zero for the top.</param>
    /// <param name="limit">
    /// How many rows. Pass the number visible plus a screenful, not the whole list: a list of ten
    /// thousand should cross the boundary as the fifty on screen.
    /// </param>
    /// <remarks>
    /// No display mode any more: the core dropped the project layout (ADEV-72), so every row is
    /// the list layout and a <c>displayMode</c> sent here would be ignored.
    /// </remarks>
    public static object RowsForList(string listId, int offset = 0, int? limit = null,
        string? surface = null) =>
        new RowsRequest("rowsForList", listId, surface, offset, limit);

    /// <summary>
    /// How many rows a list would show with nothing narrowing it (task e0bf2e65): the same
    /// <c>rowsForList</c>, over the list with no filters of its own. Read
    /// <see cref="RowWindow.Total"/>; no rows come back.
    /// </summary>
    /// <remarks>
    /// The list is sent with its id and nothing else, and My Tasks with preferences that hold
    /// nothing, so what an unfiltered view shows stays the core's to say, such as how long a
    /// finished task stays in one. Nothing is saved: these win over the cache for this answer only.
    /// </remarks>
    public static object UnfilteredRowCount(string listId, bool isMyTasks) =>
        new UnfilteredRowsRequest("rowsForList", listId,
            isMyTasks ? null : new WithIdOnly(listId),
            isMyTasks ? new NoPreferences() : null,
            Limit: 0, IdsOnly: true);

    public static object Task(string taskId) => new WithTaskId("task", taskId);

    /// <summary>
    /// Everything one task's detail screen needs, including the order to lay its fields out in.
    /// </summary>
    /// <remarks>
    /// One command rather than five. The field order — Who, Date, Priority, Lists — is a product
    /// decision shared with web and both Apple clients, and a shell that assembled the screen
    /// itself would be the fifth place to get it wrong.
    /// </remarks>
    public static object TaskDetail(string taskId) =>
        new DetailRequest("taskDetail", taskId);

    public static object Comments(string taskId) => new WithTaskId("comments", taskId);

    /// <summary>
    /// Refresh what one task is waiting on, from the server (task 69a840a4).
    /// </summary>
    /// <remarks>
    /// <see cref="TaskDetail"/> already answers with whatever is cached, so the WAITING ON row
    /// draws before this returns and still draws with no network at all. This is the round trip
    /// that corrects it — and the only thing that can tell "a task you cannot see" from "a task
    /// this cache has not got yet", since the ids on the task cannot say which.
    /// </remarks>
    public static object TaskBlockers(string taskId) => new WithTaskId("taskBlockers", taskId);

    /// <summary>Make one task wait on another (task 69a840a4).</summary>
    /// <remarks>
    /// Optimistic and journalled, like every other write. The server moves statuses off the back
    /// of it — a Ready task with a new blocker becomes Waiting — and those arrive as ordinary task
    /// updates. No client writes <c>statusRole</c> for this.
    /// </remarks>
    public static object AddTaskBlocker(string taskId, string blockingTaskId) =>
        new BlockerRequest("addTaskBlocker", taskId, blockingTaskId);

    /// <summary>Stop one task waiting on another (task 69a840a4).</summary>
    public static object RemoveTaskBlocker(string taskId, string blockingTaskId) =>
        new BlockerRequest("removeTaskBlocker", taskId, blockingTaskId);

    /// <summary>
    /// What the "Wait on a task…" picker may offer for a query (task 69a840a4).
    /// </summary>
    /// <remarks>
    /// The core leaves out the task itself, everything it already waits on, and everything that
    /// waits on it, and ranks the task's own board first. Two characters is the threshold; below
    /// it the answer is empty rather than everything.
    /// </remarks>
    public static object TaskBlockerCandidates(string taskId, string query, int? limit = null) =>
        new BlockerSearchRequest("taskBlockerCandidates", taskId, query, limit);

    /// <summary>
    /// The quick date and time choices for a task, with the instant each one means.
    /// </summary>
    /// <remarks>
    /// The shell shows a label and sends back a value it did not have to compute. The arithmetic
    /// is where this goes wrong — a day is 23 or 25 hours across a daylight-saving boundary, an
    /// all-day date is stored differently from a timed one, and "morning" means 09:00 where the
    /// reader is — so it is done once, in the core, for all three clients.
    /// </remarks>
    public static object DueDateOptions(string taskId) =>
        new WithTaskId("dueDateOptions", taskId);

    /// <summary>
    /// The quick due choices for a task not made yet: the add-task box's due row (task 20517fb3).
    /// </summary>
    /// <remarks>
    /// No task to name, so the date the box holds so far goes as the core's <c>draft</c>, which is
    /// how a pick reads back as chosen. With nothing picked there is no draft, and the core answers
    /// for a task with no date.
    /// </remarks>
    public static object DueDateOptionsForDraft(string? dueDateTime, bool isAllDay) =>
        dueDateTime is null
            ? new KindOnly("dueDateOptions")
            : new DueDraftRequest("dueDateOptions", new DueDraft(dueDateTime, isAllDay));

    /// <summary>
    /// What a chosen calendar day means for this task, as an instant.
    /// </summary>
    /// <remarks>
    /// Asked rather than computed. A calendar hands back a day; whether that is a date or a
    /// date-and-time depends on the task, and an all-day date written as a local midnight reads
    /// back as the day before for anyone west of UTC. Same reason the quick picks carry instants.
    /// </remarks>
    public static object DueDateOnDay(string taskId, string day) =>
        new DayRequest("dueDateOnDay", taskId, day);

    /// <summary>
    /// What a chosen time of day means for this task, as an instant (AATD-25).
    /// </summary>
    /// <remarks>
    /// Asked for the same reasons <see cref="DueDateOnDay"/> is, plus one of its own: a clock hands
    /// back an hour with no day attached, and which day it belongs on depends on the task — an
    /// all-day task's calendar date, a timed one's local day, or today when there is no date at
    /// all. The answer always says <c>isAllDay: false</c>, because a time of day is what makes a
    /// task timed. The same anchor the quick time picks use, so "14:30" and "Afternoon" land on the
    /// same date.
    /// </remarks>
    public static object DueDateAtTime(string taskId, int hour, int minute) =>
        new TimeRequest("dueDateAtTime", taskId, hour, minute);

    /// <summary>
    /// Taking the time off a task: all-day, on the day it was already showing (task 0616f2d1).
    /// </summary>
    /// <remarks>
    /// The inverse of <see cref="DueDateAtTime"/>, and asked rather than computed for a reason
    /// sharper than the others: the write that looks obvious here — the instant the task already
    /// has, with <c>isAllDay: true</c> — moves the date. Nothing normalises that pair on either
    /// side of the wire, and an all-day date means its UTC day, so a task due 20:00 in California
    /// would read back as tomorrow. The answer is the task's local day at UTC midnight, in the
    /// same shape a quick pick comes in; a task with no date has no day to keep and answers a null
    /// date. See <c>astrid_core</c>'s <c>docs/CONTRACTS.md</c> D58.
    /// </remarks>
    public static object DueDateAllDay(string taskId) =>
        new WithTaskId("dueDateAllDay", taskId);

    /// <summary>
    /// Who a task can be assigned to, in the order the picker shows them.
    /// </summary>
    /// <remarks>
    /// One rule for every surface. On iOS the picker built its option list inside the view, so
    /// "who can this be assigned to" depended on what the surrounding screen had loaded, and the
    /// board could not offer an AI agent at all. Assigning is an ordinary update carrying an
    /// <c>assigneeId</c>; this is only the question of who may be offered.
    /// </remarks>
    /// <summary>The Agent Hub: the agents, their modes, the credentials, and Copilot.</summary>
    /// <remarks>
    /// One command, like the external-sync panel: a screen that drew the agents before it knew
    /// which had a credential would show "needs setup" on all of them and then correct itself.
    /// </remarks>
    public static object Agents() => new KindOnly("agents");

    /// <summary>The agents that could power @astrid, and which one does (task 810e1876).</summary>
    public static object AstridModel() => new KindOnly("astridModel");

    /// <summary>Choose the agent that powers @astrid; null leaves the server to pick.</summary>
    public static object SetAstridModel(string? agentId) => new AgentIdRequest("setAstridModel", agentId);

    /// <summary>What is on the clipboard, and which of it was meant to be attached.</summary>
    /// <remarks>
    /// Reading the clipboard is the shell's job; deciding what it means is not — files beat a
    /// rendition of them, a screenshot needs a name, and a text-only board is left to type.
    /// </remarks>
    public static object ClipboardPaste(IReadOnlyList<string> files, string? imageExtension,
        bool hasText) =>
        new PasteRequest("clipboardPaste", files, imageExtension, hasText);

    /// <summary>Where an account's own agent is told about work.</summary>
    public static object WebhookSettings() => new KindOnly("webhookSettings");

    /// <summary>Save where deliveries go, and what is delivered.</summary>
    /// <remarks>
    /// <paramref name="regenerateSecret"/> asks for a new signing secret. The server answers with
    /// it once and never again, so whatever shows it has one chance to.
    /// </remarks>
    public static object SaveWebhook(string url, bool enabled, IReadOnlyList<string> events,
        IReadOnlyList<string> agents, bool regenerateSecret = false) =>
        new WebhookRequest("saveWebhook", url, enabled, events, agents, regenerateSecret);

    public static object DeleteWebhook() => new KindOnly("deleteWebhook");

    /// <summary>Fire a test delivery, which is the only way to know the wiring works.</summary>
    public static object TestWebhook() => new KindOnly("testWebhook");

    /// <summary>The agents this account has registered of its own.</summary>
    public static object CustomAgents() => new KindOnly("customAgents");

    /// <summary>Register one. Answers with credentials shown only this once.</summary>
    public static object RegisterCustomAgent(string name, IReadOnlyList<string>? listIds = null) =>
        new RegisterAgentRequest("registerCustomAgent", name, listIds);

    /// <summary>
    /// Register an agent of your own, "Jon's Claude" (task 72241d08): only which tool it is. The
    /// server makes its address and the core's rule its name.
    /// </summary>
    public static object RegisterPersonalAgent(string agentKind) =>
        new RegisterAgentRequest("registerCustomAgent", string.Empty, null, agentKind);

    /// <summary>
    /// Say who may give your own agent work on one list: <c>onlyMe</c> or <c>everyoneOnList</c>
    /// (task 72241d08). The other lists it is on are left alone.
    /// </summary>
    public static object SetAgentWorkFrom(string agentId, string listId, string workFrom) =>
        new UpdateAgentRequest("updateCustomAgent", agentId,
            new Dictionary<string, string> { [listId] = workFrom });

    public static object DeleteCustomAgent(string agentId) =>
        new AgentIdRequest("deleteCustomAgent", agentId);

    /// <summary>
    /// Set a registered agent's photo, or clear it back to the default by passing null. A URL,
    /// not an upload. The answer says which image the server settled on (task 959b24b5).
    /// </summary>
    public static object SetCustomAgentPhoto(string agentId, string? image) =>
        new AgentPhotoRequest("setCustomAgentPhoto", agentId, image);

    // ── Connections ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Everything that can act as this account, grouped and reviewed (astrid-web #285).
    /// </summary>
    /// <remarks>
    /// Read-only, so the page opens without minting anything. No secret comes back: the server
    /// stores a hash and shows plaintext once, at creation.
    /// </remarks>
    public static object Connections() => new KindOnly("connections");

    /// <summary>Stop one connection, by the kind and id the server revokes by.</summary>
    public static object RevokeConnection(string kind, string id) =>
        new ConnectionRequest("revokeConnection", kind, id);

    /// <summary>One OAuth client, for editing — the list knows its id but not its redirect URIs.</summary>
    public static object LoadOAuthClient(string clientId) =>
        new ClientIdRequest("loadOAuthClient", clientId);

    /// <summary>
    /// Judge a draft as it stands, optionally after flipping one grant with its pair. Pure, and
    /// asked after every edit, so the editor never has to know a rule.
    /// </summary>
    public static object CheckOAuthClientDraft(OAuthClientDraft draft, string? toggleGrant = null) =>
        new OAuthClientDraftRequest("checkOAuthClientDraft", draft.Name, draft.Description,
            draft.Scopes, draft.GrantTypes, draft.RedirectUriText, toggleGrant, ClientId: null);

    /// <summary>Register a client the caller shaped. Answers with the secret shown only this once.</summary>
    public static object CreateOAuthClient(OAuthClientDraft draft) =>
        new OAuthClientDraftRequest("createOAuthClient", draft.Name, draft.Description,
            draft.Scopes, draft.GrantTypes, draft.RedirectUriText, ToggleGrant: null, ClientId: null);

    /// <summary>Change a client's redirect URIs. The rest of the draft rides along for the rule.</summary>
    public static object UpdateOAuthClient(string clientId, OAuthClientDraft draft) =>
        new OAuthClientDraftRequest("updateOAuthClient", draft.Name, draft.Description,
            draft.Scopes, draft.GrantTypes, draft.RedirectUriText, ToggleGrant: null, clientId);

    /// <summary>
    /// Client credentials for a transport the agents page configures. The server decides scopes
    /// and grant types from the preset.
    /// </summary>
    public static object MintTransportCredentials(string preset, string agent) =>
        new PresetRequest("mintTransportCredentials", preset, agent);

    /// <summary>
    /// A user-level access token, for a cloud agent that has to act as this account.
    /// </summary>
    /// <remarks>
    /// Answers with the token in the one form it will ever be readable, so the caller shows it at
    /// once and stores nothing. It is listed and revoked afterwards as an access token, through
    /// <see cref="Connections"/> and <see cref="RevokeConnection"/>.
    /// <paramref name="expiresInDays"/> is 1-365; null asks for a token that does not expire.
    /// </remarks>
    public static object MintAccessToken(IReadOnlyList<string> permissions,
        int? expiresInDays = null, string? description = null, string? agent = null) =>
        new AccessTokenRequest("mintAccessToken", permissions, expiresInDays, description, agent);

    /// <summary>Start connecting Copilot. Answers with the URL a browser should open.</summary>
    public static object ConnectCopilot() => new KindOnly("connectCopilot");

    public static object DisconnectCopilot() => new KindOnly("disconnectCopilot");

    /// <summary>Change how one agent runs.</summary>
    public static object SetAgentMode(string agent, string mode) =>
        new AgentModeRequest("setAgentMode", agent, mode);

    /// <summary>Store a key for one service. Straight to the server; never cached here.</summary>
    public static object SaveAgentCredential(string serviceId, string key) =>
        new CredentialRequest("saveAgentCredential", serviceId, key);

    /// <summary>Ask the server whether a stored key works.</summary>
    public static object TestAgentCredential(string serviceId) =>
        new ServiceRequest("testAgentCredential", serviceId);

    public static object DeleteAgentCredential(string serviceId) =>
        new ServiceRequest("deleteAgentCredential", serviceId);

    /// <summary>
    /// What a list's external sync looks like: what is connected, what it could be linked to, and
    /// what it is linked to.
    /// </summary>
    /// <remarks>
    /// One command rather than three: the panel needs all of it before it can draw a single row,
    /// and three round trips to fill one panel is three chances to show it half done.
    /// </remarks>
    public static object ExternalSync(string listId) =>
        new WithListId("externalSync", listId);

    /// <summary>
    /// The account's side of external sync: per provider, whether it is connected, which account
    /// it is connected as, and every list it has linked — both ends of each named.
    /// </summary>
    /// <remarks>
    /// Account-wide where <see cref="ExternalSync"/> is one list's, because that is the shape of
    /// the Integrations page: a section per provider, headed "Connected as …" over its links.
    /// </remarks>
    public static object ExternalAccounts() => new KindOnly("externalAccounts");

    /// <summary>Google's "New List": make a list on Google and bind it to an Astrid list.</summary>
    /// <remarks>
    /// One command because it is one gesture. The core also owns the half-done state — a list made
    /// on Google that could not be bound is adopted by the next attempt rather than duplicated.
    /// </remarks>
    public static object CreateAndLinkGoogleList(string listId, string name) =>
        new ListNamedRequest("createAndLinkGoogleList", listId, name);

    /// <summary>The URL to open in a browser to connect a provider.</summary>
    public static object ConnectProvider(string provider) =>
        new ProviderRequest("connectProvider", provider);

    public static object DisconnectProvider(string provider) =>
        new ProviderRequest("disconnectProvider", provider);

    /// <summary>Mirror a list to a container on the other side.</summary>
    public static object LinkList(string provider, string listId, string containerId) =>
        new LinkRequest("linkList", provider, listId, containerId);

    public static object UnlinkList(string provider, string linkId) =>
        new UnlinkRequest("unlinkList", provider, linkId);

    /// <summary>Which look the app wears, and the ones it could.</summary>
    public static object Theme() => new KindOnly("theme");

    /// <summary>Choose a look. Per installation, not per account.</summary>
    public static object SetTheme(string theme) => new ThemeRequest("setTheme", theme);

    /// <summary>How much of a title a row shows, the ones it could, and the line count (DS19).</summary>
    public static object TitleDisplay() => new KindOnly("titleDisplay");

    /// <summary>Choose how much of a title a row shows. Per installation, like the look.</summary>
    public static object SetTitleDisplay(string display) =>
        new TitleDisplayRequest("setTitleDisplay", display);

    /// <summary>The My Tasks entry for the sidebar: the view the app opens on.</summary>
    public static object MyTasksList() => new KindOnly("myTasksList");

    /// <summary>Fetch My Tasks' filters from the account.</summary>
    public static object RefreshMyTasks() => new KindOnly("refreshMyTasks");

    /// <summary>Set one filter on one list.</summary>
    /// <remarks>
    /// Not an <c>updateList</c> from here: where a filter is written depends on what is being
    /// filtered — a list's go on the list, My Tasks' go on the account — and that is a decision.
    /// A null <paramref name="value"/> clears the filter, and is sent as an explicit <c>null</c>:
    /// the core refuses a value that is left out (task d5c40949).
    /// </remarks>
    public static object SetFilter(string listId, string field, string? value) =>
        new FilterRequest("setFilter", listId, field, value);

    /// <summary>How Google lists get linked, and what a list made here is called.</summary>
    public static object GoogleSyncMode() => new KindOnly("googleSyncMode");

    /// <summary>Choose how Google lists get linked.</summary>
    /// <remarks>
    /// The choice is the account's rather than this machine's, so somebody who turns on "every
    /// list" at a desk finds it on their laptop too.
    /// </remarks>
    public static object SetGoogleSyncMode(string mode) =>
        new SyncModeRequest("setGoogleSyncMode", mode);

    /// <summary>
    /// Run one Google pass over every linked list.
    /// </summary>
    /// <remarks>
    /// GitHub needs no equivalent: a cron on the server does that one, so a list linked here syncs
    /// whether or not this app is running.
    /// </remarks>
    public static object SyncExternal() => new KindOnly("syncExternal");

    /// <summary>Whether the first-run tour has been seen on this machine.</summary>
    /// <remarks>
    /// Per installation rather than per account: it is about where this app's hotkey is and what
    /// its palette does, and somebody who has used Astrid for a year on a laptop still wants to be
    /// told that the first time they open it on a desktop.
    /// </remarks>
    public static object HasSeenTour() => new KindOnly("hasSeenTour");

    /// <summary>Remember that the tour has been seen.</summary>
    public static object TourSeen() => new KindOnly("tourSeen");

    /// <summary>Everything one box can find: commands, lists, tasks, ranked.</summary>
    /// <remarks>
    /// The matcher is the Mac's, character for character. The ranking is what a palette is, and
    /// two clients that rank differently are two products — typing the same three letters has to
    /// put the same row first.
    /// </remarks>
    public static object Palette(string query) => new PaletteRequest("palette", query);

    /// <summary>The three numbers on this account's profile.</summary>
    public static object ProfileStats() => new KindOnly("profileStats");

    /// <summary>Write everything this account has to a file on this machine.</summary>
    /// <remarks>
    /// Straight to a path rather than back across the boundary: an export is somebody's entire
    /// history, and carrying megabytes through JSON to hand them to a save dialog would be work
    /// for its own sake.
    /// </remarks>
    public static object ExportAccount(string format, string path) =>
        new ExportRequest("exportAccount", format, path);

    /// <summary>
    /// Change the signed-in user's name, photo, or both (task 19fd9289). The photo is a file on
    /// this machine; the core uploads it and puts its address on the profile.
    /// </summary>
    public static object UpdateProfile(string? name, string? photoPath) =>
        new ProfileRequest("updateProfile", name, photoPath);

    /// <summary>Send the verification email again.</summary>
    public static object ResendVerification() => new KindOnly("resendVerification");

    /// <summary>
    /// Change the signed-in user's email address (task 4c285039). The address changes only when
    /// the link in the mail is followed, so the answer says verification was asked for — the
    /// account screen keeps showing the old address until the server says otherwise.
    /// </summary>
    public static object ChangeEmail(string email) => new EmailRequest("changeEmail", email);

    /// <summary>The contacts this account imported for collaborator suggestions (task 438494c7).</summary>
    public static object Contacts() => new KindOnly("contacts");

    /// <summary>Remove every imported contact.</summary>
    public static object ClearContacts() => new KindOnly("clearContacts");

    /// <summary>The passkeys the account signs in with (task 19fd9289).</summary>
    public static object Passkeys() => new KindOnly("passkeys");

    /// <summary>Rename a passkey.</summary>
    public static object RenamePasskey(string id, string name) =>
        new PasskeyNameRequest("renamePasskey", id, name);

    /// <summary>Revoke a passkey.</summary>
    public static object RevokePasskey(string id) => new WithId("revokePasskey", id);

    /// <summary>
    /// Begin registering a passkey (task 4c285039). Answers the server's registration options and
    /// a <c>sessionId</c>: the options go to Windows Hello unchanged, and the session id comes
    /// back to <see cref="RegisterPasskey"/>. The two calls are one ceremony.
    /// </summary>
    public static object PasskeyRegistrationOptions() => new KindOnly("passkeyRegistrationOptions");

    /// <summary>
    /// Finish registering a passkey (task 4c285039) with what Windows Hello signed.
    /// <paramref name="attestation"/> is the platform's registration response, passed through
    /// whole — its shape is the WebAuthn spec's, and neither this shell nor the core reads it.
    /// </summary>
    public static object RegisterPasskey(
        IReadOnlyDictionary<string, object?> attestation,
        string sessionId,
        string? name) =>
        new RegisterPasskeyRequest("registerPasskey", sessionId, attestation, name);

    /// <summary>
    /// Delete the account for good. The core refuses anything but the exact phrase, as the server
    /// does, and signs out afterwards.
    /// </summary>
    public static object DeleteAccount(string confirmation) =>
        new DeleteAccountRequest("deleteAccount", confirmation);

    /// <summary>The account and its reminder settings, from the cache.</summary>
    public static object Settings() => new KindOnly("settings");

    /// <summary>Fetch the account and its settings from the server.</summary>
    public static object RefreshSettings() => new KindOnly("refreshSettings");

    /// <summary>
    /// Change the reminder settings.
    /// </summary>
    /// <remarks>
    /// The fields are the server's — <c>enablePushReminders</c>, <c>dailyDigestTime</c> — and they
    /// are merged into what is stored, so one toggle does not clear everything else this account
    /// has chosen, possibly on another client.
    /// </remarks>
    public static object UpdateReminderSettings(IReadOnlyDictionary<string, object?> changes) =>
        new SettingsRequest("updateReminderSettings", changes);

    /// <summary>
    /// Change the account's task defaults or its task-detail layout (task c0f3db19). One field at
    /// a time, merged in the core, refused there when the server would refuse it.
    /// </summary>
    public static object UpdateSmartTaskSettings(IReadOnlyDictionary<string, object?> changes) =>
        new SettingsRequest("updateSmartTaskSettings", changes);

    /// <summary>Start timing a task.</summary>
    /// <remarks>
    /// The start time is kept in the cache rather than in memory, so a timer survives a restart —
    /// on Apple it does not, and a timer left running an hour ago is simply lost.
    /// </remarks>
    public static object StartTimer(string taskId) => new WithTaskId("startTimer", taskId);

    /// <summary>Stop timing, and record what the session was worth.</summary>
    public static object StopTimer(string taskId) => new WithTaskId("stopTimer", taskId);

    /// <summary>
    /// The files on a task: its own, and its comments'.
    /// </summary>
    /// <remarks>
    /// There is no attach-to-task endpoint anywhere. A file reaches a task by being uploaded and
    /// then named by a comment, which is why the Mac's attachments section was empty on nearly
    /// every task until it started gathering both.
    /// </remarks>
    public static object Attachments(string taskId) =>
        new WithTaskId("attachments", taskId);

    /// <summary>Fetch a file's bytes; answers with the path they were written to.</summary>
    public static object DownloadAttachment(string taskId, string fileId) =>
        new DownloadRequest("downloadAttachment", taskId, fileId);

    /// <summary>Attach a file from this machine, and post the comment that carries it.</summary>
    /// <remarks>
    /// Works offline, like every other write here: the bytes are copied into a pending directory
    /// and the journal row names the copy, so the file survives the original being moved away.
    /// </remarks>
    public static object AttachFile(string taskId, string path, string? content = null) =>
        new AttachRequest("attachFile", taskId, path, content);

    /// <summary>
    /// What a list is filtered and sorted by, and what else it could be.
    /// </summary>
    /// <remarks>
    /// Setting one is an ordinary <see cref="UpdateList"/> carrying the field the group names.
    /// The values are the ones the core's rules match on — they are saved on the list and read by
    /// every client, so one spelled differently would be a filter the others keep and this one
    /// silently ignores.
    /// </remarks>
    public static object FilterOptions(string listId) =>
        new WithListId("filterOptions", listId);

    /// <summary>A list's conversation, from the cache.</summary>
    public static object Chat(string listId) => new WithListId("chat", listId);

    /// <summary>Catch the conversation up with the server.</summary>
    /// <remarks>
    /// Separate from <see cref="Chat"/> so a panel draws instantly from what is already on this
    /// machine and catches up afterwards — the same order the task list uses.
    /// </remarks>
    public static object RefreshChat(string listId) => new WithListId("refreshChat", listId);

    /// <summary>Say something. In the transcript before this returns.</summary>
    /// <remarks>
    /// Always with <c>askAstrid</c> (task a5044a6d): the core decides whether Astrid is the one to
    /// answer, and its Outbox asks her once the message is delivered, on a later launch if need be.
    /// Left out, the core asks nobody. Empty, because Windows has no on-device model to offer.
    /// Answers a <see cref="SentChatMessage"/>, which says what it decided.
    /// </remarks>
    public static object SendChatMessage(string channelId, string content, string? replyToId = null) =>
        new SendMessageRequest("sendChatMessage", channelId, content, replyToId, new AskAstrid());

    /// <summary>
    /// What the person's own computer is doing with their messages (task b3ac35c9, ADEV-1288): in
    /// one conversation, or with no channel just whether it has checked in.
    /// </summary>
    /// <remarks>Asked of the server each time, so it fails offline.</remarks>
    public static object ChatComputer(string? channelId = null) =>
        new ChatComputerRequestBody("chatComputer", channelId);

    /// <summary>
    /// Who a list is shared with, and what this account may do about it.
    /// </summary>
    /// <remarks>
    /// Reaches the network. Membership is not a local fact: a cached member list a day old is how
    /// somebody removed last week is still offered a role.
    /// </remarks>
    public static object ListMembers(string listId) =>
        new WithListId("listMembers", listId);

    /// <summary>Invite somebody by email.</summary>
    public static object InviteToList(string listId, string email, string role) =>
        new InviteRequest("inviteToList", listId, email, role);

    public static object SetMemberRole(string listId, string userId, string role) =>
        new MemberRoleRequest("setMemberRole", listId, userId, role);

    public static object RemoveMember(string listId, string userId) =>
        new MemberRequest("removeMember", listId, userId);

    /// <summary>Leave a list somebody else owns.</summary>
    public static object LeaveList(string listId) => new WithListId("leaveList", listId);

    // ── The people in a project (task 4842c482) ─────────────────────────────────────────────
    //
    // Every change is online only in the core and never journalled: it opens or closes every list
    // in the project. The previews answer from the cache.

    /// <summary>A project's people and pending invitations as last read, from the cache.</summary>
    public static object ProjectMembers(string projectId) =>
        new WithProjectOnly("projectMembers", projectId);

    /// <summary><see cref="ProjectMembers"/>, asked of the server first. Fails offline.</summary>
    public static object RefreshProjectMembers(string projectId) =>
        new WithProjectOnly("refreshProjectMembers", projectId);

    /// <summary>Invite an address to the whole project; somebody with an account is in at once.</summary>
    public static object InviteToProject(string projectId, string email, string role) =>
        new ProjectInviteRequest("inviteToProject", projectId, email, role);

    public static object SetProjectMemberRole(string projectId, string userId, string role) =>
        new ProjectMemberRoleRequest("setProjectMemberRole", projectId, userId, role);

    /// <summary>
    /// Take somebody out of a project; <paramref name="alsoFromLists"/> takes their own seats on its
    /// lists too, where the reader may. Show <see cref="PreviewProjectDeparture"/> first.
    /// </summary>
    public static object RemoveProjectMember(string projectId, string userId, bool alsoFromLists) =>
        new RemoveProjectMemberRequest("removeProjectMember", projectId, userId, alsoFromLists);

    public static object LeaveProject(string projectId) => new WithProjectOnly("leaveProject", projectId);

    public static object SetProjectInvitationRole(string projectId, string invitationId, string role) =>
        new ProjectInvitationRoleRequest("setProjectInvitationRole", projectId, invitationId, role);

    public static object CancelProjectInvitation(string projectId, string invitationId) =>
        new ProjectInvitationRequest("cancelProjectInvitation", projectId, invitationId);

    /// <summary>Who gains and loses access if the list goes to a project, or with null, to none.</summary>
    public static object PreviewListMove(string listId, string? projectId) =>
        new SetListProjectRequest("previewListMove", listId, projectId);

    /// <summary>What taking somebody out leaves them; with no person, what leaving means for the reader.</summary>
    public static object PreviewProjectDeparture(string projectId, string? userId) =>
        new ProjectDepartureRequest("previewProjectDeparture", projectId, userId);

    /// <summary>Who the owner may hand this list to. Four states, never a bare error.</summary>
    public static object EligibleNewOwners(string listId) => new WithListId("eligibleNewOwners", listId);

    /// <summary>Hand the list to another member and leave it, in one call.</summary>
    public static object TransferListOwnership(string listId, string newOwnerId) =>
        new TransferRequest("transferListOwnership", listId, newOwnerId);

    /// <summary>
    /// The board a list belongs to: its columns, and the cards in each.
    /// </summary>
    /// <remarks>
    /// Cards come back as rows, so a card draws with the same converters a list row does. Which
    /// columns a board has and which one a card is in is decided in the core and locked against
    /// astrid-web's own implementation — a card in the wrong column looks like somebody moved it,
    /// and a card in no column looks like it was deleted.
    /// </remarks>
    /// <param name="doneSince">
    /// How far back Done reaches, when the header names a period (task c8be8a46): an RFC 3339
    /// instant or <c>"all"</c>. Done then holds every card finished since it, in place of the list's
    /// own completion filter and window. Null is the list's own window.
    /// </param>
    public static object Board(string listId, int? limit = null, string? doneSince = null) =>
        new BoardRequest("board", listId, limit, doneSince);

    /// <summary>
    /// Which lists this person's multi-list board for a project draws as rows, and which could be
    /// added (task f8b844dd; core AWTD-1676, web AWTD-1660).
    /// </summary>
    /// <remarks>
    /// The answer carries both <c>savedListIds</c> — what the server holds, null for nothing saved
    /// — and <c>rowListIds</c>, the rows to draw. They are not the same question: nothing saved
    /// means the project's own lists, and an empty list means a board somebody emptied on purpose.
    /// See <see cref="ProjectBoardRowsAnswer"/>.
    /// </remarks>
    public static object ProjectBoardRows(string projectId) =>
        new ProjectRowsRequest("projectBoardRows", projectId, null, null, null);

    /// <summary>
    /// Save which lists are rows: the whole ordered set, or one added, or one removed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Exactly one of the three, which is why they are separate parameters and not one. The core
    /// does the arithmetic against the rows it last drew, so adding a row does not mean reading
    /// the set, appending to it and writing it back from here — a race the web does not have
    /// either.
    /// </para>
    /// <para>
    /// An empty <paramref name="listIds"/> is sent as <c>[]</c> rather than omitted, because that
    /// is the write that empties a board on purpose. The serializer drops nulls, so the two other
    /// parameters disappear when they are not the one being used.
    /// </para>
    /// </remarks>
    /// <summary>A board's goals and guardrails, cached; the round trip refreshes the cache (core ADEV-187).</summary>
    public static object GetProjectGoals(string projectId) =>
        new ProjectGoalsRequest("getProjectGoals", projectId);

    /// <summary>The goals of the board a list is on; <see cref="SetListGoals"/> writes them.</summary>
    public static object GetListGoals(string listId) =>
        new ListGoalsRequest("getListGoals", listId);

    /// <summary>
    /// Replace a board's goals and guardrails, the whole value (core ADEV-187).
    /// </summary>
    /// <remarks>
    /// A row with no id is new and the server assigns it one; a blank row is dropped there. Sent
    /// at once and journalled through the Outbox only when offline.
    /// </remarks>
    public static object SetProjectGoals(string projectId, IReadOnlyList<GoalDraft> goals,
        IReadOnlyList<GuardrailDraft> guardrails) =>
        new SetProjectGoalsRequest("setProjectGoals", projectId, goals, guardrails);

    /// <summary>
    /// Replace the goals and guardrails of the project a list is in, from the list (core ADEV-588,
    /// web ADEV-476, task a2174b80).
    /// </summary>
    /// <remarks>
    /// A list in no project is fine: the server makes its goals-only project on the first save. The
    /// echo answers for the list. Sent at once, and journalled through the Outbox only when offline.
    /// </remarks>
    public static object SetListGoals(string listId, IReadOnlyList<GoalDraft> goals,
        IReadOnlyList<GuardrailDraft> guardrails) =>
        new SetListGoalsRequest("setListGoals", listId, goals, guardrails);

    /// <summary>
    /// A project's connectors to outside services, cached (core ADEV-590, task 39457485). Answers
    /// <see cref="ProjectConnectors"/>; offline, the cache answers. A refusal (an agent, not an
    /// owner or admin, the capability off) is a failure: draw no section.
    /// </summary>
    public static object GetProjectConnectors(string projectId) =>
        new ProjectConnectorsRequest("getProjectConnectors", projectId);

    /// <summary>
    /// Connect a service to a project. <paramref name="sourceKind"/> is <c>metric</c>,
    /// <c>experiment</c> or <c>estimator</c>; the endpoint and credential only when the rules
    /// door's <c>projectSourceConnectFields</c> asks for them.
    /// </summary>
    /// <remarks>
    /// Online only and never journalled: a credential is not kept in the Outbox. Answers the new
    /// <see cref="Connector"/>.
    /// </remarks>
    public static object ConnectProjectSource(string projectId, string sourceKind, string serviceKey,
        string? endpointUrl = null, string? credential = null) =>
        new ConnectProjectSourceRequest("connectProjectSource", projectId, sourceKind, serviceKey,
            endpointUrl, credential);

    /// <summary>
    /// Call a connector's service once and record how it went. Online only. A service that did not
    /// answer is <c>ok: false</c> in the <see cref="ConnectorTest"/>, not a failed command.
    /// </summary>
    public static object TestProjectConnector(string projectId, string connectorId, string? metricKey = null) =>
        new ConnectorRequest("testProjectConnector", projectId, connectorId, metricKey);

    /// <summary>Remove a connector. Online only. Answers the remaining <see cref="ProjectConnectors"/>.</summary>
    public static object RemoveProjectConnector(string projectId, string connectorId) =>
        new ConnectorRequest("removeProjectConnector", projectId, connectorId, null);

    /// <summary>
    /// A list's orchestration policy, both stored layers and the effective one (core ADEV-590).
    /// Cached; offline the cache answers, and with none cached it fails.
    /// </summary>
    public static object GetListOrchestrationPolicy(string listId) =>
        new ListOrchestrationPolicyRequest("getListOrchestrationPolicy", listId);

    /// <summary>
    /// Save a project's <c>tradeoff</c> policy — "How ideas are judged". Null switches it off. Only
    /// that key is written; the project's other policy keys are kept as stored. Online only.
    /// Answers <see cref="ProjectOrchestrationPolicy"/>.
    /// </summary>
    public static object SetProjectTradeoff(string projectId, JsonElement? tradeoff) =>
        new SetProjectTradeoffRequest("setProjectTradeoff", projectId, tradeoff);

    /// <summary>
    /// Save a list's own agent-policy override (core ADEV-593, task 995db69f). <paramref name="policy"/>
    /// replaces the stored override whole — null clears it and the list follows its project.
    /// <paramref name="preset"/> (<c>person</c>, <c>ask</c> or <c>own</c>) is written over its nine
    /// autonomy values by the core first. Online only. Answers <see cref="ListOrchestrationPolicy"/>.
    /// </summary>
    public static object SetListOrchestrationPolicy(string listId, JsonElement? policy, string? preset = null) =>
        new SetListOrchestrationPolicyRequest("setListOrchestrationPolicy", listId, policy, preset);

    /// <summary>
    /// Save a project's whole agent-policy override, "This project" in list settings (core
    /// ADEV-593, task 52979461). Same arguments and rules as <see cref="SetListOrchestrationPolicy"/>.
    /// Online only. Answers <see cref="ProjectOrchestrationPolicy"/>, the project's view: a list
    /// re-reads <see cref="GetListOrchestrationPolicy"/> after it.
    /// </summary>
    public static object SetProjectOrchestrationPolicy(string projectId, JsonElement? policy, string? preset = null) =>
        new SetProjectOrchestrationPolicyRequest("setProjectOrchestrationPolicy", projectId, policy, preset);

    public static object SaveProjectBoardRows(string projectId,
        IReadOnlyList<string>? listIds = null, string? addListId = null,
        string? removeListId = null) =>
        new ProjectRowsRequest("saveProjectBoardRows",
            projectId, listIds, addListId, removeListId);

    /// <summary>
    /// Save part of this person's project view — its mode and its sort — beside the rows they
    /// chose (core ADEV-766, task d354ed6c).
    /// </summary>
    /// <remarks>
    /// A patch: a key left out stays as saved. Online only, like the rows, because the server
    /// checks a view preference against what this person can see. Answers as
    /// <see cref="ProjectBoardRows"/>.
    /// </remarks>
    public static object SaveProjectView(string projectId, string? viewMode = null,
        string? sortBy = null) =>
        new ProjectViewSaveRequest("saveProjectBoardRows", projectId,
            new ProjectViewPatch(viewMode, sortBy));

    /// <summary>
    /// Save one field of this person's project view — its sort or one of its filters, as a pick
    /// in Sort &amp; Filters names it — or clear it with a null <paramref name="value"/> (task
    /// 4519f4a6).
    /// </summary>
    /// <remarks>
    /// The same patch as <see cref="SaveProjectView"/>, but able to send an explicit
    /// <c>null</c>: the core reads <c>null</c> as "clear it" and an absent key as "leave it", and
    /// the serializer drops null properties. A dictionary's values are not dropped, so the field
    /// travels as one. Which fields exist, and what each value means, is the core's and the
    /// server's to check. Online only; answers as <see cref="ProjectBoardRows"/>.
    /// </remarks>
    public static object SaveProjectViewField(string projectId, string field, string? value) =>
        new ProjectViewFieldSaveRequest("saveProjectBoardRows", projectId,
            new Dictionary<string, string?> { [field] = value });

    /// <summary>
    /// A project opened like a list whose tasks are the tasks of its lists (core ADEV-782, spec
    /// PROJECT_VIEW.md; task d354ed6c). Built from the store, so offline is the ordinary case.
    /// </summary>
    /// <remarks>
    /// <paramref name="viewMode"/> wins over the saved one, so the switch can flip before its save
    /// returns. Answers <see cref="ProjectViewAnswer"/>: the groups (lanes or sections), each
    /// drawn task's row once, and where a new task goes.
    /// </remarks>
    /// <param name="doneSince">How far back Done reaches, as <see cref="Board"/> takes it (task 53f29b58).</param>
    public static object ProjectView(string projectId, bool wide = true, string? viewMode = null,
        int? limit = null, string? doneSince = null) =>
        new ProjectViewRequest("projectView", projectId, wide, viewMode, limit, doneSince);

    /// <summary>
    /// The project view's Sort &amp; Filters (core ADEV-786, task 4519f4a6): a list's groups, filled
    /// from this person's saved view of the project, with <c>sortBy</c> offering List and "Also in"
    /// limited to the project's lists. Every pick's field and value is what
    /// <see cref="SaveProjectViewField"/> takes. Answers <see cref="ProjectViewFilterOptions"/>.
    /// </summary>
    public static object ProjectViewFilterOptions(string projectId, bool wide = true) =>
        new ProjectViewFilterOptionsRequest("projectViewFilterOptions", projectId, wide);

    /// <summary>
    /// The list a task added in the project view goes to: the group it was added in, else the one
    /// list the view is filtered to, else the person's default list. Answers <c>{ listId }</c>.
    /// </summary>
    public static object ProjectViewNewTaskList(string projectId, string? groupListId = null) =>
        new ProjectViewNewTaskListRequest("projectViewNewTaskList", projectId, groupListId);

    /// <summary>
    /// Drop a card in the project view (spec rule 6). With <paramref name="groupListId"/> it is
    /// that list's reorder; without, the flat board, where only another column writes anything.
    /// </summary>
    /// <remarks>
    /// Every write goes through the core's services and the Outbox; a drop on Done completes
    /// through the completion service. A drop on Waiting may need <paramref name="wait"/>, asked
    /// for only once the core says so.
    /// </remarks>
    public static object MoveProjectViewCard(string projectId, string taskId, string columnId,
        int index = 0, string? groupListId = null, WaitCondition? wait = null) =>
        new MoveProjectViewCardRequest("moveProjectViewCard", projectId, taskId, columnId, index,
            groupListId, wait?.DueDateTime, wait?.IsAllDay, wait?.WaitOnTaskId,
            wait?.KeepAssigneeOrNull);

    /// <summary>
    /// Every cached board, in the wire shape (<see cref="ProjectSummary"/>): what names the
    /// projects list settings' project picker offers, and the project's key (task 1b37ff8d).
    /// </summary>
    public static object Projects() => new KindOnly("projects");

    /// <summary>
    /// What a list's project picker may offer (astrid-ios AITD-680, D68): whether it may leave
    /// its project, where it may move, ids only, ordered by name. Answers <see cref="ListProjectMoves"/>.
    /// </summary>
    public static object ListProjectMoves(string listId) =>
        new WithListId("listProjectMoves", listId);

    /// <summary>
    /// Move a list into a project, or out of one with a null <paramref name="projectId"/> (the
    /// serializer drops it, and the core reads a missing one as null). Checked against D68 in the
    /// core first, applied at once and sent through the Outbox; a server refusal puts it back.
    /// </summary>
    public static object SetListProject(string listId, string? projectId) =>
        new SetListProjectRequest("setListProject", listId, projectId);

    /// <summary>Turn a list into a board in one request — list settings' Create a project. Online only.</summary>
    public static object CreateBoardForList(string listId) =>
        new WithListId("createBoardForList", listId);

    /// <summary>
    /// Change a project's task-id key (core ADEV-586; the owner's alone). Only the key is sent.
    /// Online only; a refusal (403, or 409 for a key already taken) puts the cache back.
    /// </summary>
    public static object UpdateProjectKey(string projectId, string key) =>
        new UpdateProjectKeyRequest("updateProject", projectId, key);

    /// <summary>
    /// One row of a project's multi-list board: that list's cards under the PROJECT's columns.
    /// </summary>
    /// <remarks>
    /// Answers in <see cref="Board"/>'s shape, so a row draws with the column views and the card
    /// converters the single-list board already has. Which column a card is in is the core's
    /// decision against the project's columns — a role this project has no column for is the
    /// Inbox, and a row list with no board of its own still draws its cards.
    /// </remarks>
    /// <param name="doneSince">How far back Done reaches, as <see cref="Board"/> takes it (task e68cd584).</param>
    public static object ProjectBoardRow(string projectId, string listId, int? limit = null,
        bool? idsOnly = null, string? doneSince = null) =>
        new ProjectRowRequest("projectBoardRow", projectId, listId, limit, idsOnly, doneSince);

    /// <summary>Move a card to a column.</summary>
    /// <param name="wait">
    /// The wait condition, when the column is Waiting and the user has answered for one. Omitted
    /// otherwise — and a first attempt is always omitted, because the condition is only asked for
    /// once the core says it is needed (<see cref="WaitCondition"/>).
    /// </param>
    public static object MoveTaskToColumn(string taskId, string columnId, string listId,
        WaitCondition? wait = null) =>
        new MoveRequest("moveTaskToColumn", taskId, columnId, listId,
            wait?.DueDateTime, wait?.IsAllDay, wait?.WaitOnTaskId, wait?.KeepAssigneeOrNull);

    /// <summary>
    /// When to be reminded about one task, and the instant each choice means.
    /// </summary>
    /// <remarks>
    /// Offsets from the due time rather than a clock: "an hour before" is what somebody means, and
    /// an hour before a time is not the same wall-clock answer across a daylight-saving boundary.
    /// </remarks>
    public static object ReminderOptions(string taskId) =>
        new WithTaskId("reminderOptions", taskId);

    /// <summary>
    /// Reminders that have come due and have not been shown yet.
    /// </summary>
    /// <remarks>
    /// The server owns push and email — it knows about quiet hours, digests, and every device
    /// somebody owns. This is only what a running client can notice: that a reminder's time has
    /// arrived for the app open in front of them.
    /// </remarks>
    public static object RemindersDue() => new KindOnly("remindersDue");

    /// <summary>Remember that a reminder was shown, so it is not shown twice.</summary>
    public static object ReminderShown(string taskId) =>
        new WithTaskId("reminderShown", taskId);

    /// <summary>Move a reminder forward.</summary>
    /// <remarks>
    /// A write, not a timer: an in-memory snooze is lost on a restart, and it would leave the
    /// server's copy where it was, so the push still arrives at the original time.
    /// </remarks>
    public static object SnoozeReminder(string taskId, int minutes) =>
        new SnoozeRequest("snoozeReminder", taskId, minutes);

    /// <summary>
    /// The repeat presets, and how this task's repeat describes itself.
    /// </summary>
    /// <remarks>
    /// The summary comes back as parts carrying resource keys rather than a finished sentence: a
    /// sentence built by joining fragments is exactly what does not survive translation, where the
    /// order of "every 2 weeks" and "on Mondays" is not the English order.
    /// </remarks>
    public static object RepeatOptions(string taskId) =>
        new WithTaskId("repeatOptions", taskId);

    public static object AssigneeOptions(string taskId) =>
        new WithTaskId("assigneeOptions", taskId);

    /// <summary>Who a task on these lists could be assigned to, where there is no task (task dd6a4d23).</summary>
    /// <remarks>
    /// No list at all asks for the account's own agents and the reader, which is what a chat box
    /// needs: the people come with the list.
    /// </remarks>
    public static object AssigneeOptions(IReadOnlyList<string> listIds) =>
        new WithListIds("assigneeOptions", listIds);

    /// <summary>
    /// What quick-add's leading control shows before anything is typed, and who it may offer
    /// (task 8aa5732c).
    /// </summary>
    /// <remarks>
    /// A preview of the task <see cref="CreateTask"/> is about to make, produced by the core from
    /// the same <c>list_defaults</c> pass. Asked rather than worked out here: a list with no default
    /// assignee makes a task that is the reader's, so the control draws a checkbox, and a shell that
    /// decided that itself would show one thing and create another. <paramref name="listId"/> is
    /// null for a pseudo-list such as My Tasks.
    ///
    /// Re-asked after every pick, passing what has been chosen, because which of the three states a
    /// pick produces is the same rule. <paramref name="assigneeId"/> is <c>"unassigned"</c> for
    /// "nobody, on purpose" and null for "nothing chosen yet" — a bare null cannot carry both.
    /// </remarks>
    public static object QuickAddDefaults(string? listId, string? assigneeId = null,
        int? priority = null) =>
        new QuickAddDefaultsRequest("quickAddDefaults", listId, assigneeId, priority);

    public static object CurrentUser() => new KindOnly("currentUser");

    /// <summary>
    /// Find a task by what it says.
    /// </summary>
    /// <remarks>
    /// Over the cache: there is no server search endpoint, and every client matches over what it
    /// already has. Instant, and it works on a train.
    /// </remarks>
    public static object SearchTasks(string query, string? listId = null,
        bool? includeCompleted = null, int? limit = null) =>
        new SearchTasksRequest("searchTasks", query, listId, includeCompleted, limit);

    /// <summary>Whether there is a stored session. Not whether the server still accepts it.</summary>
    public static object IsSignedIn() => new KindOnly("isSignedIn");

    public static object OutboxStats() => new KindOnly("outboxStats");

    /// <summary>
    /// Give every write the server refused another go, then drain. Answers <c>{ "revived": n }</c>.
    /// </summary>
    /// <remarks>
    /// How many were given the chance, not how many got through — the core drains after reviving
    /// them and does not wait to see. A caller that wants to know whether they landed asks
    /// <see cref="OutboxStats"/> again afterwards (task 84e077ca).
    /// </remarks>
    public static object RetryDeadLetters() => new KindOnly("retryDeadLetters");

    /// <summary>
    /// What a pressed key means, given what is on screen.
    /// </summary>
    /// <remarks>
    /// The shell asks rather than knowing: the bare-key scheme is a cross-platform contract, and
    /// so is the guard about when a key may fire at all. Pure — no cache, no network — so it is
    /// safe to ask while a key is being handled.
    /// </remarks>
    public static object ResolveShortcut(string key, bool hasSelection = false,
        bool isTextFieldFocused = false, bool isModalPresented = false, int selectionCount = 0) =>
        new ShortcutRequest("resolveShortcut", key, hasSelection, selectionCount, isTextFieldFocused,
            isModalPresented);

    /// <summary>
    /// Do one action to every selected task (task ea9b2075, astrid-core ADEV-696).
    /// </summary>
    /// <remarks>
    /// There is no batch write: the core expands this into the single-task command each task would
    /// have run alone, one journal entry each, and skips — never half-applies — a task the person
    /// may not edit or a Waiting move with no condition for that task. Answers
    /// <see cref="SelectionOutcome"/>.
    /// </remarks>
    public static object ApplySelection(IReadOnlyList<string> taskIds, SelectionAction action) =>
        new ApplySelectionRequest("applySelection", taskIds, action);

    /// <summary>The whole scheme, for a shortcuts sheet.</summary>
    public static object Shortcuts() => new KindOnly("shortcuts");

    // ── Writes ───────────────────────────────────────────────────────────────────────────────

    public static object CreateTask(string title, IReadOnlyList<string>? listIds = null,
        string? description = null, int? priority = null, string? dueDateTime = null,
        bool? isAllDay = null, string? assigneeId = null, string? parentTaskId = null,
        string? statusRole = null, bool quickAdd = false, string? locale = null) =>
        new CreateTaskRequest("createTask", title, description, listIds ?? [], priority,
            dueDateTime, isAllDay, assigneeId, parentTaskId, statusRole, quickAdd, locale);

    /// <summary>Add a card at the bottom of a board column (task 95c7a68f).</summary>
    /// <remarks>
    /// One request, not a create followed by a move. The column decides the card's lists, its status
    /// role and — in Done — that it is already finished, and the core is where that is decided: a
    /// card created bare and moved afterwards is the Mac's AITD-328, where the role was lost in
    /// between and every card typed into a column turned up in the Inbox.
    /// </remarks>
    /// <param name="wait">
    /// The wait condition, for a card typed straight into Waiting — see <see cref="WaitCondition"/>.
    /// </param>
    /// <param name="priority">
    /// What the column field's priority picker chose, or null to leave the list's own default to
    /// fill it (task 71ad20a0).
    /// </param>
    /// <param name="assigneeId">
    /// What its assignee picker chose — a user id, or <c>unassigned</c>. Null as above.
    /// </param>
    public static object AddBoardCard(string listId, string columnId, string title,
        WaitCondition? wait = null, int? priority = null, string? assigneeId = null) =>
        new AddBoardCardRequest("addBoardCard", listId, columnId, title, priority, assigneeId,
            wait?.DueDateTime, wait?.IsAllDay, wait?.WaitOnTaskId, wait?.KeepAssigneeOrNull);

    /// <summary>
    /// Edit a task. <paramref name="changes"/> carries only what changed; a property present and
    /// null clears the field, and one that is absent leaves it alone.
    /// </summary>
    /// <remarks>
    /// <b>Cannot complete a task.</b> The core refuses a <c>completed</c> field here, because that
    /// path skips the repeat rollover. Use <see cref="CompleteTask"/>.
    /// </remarks>
    public static object UpdateTask(string taskId, IReadOnlyDictionary<string, object?> changes) =>
        new UpdateRequest("updateTask", taskId, null, changes);

    /// <summary>Complete or un-complete a task. The only way to do either.</summary>
    public static object CompleteTask(string taskId, bool completed) =>
        new CompleteRequest("completeTask", taskId, completed);

    public static object DeleteTask(string taskId) => new WithTaskId("deleteTask", taskId);

    /// <summary>
    /// Close a task as something other than done — <c>canceled</c>, <c>duplicate</c> or
    /// <c>not_planned</c> — or reopen it with <c>null</c> (task 016ce981). Not a way to complete
    /// one: a canceled close does not roll a repeating task forward, on purpose.
    /// </summary>
    public static object SetClosedReason(string taskId, string? closedReason) =>
        new ClosedReasonRequest("setClosedReason", taskId, closedReason);

    /// <summary>The board columns a task's menu can put it in, and which one it is in now.</summary>
    public static object TaskStatusOptions(string taskId) => new WithTaskId("taskStatusOptions", taskId);

    /// <summary>Put a task in a column from its menu: the same move a dragged card makes.</summary>
    /// <param name="wait">
    /// The wait condition — the same rule as a dragged card, because it is the same move
    /// (<see cref="WaitCondition"/>).
    /// </param>
    public static object SetTaskStatus(string taskId, string columnId, WaitCondition? wait = null) =>
        new StatusRequest("setTaskStatus", taskId, columnId,
            wait?.DueDateTime, wait?.IsAllDay, wait?.WaitOnTaskId, wait?.KeepAssigneeOrNull);

    /// <summary>Mint a link to the task other people can open. Online-only, like the web's.</summary>
    public static object ShareTask(string taskId) => new WithTaskId("shareTask", taskId);

    public static object SetTaskLists(string taskId, IReadOnlyList<string> listIds) =>
        new SetListsRequest("setTaskLists", taskId, listIds);

    /// <summary>The detail's list editor: what a task is in, what it could be added to (task d3f3b111).</summary>
    public static object ListPicks(string taskId, string query) =>
        new ListPicksRequest("listPicks", taskId, query);

    public static object AddTaskToList(string taskId, string listId) =>
        new TaskListRequest("addTaskToList", taskId, listId);

    public static object RemoveTaskFromList(string taskId, string listId) =>
        new TaskListRequest("removeTaskFromList", taskId, listId);

    /// <summary>Make a list and put the task in it. Colour and privacy are the core's to choose.</summary>
    public static object CreateListForTask(string taskId, string name) =>
        new CreateListForTaskRequest("createListForTask", taskId, name);

    /// <summary>A board's columns (task e5214fba), by the list the board was opened from.</summary>
    public static object AddBoardStatus(string listId, string name) =>
        new BoardStatusRequest("addBoardStatus", listId, null, name, null);

    public static object RenameBoardStatus(string listId, string role, string name) =>
        new BoardStatusRequest("renameBoardStatus", listId, role, name, null);

    /// <param name="direction"><c>up</c> or <c>down</c>.</param>
    public static object ReorderBoardStatus(string listId, string role, string direction) =>
        new BoardStatusRequest("reorderBoardStatus", listId, role, null, direction);

    public static object RemoveBoardStatus(string listId, string role) =>
        new BoardStatusRequest("removeBoardStatus", listId, role, null, null);

    /// <summary>The agents and repositories a list's coding-agent settings can be set to (task f44b4a0c).</summary>
    public static object ListAgentOptions(string listId) => new WithListId("listAgentOptions", listId);

    /// <summary>
    /// What a list has been doing over the last <paramref name="days"/> (task 48c624ad).
    /// </summary>
    /// <remarks>
    /// <paramref name="timeZone"/> is an IANA zone and should be this machine's, so that the
    /// days bucket like the reader's own calendar rather than UTC's — an evening west of
    /// Greenwich otherwise lands on the following day. The core normalises an unoffered window,
    /// so a stale picker cannot send one the server refuses.
    /// </remarks>
    public static object ListInsights(string listId, int days, string timeZone) =>
        new InsightsRequest("listInsights", listId, days, timeZone);

    /// <param name="wait">
    /// The wait condition, when <paramref name="statusRole"/> is the waiting role — see
    /// <see cref="WaitCondition"/>.
    /// </param>
    public static object SetTaskStatusRole(string taskId, string? statusRole,
        WaitCondition? wait = null) =>
        new StatusRoleRequest("setTaskStatusRole", taskId, statusRole,
            wait?.DueDateTime, wait?.IsAllDay, wait?.WaitOnTaskId, wait?.KeepAssigneeOrNull);

    public static object CreateList(string name, string? color = null) =>
        new CreateListRequest("createList", name, color);

    public static object UpdateList(string listId, IReadOnlyDictionary<string, object?> changes) =>
        new UpdateRequest("updateList", null, listId, changes);

    /// <summary>
    /// Make my current sort and filters the list's default view for everyone who has not chosen
    /// their own (task a10dcdfb, ADEV-694).
    /// </summary>
    /// <remarks>
    /// Owner or admin only, which the core decides: draw the control from
    /// <see cref="Bindings.FilterOptions.CanSetDefaultView"/>. Journaled, so it works offline.
    /// </remarks>
    public static object SetListDefaultView(string listId) =>
        new WithListId("setListDefaultView", listId);

    /// <summary>
    /// Drop my own sort and filters and follow the list's default again (task a10dcdfb, ADEV-694).
    /// On a list with no default, this clears them. Journaled, so it works offline.
    /// </summary>
    public static object ReturnToListDefaultView(string listId) =>
        new WithListId("returnToListDefaultView", listId);

    public static object DeleteList(string listId) => new WithListId("deleteList", listId);

    /// <summary>Put a picture from this machine on a list (task 3a913e52). Online-only, like the profile photo.</summary>
    public static object SetListImage(string listId, string path) =>
        new ListImageRequest("setListImage", listId, path);

    /// <summary>Where a list's picture can be drawn from: a local path or an address, or null for none.</summary>
    public static object ListImage(string listId) => new WithListId("listImage", listId);

    /// <summary>The public lists anybody may browse and copy, most copied first (task f6bc59e8). Online-only.</summary>
    public static object PublicLists() => new KindOnly("publicLists");

    /// <summary>Copy a public list, with its tasks, into this account. The server makes the copy.</summary>
    public static object CopyList(string listId) => new WithListId("copyList", listId);

    /// <summary>
    /// Open <em>one</em> public list by its id, for somebody who is not a member of it (core task
    /// c5f7d870, bound for task 6fc92134). Answers the list and what this reader may do in it.
    /// </summary>
    /// <remarks>
    /// Online-only, and deliberately <em>not cached</em> — opening somebody else's list is not
    /// joining it, so the list does not appear in <see cref="Lists"/> or in the sidebar and the
    /// caller must hold what it was handed. That is why this is not <see cref="CopyList"/>: filing
    /// a bug must not leave the Bugs &amp; Feedback list in somebody's sidebar.
    /// </remarks>
    public static object PublicList(string listId) => new WithListId("publicList", listId);

    /// <summary>
    /// A public list's rows, fetched from the server rather than the cache, with this account's own
    /// unsent ones for it (AATD-46; bound for task 6fc92134).
    /// </summary>
    /// <param name="list">
    /// The list as <see cref="PublicList"/> answered it. Required in practice: the core does not
    /// cache a public list, so without it the rows are projected against a synthesised empty one.
    /// </param>
    public static object FeaturedRows(string listId, JsonElement list) =>
        new FeaturedRowsRequest("featuredRows", listId, list);

    public static object SetListFavorite(string listId, bool favorite) =>
        new FavoriteRequest("setListFavorite", listId, favorite);

    /// <summary>
    /// The rows were dragged into this order (task 7883f710). Only the rows that were on screen;
    /// the core completes the list's order and journals it whole.
    /// </summary>
    public static object SetManualOrder(string listId, IReadOnlyList<string> order) =>
        new ManualOrderRequest("setManualOrder", listId, order);

    /// <param name="parentCommentId">The comment this one answers (task 97c817dd); null for a top-level one.</param>
    public static object PostComment(string taskId, string content, string? parentCommentId = null) =>
        new PostCommentRequest("postComment", taskId, content, parentCommentId);

    /// <summary>Change what a comment says. Offline through the Outbox, like posting one.</summary>
    public static object EditComment(string commentId, string content) =>
        new EditCommentRequest("editComment", commentId, content);

    /// <summary>What the comment box's popup should show for this text and caret (task 3271a0c5). Positions are UTF-16 units.</summary>
    public static object CommentSuggestions(string taskId, string text, int caret) =>
        new CommentSuggestionsRequest("commentSuggestions", taskId, text, caret);

    /// <summary>Put a chosen row into the text, the way the server will read it back.</summary>
    public static object ApplyCommentSuggestion(string text, int caret, string triggerKind, string id, string label) =>
        new ApplyCommentSuggestionRequest("applyCommentSuggestion", text, caret, triggerKind, id, label);

    public static object DeleteComment(string commentId) =>
        new CommentIdRequest("deleteComment", commentId);

    // ── The network ──────────────────────────────────────────────────────────────────────────

    public static object Sync() => new KindOnly("sync");

    public static object Drain() => new KindOnly("drain");

    /// <summary>
    /// Drop the live stream and connect again now, from a clean failure count.
    /// </summary>
    /// <remarks>
    /// For the moments the core cannot see: the machine woke, or the network came back, and neither
    /// the open connection nor the backoff it chose while the network was gone describes the world
    /// any more. Waiting one out can cost a minute of a stream that would connect immediately.
    /// </remarks>
    public static object ReconnectStream() => new KindOnly("reconnectStream");

    /// <summary>The device is back online: send the writes waiting for the network now.</summary>
    /// <remarks>
    /// The core stopped retrying a write made with no network (astrid-core 126596f): it waits for
    /// this, a sign-in, or a wake. Without it a change made offline sat in the outbox until one of
    /// the others happened. <c>NetworkWatch</c> sends it when connectivity comes back.
    /// </remarks>
    public static object NetworkRestored() => new KindOnly("networkRestored");

    /// <summary>
    /// Whether the live stream is connected: <c>{ "live": bool }</c>.
    /// </summary>
    /// <remarks>
    /// The other half of the <c>stream</c> changes, which are edges and so say nothing at all when
    /// there has been no edge. A window that only listened would have no opening value for a
    /// stream that has never connected — which is the state it is least able to explain and most
    /// needs to (task 1e4c959e).
    /// </remarks>
    public static object StreamState() => new KindOnly("streamState");

    public static object RefreshComments(string taskId) => new WithTaskId("refreshComments", taskId);

    /// <summary>
    /// Ask the server who a task, or a task on a list, can be given to (task 72241d08). It alone
    /// knows whose an agent is and whether this person may give it work. The core keeps the answer,
    /// so <see cref="AssigneeOptions(string)"/> and <see cref="QuickAddDefaults"/> say it next.
    /// </summary>
    public static object SearchAssignable(string? taskId, string? listId) =>
        new SearchRequest("searchUsers", string.Empty, taskId,
            string.IsNullOrEmpty(listId) ? [] : [listId], true);

    public static object RefreshCapabilities() => new KindOnly("refreshCapabilities");

    /// <summary>
    /// The public list this deployment's Report an Issue opens, or null when it names none —
    /// then the shell opens the web instead (task a4352b30).
    /// </summary>
    /// <remarks>
    /// Brand config, from the cached capabilities, because a feedback list id is a row in the
    /// deployment's own database: a value built into the client is right only for whichever server
    /// it was built against. iOS had Astrid's own production id compiled in, which sent a
    /// white-label build's users to Astrid's feedback list. So the shell carries no id of its own
    /// and asks for this one.
    /// </remarks>
    public static object FeedbackListId() => new KindOnly("feedbackListId");

    /// <summary>This user's feature flags, from the cache. Null for a flag the server has not been asked about.</summary>
    public static object Features() => new KindOnly("features");

    /// <summary>The global quick-add chord and its parts.</summary>
    public static object Hotkey() => new KindOnly("hotkey");

    /// <summary>Choose another chord. Refused with a reason when the shell could not register it.</summary>
    public static object SetHotkey(string chord) => new ChordRequest("setHotkey", chord);

    /// <summary>
    /// Open an editor in the one editing session, committing and closing whatever was open
    /// (PRODUCT_CONTRACT.md §6). The answer names what to commit or revert.
    /// </summary>
    public static object BeginEditing(string editor) => new EditorRequest("beginEditing", editor);

    /// <summary>Close an editor, committing it. A stale end — one already handed off — is ignored.</summary>
    public static object EndEditing(string editor) => new EditorRequest("endEditing", editor);

    /// <summary>Close an editor, reverting it: the only transition that discards.</summary>
    public static object CancelEditing(string editor) => new EditorRequest("cancelEditing", editor);

    /// <summary>Close the session, committing whatever was open: navigating away and backgrounding save.</summary>
    public static object CommitAllEditing() => new KindOnly("commitAllEditing");

    /// <summary>Copy a task into a list, with or without its comments. The server makes the copy.</summary>
    public static object CopyTask(string taskId, string? targetListId, bool includeComments) =>
        new CopyTaskRequest("copyTask", taskId, targetListId, includeComments);

    /// <summary>The inbox, from the cache.</summary>
    public static object Notifications() => new KindOnly("notifications");

    /// <summary>The inbox, after asking the server.</summary>
    public static object RefreshNotifications() => new KindOnly("refreshNotifications");

    public static object MarkNotificationsRead(IReadOnlyList<string> ids) =>
        new IdsRequest("markNotificationsRead", ids);

    /// <summary>Clear everything about these tasks, on every device (task 3fb8c8ac).</summary>
    public static object MarkTaskNotificationsRead(IReadOnlyList<string> taskIds) =>
        new NotificationTasksRequest("markTaskNotificationsRead", taskIds);

    /// <summary>Clear every mention in these chats, on every device (task 3fb8c8ac).</summary>
    public static object MarkChatNotificationsRead(IReadOnlyList<string> channelIds) =>
        new NotificationChatsRequest("markChatNotificationsRead", channelIds);

    public static object MarkAllNotificationsRead() => new KindOnly("markAllNotificationsRead");

    /// <summary>
    /// The list's settings again, after the server has been asked for the roster. Follows
    /// <see cref="ListMembers"/>, which answers from the cache so the flyout opens at once.
    /// </summary>
    public static object RefreshListMembers(string listId) => new WithListId("refreshListMembers", listId);

    /// <summary>Start signing in. Answers with the URL to open in the browser.</summary>
    public static object BeginSignIn() => new KindOnly("beginSignIn");

    /// <summary>Finish signing in, from the URL Windows activated the app with.</summary>
    public static object CompleteSignIn(string callbackUrl) =>
        new CallbackRequest("completeSignIn", callbackUrl);

    public static object CancelSignIn() => new KindOnly("cancelSignIn");

    public static object SignOut() => new KindOnly("signOut");

    // The shapes. One per distinct field set rather than one per command, so a new command that
    // takes a task id needs no new type.
    private sealed record KindOnly([property: JsonPropertyName("kind")] string Kind);

    private sealed record SidebarRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("currentUserId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CurrentUserId);

    private sealed record WithTaskId(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId);

    private sealed record WithListIds(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listIds")] IReadOnlyList<string> ListIds);

    private sealed record WithListId(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId);

    private sealed record ListBadgesRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("lists")] JsonElement Lists,
        [property: JsonPropertyName("myTasksId")] string? MyTasksId);

    private sealed record QuickAddDefaultsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string? ListId,
        [property: JsonPropertyName("assigneeId")] string? AssigneeId,
        [property: JsonPropertyName("priority")] int? Priority);

    private sealed record TransferRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("newOwnerId")] string NewOwnerId);

    private sealed record CommentIdRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("commentId")] string CommentId);

    private sealed record CopyTaskRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("targetListId")] string? TargetListId,
        [property: JsonPropertyName("includeComments")] bool IncludeComments);

    private sealed record IdsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("ids")] IReadOnlyList<string> Ids);

    private sealed record NotificationTasksRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskIds")] IReadOnlyList<string> TaskIds);

    private sealed record NotificationChatsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("channelIds")] IReadOnlyList<string> ChannelIds);

    private sealed record ChordRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("chord")] string Chord);

    private sealed record EditorRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("editor")] string Editor);

    private sealed record UnfilteredRowsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("list")] WithIdOnly? List,
        [property: JsonPropertyName("myTasks")] NoPreferences? MyTasks,
        [property: JsonPropertyName("limit")] int Limit,
        [property: JsonPropertyName("idsOnly")] bool IdsOnly);

    private sealed record WithIdOnly([property: JsonPropertyName("id")] string Id);

    private sealed record NoPreferences;

    private sealed record RowsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("surface")] string? Surface,
        [property: JsonPropertyName("offset")] int Offset,
        [property: JsonPropertyName("limit")] int? Limit);

    private sealed record CreateTaskRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("listIds")] IReadOnlyList<string> ListIds,
        [property: JsonPropertyName("priority")] int? Priority,
        [property: JsonPropertyName("dueDateTime")] string? DueDateTime,
        [property: JsonPropertyName("isAllDay")] bool? IsAllDay,
        [property: JsonPropertyName("assigneeId")] string? AssigneeId,
        [property: JsonPropertyName("parentTaskId")] string? ParentTaskId,
        // The board status the task is born with: a ROLE, never a list id — one bad list id
        // rejects the whole write. Null is the Inbox, which is the absence of a status.
        [property: JsonPropertyName("statusRole")] string? StatusRole,
        // True for the quick-add box, whose `#list` tags the core reads when the account has
        // smart parsing on (task 6ac2639a). The shell says where the title came from, not what
        // to do with it.
        [property: JsonPropertyName("quickAdd")] bool QuickAdd,
        // The reader's language tag, for the words the quick-add box reads out of a sentence —
        // "morgen" is tomorrow in German and a plain word in English.
        [property: JsonPropertyName("locale")] string? Locale);

    private sealed record AddBoardCardRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("columnId")] string ColumnId,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("priority")] int? Priority,
        [property: JsonPropertyName("assigneeId")] string? AssigneeId,
        [property: JsonPropertyName("dueDateTime")] string? DueDateTime,
        [property: JsonPropertyName("isAllDay")] bool? IsAllDay,
        [property: JsonPropertyName("waitOnTaskId")] string? WaitOnTaskId,
        [property: JsonPropertyName("keepAssignee")] bool? KeepAssignee);

    private sealed record UpdateRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string? TaskId,
        [property: JsonPropertyName("listId")] string? ListId,
        [property: JsonPropertyName("changes")] IReadOnlyDictionary<string, object?> Changes);

    private sealed record CompleteRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("completed")] bool Completed);

    private sealed record SetListsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("listIds")] IReadOnlyList<string> ListIds);

    private sealed record ListPicksRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("query")] string Query);

    private sealed record TaskListRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("listId")] string ListId);

    private sealed record CreateListForTaskRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("name")] string Name);

    private sealed record BoardStatusRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("role"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Role,
        [property: JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
        [property: JsonPropertyName("direction"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Direction);

    private sealed record StatusRoleRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("statusRole")] string? StatusRole,
        [property: JsonPropertyName("dueDateTime")] string? DueDateTime,
        [property: JsonPropertyName("isAllDay")] bool? IsAllDay,
        [property: JsonPropertyName("waitOnTaskId")] string? WaitOnTaskId,
        [property: JsonPropertyName("keepAssignee")] bool? KeepAssignee);

    private sealed record CreateListRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("color")] string? Color);

    private sealed record ListNamedRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("name")] string Name);

    private sealed record FavoriteRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("favorite")] bool Favorite);

    private sealed record ManualOrderRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("order")] IReadOnlyList<string> Order);

    private sealed record PostCommentRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("parentCommentId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ParentCommentId);

    private sealed record EditCommentRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("commentId")] string CommentId,
        [property: JsonPropertyName("content")] string Content);

    private sealed record CommentSuggestionsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("caret")] int Caret);

    private sealed record ApplyCommentSuggestionRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("caret")] int Caret,
        [property: JsonPropertyName("triggerKind")] string TriggerKind,
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("label")] string Label);

    private sealed record ThemeRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("theme")] string Theme);

    private sealed record TitleDisplayRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("display")] string Display);

    private sealed record PasteRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("files")] IReadOnlyList<string> Files,
        [property: JsonPropertyName("imageExtension"),
                   JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? ImageExtension,
        [property: JsonPropertyName("hasText")] bool HasText);

    private sealed record WebhookRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("url")] string Url,
        [property: JsonPropertyName("enabled")] bool Enabled,
        [property: JsonPropertyName("events")] IReadOnlyList<string> Events,
        [property: JsonPropertyName("agents")] IReadOnlyList<string> Agents,
        [property: JsonPropertyName("regenerateSecret")] bool RegenerateSecret);

    private sealed record RegisterAgentRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("name")] string Name,
        // Absent rather than empty when nothing is chosen: absent means the account's lists, and
        // an empty array would mean none of them.
        [property: JsonPropertyName("listIds"),
                   JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        IReadOnlyList<string>? ListIds,
        [property: JsonPropertyName("agentKind"),
                   JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? AgentKind = null);

    private sealed record UpdateAgentRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("agentId")] string AgentId,
        [property: JsonPropertyName("workFrom")] IReadOnlyDictionary<string, string> WorkFrom);

    private sealed record AgentIdRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("agentId")] string? AgentId);

    private sealed record AgentPhotoRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("agentId")] string AgentId,
        // Written even when null: the route only acts on an `image` key that is present, and the
        // core clears a photo by sending null rather than by leaving it out.
        [property: JsonPropertyName("image")] string? Image);

    /// <summary>The date an editor holds before the task exists (task 20517fb3).</summary>
    private sealed record DueDraftRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("draft")] DueDraft Draft);

    private sealed record DueDraft(
        [property: JsonPropertyName("dueDateTime")] string DueDateTime,
        [property: JsonPropertyName("isAllDay")] bool IsAllDay);

    /// <summary>A calendar day, as <c>YYYY-MM-DD</c>.</summary>
    private sealed record DayRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("day")] string Day);

    /// <summary>A time of day on a 24-hour clock, with no date attached.</summary>
    private sealed record TimeRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("hour")] int Hour,
        [property: JsonPropertyName("minute")] int Minute);

    /// <summary>A pair is addressed by its public half — the route matches nothing else.</summary>
    private sealed record ClientIdRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("clientId")] string ClientId);

    /// <summary>The row's kind is <c>connectionKind</c>: <c>kind</c> is the command's own word.</summary>
    private sealed record ConnectionRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("connectionKind")] string ConnectionKind,
        [property: JsonPropertyName("id")] string Id);

    private sealed record OAuthClientDraftRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("scopes")] IReadOnlyList<string> Scopes,
        [property: JsonPropertyName("grantTypes")] IReadOnlyList<string> GrantTypes,
        [property: JsonPropertyName("redirectUriText")] string RedirectUriText,
        [property: JsonPropertyName("toggleGrant"),
                   JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? ToggleGrant,
        [property: JsonPropertyName("clientId"),
                   JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? ClientId);

    private sealed record PresetRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("preset")] string Preset,
        [property: JsonPropertyName("agent")] string Agent);

    private sealed record AccessTokenRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("permissions")] IReadOnlyList<string> Permissions,
        [property: JsonPropertyName("expiresInDays")] int? ExpiresInDays,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("agent")] string? Agent);

    private sealed record AgentModeRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("agent")] string Agent,
        [property: JsonPropertyName("mode")] string Mode);

    private sealed record CredentialRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("serviceId")] string ServiceId,
        [property: JsonPropertyName("key")] string Key);

    private sealed record ServiceRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("serviceId")] string ServiceId);

    private sealed record ProviderRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("provider")] string Provider);

    private sealed record LinkRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("provider")] string Provider,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("containerId")] string ContainerId);

    private sealed record FilterRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("field")] string Field,
        [property: JsonPropertyName("value"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Value);

    private sealed record SyncModeRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("mode")] string Mode);

    private sealed record UnlinkRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("provider")] string Provider,
        [property: JsonPropertyName("linkId")] string LinkId);

    private sealed record PaletteRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("query")] string Query);

    private sealed record ExportRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("format")] string Format,
        [property: JsonPropertyName("path")] string Path);

    private sealed record FeaturedRowsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("list")] JsonElement List);

    private sealed record ListImageRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("path")] string Path);

    private sealed record InsightsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("days")] int Days,
        [property: JsonPropertyName("timeZone")] string TimeZone);

    private sealed record ProfileRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("photoPath")] string? PhotoPath);

    private sealed record DeleteAccountRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("confirmation")] string Confirmation);

    private sealed record SettingsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("changes")] IReadOnlyDictionary<string, object?> Changes);

    private sealed record DownloadRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("fileId")] string FileId);

    private sealed record AttachRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("path")] string Path,
        [property: JsonPropertyName("content")] string? Content);

    private sealed record ChatComputerRequestBody(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("channelId")] string? ChannelId);

    private sealed record SendMessageRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("channelId")] string ChannelId,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("replyToId")] string? ReplyToId,
        [property: JsonPropertyName("askAstrid")] AskAstrid AskAstrid);

    /// <summary>What this device can do about answering as Astrid itself: nothing.</summary>
    private sealed record AskAstrid;

    private sealed record InviteRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("role")] string Role);

    private sealed record MemberRoleRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("userId")] string UserId,
        [property: JsonPropertyName("role")] string Role);

    private sealed record MemberRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("userId")] string UserId);

    private sealed record BoardRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("limit")] int? Limit,
        [property: JsonPropertyName("doneSince")] string? DoneSince);

    private sealed record MoveRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("columnId")] string ColumnId,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("dueDateTime")] string? DueDateTime,
        [property: JsonPropertyName("isAllDay")] bool? IsAllDay,
        [property: JsonPropertyName("waitOnTaskId")] string? WaitOnTaskId,
        [property: JsonPropertyName("keepAssignee")] bool? KeepAssignee);

    private sealed record WithId(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("id")] string Id);

    private sealed record PasskeyNameRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name);

    private sealed record EmailRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("email")] string Email);

    private sealed record RegisterPasskeyRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("sessionId")] string SessionId,
        [property: JsonPropertyName("attestation")] IReadOnlyDictionary<string, object?> Attestation,
        [property: JsonPropertyName("name")] string? Name);

    private sealed record ClosedReasonRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("closedReason")] string? ClosedReason);

    private sealed record StatusRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("columnId")] string ColumnId,
        [property: JsonPropertyName("dueDateTime")] string? DueDateTime,
        [property: JsonPropertyName("isAllDay")] bool? IsAllDay,
        [property: JsonPropertyName("waitOnTaskId")] string? WaitOnTaskId,
        [property: JsonPropertyName("keepAssignee")] bool? KeepAssignee);

    private sealed record SnoozeRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("minutes")] int Minutes);

    private sealed record SearchTasksRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("query")] string Query,
        [property: JsonPropertyName("listId")] string? ListId,
        [property: JsonPropertyName("includeCompleted")] bool? IncludeCompleted,
        [property: JsonPropertyName("limit")] int? Limit);

    private sealed record DetailRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId);

    private sealed record BlockerRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("blockingTaskId")] string BlockingTaskId);

    private sealed record BlockerSearchRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("query")] string Query,
        [property: JsonPropertyName("limit")] int? Limit);

    private sealed record ShortcutRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("key")] string Key,
        [property: JsonPropertyName("hasSelection")] bool HasSelection,
        [property: JsonPropertyName("selectionCount")] int SelectionCount,
        [property: JsonPropertyName("isTextFieldFocused")] bool IsTextFieldFocused,
        [property: JsonPropertyName("isModalPresented")] bool IsModalPresented);

    private sealed record ApplySelectionRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("taskIds")] IReadOnlyList<string> TaskIds,
        [property: JsonPropertyName("action")] SelectionAction Action);

    private sealed record CallbackRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("callbackUrl")] string CallbackUrl);

    private sealed record SearchRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("query")] string Query,
        [property: JsonPropertyName("taskId")] string? TaskId,
        [property: JsonPropertyName("listIds")] IReadOnlyList<string> ListIds,
        [property: JsonPropertyName("includeAgents")] bool IncludeAgents);

    /// <summary>
    /// The read and the write of a project board's rows (task f8b844dd), which answer alike.
    /// </summary>
    /// <remarks>
    /// One record for both because the nulls are what distinguish them: the read sends the project
    /// id alone, and a write adds exactly one of the three. The serializer drops nulls, so a read
    /// built here is <c>{ kind, projectId }</c> and nothing more.
    /// </remarks>
    private sealed record ProjectRowsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("listIds")] IReadOnlyList<string>? ListIds,
        [property: JsonPropertyName("addListId")] string? AddListId,
        [property: JsonPropertyName("removeListId")] string? RemoveListId);

    private sealed record ProjectViewPatch(
        [property: JsonPropertyName("viewMode")] string? ViewMode,
        [property: JsonPropertyName("sortBy")] string? SortBy);

    private sealed record ProjectViewSaveRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("view")] ProjectViewPatch View);

    private sealed record ProjectViewFieldSaveRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("view")] IReadOnlyDictionary<string, string?> View);

    private sealed record ProjectViewRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("wide")] bool Wide,
        [property: JsonPropertyName("viewMode")] string? ViewMode,
        [property: JsonPropertyName("limit")] int? Limit,
        [property: JsonPropertyName("doneSince")] string? DoneSince);

    private sealed record ProjectViewFilterOptionsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("wide")] bool Wide);

    private sealed record ProjectViewNewTaskListRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("groupListId")] string? GroupListId);

    private sealed record MoveProjectViewCardRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("taskId")] string TaskId,
        [property: JsonPropertyName("column")] string Column,
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("groupListId")] string? GroupListId,
        [property: JsonPropertyName("dueDateTime")] string? DueDateTime,
        [property: JsonPropertyName("isAllDay")] bool? IsAllDay,
        [property: JsonPropertyName("waitOnTaskId")] string? WaitOnTaskId,
        [property: JsonPropertyName("keepAssignee")] bool? KeepAssignee);

    private sealed record ProjectRowRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("limit")] int? Limit,
        [property: JsonPropertyName("idsOnly")] bool? IdsOnly,
        [property: JsonPropertyName("doneSince")] string? DoneSince);

    private sealed record ProjectGoalsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId);

    private sealed record ListGoalsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId);

    private sealed record WithProjectOnly(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId);

    private sealed record ProjectInviteRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("role")] string Role);

    private sealed record ProjectMemberRoleRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("userId")] string UserId,
        [property: JsonPropertyName("role")] string Role);

    private sealed record RemoveProjectMemberRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("userId")] string UserId,
        [property: JsonPropertyName("alsoFromLists")] bool AlsoFromLists);

    private sealed record ProjectInvitationRoleRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("invitationId")] string InvitationId,
        [property: JsonPropertyName("role")] string Role);

    private sealed record ProjectInvitationRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("invitationId")] string InvitationId);

    private sealed record ProjectDepartureRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("userId")] string? UserId);

    private sealed record SetListProjectRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("projectId")] string? ProjectId);

    private sealed record UpdateProjectKeyRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("key")] string Key);

    private sealed record SetProjectGoalsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("goals")] IReadOnlyList<GoalDraft> Goals,
        [property: JsonPropertyName("guardrails")] IReadOnlyList<GuardrailDraft> Guardrails);

    private sealed record SetListGoalsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("goals")] IReadOnlyList<GoalDraft> Goals,
        [property: JsonPropertyName("guardrails")] IReadOnlyList<GuardrailDraft> Guardrails);

    private sealed record ProjectConnectorsRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId);

    private sealed record ConnectProjectSourceRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("sourceKind")] string SourceKind,
        [property: JsonPropertyName("serviceKey")] string ServiceKey,
        [property: JsonPropertyName("endpointUrl")] string? EndpointUrl,
        [property: JsonPropertyName("credential")] string? Credential);

    private sealed record ConnectorRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("connectorId")] string ConnectorId,
        [property: JsonPropertyName("metricKey")] string? MetricKey);

    private sealed record ListOrchestrationPolicyRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId);

    private sealed record SetProjectTradeoffRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("tradeoff")] JsonElement? Tradeoff);

    private sealed record SetListOrchestrationPolicyRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("listId")] string ListId,
        [property: JsonPropertyName("policy")] JsonElement? Policy,
        [property: JsonPropertyName("preset")] string? Preset);

    private sealed record SetProjectOrchestrationPolicyRequest(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("projectId")] string ProjectId,
        [property: JsonPropertyName("policy")] JsonElement? Policy,
        [property: JsonPropertyName("preset")] string? Preset);
}

/// <summary>One goal as it is sent: no <c>Id</c> on a new row (core <c>GoalDraft</c>).</summary>
/// <remarks>
/// The server replaces goals whole, so <c>targetDate</c> has to be sent back or a save erases a date
/// set on web (task a2174b80, core ADEV-588). <c>metric</c> is sent whole once the editor holds one
/// (task c77aec67); left out, the server keeps the stored block.
/// </remarks>
public sealed record GoalDraft(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("statement")] string Statement,
    [property: JsonPropertyName("measure")] string? Measure,
    [property: JsonPropertyName("target")] string? Target,
    [property: JsonPropertyName("current")] string? Current,
    [property: JsonPropertyName("targetDate")] string? TargetDate = null,
    [property: JsonPropertyName("metric")] GoalMetric? Metric = null);

/// <summary>One guardrail as it is sent: <c>stated</c> or <c>enforced</c> (core <c>GuardrailDraft</c>).</summary>
/// <remarks>
/// <c>check</c> is what a program evaluates for an enforced guardrail. It is sent back as it arrived,
/// because the replace-whole write would otherwise drop a check set on web (task a2174b80).
/// </remarks>
public sealed record GuardrailDraft(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("statement")] string Statement,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("check")] JsonElement? Check = null);

/// <summary>
/// What <see cref="Commands.ApplySelection"/> does to each selected task: one of the actions that
/// already exist for one task, with the arguments the one-task command takes (task ea9b2075).
/// </summary>
/// <remarks>
/// Mirrors <c>astrid_core::app::command::SelectionAction</c>, tagged by <c>kind</c>. One record
/// with every field optional rather than a hierarchy, because the core reads only the fields its
/// kind names and the serializer drops the nulls.
/// </remarks>
public sealed record SelectionAction(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("priority")] int? Priority = null,
    [property: JsonPropertyName("listId")] string? ListId = null,
    [property: JsonPropertyName("columnId")] string? ColumnId = null,
    [property: JsonPropertyName("waiting")] bool? Waiting = null,
    [property: JsonPropertyName("dueDateTime")] string? DueDateTime = null,
    [property: JsonPropertyName("isAllDay")] bool? IsAllDay = null,
    [property: JsonPropertyName("waitOnTaskId")] string? WaitOnTaskId = null,
    [property: JsonPropertyName("keepAssignee")] bool? KeepAssignee = null)
{
    public static SelectionAction Complete() => new("complete");
    public static SelectionAction Reopen() => new("reopen");
    public static SelectionAction Delete() => new("delete");
    public static SelectionAction SetPriority(int priority) => new("setPriority", Priority: priority);

    /// <summary>Remove the due date: <c>dueDateTime</c> absent is null, which removes it.</summary>
    public static SelectionAction RemoveDueDate() => new("setDueDate");

    public static SelectionAction AddToList(string listId) => new("addToList", ListId: listId);

    /// <summary>
    /// Move to a board column. <paramref name="waiting"/> is whether that column is Waiting (only
    /// the shell has the board in hand) and <paramref name="wait"/> the condition, if one was named.
    /// </summary>
    public static SelectionAction MoveToColumn(string columnId, bool waiting, WaitCondition? wait = null) =>
        new("moveToColumn", ColumnId: columnId, Waiting: waiting ? true : null,
            DueDateTime: wait?.DueDateTime, IsAllDay: wait?.IsAllDay,
            WaitOnTaskId: wait?.WaitOnTaskId, KeepAssignee: wait?.KeepAssigneeOrNull);
}
