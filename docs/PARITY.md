# Parity with the Mac app

*What the Windows app does, what it does not yet, and what it deliberately never will.*

> The Mac trails the web (`astrid-ios/docs/MAC_IOS_GAP_ASSESSMENT.md`), so a ✅ here is not a ✅
> against the web. The gap against the web is listed in `docs/PROGRESS.md`, "Release readiness".

The target is **the Mac app minus the Apple-only surfaces**. That is the honest comparison: the Mac
and Windows apps are the two desktop clients, they read the same API, and a person moving between a
work laptop and a home machine should not have to learn a different product.

This file is the M3 deliverable and is kept current as work lands. `docs/PROGRESS.md` tracks the
milestones; this tracks the *product*.

---

## Done

| What | Mac | Windows | Notes |
|---|---|---|---|
| Sidebar: lists, favourites, virtual lists | ✅ | ✅ | Today, Not in a List, I've Assigned |
| My Tasks | ✅ | ✅ | The view the app opens on — yours and nobody's — with filters that belong to the account and follow you between machines |
| Task list with subtasks and windowing | ✅ | ✅ | Windows sends a window of rows; the Mac loads the list |
| Quick add, with `#list` tags | ✅ | ✅ | When the account's smart parsing is on, `#health` files the task in Health and leaves the title, by the web's rule in the core; off, the title is kept as typed. Dates and priority words are not parsed here (CONTRACTS D11) |
| Task detail: title, description, priority, lists | ✅ | ✅ | Field order comes from the core. The description is drawn as the web draws it — GFM plus the @/#/! pills, rendered in the core — and clicked to edit. The Lists row edits: add, remove, or create a list from a search, with the web's privacy and colour rules in the core. A board task in list mode shows its **board state** as chips after Lists, Done left out, the rule shared with the Mac (AITD-327) and the web (5221e43f). The action menu is the web's: Copy link, Share (a shortcode minted on the server), Status (the board's columns, the same move a dragged card makes), Won't do / Reopen (`closedReason`, no repeat rollover), Delete |
| Completion, including repeat rollover | ✅ | ✅ | One path, `TaskService::complete` |
| Due dates and quick picks | ✅ | ✅ | Instants computed in the core, not in XAML |
| Reminders | ✅ | ✅ | Windows adds a banner with Complete and Snooze |
| Repeat editor, presets and custom | ✅ | ✅ | The summary is one function on both. The custom sheet also **authors** a monthly rule — a date, or a weekday and which week of the month, "last" included (`weekOfMonth: -1`, web's `LAST_WEEK_OF_MONTH`) — so a rule this client renders is one it can also change (task 914fc180) |
| Assignee picker | ✅ | ✅ | Windows offers agents; the Mac's picker predates them (CONTRACTS D8). It asks the server who may be given work, so somebody's own agent shows by name and icon, with the reason when it cannot be picked (task 72241d08) |
| Comments | ✅ | ✅ | Replies nest under their parent; your own can be edited and deleted; all of it offline through the Outbox. `@person`, `#list` and `!task` autocomplete in the box, inserting the form the server resolves; comment text renders through the same markdown as a description, so a mention is a pill |
| Comment by voice | ✅ | ✅ | A microphone inside the comment box (task `e9e417ef`). The recogniser is the one built into Windows (`System.Speech`), because the newer `Windows.Media.SpeechRecognition` sends dictation to Microsoft; it is less accurate than Apple's. It listens in the app's language, and where Windows has no recogniser for it no microphone is drawn |
| Search | ✅ | ✅ | Over the cache on both — there is no server search |
| Board view | ✅ | ✅ | Drag a card, or move it from its menu — which a keyboard can also do. A tapped card opens its task in place, inside the column, as the web's does; the list keeps its side pane. Columns are added, renamed, reordered and removed from list settings, with the web's rules locked by a fixture. Done is newest finished first, the core's order, and each Done card carries the day it was finished as a pill under its title ("✓ on Nov 19", the year only when it is not this one; a screen reader hears "Completed Nov 19") — the same on every platform **Done names its period** under its title, as web's header does: Today, This week (the default), This month, This year, Pick a date… or All time, from the core's `viewOptions` rule, which also says the week starts on Monday and where each period starts (task c8be8a46, astrid-core ADEV-1043). Done then holds every card finished since then. The choice is kept per list for the session; web keeps it in the browser. The project board does not offer it yet. |
| Project board (lists as rows) | ✅ | ✅ | Every chosen list is a swimlane and the project's statuses stay the columns, behind the same `project_mode` flag. Reached two ways, as the web is: the sidebar's **Projects** section — each project expanding to its lists, its name opening its board — and a third toggle in the list header. Rows are chosen three ways — "Add list", the cross on a row header, and a list dragged out of the sidebar — and saved per person per project on the server, which is online-only there as it is on the web. Which lists are rows, which could be added, which column a card falls in and which projects the sidebar shows are all the core's (`astrid_rules::board_rows`, `rows::sidebar`), locked by `board-rows.json`. Cards are compact here — the mark and the title, plus Done's finished-on pill, the same one the list board draws — because a swimlane board is an overview and the full card would make every row as tall as a column (task f8b844dd) Done's head names its period and opens the core's `viewOptions` menu, one per project, as the list board's does (task `e68cd584`), on the lanes and on the flat board alike (task `53f29b58`). |
| Filters and sort | ✅ | ✅ | Every filter the core lists, drawn by kind, so a new one needs no change here: radio buttons, or check boxes for a multi-select such as Board state (task `d5c40949`). A list and a project share the sheet, and a project's lanes follow its filters |
| Drag rows into your own order | ✅ | ✅ | When the list is sorted by hand. The whole order is completed here and sent to the web's route for it, whose reconciled answer is kept (CONTRACTS D17) |
| Chat | ✅ | ✅ | The box has the comment box's picker for `@person`, `#list` and `!task` (task `dd6a4d23`): the same popup, asked through the core's `mentionTrigger`, `mentionCandidates` and `mentionInsert`. Above the box, one line says an agent is working, or that the message waits for the person's own computer or finds it offline (task `b3ac35c9`, the core's `chatComputer`). A task's comments say an agent is working too (task `7ef844c8`) |
| List settings, sharing, members | ✅ | ✅ | Colour (the web's palette), favourite, privacy, the coding agent and its repository, and the defaults for new tasks have controls in the flyout; quick-add applies the defaults in the core, as the web does (CONTRACTS D10). The owner is offered **Transfer ownership** where a member is offered Leave (Apple AITD-392): who is eligible is the server's answer, and the handover is one call. **The tabs and sections are the core's one layout** (astrid-core ADEV-528, task 79a79fa2): Members, Insights, then Admin and Project & Agents for editors, in the core's order under its titles. Filters stay in the toolbar, as on web. The description (under the name) and the list id (selectable, with Copy) are drawn (task 2f92f769), and so is the **Recently completed window** picker, from the core's `recentlyCompletedPicks` rows with a date picker for "since a specific date" (task abacbc78, astrid-core ADEV-577). The **board rows** editor is drawn after the board columns, on a board: which lists this person's board draws as swimlanes, added from the core's candidates, reordered by drag or Alt+Up/Down, removed with the cross (task 44e3c6b7, the same saved set the project board edits). **Goals and guardrails** are drawn with or without a project: the board's goals control in place, and Edit opens the board's editor, saved through the list (`setListGoals`, astrid-core ADEV-588), so on a list in no project the first goal makes the project as on web (task a2174b80). The editor draws a goal's target date and where its number is read from (one of the project's metric connectors and a metric key), and an enforced guardrail's limit (source, at most / at least, threshold); a number target sets the metric, and which way is better is the rules door's `projectGoalDirection`, never asked, as on web (task c77aec67, astrid-core ADEV-595). Unlike web's picker it does not connect a service on the spot: that is Connected services. A policy check, which it does not edit, is sent back as it came. **Connected services** are drawn inside a project: the project's connectors, each with Test and Remove, and Connect offering the services the rules door's `projectSourceOffering` answers over the capabilities' goal signals (task 39457485, astrid-core ADEV-590; the writes are online-only, so a credential never reaches the Outbox). Where the server allows one, Connect also offers a **custom endpoint** under metrics and experiments (where web's metric picker and judging sources offer it), asking for what the rules door's `projectSourceConnectFields` says: its URL, and a key sent once (task e45ff066). The **project** section leads Project & Agents (task 1b37ff8d): in a project, the picker offers where the core's `listProjectMoves` says the list may go (D68) plus None when it may leave, and a move is `setListProject` through the Outbox; the board toggle is drawn on and disabled, since no core command hides a project's board and a project here always shows one; the project key is edited through `updateProject` (online only, the owner's alone). In no project, Create a project is `createBoardForList`. **How ideas are judged** is drawn inside a project (task e45ff066, astrid-core ADEV-590/591): the project's trade-off switch, the seven thresholds in the core's order, each taking the server's resolved default ("Default (…)") or a value, and the project's goals in priority order with move up/down and Use the default order, saved with `setProjectTradeoff` (online only). The list's own trade-off layer, which web's list scope edits, is not drawn here. The AI agent section's **model** and **repository** pickers carry the core's row labels (task 995db69f); the model picker chooses `defaultAgentId`, which web calls the model for this list. **Agent policy** draws the list's own layer (task 995db69f, astrid-core ADEV-593): the Autonomy preset, which the core derives and applies, and the nine actions in the core's order, each following the layer below ("Inherited (…)") or set to Allowed, Ask first or Never, saved with `setListOrchestrationPolicy` (online only). The list's **routing** ("Unassigned Ready tasks go to": follow the project, any agent, or one of the core's `agentRows` agents) and **escalation** ("Questions go to": the list owner or whoever created the task), and the **In effect on this list** summary, are drawn too (task 67378cb6). Unlike web, escalation does not offer each member (the member list here does not say who is an agent); a people escalation already stored is shown by name. **This project**, the project's own layer, is drawn above the list's when the server says this person may edit it (task 52979461, astrid-core ADEV-599): its Autonomy preset (the core's `projectPreset`), routing, the nine actions and escalation, each unset field saying "Default (…)" with the core's `inherited.project`, saved with `setProjectOrchestrationPolicy` (online only) and the list's policy read again after it, as web does; "This list" then heads the list's layer. A field the list sets offers "Inherited (…)" with the core's `inherited.list`. **People from the project** (task 4842c482, astrid-web docs/specs/PROJECT_MEMBERSHIP.md), where the server has `project_members` on: Members draws the core's `listMembers` roster as two groups, "From <project>" with its pending invitations and "Only on this list"; an invitation goes to only this list (chosen first) or the whole project; and removing from the project, leaving it and moving a list each say first who loses what, from the core's previews. The flag is the one the core keeps (`features.projectMembers`), so a start with no connection draws the groups too, and while the flyout is open a change made on another device is read into it (task e46be642). There is no screen here to delete a project |
| Keyboard scheme | ✅ | ✅ | The same table, from one fixture |
| Offline-first with an Outbox | ✅ | ✅ | |
| Sign-in through the browser | ✅ | ✅ | |
| Localisation | ✅ (12 languages) | ✅ (12 languages) | The same twelve since task b63d8679 (AWTD2-173), copied from astrid-core's `strings/generated/windows/` and held to it by `crates/astrid-ffi/tests/windows_strings_contract.rs`; a word is changed in the core, not here |
| Themes | ✅ | ✅ | Ocean, light, dark and auto — the same four the Apple clients store, chosen per machine. Appearance also carries smart task creation on/off and where subtasks appear — indented in lists, or inside the parent only |
| Task settings | ✅ | ✅ | The web's Tasks page: Email-to-Task on/off and address, default due date and time for emailed tasks — stored on the server through `/api/v1/users/me/smart-tasks`, shaped and validated in the core |
| Attachments | ✅ | ✅ | Open, attach from disk, paste from the clipboard; drawn in the comment they arrived on. A picture draws as a thumbnail from bytes already on this machine — the Outbox's own copy for one just posted — rather than being fetched back (AITD-308). Queued offline, with the bytes copied so the original can move away |
| Timer on a task | ✅ | ✅ | Windows keeps a running timer across a restart; the Mac's is in memory |
| Account screen and reminder settings | ✅ | ✅ | Push, email, default offset, digest, quiet hours. The Account page carries the web's sections: profile photo and display name, email verification with resend, account information, and account deletion behind the typed phrase the server requires. The email address can be changed here (task e61a3e60): the screen keeps showing the old one and says a confirmation went out, because the server swaps on the link. Passkeys are listed, renamed and revoked over the web's `/api/v1/users/me/passkeys`, and Windows Hello adds one here between the core's two commands |
| Global quick-add hotkey | ✅ | ✅ | Ctrl+Shift+A by default; see the rebindable row below |
| Command palette | ✅ | ✅ | Ctrl+K, with the Mac's own fuzzy ranking |
| First-run tour | ✅ | ✅ | The three things nobody can discover by looking |
| External sync: connect, link a list | ✅ | ✅ | Both providers |
| External sync: mirroring Google Tasks | ✅ | ✅ | Pull and push, every five minutes and on demand |
| My Tasks ↔ Google's default list | ✅ | ✅ | Unlisted tasks assigned to you, mirrored against the list Google files stray tasks in |
| Google auto-link modes (all lists, bidirectional) | ✅ | ✅ | Chosen in the account flyout; the pass makes counterparts on both sides, adopting a same-name list rather than duplicating it (CONTRACTS D9) |
| Deleting a Google twin when a task is deleted here | ✅ | ✅ | A ledger captures the link at delete time — the server's link row cascades away with the task — and the next pass removes the twin and tombstones the id |
| Agent Hub | ✅ | ✅ | Modes, credentials, Copilot, the webhook editor and the agents an account registers of its own. The agents are the server's list — Muse (AITD-423) arrived without a build — and a harness-only agent offers polling and off, nothing the server would refuse (web 42349da6). The webhook server's client-credentials pair is minted here from the web's preset. Astrid's row offers who answers Messages, "I run it" or "Astrid runs it", where the server offers the choice (task `b3ac35c9`), and "I run it" asks which agent, Claude Code or GitHub Copilot (task `fca90c96`) |
| Connections | ✅ | ✅ | Everything that can act as the account (Mac #517, AITD-420): apps with an owner badge, access tokens, the webhook server; each reviewed for looking unused, revocable one at a time; an OAuth client made and edited by hand (AITD-419). The grouping, the review and the draft rules are the core's, ported from the Swift tests |
| Profile numbers and data export | ✅ | ✅ | JSON or CSV, written where you choose |
| Contacts, Help & Support, Privacy, Terms | ✅ | ✅ | Contacts lists what the account imported and can clear it (no import here: Windows has no address book to read); Help, Privacy and Terms open the web's own pages in the browser |
| Notification inbox | ❌ | ✅ | The web's bell (`/api/v1/notifications`): assigned, mentioned, replied, commented, status changed, completed, and mentions in Messages. Rows say the server's own words. Opening one clears everything about its task or chat on every device. Unread count from the cache, refreshed by the live event and on every sync pass. Only due reminders are toasts here, so clearing never takes a toast down |
| Search with the web's grammar | ❌ | ✅ | `assignee:me priority:high due:week is:open status:ready list:Work label:bug AST-142`, locked by `search.json`. Over the cache, which holds finished tasks too |
| Task identifiers | ❌ | ✅ | `AST-142` beside the title, and a direct hit in search |
| Label lists | ❌ | ✅ | `listType: "label"` draws as a tag on the rows that carry it and is never a sidebar entry (the web's list flavours) |
| Copy a task | ❌ | ✅ | Into a list, with or without its comments, from the task menu — the web's Copy |
| Natural-language quick-add | ✅ | ✅ | "Call mum tomorrow urgent #health", "Standup weekly mon and wed" — the web's parser, in twelve languages, locked by `smart.json` (CONTRACTS D11, closed; D12 and D13 for what differs) |
| Feature flags | ✅ | ✅ | The board and Google list linking follow `project_mode` and `google_tasks` from `/api/v1/features`. The board toggle needs both: the flag, and a list that actually belongs to a board — the sidebar's own `projectId`, the field web gates on (task a66f0a16) |
| Global quick-add hotkey | ✅ | ✅ | Ctrl+Shift+A, and now rebindable from Appearance; the core judges the chord |
| The leading control's three states | ✅ | ✅ | Your checkbox, someone else's initial in a priority square, the localised unassigned mark (PRODUCT_CONTRACT §4) |

## Not yet

| What | Mac | Windows | What it needs |
|---|---|---|---|
| Signing the MSIX bundle | n/a | ➖ | Not needed: Astrid ships through the Store, which signs at submission. A certificate of ours would only be replaced by theirs. A self-hosted download would need one — see the Store section below |
| The Store listing | n/a | ⏳ | The package is Store-shaped: packaged build, full tile set, `.msixupload` container. Blocked on a Partner Center company account for Graceful Tools LLC — business verification gates the app-name reservation, and the reservation is what supplies the package identity |
| The update feed (`.appinstaller`) | n/a | ❌ | Superseded for now: the Store updates Store installs. A self-hosted feed would need our own certificate, and Windows disables the `ms-appinstaller:` handler by default, so it would be a download-and-double-click rather than a web install |

## Never — Apple-only by nature

| What | Why |
|---|---|
| Apple Reminders sync | An Apple framework. Windows has no equivalent to mirror. |
| Apple Foundation Models (on-device AI) | Ships with the OS. The server-side agents are the cross-platform path. |
| Contacts picker | Windows has no comparable shared address book to read. |
| iCloud handoff, Shortcuts, widgets | Platform features with Windows analogues that are not the same product — a Windows widget would be its own design, not a port. |

## Where Windows is ahead

- **The rules are in one place and tested.** Filters, repeats, board columns, permissions and the
  keyboard scheme are a Rust core with 750-odd tests, and four of them are locked against
  astrid-web's own implementation by generated fixtures. The Apple clients implement the same rules
  twice — iOS and Mac — which is where several of the divergences in `docs/CONTRACTS.md` came from.
- **Selection opens a task.** The Mac and web both do this; Windows briefly required a double-tap,
  which is fixed, and the fix is what made the detail pane reachable from a keyboard.
- **An assignee picker that offers agents from every surface**, which on the Mac is detail-only.
- **A timer that survives a restart.** The start time is in the cache rather than in memory, so
  quitting the app does not lose a session somebody started an hour ago and never noticed.
- **A reminder that says what it is for.** Windows offers offsets from the due time per task; the
  Mac has offsets only as a global default.

## Known divergences

Every difference in *behaviour* — as opposed to a screen that exists on one client and not the
other — is written up in [CONTRACTS.md](./CONTRACTS.md) with the reason it was reproduced rather
than fixed. D7 (an unknown due-date filter hides undated tasks), D8 (the two Apple clients order
the assignee picker differently) and D9 (auto-link duplicates a list Apple cannot get to the
server) are the ones that touch this app today.

**A trade-off grid's row numbers and column letters are produced here, not sent.** The core's
`tradeoffGrid` block carries neither — its own comment says so — because both come from a row's or
a column's position rather than from anything the writer typed, and the core drops the writer's own
marker ("A." of "A. Lisbon") on the way. Every client therefore produces them itself, so this is
the design rather than a divergence, and there is nothing to record in astrid-core's CONTRACTS.md.
What *is* worth knowing is where the Windows copy lives and what it is a copy of:
`TradeoffGridLabels.ColumnLetter` is a faithful port of `astrid_rules::decisions::column_letter`,
pinned by `A_criterion_is_lettered_by_position_task_cca2483d` on the cases that function is
specified by. It is a port rather than a call because `column_letter` is a plain public Rust
function and not a `Rule` variant, and this repository has no binding to the stateless rules door
at all — `Commands.cs` has no rules call. If that door is ever bound here, this is one of the first
things that should go through it (task `cca2483d`).

**Task details: which controls are larger than the Mac's on purpose** (task ac748cb1, from the
design comparison in task 82c1849b). The board-state choices and the list chips now match the Mac:
the states are DS33-sized pills (24 high, 8 across and 2 down) in one row, and a list is the DS33
pill in its own colour. In a callout too narrow for four readable pills (the chat pane open) the
states split two and two rather than trim to "W…", and with room they stand in one row. Three
things stay larger than the Mac's, deliberately, and the next comparison should not file them
again:

- **The priority squares are 36 square** (down to 28 in a narrow callout, task e012526e). Windows
  is used with touch as well as a pointer, and 32–40 effective pixels is Fluent's target size for
  that. The Mac's smaller squares assume a pointer.
- **Every field row is at least 36 high** (the `DetailField` style), for the same reason. The
  whole row is the button, so the assignee chip's target is its row and not the chip.
- **The callout's ✕ and ⋯ are 32-pixel targets**, the field-icon column's width, which keeps every
  field's icon under the close button.

The callout's header has the "Task Details" title as the Mac's does, but not the Mac's expand
button: PRODUCT_CONTRACT §3 says full screen is "never offered on the inline/board panel", so the
Mac's board callout is the one out of step there.

**The header's controls** are the core's `surfaceHeader` (task `4bb4201f`), drawn in its order. Two
things differ on purpose: a named list keeps its funnel, because list settings here have no Filters
section for the gear to open; and a project has no gear, because there are no project settings here.
Filters never change the gear or what it opens: only the funnel is tinted by them (task `47f9f122`).
A board has no full screen since core ADEV-1159 (task `b21df69a`): the messages pane's own button hides it.
The sidebar's and the messages' toggles are the rails at the window's
edges.

**The add-task box stays at the top of the list**, as the Mac's does. For a `regular` window the core's
`composer` answers `columnFooter`, which is the iPad's bar (core ADEV-1156). This shell takes that
answer's words ("Add a task...") and not its place (task `b21df69a`).

**List rows and the sidebar: what differs from the Mac on purpose** (task 43ab450c, from the same
comparison). Two differences were changed: a row's title is now `type.compact.row-title` (14 at
Medium, 500, which is the token and not the Mac's semibold), and a sidebar count is web's capsule
on `count-bg` in the secondary text. A list's own chip on its rows is the core's answer, filed as
`e3b3b275` on the web board. The rest follow web's desktop layout, which this shell tracks for its
chrome, so the next comparison should not file them again:

- **Sidebar list icons** are the list's colour as a 20-pixel circle, the shape of web's
  `ListItem.tsx` list image, not the Mac's list glyph in a coloured rounded square.
- **Sidebar counts** stay a capsule (web's badge), not the Mac's plain secondary text.
- **The add-a-task field** is web's `quick-add`: a card holding a borderless box and a separate
  square accent "+" button, not the Mac's single field with a grey circle-plus inside it.
- **The page title** ("Priorities") is drawn large above the rows, where the Mac puts the list's
  name in the title bar. This window draws its own title bar, and the list's name lives with the
  view's controls.

Two items in the task-detail overflow menu are this client's own, and are kept on purpose
(task ffcc6abf, AWTD-1181, where Jon chose web's menu). They are shell shape rather than a rule, so
they are recorded here and not in the core's CONTRACTS.md: **Copy link**, because a window has no
address bar and the menu is the only place a URL can come from; and **Close**, because the detail is
a pane with something to shut, where web's routed page has nothing. Everything web's
`TaskActionMenu` offers is there, in web's order, each of the two extras after the group it belongs
to — pinned by `WebUxParityTests`.

**A row's leading mark never draws the assignee's photo.** Where web puts a teammate's picture at
the start of their task, this shell puts the first letter of their name in a priority-coloured
square — `UserSummary.Image` arrives on every row and no view asks for it. Found while porting
astrid-web's `3aa45e73` (task fa63a5dd), which made the repeat arrows the border of that mark: on
web the arrows frame a photo, here they frame a letter. Deliberately left as it is, because fetching
and caching a remote avatar per row is a wider change than the one that found it; the frame itself
needs nothing from the photo and is drawn the same either way.

**Four theme brushes follow astrid-web rather than the shared tokens.** Since task `b4807cb5` the
brushes in `App.xaml` are compared to a vendored copy of astrid-core's design tokens
(`design/tokens.resolved.json` at `design/REVISION`) by `DesignTokenTests`. `AstridBorder`,
`AstridBorderHover` and Light's `AstridBgSelected` / `AstridBgSelectedBorder` are listed there as
named exceptions: they match web's `styles/themes/*.css` to the byte and the tokens differ, so the
drift is web-to-token and web's to resolve when it vendors. astrid-core's register names Light's two
selection tints among the values DS26 leaves alone.

**The priority colours are the tokens** (task `82e4ad32`). The mark is the shared vector art
(`design/AstridCheckbox.xaml`) stroked in `AstridPriority*`, so the row and the picker cannot disagree
— the bug task `204c9d98` fixed — and low priority is the accent `#2563EB` on light and its ink on
dark. No colour is written by hand anywhere in the shell: `DesignMetricsTests` holds
`xaml.hex-colours` and `code.hex-colours` at zero (task `c4174b14`).
