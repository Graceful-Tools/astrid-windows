using System.ComponentModel;
using System.Diagnostics;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Astrid.App.Views;

/// <summary>
/// The list's settings, sharing and members. Every handler reads what the user did and calls the view model.
/// </summary>
public sealed partial class ListSettingsFlyout : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(ListSettingsFlyout),
        new PropertyMetadata(null));

    /// <summary>What this control binds to. <see cref="ShellPage"/> sets it before the control loads.</summary>
    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    public ListSettingsFlyout()
    {
        InitializeComponent();
        // Words from the core's catalog rather than x:Uid literals (task 2f92f769): the rows are
        // the core's, and so are their labels.
        ListDescriptionBox.Header = Strings.Get("list_settings.row.description");
        AutomationProperties.SetName(ListDescriptionBox, Strings.Get("list_settings.row.description"));
        ConnectSourceButton.Content = Strings.Get("agents.connect");
        AutomationProperties.SetName(ConnectSourceButton, Strings.Get("agents.connect"));
        CopyListIdButton.Content = Strings.Get("actions.copy");
        AutomationProperties.SetName(CopyListIdButton, Strings.Get("actions.copy"));
        AutomationProperties.SetName(RecentlyCompletedBox, Strings.Get("recently_completed.label"));
        AutomationProperties.SetName(RecentlyCompletedDatePicker, Strings.Get("recently_completed.preset.since_specific_date"));
        RecentlyCompletedDescription.Text = Strings.Get("recently_completed.description");
        // The aiAgent section's two rows (task 995db69f).
        ProjectBox.Header = Strings.Get("list_settings.row.project");
        AutomationProperties.SetName(ProjectBox, Strings.Get("list_settings.row.project"));
        BoardToggle.Header = Strings.Get("list_settings.row.board");
        AutomationProperties.SetName(BoardToggle, Strings.Get("list_settings.row.board"));
        ProjectKeyBox.Header = Strings.Get("list_settings.row.project_key");
        AutomationProperties.SetName(ProjectKeyBox, Strings.Get("list_settings.row.project_key"));
        CreateProjectButton.Content = Strings.Get("list_settings.row.create_project");
        AutomationProperties.SetName(CreateProjectButton, Strings.Get("list_settings.row.create_project"));
        ModelBox.Header = Strings.Get("list_settings.row.model");
        AutomationProperties.SetName(ModelBox, Strings.Get("list_settings.row.model"));
        RepositoryBox.Header = Strings.Get("list_settings.row.repository");
        AutomationProperties.SetName(RepositoryBox, Strings.Get("list_settings.row.repository"));
        // The agentPolicy section (task 995db69f).
        AgentPolicyHelp.Text = Strings.Get("list_settings.agent_policy.scope.list_help");
        AgentPresetBox.Header = Strings.Get("list_settings.agent_policy.preset.label");
        AutomationProperties.SetName(AgentPresetBox, Strings.Get("list_settings.agent_policy.preset.label"));
        AgentPresetHelp.Text = Strings.Get("list_settings.agent_policy.preset.help");
        // Routing, escalation and the in-effect summary (task 67378cb6).
        AgentRoutingBox.Header = Strings.Get("list_settings.agent_policy.routing.label");
        AutomationProperties.SetName(AgentRoutingBox, Strings.Get("list_settings.agent_policy.routing.label"));
        AgentEscalationBox.Header = Strings.Get("list_settings.agent_policy.escalation.label");
        AutomationProperties.SetName(AgentEscalationBox, Strings.Get("list_settings.agent_policy.escalation.label"));
        AgentEffectiveTitle.Text = Strings.Get("list_settings.agent_policy.effective");
        // The project's own layer, above the list's (task 52979461).
        AgentProjectTitle.Text = Strings.Get("list_settings.agent_policy.scope.project");
        AgentProjectHelp.Text = Strings.Get("list_settings.agent_policy.scope.project_help");
        AgentProjectRoutingBox.Header = Strings.Get("list_settings.agent_policy.routing.label");
        AutomationProperties.SetName(AgentProjectRoutingBox, Strings.Get("list_settings.agent_policy.routing.label"));
        AgentProjectPresetBox.Header = Strings.Get("list_settings.agent_policy.preset.label");
        AutomationProperties.SetName(AgentProjectPresetBox, Strings.Get("list_settings.agent_policy.preset.label"));
        AgentProjectEscalationBox.Header = Strings.Get("list_settings.agent_policy.escalation.label");
        AutomationProperties.SetName(AgentProjectEscalationBox, Strings.Get("list_settings.agent_policy.escalation.label"));
        AgentListTitle.Text = Strings.Get("list_settings.agent_policy.scope.list");
        // How ideas are judged and a custom endpoint (task e45ff066).
        IdeasSwitch.Header = Strings.Get("list_settings.ideas.switch");
        AutomationProperties.SetName(IdeasSwitch, Strings.Get("list_settings.ideas.switch"));
        IdeasHelp.Text = Strings.Get("list_settings.ideas.help");
        IdeasGoalOrderTitle.Text = Strings.Get("list_settings.ideas.goal_order");
        IdeasGoalOrderHelp.Text = Strings.Get("list_settings.ideas.goal_order_help");
        IdeasGoalOrderReset.Content = Strings.Get("list_settings.ideas.goal_order_reset");
        CustomEndpointUrlBox.Header = Strings.Get("list_settings.services.endpoint_url");
        AutomationProperties.SetName(CustomEndpointUrlBox, Strings.Get("list_settings.services.endpoint_url"));
        CustomEndpointKeyBox.Header = Strings.Get("list_settings.services.credential");
        AutomationProperties.SetName(CustomEndpointKeyBox, Strings.Get("list_settings.services.credential"));
        CustomEndpointConnectButton.Content = Strings.Get("agents.connect");
        CustomEndpointCancelButton.Content = Strings.Get("common.cancel");
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    // ── The core's layout (task 79a79fa2, astrid-core ADEV-528) ─────────────────────────────

    private Dictionary<string, FrameworkElement>? _panels;

    /// <summary>
    /// The panel this file draws for each section id the core can lay out, read off the parked
    /// panels' <c>Tag</c>s — the ids are <see cref="ListSettingsViewModel.DrawnSections"/>. Which of
    /// them show, in what order and under which title, is the core's.
    /// </summary>
    private Dictionary<string, FrameworkElement> Panels => _panels ??= Parking.Children
        .OfType<FrameworkElement>()
        .Where(panel => panel.Tag is string)
        .ToDictionary(panel => (string)panel.Tag, StringComparer.Ordinal);

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        Shell.ListSettings.PropertyChanged += OnListSettingsChanged;
        Shell.ListSettings.ConfirmMove = ConfirmMoveAsync;
        RebuildTabs();
        ShowRecentlyCompletedDate();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args) =>
        Shell.ListSettings.PropertyChanged -= OnListSettingsChanged;

    private void OnListSettingsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ListSettingsViewModel.Tabs))
        {
            RebuildTabs();
        }
        else if (args.PropertyName == nameof(ListSettingsViewModel.RecentlyCompletedDate))
        {
            ShowRecentlyCompletedDate();
        }
    }

    // ── Recently completed (task abacbc78) ───────────────────────────────────────────────────

    /// <summary>
    /// The picker shows the stored date. Set here rather than bound, because the view model speaks
    /// in <see cref="DateOnly"/> and the picker in <see cref="DateTimeOffset"/>.
    /// </summary>
    private void ShowRecentlyCompletedDate()
    {
        var date = Shell.ListSettings.RecentlyCompletedDate;
        RecentlyCompletedDatePicker.Date = date is { } day
            ? new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue))
            : null;
    }

    /// <summary>A date was picked. The view model ignores the one already stored.</summary>
    private async void OnRecentlyCompletedDateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (args.NewDate is { } picked)
        {
            await Shell.ListSettings.SetRecentlyCompletedDateAsync(DateOnly.FromDateTime(picked.DateTime));
        }
    }

    /// <summary>
    /// One tab per tab the core lays out, titled with its word, keeping the tab that was showing
    /// when it is still there — a list loaded again, or a permission that changed, should not throw
    /// somebody back to the first tab.
    /// </summary>
    private void RebuildTabs()
    {
        var showing = (SectionBar.SelectedItem as SelectorBarItem)?.Tag as string;
        SectionBar.Items.Clear();
        foreach (var tab in Shell.ListSettings.Tabs)
        {
            SectionBar.Items.Add(new SelectorBarItem { Text = Strings.Get(tab.TitleKey), Tag = tab.Id });
        }
        var chosen = SectionBar.Items.FirstOrDefault(item => item.Tag as string == showing)
            ?? SectionBar.Items.FirstOrDefault();
        if (chosen is not null)
        {
            chosen.IsSelected = true;
        }
        ShowTab(chosen?.Tag as string);
    }

    /// <summary>
    /// A tab was chosen. A tab chosen again is not a deselection — <see cref="SelectorBar"/> can
    /// report none selected, and an empty flyout would be the one wrong answer, so that keeps
    /// whatever is showing.
    /// </summary>
    private void OnSectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem?.Tag is string id)
        {
            ShowTab(id);
        }
    }

    /// <summary>
    /// Draw a tab's sections in the core's order, each under the core's title. Nothing is decided
    /// here: a section with no panel was already left out by the view model.
    /// </summary>
    private void ShowTab(string? id)
    {
        SectionHost.Children.Clear();
        var tab = Shell.ListSettings.Tabs.FirstOrDefault(candidate => candidate.Id == id);
        if (tab is null)
        {
            return;
        }
        foreach (var section in tab.Sections)
        {
            if (!Panels.TryGetValue(section.Id, out var panel))
            {
                continue;
            }
            (panel.Parent as Panel)?.Children.Remove(panel);
            if (section.TitleKey is { } key)
            {
                // Dressed as the parked SectionTitle, so the look stays in the XAML.
                SectionHost.Children.Add(new TextBlock
                {
                    Text = Strings.Get(key),
                    Style = SectionTitle.Style,
                    Margin = SectionTitle.Margin,
                });
            }
            SectionHost.Children.Add(panel);
            if (panel == InsightsPanel)
            {
                // Asked every time the tab is shown, because the numbers move (task 48c624ad).
                _ = Shell.LoadListInsightsAsync();
            }
        }
    }

    /// <summary>
    /// Connect a provider, in the browser.
    /// </summary>
    /// <remarks>
    /// The same hand-off as signing in: somebody's Google password belongs in their browser, and
    /// an app that asked for it in its own window would be teaching a habit worth not having.
    /// </remarks>
    private async void OnConnectProvider(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is not string provider)
        {
            return;
        }
        var url = await Shell.ListSettings.ConnectProviderAsync(provider);
        if (!string.IsNullOrEmpty(url))
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri(url));
        }
    }

    /// <summary>Mirror this list to the chosen container.</summary>
    private async void OnMirrorChosen(object sender, SelectionChangedEventArgs args)
    {
        if (sender is not ComboBox box
            || box.Tag is not string provider
            || box.SelectedItem is not ExternalContainer container)
        {
            return;
        }
        var linked = Shell.ListSettings.Providers.FirstOrDefault(p => p.Provider == provider);
        if (linked?.Link?.RemoteContainerId == container.Id)
        {
            // Already mirrored there. The box is set from what was loaded, and writing then would
            // re-link on every open.
            return;
        }
        await Shell.ListSettings.SetLinkAsync(provider, container.Id, linked?.Link?.Id);
    }

    private async void OnListRenamed(object sender, RoutedEventArgs args)
    {
        await Shell.ListSettings.RenameAsync(ListNameBox.Text);
        await Shell.Sidebar.LoadAsync();
    }

    private async void OnListDescriptionChanged(object sender, RoutedEventArgs args) =>
        await Shell.ListSettings.SetDescriptionAsync(ListDescriptionBox.Text);

    private void OnCopyListId(object sender, RoutedEventArgs args) =>
        ClipboardText.Copy(Shell.ListSettings.ListId);

    /// <summary>Create a project from this list (task 1b37ff8d); the sidebar's Projects follow.</summary>
    private async void OnCreateProject(object sender, RoutedEventArgs args)
    {
        if (await Shell.ListSettings.CreateProjectAsync())
        {
            await Shell.Sidebar.LoadAsync();
        }
    }

    /// <summary>The project key box lost focus; the view model sends only a change.</summary>
    private async void OnProjectKeyChanged(object sender, RoutedEventArgs args) =>
        await Shell.ListSettings.SetProjectKeyAsync(ProjectKeyBox.Text);

    // ── How the list looks, and who can see it (task 53780e75) ─────────────────────────────

    // ── The list's picture (task 3a913e52) ───────────────────────────────────────────────────

    /// <summary>
    /// Pick a picture for the list. The kinds offered are the ones the server accepts for an
    /// upload, as for the profile photo; the core sends the file and puts its address on the
    /// list. The sidebar reloads so it knows the list has a picture, and the header draws it.
    /// </summary>
    private async void OnChooseListImage(object sender, RoutedEventArgs args)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".gif", ".webp" })
        {
            picker.FileTypeFilter.Add(extension);
        }
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);

        var file = await picker.PickSingleFileAsync();
        if (file is not null && await Shell.ListSettings.SetImageAsync(file.Path))
        {
            await Shell.Sidebar.LoadAsync();
            await Shell.RefreshListImageAsync();
        }
    }

    private async void OnRemoveListImage(object sender, RoutedEventArgs args)
    {
        if (await Shell.ListSettings.ClearImageAsync())
        {
            await Shell.Sidebar.LoadAsync();
            await Shell.RefreshListImageAsync();
        }
    }

    /// <summary>A swatch was chosen. The sidebar mark and the chips follow on the reload.</summary>
    private async void OnListColourChosen(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string hex
            && await Shell.ListSettings.SetColorAsync(hex))
        {
            await Shell.Sidebar.LoadAsync();
            await Shell.Tasks.RefreshAsync();
        }
    }

    /// <summary>
    /// The favourite switch moved. It also moves when the binding sets it, so a value that already
    /// matches the list is not a request.
    /// </summary>
    private async void OnListFavoriteToggled(object sender, RoutedEventArgs args)
    {
        if (sender is ToggleSwitch toggle
            && toggle.IsOn != Shell.ListSettings.IsFavorite
            && await Shell.ListSettings.SetFavoriteAsync(toggle.IsOn))
        {
            await Shell.Sidebar.LoadAsync();
        }
    }

    // ── The board's columns (task e5214fba) ────────────────────────────────────────────────

    /// <summary>After a column changes, the board on screen — if it is on screen — redraws.</summary>
    private async Task StatusesChangedAsync()
    {
        if (Shell.IsBoardView)
        {
            await Shell.Board.RefreshAsync();
        }
    }

    private async void OnAddStatus(object sender, RoutedEventArgs args) => await AddTypedStatusAsync();

    private async void OnNewStatusKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter)
        {
            return;
        }
        args.Handled = true;
        await AddTypedStatusAsync();
    }

    private async Task AddTypedStatusAsync()
    {
        if (await Shell.ListSettings.AddStatusAsync(NewStatusBox.Text))
        {
            NewStatusBox.Text = string.Empty;
            await StatusesChangedAsync();
        }
    }

    private async void OnStatusRenamed(object sender, RoutedEventArgs args)
    {
        if (sender is TextBox { Tag: string role } box
            && await Shell.ListSettings.RenameStatusAsync(role, box.Text))
        {
            await StatusesChangedAsync();
        }
    }

    private void OnStatusNameKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter && sender is TextBox box)
        {
            args.Handled = true;
            // Losing focus is what commits the rename, the same as the list's name above.
            box.IsEnabled = false;
            box.IsEnabled = true;
        }
    }

    private async void OnStatusMovedUp(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string role
            && await Shell.ListSettings.MoveStatusAsync(role, "up"))
        {
            await StatusesChangedAsync();
        }
    }

    private async void OnStatusMovedDown(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string role
            && await Shell.ListSettings.MoveStatusAsync(role, "down"))
        {
            await StatusesChangedAsync();
        }
    }

    private async void OnStatusRemoved(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string role
            && await Shell.ListSettings.RemoveStatusAsync(role))
        {
            await StatusesChangedAsync();
        }
    }

    // ── The board's rows (task 44e3c6b7) ─────────────────────────────────────────────────────

    /// <summary>After the rows change, the board on screen — if it is on screen — redraws.</summary>
    private async Task BoardRowsChangedAsync()
    {
        if (Shell.IsProjectBoardView)
        {
            await Shell.ProjectBoard.RefreshAsync();
        }
    }

    /// <summary>
    /// Fill Add when it opens, from the candidates the core named, in its order. Built on opening
    /// rather than bound, as on the board, because the set changes with every row added.
    /// </summary>
    private void OnAddBoardRowMenuOpening(object sender, object args)
    {
        AddBoardRowMenu.Items.Clear();
        foreach (var list in Shell.ListSettings.BoardRowCandidates)
        {
            var item = new MenuFlyoutItem { Text = list.Name, Tag = list.Id };
            item.Click += async (_, _) =>
            {
                if (await Shell.ListSettings.AddBoardRowAsync(list.Id))
                {
                    await BoardRowsChangedAsync();
                }
            };
            AddBoardRowMenu.Items.Add(item);
        }
    }

    // ── Connected services (task 39457485) ──────────────────────────────────────────────────

    /// <summary>What a screen reader should call a colour swatch.</summary>
    public static string SwatchName(string hex) => Strings.Get("message.colour_swatch", hex);

    /// <summary>The connector row's Test, from the core's catalog.</summary>
    public static string TestLabel => Strings.Get("settings.agents.test_key");

    /// <summary>The connector row's Remove, from the core's catalog.</summary>
    public static string RemoveLabel => Strings.Get("actions.remove");

    /// <summary>
    /// The line under a connector's name: the server's reason when its last call failed,
    /// Connected when it worked, nothing before it has been called.
    /// </summary>
    public static string ConnectorStatus(string state, string? lastError) => state switch
    {
        "error" => lastError ?? string.Empty,
        "ok" => Strings.Get("agents.status.connected"),
        _ => string.Empty,
    };

    /// <summary>
    /// Connect's menu: one sub-menu per kind of source, worded from the catalog, holding that
    /// kind's services and, where offered, a custom endpoint (task e45ff066).
    /// </summary>
    private void OnConnectSourceMenuOpening(object sender, object args)
    {
        ConnectSourceMenu.Items.Clear();
        foreach (var kind in Shell.ListSettings.ConnectChoices.GroupBy(choice => choice.Kind))
        {
            var group = new MenuFlyoutSubItem { Text = Strings.Get($"list_settings.services.kind.{kind.Key}") };
            foreach (var choice in kind)
            {
                var item = new MenuFlyoutItem
                {
                    Text = choice.IsCustom ? Strings.Get("list_settings.services.custom") : choice.Name,
                };
                item.Click += async (_, _) =>
                {
                    if (choice.IsCustom)
                    {
                        CustomEndpointUrlBox.Text = string.Empty;
                        CustomEndpointKeyBox.Password = string.Empty;
                        Shell.ListSettings.BeginCustomEndpoint(choice);
                        CustomEndpointUrlBox.Focus(FocusState.Programmatic);
                    }
                    else
                    {
                        await Shell.ListSettings.ConnectSourceAsync(choice);
                    }
                };
                group.Items.Add(item);
            }
            ConnectSourceMenu.Items.Add(group);
        }
    }

    private async void OnConnectCustomEndpoint(object sender, RoutedEventArgs args)
    {
        if (await Shell.ListSettings.ConnectCustomEndpointAsync(CustomEndpointUrlBox.Text, CustomEndpointKeyBox.Password))
        {
            // The key is sent once and never kept on screen.
            CustomEndpointKeyBox.Password = string.Empty;
        }
    }

    private void OnCancelCustomEndpoint(object sender, RoutedEventArgs args)
    {
        CustomEndpointKeyBox.Password = string.Empty;
        Shell.ListSettings.CancelCustomEndpoint();
    }

    /// <summary>A goal in the priority order: its place, then its statement.</summary>
    public static string GoalLine(int position, string statement) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0}. {1}", position, statement);

    public static string MoveGoalUpLabel(string statement) => Strings.Get("list_settings.ideas.move_up", statement);

    public static string MoveGoalDownLabel(string statement) => Strings.Get("list_settings.ideas.move_down", statement);

    private async void OnIdeasToggled(object sender, RoutedEventArgs args)
    {
        if (sender is ToggleSwitch toggle && toggle.IsOn != Shell.ListSettings.Ideas.IsStated)
        {
            if (!await Shell.ListSettings.Ideas.SetStatedAsync(toggle.IsOn))
            {
                toggle.IsOn = Shell.ListSettings.Ideas.IsStated;
            }
        }
    }

    private async void OnIdeasChosen(object sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { SelectedItem: IdeasChoice { IsSelected: false } choice })
        {
            await Shell.ListSettings.Ideas.ChooseAsync(choice.Field, choice.Value);
        }
    }

    private async void OnIdeasGoalUp(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string goalId)
        {
            await Shell.ListSettings.Ideas.MoveGoalAsync(goalId, -1);
        }
    }

    private async void OnIdeasGoalDown(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string goalId)
        {
            await Shell.ListSettings.Ideas.MoveGoalAsync(goalId, 1);
        }
    }

    private async void OnIdeasGoalOrderReset(object sender, RoutedEventArgs args) =>
        await Shell.ListSettings.Ideas.ResetGoalOrderAsync();

    private async void OnTestConnector(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string connectorId)
        {
            await Shell.ListSettings.TestConnectorAsync(connectorId);
        }
    }

    private async void OnRemoveConnector(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string connectorId)
        {
            await Shell.ListSettings.RemoveConnectorAsync(connectorId);
        }
    }

    private async void OnRemoveBoardRow(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string listId
            && await Shell.ListSettings.RemoveBoardRowAsync(listId))
        {
            await BoardRowsChangedAsync();
        }
    }

    /// <summary>A drag left the rows in a new order on screen; save that order.</summary>
    private async void OnBoardRowsDragged(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        var order = Shell.ListSettings.BoardRows.Select(row => row.ListId).ToList();
        if (await Shell.ListSettings.ReorderBoardRowsAsync(order))
        {
            await BoardRowsChangedAsync();
        }
    }

    /// <summary>
    /// Alt+Up and Alt+Down move the focused row a place: the keyboard's way to do what a drag does.
    /// </summary>
    private async void OnBoardRowKeyDown(object sender, KeyRoutedEventArgs args)
    {
        var offset = args.Key switch
        {
            VirtualKey.Up => -1,
            VirtualKey.Down => 1,
            _ => 0,
        };
        var alt = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (offset == 0 || !alt
            || (args.OriginalSource as FrameworkElement)?.DataContext is not BoardRowChoice row)
        {
            return;
        }
        args.Handled = true;
        if (await Shell.ListSettings.MoveBoardRowAsync(row.ListId, offset))
        {
            await BoardRowsChangedAsync();
            var index = Shell.ListSettings.BoardRows.ToList().FindIndex(r => r.ListId == row.ListId);
            if (index >= 0 && BoardRowsList.ContainerFromIndex(index) is ListViewItem item)
            {
                item.Focus(FocusState.Keyboard);
            }
        }
    }

    /// <summary>A default for new tasks was chosen (task c4102c67). The view model writes only a change.</summary>
    private async void OnDefaultChosen(object sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { SelectedItem: DefaultChoice choice }
            && await Shell.ListSettings.ChooseDefaultAsync(choice)
            && choice.Field == ListSettingsViewModel.ProjectField)
        {
            // A move changes which project the sidebar lists it under (task 1b37ff8d).
            await Shell.Sidebar.LoadAsync();
        }
    }

    /// <summary>
    /// An agent-policy picker moved (task 995db69f). The one already showing is the binding's own
    /// selection, not the reader's, so it sends nothing.
    /// </summary>
    private async void OnAgentPolicyChosen(object sender, SelectionChangedEventArgs args)
    {
        if (sender is not ComboBox { SelectedItem: AgentPolicyChoice { IsSelected: false } choice })
        {
            return;
        }
        var policy = Shell.ListSettings.AgentPolicy;
        // A choice of the project's layer is written to the project (task 52979461).
        if (choice.Field == AgentPolicyViewModel.PresetField && choice.Value is { } preset)
        {
            await (choice.IsProject ? policy.ChooseProjectPresetAsync(preset) : policy.ChoosePresetAsync(preset));
        }
        else
        {
            await (choice.IsProject
                ? policy.ChooseProjectAsync(choice.Field, choice.Value)
                : policy.ChooseAsync(choice.Field, choice.Value));
        }
    }

    // ── What the list has been doing (task 48c624ad) ─────────────────────────────────────────

    /// <summary>A window was chosen. The view model ignores the one already showing.</summary>
    private async void OnInsightWindowChosen(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is int days)
        {
            await Shell.Insights.SetDaysAsync(days);
        }
    }

    private async void OnListPrivacyChosen(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string privacy)
        {
            await Shell.ListSettings.SetPrivacyAsync(privacy);
        }
    }

    private async void OnInvite(object sender, RoutedEventArgs args)
    {
        if (await Shell.ListSettings.InviteTypedAsync(InviteBox.Text))
        {
            InviteBox.Text = string.Empty;
        }
    }

    private async void OnInviteKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter)
        {
            return;
        }
        args.Handled = true;
        if (await Shell.ListSettings.InviteTypedAsync(InviteBox.Text))
        {
            InviteBox.Text = string.Empty;
        }
    }

    private async void OnRemoveMember(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string userId)
        {
            await Shell.ListSettings.RemoveAsync(userId);
        }
    }

    /// <summary>Put one of the reader's own agents on this list (task 72241d08).</summary>
    private async void OnAddOwnAgent(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is string agentId)
        {
            await Shell.ListSettings.AddOwnAgentAsync(agentId);
        }
    }

    /// <summary>
    /// Who may give an agent work moved (task 72241d08). The one already showing is the binding's own
    /// selection, not the reader's, so it sends nothing.
    /// </summary>
    private async void OnWorkFromChosen(object sender, SelectionChangedEventArgs args)
    {
        if (sender is ComboBox { SelectedItem: WorkFromChoice { IsSelected: false } choice })
        {
            await Shell.ListSettings.ChooseWorkFromAsync(choice);
        }
    }

    private async void OnLeaveList(object sender, RoutedEventArgs args)
    {
        await Shell.LeaveListAsync();
    }

    // ── The people in the list's project (task 4842c482) ────────────────────────────────────
    //
    // Which roles a menu offers and what a dialog names are the core's; this words and sends them.

    internal static string AdminOnList => Strings.Get("project_people.admin_on_list");

    internal static string OptionsFor(string name) => Strings.Get("picker.options_for", name);

    /// <summary>Somebody on this list alone is not told the project's name, so the group is just "Project".</summary>
    internal static string FromProject(string project) => project.Length > 0
        ? Strings.Get("project_people.group.from_project", project)
        : Strings.Get("list_settings.row.project");

    internal static string WholeProjectNote(string project) =>
        Strings.Get("project_people.add.whole_project_note", project);

    internal static bool? Is(bool value) => value;

    internal static bool? Not(bool value) => !value;

    private void OnInviteWhereChosen(object sender, RoutedEventArgs args) =>
        Shell.ListSettings.InvitesWholeProject = ReferenceEquals(sender, InviteWholeProject);

    private void OnRosterOptions(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: RosterRow row } button)
        {
            return;
        }
        var settings = Shell.ListSettings;
        var menu = new MenuFlyout();
        AddRoles(menu, row.Person.ProjectRoleChoices, row.Person.ProjectRole,
            role => settings.SetProjectRoleAsync(row.UserId, role));
        var listChoices = row.Person.ListRoleChoices;
        if (row.IsFromProject && listChoices.Count > 0)
        {
            // A project member is a member of every list; on this one they can be an admin as well.
            Separate(menu);
            var admin = new ToggleMenuFlyoutItem { Text = AdminOnList, IsChecked = row.IsAdminOnList };
            admin.Click += async (_, _) => await settings.ChooseListRoleAsync(
                row.UserId, listChoices.First(choice => choice.Seat is null == row.IsAdminOnList));
            menu.Items.Add(admin);
        }
        else
        {
            AddRoles(menu, listChoices.Select(choice => choice.Role), row.Person.ListRole,
                role => settings.ChooseListRoleAsync(row.UserId, listChoices.First(choice => choice.Role == role)));
        }
        if (row.Person.CanRemoveFromProject)
        {
            Separate(menu);
            var remove = new MenuFlyoutItem { Text = Strings.Get("project_people.remove.action", row.ProjectName) };
            remove.Click += async (_, _) => await RemoveFromProjectAsync(row);
            menu.Items.Add(remove);
        }
        menu.ShowAt(button);
    }

    private void OnInvitationOptions(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: ProjectInvitationRow row } button)
        {
            return;
        }
        var menu = new MenuFlyout();
        AddRoles(menu, new[] { "member", "admin" }, row.Invitation.Role,
            role => Shell.ListSettings.SetProjectInvitationRoleAsync(row.Id, role));
        Separate(menu);
        var cancel = new MenuFlyoutItem { Text = Strings.Get("actions.remove") };
        cancel.Click += async (_, _) => await Shell.ListSettings.CancelProjectInvitationAsync(row.Id);
        menu.Items.Add(cancel);
        menu.ShowAt(button);
    }

    private static void AddRoles(MenuFlyout menu, IEnumerable<string> roles, string? current, Func<string, Task> choose)
    {
        foreach (var role in roles)
        {
            var item = new RadioMenuFlyoutItem { Text = Strings.Get($"role.{role}"), IsChecked = role == current };
            if (role != current)
            {
                item.Click += async (_, _) => await choose(role);
            }
            menu.Items.Add(item);
        }
    }

    private static void Separate(MenuFlyout menu)
    {
        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
        }
    }

    /// <summary>Take somebody out of the project, once the lists they lose and keep have been read.</summary>
    private async Task RemoveFromProjectAsync(RosterRow row)
    {
        if (await Shell.ListSettings.PreviewDepartureAsync(row.UserId) is not { } departure)
        {
            return;
        }
        var alsoFromLists = new CheckBox { Content = Strings.Get("project_people.remove.also_from_lists") };
        var action = Strings.Get("project_people.remove.action", row.ProjectName);
        if (await AskAsync(action, action,
            Line(row.DisplayName),
            Named("project_people.remove.loses_lists", departure.Loses),
            Named("project_people.remove.still_on", departure.AlsoRemovable),
            departure.AlsoRemovable.Count > 0 ? alsoFromLists : null,
            Named("project_people.remove.not_removed", departure.NotRemovable)))
        {
            await Shell.ListSettings.RemoveFromProjectAsync(row.UserId, alsoFromLists.IsChecked == true);
        }
    }

    private async void OnLeaveProject(object sender, RoutedEventArgs args)
    {
        if (await Shell.ListSettings.PreviewDepartureAsync(null) is { } departure
            && await AskAsync(Strings.Get("project_people.leave.action"), Strings.Get("project_people.leave.action"),
                Line(Shell.ListSettings.ProjectName),
                Named("project_people.leave.still_on", departure.StillOnLists)))
        {
            await Shell.LeaveProjectAsync();
        }
    }

    /// <summary>Who gains and who loses access, before the list changes project.</summary>
    private Task<bool> ConfirmMoveAsync(AccessChange change) => AskAsync(
        Strings.Get("list_settings.row.project"), Strings.Get("actions.move"),
        People("project_people.move.gain_access", change.Gains, change.NamesShown),
        People("project_people.move.lose_access", change.Loses, change.NamesShown));

    private static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static TextBlock? Named(string key, IReadOnlyList<DepartureList> lists) =>
        lists.Count == 0 ? null : Line(Strings.Get(key, string.Join(", ", lists.Select(list => list.Name))));

    /// <summary>"Ann, Bob, Cy and 4 more". Somebody the core has no name for is counted, not named.</summary>
    private static TextBlock? People(string key, IReadOnlyList<AccessPerson> people, int shown)
    {
        if (people.Count == 0)
        {
            return null;
        }
        var names = people.Select(person => person.User?.Name).Where(name => !string.IsNullOrWhiteSpace(name))
            .Take(shown).ToList();
        var rest = people.Count - names.Count;
        var named = string.Join(", ", names);
        return Line(Strings.Get(key, rest == 0 ? named
            : names.Count == 0 ? rest.ToString(System.Globalization.CultureInfo.CurrentCulture)
            : Strings.Get("project_people.names_and_more", named, rest)));
    }

    /// <summary>One question, with Cancel as the answer Enter gives.</summary>
    private async Task<bool> AskAsync(string title, string yes, params UIElement?[] lines)
    {
        var body = new StackPanel { Spacing = 8 };
        foreach (var line in lines.OfType<UIElement>())
        {
            body.Children.Add(line);
        }
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = title,
            Content = body,
            PrimaryButtonText = yes,
            CloseButtonText = Strings.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>Ask who the list may be handed to, every time the control opens: the roster moves.</summary>
    private async void OnTransferFlyoutOpening(object sender, object args) =>
        await Shell.ListSettings.ProbeTransferAsync();

    /// <summary>
    /// Hand the list over, after asking: the caller leaves in the same call, and there is no undo
    /// for that on any client.
    /// </summary>
    private async void OnTransferTo(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: UserSummary newOwner })
        {
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = Strings.Get("list.transfer_title"),
            Content = Strings.Get("list.transfer_confirm", newOwner.DisplayName),
            PrimaryButtonText = Strings.Get("list.transfer_yes"),
            CloseButtonText = Strings.Get("dialog.close"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await Shell.TransferListOwnershipAsync(newOwner.Id);
        }
    }

    private async void OnDeleteList(object sender, RoutedEventArgs args)
    {
        await Shell.DeleteListAsync();
    }
}
