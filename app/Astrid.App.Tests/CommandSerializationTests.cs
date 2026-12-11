using System.Text.Json;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// What a command looks like on the wire.
/// </summary>
/// <remarks>
/// These would be pedantic if the core were forgiving, and it is not: a field it does not
/// recognise is ignored and a field that is absent means "leave it alone". Both failures are
/// silent — a button that does nothing, or an edit that half-applies — so the shapes are pinned
/// here rather than discovered in use.
/// </remarks>
public sealed class CommandSerializationTests
{
    private static string Json(object command) =>
        JsonSerializer.Serialize(command, CommandJson.Options);

    /// <summary>
    /// Minting an access token sends the permissions and leaves out what the caller did not ask
    /// for (task 1c8bb8f4).
    /// </summary>
    /// <remarks>
    /// The route reads an absent optional as "no opinion" and a null as a bad body, so
    /// <c>WhenWritingNull</c> doing its job is the contract here, not an incidental detail. An
    /// unasked-for expiry must mean "a token that does not expire", which is absence.
    /// </remarks>
    [Fact]
    public void Minting_an_access_token_omits_what_was_not_asked_for_task_1c8bb8f4()
    {
        var bare = Json(Commands.MintAccessToken(["read", "write"]));

        Assert.Contains("\"kind\":\"mintAccessToken\"", bare, StringComparison.Ordinal);
        Assert.Contains("\"permissions\":[\"read\",\"write\"]", bare, StringComparison.Ordinal);
        Assert.DoesNotContain("expiresInDays", bare, StringComparison.Ordinal);
        Assert.DoesNotContain("description", bare, StringComparison.Ordinal);
        Assert.DoesNotContain("agent", bare, StringComparison.Ordinal);

        var full = Json(Commands.MintAccessToken(["read"], 30, "Copilot cloud agent", "copilot"));

        Assert.Contains("\"expiresInDays\":30", full, StringComparison.Ordinal);
        Assert.Contains("\"description\":\"Copilot cloud agent\"", full, StringComparison.Ordinal);
        Assert.Contains("\"agent\":\"copilot\"", full, StringComparison.Ordinal);
    }

    /// <summary>
    /// The one that would be silent and expensive: <c>WhenWritingNull</c> is set on the serializer,
    /// and if it applied to dictionary entries then "clear the due date" would serialise to an
    /// empty change set and do nothing at all.
    /// </summary>
    [Fact]
    public void Clearing_a_field_sends_an_explicit_null()
    {
        var json = Json(Commands.UpdateTask("t1",
            new Dictionary<string, object?> { ["dueDateTime"] = null }));

        Assert.Contains("\"dueDateTime\":null", json, StringComparison.Ordinal);
    }

    /// <summary>And a field that was not touched is not in the payload at all.</summary>
    [Fact]
    public void An_untouched_field_is_absent_rather_than_null()
    {
        var json = Json(Commands.UpdateTask("t1",
            new Dictionary<string, object?> { ["title"] = "Buy oat milk" }));

        Assert.DoesNotContain("dueDateTime", json, StringComparison.Ordinal);
        Assert.Contains("\"title\":\"Buy oat milk\"", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// The core reads commands with camelCase field names. A call site that serialised with the
    /// default naming would send <c>ListId</c> and get "bad request" back with nothing to explain
    /// it.
    /// </summary>
    /// <summary>A reorder carries the rows' ids as an array, in order (task 7883f710).</summary>
    [Fact]
    public void A_manual_order_is_an_array_of_ids_task_7883f710()
    {
        var json = Json(Commands.SetManualOrder("l1", ["t2", "t1"]));

        Assert.Contains("\"kind\":\"setManualOrder\"", json, StringComparison.Ordinal);
        Assert.Contains("\"listId\":\"l1\"", json, StringComparison.Ordinal);
        Assert.Contains("\"order\":[\"t2\",\"t1\"]", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// A <c>stream</c> change carries which edge it is, and the shell has to read it (task
    /// ef92df55). <c>Parse</c> only ever looked for ids, so both edges arrived identical and the
    /// window could not have told them apart even with an arm for them.
    /// </summary>
    [Fact]
    public void A_stream_change_carries_which_edge_it_is_task_ef92df55()
    {
        Assert.True(ChangeNotification.Parse("{\"change\":\"stream\",\"live\":true}").Live);
        Assert.False(ChangeNotification.Parse("{\"change\":\"stream\",\"live\":false}").Live);
        // Every other change says nothing about the stream, which is not the same as "down".
        Assert.Null(ChangeNotification.Parse("{\"change\":\"task\",\"id\":\"t1\"}").Live);
    }

    /// <summary>
    /// Starting the stream over is a command the core has and the bindings did not (task ef92df55).
    /// </summary>
    [Fact]
    public void Reconnecting_the_stream_is_a_bare_command_task_ef92df55()
    {
        Assert.Contains("\"kind\":\"reconnectStream\"", Json(Commands.ReconnectStream()),
            StringComparison.Ordinal);
    }

    /// <summary>The core waits for this before sending writes made offline (astrid-core 126596f).</summary>
    [Fact]
    public void Network_restored_is_a_bare_command() =>
        Assert.Contains("\"kind\":\"networkRestored\"", Json(Commands.NetworkRestored()),
            StringComparison.Ordinal);

    /// <summary>
    /// Asking whether the stream is live is a command the core has and the bindings did not (task
    /// 1e4c959e) — the edges are only half the answer, and a stream that never connects has no
    /// edge to send.
    /// </summary>
    [Fact]
    public void Asking_whether_the_stream_is_live_is_a_bare_command_task_1e4c959e()
    {
        Assert.Contains("\"kind\":\"streamState\"", Json(Commands.StreamState()),
            StringComparison.Ordinal);
        Assert.True(AstridResponse.Parse("{\"ok\":true,\"value\":{\"live\":true}}")
            .Read<StreamState>()!.Live);
        Assert.False(AstridResponse.Parse("{\"ok\":true,\"value\":{\"live\":false}}")
            .Read<StreamState>()!.Live);
    }

    /// <summary>
    /// Sending a refused write again is a command the core has and the bindings did not (task
    /// 84e077ca) — which is what made a dead-lettered write a dead end on this client.
    /// </summary>
    [Fact]
    public void Retrying_refused_writes_is_a_bare_command_task_84e077ca()
    {
        Assert.Contains("\"kind\":\"retryDeadLetters\"", Json(Commands.RetryDeadLetters()),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>outboxStats</c> carries the writes the server refused as well as the counts, and the
    /// shell has to read both (task 84e077ca). The core gained the list in <c>c0ec031</c>;
    /// <c>failed</c> is what <c>hasUnsentWork</c> deliberately leaves out.
    /// </summary>
    [Fact]
    public void The_outbox_answer_carries_the_writes_that_were_refused_task_84e077ca()
    {
        var stats = AstridResponse.Parse(
                "{\"ok\":true,\"value\":{\"pending\":0,\"running\":0,\"failed\":2,"
                + "\"hasUnsentWork\":false,\"deadLetters\":["
                + "{\"kind\":\"updateTask\",\"error\":\"403 forbidden\"},"
                + "{\"kind\":\"createTask\",\"error\":null}]}}")
            .Read<OutboxStats>();

        Assert.NotNull(stats);
        Assert.Equal(2, stats!.Failed);
        Assert.False(stats.HasUnsentWork);
        Assert.Equal(2, stats.DeadLetters.Count);
        Assert.Equal("updateTask", stats.DeadLetters[0].Kind);
        Assert.Equal("403 forbidden", stats.DeadLetters[0].Error);
        // The core sends `last_error` as it has it, and it can be absent.
        Assert.Null(stats.DeadLetters[1].Error);
    }

    [Fact]
    public void Fields_are_camel_case()
    {
        Assert.Contains("\"listId\":\"l1\"", Json(Commands.List("l1")), StringComparison.Ordinal);
        Assert.Contains("\"taskId\":\"t1\"", Json(Commands.Task("t1")), StringComparison.Ordinal);
        Assert.Contains("\"callbackUrl\":", Json(Commands.CompleteSignIn("astrid://x")),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_row_request_carries_its_window()
    {
        var json = Json(Commands.RowsForList("l1", offset: 40, limit: 200));

        Assert.Contains("\"offset\":40", json, StringComparison.Ordinal);
        Assert.Contains("\"limit\":200", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// Creating a task with no lists sends an empty array rather than omitting the field, because
    /// "no list" is a real answer — an inbox task — and not the absence of one.
    /// </summary>
    [Fact]
    public void Creating_a_task_with_no_list_says_so()
    {
        Assert.Contains("\"listIds\":[]", Json(Commands.CreateTask("Buy milk")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A project board's rows: exactly one of the three ways to write them, and an empty set sent
    /// as an empty set (task f8b844dd).
    /// </summary>
    /// <remarks>
    /// The core refuses a write naming more than one of <c>listIds</c>, <c>addListId</c> and
    /// <c>removeListId</c>, which makes <c>WhenWritingNull</c> load-bearing here rather than
    /// incidental: adding a row has to arrive as a write that names only the addition.
    /// </remarks>
    [Fact]
    public void Saving_board_rows_names_exactly_one_of_the_three_task_f8b844dd()
    {
        var added = Json(Commands.SaveProjectBoardRows("p1", addListId: "web"));
        Assert.Contains("\"kind\":\"saveProjectBoardRows\"", added, StringComparison.Ordinal);
        Assert.Contains("\"addListId\":\"web\"", added, StringComparison.Ordinal);
        Assert.DoesNotContain("listIds", added, StringComparison.Ordinal);
        Assert.DoesNotContain("removeListId", added, StringComparison.Ordinal);

        var removed = Json(Commands.SaveProjectBoardRows("p1", removeListId: "web"));
        Assert.Contains("\"removeListId\":\"web\"", removed, StringComparison.Ordinal);
        Assert.DoesNotContain("addListId", removed, StringComparison.Ordinal);

        // The board emptied on purpose. An omitted set would name none of the three and be
        // refused; worse, if it were not, it would mean "the project's own lists" — the opposite.
        var emptied = Json(Commands.SaveProjectBoardRows("p1", listIds: []));
        Assert.Contains("\"listIds\":[]", emptied, StringComparison.Ordinal);
        Assert.DoesNotContain("addListId", emptied, StringComparison.Ordinal);

        // And the read is the project id and nothing else.
        var read = Json(Commands.ProjectBoardRows("p1"));
        Assert.Equal("{\"kind\":\"projectBoardRows\",\"projectId\":\"p1\"}", read);
    }

    /// <summary>
    /// One field of the project view's own sort and filters, saved as a patch that can also clear
    /// (task 4519f4a6).
    /// </summary>
    /// <remarks>
    /// The core reads <c>view</c> as a patch: a key left out stays as saved and an explicit
    /// <c>null</c> clears it. So a cleared sort has to arrive as <c>"sortBy":null</c>; the
    /// serializer's <c>WhenWritingNull</c> would otherwise drop it and the save would change
    /// nothing. And the patch names only the field that changed.
    /// </remarks>
    [Fact]
    public void Saving_one_project_view_field_names_it_and_can_clear_it_task_4519f4a6()
    {
        var set = Json(Commands.SaveProjectViewField("p1", "filterInLists", "list:ios"));
        Assert.Equal(
            "{\"kind\":\"saveProjectBoardRows\",\"projectId\":\"p1\","
                + "\"view\":{\"filterInLists\":\"list:ios\"}}",
            set);

        var cleared = Json(Commands.SaveProjectViewField("p1", "sortBy", null));
        Assert.Equal(
            "{\"kind\":\"saveProjectBoardRows\",\"projectId\":\"p1\",\"view\":{\"sortBy\":null}}",
            cleared);
    }

    [Fact]
    public void Every_command_names_its_kind()
    {
        foreach (var command in new[]
        {
            Commands.Lists(),
            Commands.OutboxStats(),
            Commands.Sync(),
            Commands.IsSignedIn(),
            Commands.BeginSignIn(),
            Commands.ResolveShortcut("x", hasSelection: true),
        })
        {
            using var document = JsonDocument.Parse(Json(command));
            Assert.True(document.RootElement.TryGetProperty("kind", out var kind));
            Assert.False(string.IsNullOrEmpty(kind.GetString()));
        }
    }
}
