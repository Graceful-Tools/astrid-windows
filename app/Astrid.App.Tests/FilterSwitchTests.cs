using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// Sort &amp; Filters' multi-select groups, "Board state" first, on a list and on a project (task
/// d5c40949, ADEV-1452; core ADEV-1448, CONTRACTS D81 points 6 to 8).
/// </summary>
public sealed class FilterSwitchTests
{
    private const string Field = "filterHiddenStatuses";

    /// <summary>The core's group with these columns hidden, each switch carrying what a tap writes.</summary>
    private static object States(params string[] hidden)
    {
        string? After(string id)
        {
            var saved = string.Join(',',
                hidden.Contains(id) ? hidden.Where(held => held != id) : hidden.Append(id));
            return saved.Length > 0 ? saved : null;
        }
        return new
        {
            field = Field,
            titleKey = "filter.states.title",
            kind = "multi",
            picks = Array.Empty<object>(),
            multi = new
            {
                toggles = new[] { ("waiting", "Waiting"), ("doing", "Doing"), ("__done__", "Done") }
                    .Select(column => new
                    {
                        id = column.Item1,
                        title = column.Item2,
                        isShown = !hidden.Contains(column.Item1),
                        value = After(column.Item1),
                    }).ToArray(),
                summary = new { titleKey = "filter.states.all", shown = 3 - hidden.Length, total = 3 },
                showAll = hidden.Length == 0
                    ? null
                    : new { titleKey = "filter.states.show_all", value = (string?)null },
            },
        };
    }

    private static object Sheet(params object[] groups) => new { listId = "l1", isFiltered = false, groups };

    private static object NoRows => new { total = 0, offset = 0, sortBy = "auto", rows = Array.Empty<object>() };

    private static async Task<(FakeCore Core, TaskListViewModel View)> OpenListAsync(params object[] sheets)
    {
        var core = new FakeCore().AnswerOk("rowsForList", NoRows).AnswerOk("setFilter");
        foreach (var sheet in sheets)
        {
            core.AnswerOk("filterOptions", sheet);
        }
        var view = new TaskListViewModel(core);
        await view.OpenAsync("l1", "Home");
        await view.LoadFiltersAsync();
        return (core, view);
    }

    private static string Written(FakeCore core) =>
        Assert.Single(core.Sent, sent => sent.Contains("\"kind\":\"setFilter\""));

    [Fact]
    public async Task Board_state_is_a_switch_per_column_task_d5c40949()
    {
        var (_, view) = await OpenListAsync(Sheet(States("waiting")));

        var group = Assert.Single(view.OtherFilterGroups);
        Assert.True(group.IsMulti);
        Assert.Equal(
            [("waiting", "Waiting", false), ("doing", "Doing", true), ("__done__", "Done", true)],
            group.Switches.Select(row => (row.Id, row.Title, row.IsShown)));
        Assert.All(group.Switches, row => Assert.Equal(Field, row.Field));
        Assert.True(group.CanShowAll);
        Assert.Equal("filter.states.show_all", group.ShowAllKey);
    }

    /// <summary>A kind this build does not know is left out, never drawn as a radio group.</summary>
    [Fact]
    public async Task A_kind_this_build_does_not_know_is_left_out_task_d5c40949()
    {
        var (_, view) = await OpenListAsync(Sheet(
            new { field = "filterNext", titleKey = "filter.next", kind = "range", picks = Array.Empty<object>() },
            States()));

        Assert.Equal([Field], view.OtherFilterGroups.Select(group => group.Field));
        Assert.Equal([Field], view.FilterGroups.Select(group => group.Field));
    }

    [Fact]
    public async Task A_tap_writes_the_switchs_own_value_task_d5c40949()
    {
        var (core, view) = await OpenListAsync(Sheet(States("waiting")), Sheet(States("waiting", "doing")));

        await new FilterSwitches().SetAsync(view, Field, "doing", show: false);

        Assert.Equal(
            "{\"kind\":\"setFilter\",\"listId\":\"l1\",\"field\":\"filterHiddenStatuses\",\"value\":\"waiting,doing\"}",
            Written(core));
    }

    /// <summary>
    /// "Show all" writes null, and it has to arrive: the core refuses a setFilter whose value is
    /// left out, and the serializer drops nulls unless told not to.
    /// </summary>
    [Fact]
    public async Task Show_all_writes_an_explicit_null_task_d5c40949()
    {
        var (core, view) = await OpenListAsync(Sheet(States("waiting")), Sheet(States()));

        await new FilterSwitches().ShowAllAsync(view, Field);

        Assert.Equal(
            "{\"kind\":\"setFilter\",\"listId\":\"l1\",\"field\":\"filterHiddenStatuses\",\"value\":null}",
            Written(core));
    }

    /// <summary>
    /// A switch's value is the whole new setting, so a second tap made before the first has been
    /// redrawn must not write the value it was drawn with: that would undo the first.
    /// </summary>
    [Fact]
    public async Task A_second_tap_keeps_what_the_first_one_wrote_task_d5c40949()
    {
        var sheet = new SlowSheet(States(), States("waiting"), States("waiting", "doing"));
        var switches = new FilterSwitches();

        var first = switches.SetAsync(sheet, Field, "waiting", show: false);
        var second = switches.SetAsync(sheet, Field, "doing", show: false);
        Assert.Equal(["waiting"], sheet.Written);
        sheet.Saves[0].SetResult(true);
        sheet.Saves[1].SetResult(true);
        await Task.WhenAll(first, second);

        Assert.Equal(["waiting", "waiting,doing"], sheet.Written);
    }

    /// <summary>
    /// A refused save puts the switch back: the box flipped itself when it was pressed, and a
    /// project's save is online only.
    /// </summary>
    [Fact]
    public async Task A_refused_save_redraws_the_switches_task_d5c40949()
    {
        var sheet = new SlowSheet(States());
        var row = Assert.Single(sheet.OtherFilterGroups).Switches[0];
        var said = new List<bool>();
        row.PropertyChanged += (_, _) => said.Add(row.IsShown);

        var tap = new FilterSwitches().SetAsync(sheet, Field, "waiting", show: false);
        sheet.Saves[0].SetResult(false);
        await tap;

        Assert.Equal([true], said);
    }

    /// <summary>
    /// A redraw keeps the group and its switches: rebuilding them took the focus off the box just
    /// pressed, and the sheet scrolled away from it.
    /// </summary>
    [Fact]
    public async Task A_redraw_keeps_the_switches_on_the_sheet_task_d5c40949()
    {
        var (_, view) = await OpenListAsync(Sheet(States()), Sheet(States("waiting")));
        var group = Assert.Single(view.OtherFilterGroups);
        var row = group.Switches[0];

        await new FilterSwitches().SetAsync(view, Field, "waiting", show: false);

        Assert.Same(group, Assert.Single(view.OtherFilterGroups));
        Assert.Same(row, group.Switches[0]);
        Assert.False(row.IsShown);
        Assert.True(group.CanShowAll);
    }

    [Fact]
    public async Task A_project_saves_board_state_on_its_own_view_task_d5c40949()
    {
        var rows = new { projectId = "p1", listIds = new[] { "web" }, rows = Array.Empty<object>() };
        var core = new FakeCore()
            .AnswerOk("projectBoardRows", rows)
            .AnswerOk("saveProjectBoardRows", rows)
            .AnswerOk("projectViewFilterOptions", Sheet(States("waiting")))
            .AnswerOk("projectViewFilterOptions", Sheet(States()));
        var view = new ProjectBoardViewModel(core);
        await view.LoadAsync("p1");
        await view.LoadFiltersAsync();
        Assert.True(Assert.Single(view.OtherFilterGroups).IsMulti);

        await new FilterSwitches().SetAsync(view, Field, "waiting", show: true);

        var saved = Assert.Single(core.Sent, sent => sent.Contains("\"kind\":\"saveProjectBoardRows\""));
        Assert.Contains("\"view\":{\"filterHiddenStatuses\":null}", saved);
    }

    /// <summary>A sheet whose saves finish when told to, each success drawing the next answer.</summary>
    private sealed class SlowSheet : IFilterSheet
    {
        private readonly Queue<object> _answers;

        public SlowSheet(params object[] answers)
        {
            _answers = new Queue<object>(answers);
            Draw();
        }

        public TaskCompletionSource<bool>[] Saves { get; } = [new(), new()];

        public List<string?> Written { get; } = [];

        public ObservableCollection<FilterGroupView> FrequentFilterGroups { get; } = [];

        public ObservableCollection<FilterGroupView> OtherFilterGroups { get; } = [];

        public bool IsFiltered => false;

        public bool CanSetDefaultView => false;

        public bool CanReturnToDefaultView => false;

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public Task LoadFiltersAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public async Task<bool> SetFilterAsync(string field, string? value,
            CancellationToken cancellationToken = default)
        {
            var save = Saves[Written.Count];
            Written.Add(value);
            if (!await save.Task)
            {
                return false;
            }
            Draw();
            return true;
        }

        private void Draw()
        {
            var json = JsonSerializer.Serialize(_answers.Dequeue());
            FilterTiers.Split([JsonSerializer.Deserialize<FilterGroup>(json)!],
                FrequentFilterGroups, OtherFilterGroups);
        }
    }
}
