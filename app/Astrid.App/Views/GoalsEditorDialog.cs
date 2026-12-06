using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Astrid.App.Views;

/// <summary>
/// Edit a board's goals and guardrails, and save the whole value (task ec11e539).
/// </summary>
/// <remarks>
/// <para>
/// Web ADEV-179's project-settings editor, offered here from the goals control because this shell
/// has no project settings screen. Same fields, same words: a goal's statement, where its number is
/// read from, its measure, target, current value and target date; a guardrail's statement, whether
/// it is stated or enforced, and an enforced one's limit (task c77aec67). Which way a goal's number
/// is better is never asked: the core reads it off the target against the reading, as web does.
/// </para>
/// <para>
/// It decides nothing. Rows keep the ids they arrived with, a new row has none and the server
/// assigns one, and a blank row is sent as it is for the server to drop. A refused save keeps the
/// dialog open with the reason, so nothing typed is lost.
/// </para>
/// </remarks>
internal static class GoalsEditorDialog
{
    // Each row keeps the value it opened with, so a save carries what this editor does not show
    // (a goal's target date, an enforced guardrail's check) — task a2174b80.
    private sealed record GoalFields(Goal? From, TextBox Statement, SourceFields Source, TextBox Measure,
        TextBox Target, TextBox Current, CalendarDatePicker TargetDate);

    private sealed record GuardrailFields(Guardrail? From, TextBox Statement, ComboBox Kind, SourceFields Source,
        ComboBox Op, NumberBox Threshold);

    /// <summary>
    /// "Read it from" (task c77aec67): one of the project's metric connectors, or none, and the
    /// metric's key. Web's <c>ConnectorPicker</c>, without its connect-on-the-spot: a service is
    /// connected in list settings' Connected services.
    /// </summary>
    private sealed class SourceFields(IReadOnlyList<Connector> connectors, ComboBox connector, TextBox key,
        MetricSource? unlisted)
    {
        public ComboBox Connector { get; } = connector;

        public TextBox Key { get; } = key;

        /// <summary>
        /// A source naming a connector the read did not return (refused, offline with nothing cached,
        /// or since removed) is kept as it arrived until the picker is touched, so opening and saving
        /// erases nothing.
        /// </summary>
        public MetricSource? Unlisted { get; set; } = unlisted;

        public MetricSource? Value => Connector.SelectedIndex > 0
            ? new MetricSource(connectors[Connector.SelectedIndex - 1].Id, Key.Text)
            : Unlisted;
    }

    /// <summary>The two kinds, in web's order, with their words.</summary>
    private static readonly (string Kind, string Key)[] Kinds =
    [
        ("stated", "projectMode.goals.kindStated"),
        ("enforced", "projectMode.goals.kindEnforced"),
    ];

    /// <summary>A metric limit's two operators, in web's order, with their words.</summary>
    private static readonly (string Op, string Key)[] Ops =
    [
        ("<=", "projectMode.goals.limitAtMost"),
        (">=", "projectMode.goals.limitAtLeast"),
    ];

    public static async Task ShowAsync(XamlRoot xamlRoot, GoalsViewModel goals)
    {
        await goals.LoadSourcesAsync();
        var connectors = goals.MetricConnectors;
        var goalRows = new List<GoalFields>();
        var guardrailRows = new List<GuardrailFields>();
        var goalPanel = new StackPanel { Spacing = 10 };
        var guardrailPanel = new StackPanel { Spacing = 10 };

        void AddGoal(Goal? goal)
        {
            var targetDate = new CalendarDatePicker
            {
                Header = Strings.Get("projectMode.goals.targetDateLabel"),
                Date = GoalsViewModel.DateOf(goal?.TargetDate),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var fields = new GoalFields(goal,
                Field("projectMode.goals.goalPlaceholder", goal?.Statement),
                Source(connectors, goal?.Metric?.Source),
                Field("projectMode.goals.measurePlaceholder", goal?.Measure),
                Field("projectMode.goals.targetPlaceholder", goal?.Target),
                Field("projectMode.goals.currentPlaceholder", goal?.Current),
                targetDate);
            goalRows.Add(fields);
            var numbers = new Grid { ColumnSpacing = 6 };
            foreach (var (box, column) in new[] { (fields.Measure, 0), (fields.Target, 1), (fields.Current, 2) })
            {
                numbers.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(box, column);
                numbers.Children.Add(box);
            }
            var row = new StackPanel { Spacing = 4 };
            row.Children.Add(fields.Statement);
            row.Children.Add(SourceRow(fields.Source));
            row.Children.Add(numbers);
            row.Children.Add(targetDate);
            row.Children.Add(Remove(() =>
            {
                goalRows.Remove(fields);
                goalPanel.Children.Remove(row);
            }));
            goalPanel.Children.Add(row);
        }

        void AddGuardrail(Guardrail? guardrail)
        {
            var kind = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                kind, Strings.Get("projectMode.goals.kindLabel"));
            foreach (var (_, key) in Kinds)
            {
                kind.Items.Add(Strings.Get(key));
            }
            kind.SelectedIndex = guardrail?.IsEnforced == true ? 1 : 0;
            var limit = guardrail is null ? null : GoalsViewModel.LimitOf(guardrail);
            var op = new ComboBox
            {
                Header = Strings.Get("projectMode.goals.limitLabel"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            foreach (var (_, key) in Ops)
            {
                op.Items.Add(Strings.Get(key));
            }
            op.SelectedIndex = limit?.Op == ">=" ? 1 : 0;
            var threshold = new NumberBox
            {
                Header = Strings.Get("projectMode.goals.thresholdLabel"),
                Value = limit?.Threshold ?? double.NaN,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var fields = new GuardrailFields(guardrail,
                Field("projectMode.goals.guardrailPlaceholder", guardrail?.Statement), kind,
                Source(connectors, limit?.Source), op, threshold);
            guardrailRows.Add(fields);

            // The limit is an enforced guardrail's: drawn only while Enforced is picked.
            var limitGrid = new Grid { ColumnSpacing = 6 };
            foreach (var (control, column) in new FrameworkElement[] { op, threshold }.Select((c, i) => (c, i)))
            {
                limitGrid.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(control, column);
                limitGrid.Children.Add(control);
            }
            var limitPanel = new StackPanel { Spacing = 4 };
            limitPanel.Children.Add(SourceRow(fields.Source));
            limitPanel.Children.Add(limitGrid);
            void ShowLimit() => limitPanel.Visibility =
                Kinds[Math.Max(0, kind.SelectedIndex)].Kind == "enforced" ? Visibility.Visible : Visibility.Collapsed;
            kind.SelectionChanged += (_, _) => ShowLimit();
            ShowLimit();

            var row = new StackPanel { Spacing = 4 };
            row.Children.Add(fields.Statement);
            row.Children.Add(kind);
            row.Children.Add(limitPanel);
            row.Children.Add(Remove(() =>
            {
                guardrailRows.Remove(fields);
                guardrailPanel.Children.Remove(row);
            }));
            guardrailPanel.Children.Add(row);
        }

        foreach (var goal in goals.Goals)
        {
            AddGoal(goal);
        }
        foreach (var guardrail in goals.Guardrails)
        {
            AddGuardrail(guardrail);
        }

        var addGoal = new Button { Content = Strings.Get("projectMode.goals.addGoal") };
        addGoal.Click += (_, _) => AddGoal(null);
        var addGuardrail = new Button { Content = Strings.Get("projectMode.goals.addGuardrail") };
        addGuardrail.Click += (_, _) => AddGuardrail(null);
        var failure = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = ThemeBrushes.For("AstridError"),
        };

        var body = new StackPanel { Spacing = 12, MinWidth = 420 };
        body.Children.Add(Wrapped(Strings.Get("projectMode.goals.intro")));
        body.Children.Add(Heading("projectMode.goals.goalsHeading"));
        body.Children.Add(goalPanel);
        body.Children.Add(addGoal);
        body.Children.Add(Heading("projectMode.goals.guardrailsHeading"));
        body.Children.Add(Wrapped(Strings.Get("projectMode.goals.kindHint")));
        body.Children.Add(guardrailPanel);
        body.Children.Add(addGuardrail);
        body.Children.Add(failure);

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = Strings.Get("projectMode.goals.title"),
            Content = new ScrollViewer { Content = body, MaxHeight = 520 },
            PrimaryButtonText = Strings.Get("account.save"),
            CloseButtonText = Strings.Get("dialog.cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            var deferral = args.GetDeferral();
            try
            {
                var saved = await goals.SaveAsync(
                    goalRows.Select(row => GoalsViewModel.Draft(row.From, row.Statement.Text,
                        Optional(row.Measure), Optional(row.Target), Optional(row.Current),
                        GoalsViewModel.DateText(row.TargetDate.Date), row.Source.Value)).ToList(),
                    guardrailRows.Select(row => GoalsViewModel.Draft(row.From, row.Statement.Text,
                        Kinds[Math.Max(0, row.Kind.SelectedIndex)].Kind,
                        new MetricLimit(row.Source.Value, Ops[Math.Max(0, row.Op.SelectedIndex)].Op,
                            double.IsNaN(row.Threshold.Value) ? null : row.Threshold.Value))).ToList());
                if (!saved)
                {
                    // Kept open: what was typed is still there to try again.
                    args.Cancel = true;
                    failure.Text = Strings.Get("projectMode.goals.saveFailed");
                    failure.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                deferral.Complete();
            }
        };

        await dialog.ShowAsync();
    }

    private static TextBox Field(string placeholderKey, string? text)
    {
        var placeholder = Strings.Get(placeholderKey);
        var box = new TextBox { Text = text ?? string.Empty, PlaceholderText = placeholder };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, placeholder);
        return box;
    }

    /// <summary>
    /// The source picker for one row: None, then the project's metric connectors by name, with
    /// <paramref name="source"/> picked. One naming a connector not in the list shows None and is
    /// sent back untouched unless the picker is changed.
    /// </summary>
    private static SourceFields Source(IReadOnlyList<Connector> connectors, MetricSource? source)
    {
        var picker = new ComboBox
        {
            Header = Strings.Get("projectMode.goals.fromConnectorLabel"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        picker.Items.Add(Strings.Get("none"));
        foreach (var connector in connectors)
        {
            picker.Items.Add(connector.Name);
        }
        var index = source is null ? -1 : connectors.ToList().FindIndex(c => c.Id == source.ConnectorId);
        picker.SelectedIndex = index + 1;
        var key = new TextBox
        {
            Header = Strings.Get("projectMode.goals.fromKeyLabel"),
            Text = source?.MetricKey ?? string.Empty,
            IsEnabled = picker.SelectedIndex > 0,
        };
        var fields = new SourceFields(connectors, picker, key, index < 0 ? source : null);
        picker.SelectionChanged += (_, _) =>
        {
            key.IsEnabled = picker.SelectedIndex > 0;
            fields.Unlisted = null;
        };
        return fields;
    }

    private static Grid SourceRow(SourceFields source)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(source.Key, 1);
        grid.Children.Add(source.Connector);
        grid.Children.Add(source.Key);
        return grid;
    }

    /// <summary>An empty optional field is sent as absent, not as an empty string.</summary>
    private static string? Optional(TextBox box) =>
        string.IsNullOrWhiteSpace(box.Text) ? null : box.Text;

    private static Button Remove(Action remove)
    {
        var button = new Button { Content = Strings.Get("projectMode.goals.remove") };
        button.Click += (_, _) => remove();
        return button;
    }

    private static TextBlock Heading(string key) => new()
    {
        Text = Strings.Get(key),
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
    };

    private static TextBlock Wrapped(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12,
        Foreground = ThemeBrushes.For("AstridTextMuted"),
    };
}
