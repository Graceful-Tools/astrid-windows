using System.Diagnostics;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace Astrid.App.Views;

/// <summary>
/// The row above the list: its name, the filter, the chat, the settings, the board toggle, the
/// search, and what the connection is doing. The bell and the account are the sidebar's.
/// </summary>
public sealed partial class ListHeaderView : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(ListHeaderView),
        new PropertyMetadata(null, (sender, _) => ((ListHeaderView)sender).OnShellChanged()));

    /// <summary>What this control binds to. <see cref="ShellPage"/> sets it before the control loads.</summary>
    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    public ListHeaderView()
    {
        InitializeComponent();
    }

    /// <summary>The list's flyout binds to the same view model this row does.</summary>
    private void OnShellChanged() => ListSettings.Shell = Shell;

    /// <summary>
    /// Try the live stream again (task ef92df55). The button goes away when the core says the
    /// stream is back, not when this returns — whether it worked is the core's to say.
    /// </summary>
    private async void OnReconnectStream(object sender, RoutedEventArgs args)
    {
        await Shell.ReconnectStreamAsync();
    }

    /// <summary>
    /// Send the writes the server refused again (task 84e077ca). Whether they land is the next
    /// <c>outboxStats</c> read's to say, which the view model does for itself.
    /// </summary>
    private async void OnRetryRefusedWrites(object sender, RoutedEventArgs args)
    {
        await Shell.RetryRefusedWritesAsync();
    }

    /// <summary>
    /// Search as the query is typed.
    /// </summary>
    /// <remarks>
    /// Only when the change came from the keyboard: the box also raises this when its text is set
    /// in code, and searching for what was just put there would fight whoever set it. The search
    /// itself is a cache read, so there is no debounce — a round trip that never leaves the process
    /// is faster than the delay a debounce would add.
    /// </remarks>
    private async void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }
        await Shell.Tasks.SearchAsync(sender.Text);
    }

    // ── What the list shows ──────────────────────────────────────────────────────────

    private async void OnFiltersOpening(object sender, object args)
    {
        // The list's sheet, or the project view's own while it is open (task 4519f4a6).
        await Shell.Filters.LoadFiltersAsync();
    }

    /// <summary>
    /// A filter was chosen.
    /// </summary>
    /// <remarks>
    /// The already-chosen one fires this too, as the flyout draws itself and sets the radio button
    /// that was on. Writing then would send the list's own setting back to it on every open — a
    /// pointless round trip, and an edit in the Outbox that nobody made.
    /// </remarks>
    private async void OnFilterChosen(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is not FilterPick pick || pick.IsSelected)
        {
            return;
        }
        await Shell.Filters.SetFilterAsync(pick.Field, pick.Value);
    }

    /// <summary>One queue for the sheet's check boxes, so quick taps do not undo each other.</summary>
    private readonly FilterSwitches _filterSwitches = new();

    /// <summary>A multi-select filter's check box was pressed (task d5c40949).</summary>
    private async void OnFilterSwitched(object sender, RoutedEventArgs args)
    {
        if (sender is CheckBox { DataContext: FilterSwitch row } box)
        {
            await _filterSwitches.SetAsync(Shell.Filters, row.Field, row.Id, box.IsChecked == true);
        }
    }

    private async void OnFilterShowAll(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is FilterGroupView group)
        {
            // This button goes away once everything is shown. Leave the focus on the switch above
            // it, or the sheet scrolls to wherever the focus lands.
            FocusManager.TryMoveFocus(FocusNavigationDirection.Previous,
                new FindNextElementOptions { SearchRoot = XamlRoot.Content });
            await _filterSwitches.ShowAllAsync(Shell.Filters, group.Field);
        }
    }

    private async void OnSetDefaultView(object sender, RoutedEventArgs args)
    {
        await Shell.Tasks.SetAsDefaultViewAsync();
    }

    private async void OnReturnToDefaultView(object sender, RoutedEventArgs args)
    {
        await Shell.Tasks.ReturnToDefaultViewAsync();
    }

    // ── The conversation ─────────────────────────────────────────────────────────────────────

    private async void OnToggleChat(object sender, RoutedEventArgs args)
    {
        await Shell.ShowChatAsync(ChatToggle.IsChecked == true);
    }

    // ── The list's settings and members ──────────────────────────────────────────────────────

    private async void OnListSettingsOpening(object sender, object args)
    {
        // The settings draw from the cache and then catch up with the server. The links and
        // the agent choices (task f44b4a0c) are the server's, independent of each other, and
        // asked for together once the list's own facts are on screen.
        await Shell.LoadListSettingsAsync();
        await Task.WhenAll(
            Shell.ListSettings.LoadExternalAsync(),
            Shell.ListSettings.LoadAgentOptionsAsync());
    }

    private void OnListSettingsClosed(object sender, object args) => Shell.ListSettings.IsOpen = false;

    // ── The board ────────────────────────────────────────────────────────────────────────────

    private async void OnToggleBoard(object sender, RoutedEventArgs args)
    {
        // The list's board, or the project view's mode (task d354ed6c): the shell decides which.
        await Shell.SwitchBoardAsync(BoardToggle.IsChecked == true);
    }

    /// <summary>
    /// The project's whole board (task f8b844dd).
    /// </summary>
    /// <remarks>
    /// Both toggles bind <c>IsChecked</c> to the shell, which keeps the three views exclusive, so
    /// neither handler has to put the other one back: turning this on turns that off in the view
    /// model and the binding follows.
    /// </remarks>
    private async void OnToggleProjectBoard(object sender, RoutedEventArgs args)
    {
        await Shell.ShowProjectBoardAsync(ProjectBoardToggle.IsChecked == true);
    }

    // The bell's three handlers were here. They are SidebarView's since task 96759883, with the
    // bell itself.
}
