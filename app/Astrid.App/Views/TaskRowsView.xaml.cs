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
/// Quick add and the rows: adding, completing, deleting, selecting and opening a task.
/// </summary>
public sealed partial class TaskRowsView : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(TaskRowsView),
        new PropertyMetadata(null));

    /// <summary>What this control binds to. <see cref="ShellPage"/> sets it before the control loads.</summary>
    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    /// <summary>
    /// A row was opened or the selection moved. The page repaints the detail's priority and points
    /// its arrow.
    /// </summary>
    internal event Action? RowActivated;

    public TaskRowsView()
    {
        InitializeComponent();
        AddedPrefix.Text = Strings.Get("quickadd.added");
        Loaded += (_, _) =>
        {
            if (_watching || Shell is null)
            {
                return;
            }
            _watching = true;
            Shell.Tasks.SelectionChanged += MirrorSelection;
            Shell.Tasks.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(TaskListViewModel.SelectionNotice))
                {
                    ShowSelectionNotice();
                }
                else if (change.PropertyName == nameof(TaskListViewModel.EmptyState))
                {
                    SayEmptyState();
                }
                else if (change.PropertyName == nameof(TaskListViewModel.Composer))
                {
                    SayComposerPrompt();
                }
            };
            MirrorSelection();
            SayEmptyState();
            SayComposerPrompt();
        };
    }

    /// <summary>
    /// Say the core's <c>emptyState</c> answer for the open list (task 414a5c4c): its key, with the
    /// list's name where the key is the one that names it.
    /// </summary>
    private void SayEmptyState()
    {
        var answer = Shell.Tasks.EmptyState;
        EmptyMessage.Text = answer.ListName is { Length: > 0 } name
            ? Strings.Get(answer.MessageKey, name)
            : Strings.Get(answer.MessageKey);
    }

    private bool _watching;

    /// <summary>
    /// The box's prompt, as the core's composer answered it (task 1c84c554): its key, with the
    /// list's name for the prompt that names it.
    /// </summary>
    private void SayComposerPrompt()
    {
        var prompt = Shell.Tasks.Composer.Placeholder;
        QuickAddBox.PlaceholderText = Strings.Get(prompt.Key, prompt.ListName ?? string.Empty);
    }

    /// <summary>
    /// Does one action to every selected task, asking first if it deletes; <see cref="ShellPage"/>
    /// points it at the shortcut dispatcher, so the menu and the keyboard share one path.
    /// </summary>
    internal Func<SelectionAction, Task>? ApplyToSelection { get; set; }

    // ── The selection, drawn (task ea9b2075) ────────────────────────────────────────────────

    private bool _mirroring;

    /// <summary>Copy the view model's selected ids into the list, which draws them as selected.</summary>
    private void MirrorSelection()
    {
        _mirroring = true;
        try
        {
            var wanted = Shell.Tasks.SelectedIds.ToHashSet(StringComparer.Ordinal);
            for (var i = TaskRows.SelectedItems.Count - 1; i >= 0; i--)
            {
                if (TaskRows.SelectedItems[i] is not TaskRow row || !wanted.Contains(row.Id))
                {
                    TaskRows.SelectedItems.RemoveAt(i);
                }
            }
            foreach (var row in Shell.Tasks.Rows)
            {
                if (wanted.Contains(row.Id) && !TaskRows.SelectedItems.Contains(row))
                {
                    TaskRows.SelectedItems.Add(row);
                }
            }
        }
        finally
        {
            _mirroring = false;
        }
    }

    /// <summary>
    /// The one line that says what a selection-wide action skipped, in the place the "added"
    /// notice already uses, for as long as that notice stays.
    /// </summary>
    private async void ShowSelectionNotice()
    {
        var notice = Shell.Tasks.SelectionNotice;
        SelectionNoticeText.Text = notice is null ? string.Empty : SelectionWords.Notice(notice);
        SelectionNoticeText.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
        if (notice is null)
        {
            return;
        }
        var ticket = ++_selectionNoticeTicket;
        await Task.Delay(NoticeShown);
        if (ticket == _selectionNoticeTicket)
        {
            Shell.Tasks.ClearSelectionNotice();
        }
    }

    private int _selectionNoticeTicket;

    private static bool Held(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource
        .GetKeyStateForCurrentThread(key)
        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>Put the caret in the quick-add box.</summary>
    internal void FocusQuickAdd() => QuickAddBox.Focus(FocusState.Programmatic);

    /// <summary>The container drawing a row, if it is realised.</summary>
    internal FrameworkElement? ContainerOf(TaskRow row) => TaskRows.ContainerFromItem(row) as FrameworkElement;

    /// <summary>
    /// Call back whenever the rows scroll.
    /// </summary>
    /// <remarks>
    /// The ScrollViewer is inside the ListView's template, so it does not exist until the template
    /// is applied — which is why the page calls this once it has loaded rather than from a
    /// constructor.
    /// </remarks>
    internal void WatchScrolling(Action onScrolled)
    {
        if (ScrollViewerInside(TaskRows) is { } scroller)
        {
            scroller.ViewChanged += (_, _) => onScrolled();
        }
    }

    /// <summary>Make every live row resolve its style's theme brushes again; see <c>ShellPage.ApplyTheme</c>.</summary>
    internal void Restyle() => Restyling.Reapply(TaskRows);

    /// <summary>
    /// A row is being dragged — towards a sidebar list, which files it there (task 27cae198), or
    /// to a new place in this list, when the list is sorted by hand (task 7883f710).
    /// </summary>
    /// <remarks>
    /// The task id travels as text on the package, as the board's cards already carry it, so one
    /// drop target reads both. Move and Copy are both offered: the sidebar answers Copy while
    /// Shift is held, which is the web's "add to this list as well". The view model notes how
    /// the rows stood, so that when the drag ends it can tell a reorder from a filing.
    /// </remarks>
    private void OnRowDragStarting(object sender, DragItemsStartingEventArgs args)
    {
        var rows = args.Items.OfType<TaskRow>().ToList();
        if (rows.Count == 0 || rows.Count != args.Items.Count)
        {
            args.Cancel = true;
            return;
        }
        // Several selected rows travel together, one id per line (task ea9b2075).
        args.Data.SetText(string.Join('\n', rows.Select(row => row.Id)));
        args.Data.RequestedOperation = DataPackageOperation.Move | DataPackageOperation.Copy;
        if (rows.Count == 1)
        {
            // Reordering by hand moves one row; several go to the sidebar.
            Shell.Tasks.BeginReorder();
        }
    }

    /// <summary>
    /// The drag ended. The list has already moved the row if it was a reorder; the view model
    /// decides whether anything changed and writes it if so.
    /// </summary>
    private async void OnRowDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        await Shell.Tasks.EndReorderAsync();
    }

    private async void OnQuickAdd(object sender, RoutedEventArgs args) => await AddTypedTask();

    /// <summary>
    /// A priority chosen for the task about to be made (task 8aa5732c). The view model asks the
    /// core what that pick produces; nothing about the three states is decided here.
    /// </summary>
    /// <summary>
    /// The settings flyout opening: its rows in the core composer's order, and the due choices
    /// asked for now (task 20517fb3).
    /// </summary>
    private async void OnQuickAddSettingsOpening(object sender, object args)
    {
        var rows = new Dictionary<string, UIElement>
        {
            ["who"] = QuickAddWhoRow,
            ["priority"] = QuickAddPriorityRow,
            ["due"] = QuickAddDueRow,
        };
        var order = Shell.Tasks.QuickAddRows;
        QuickAddRowsPanel.Children.Clear();
        foreach (var id in order)
        {
            QuickAddRowsPanel.Children.Add(rows[id]);
        }
        if (order.Contains("due"))
        {
            await Shell.Tasks.LoadQuickAddDuePicksAsync();
        }
        await Shell.Tasks.RefreshQuickAddAssigneesAsync();
    }

    /// <summary>The date the task about to be made is born with, or none if chosen again.</summary>
    private async void OnQuickAddDueChosen(object sender, RoutedEventArgs args)
    {
        QuickAddSettingsFlyout.Hide();
        if (sender is FrameworkElement { Tag: string key }
            && Shell.Tasks.QuickAddDuePicks.FirstOrDefault(pick => pick.TitleKey == key) is { } pick)
        {
            await Shell.Tasks.PickQuickAddDueAsync(pick);
        }
    }

    private async void OnQuickAddPriorityPicked(object sender, RoutedEventArgs args)
    {
        QuickAddSettingsFlyout.Hide();
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, out var priority))
        {
            await Shell.Tasks.PickQuickAddPriorityAsync(priority);
        }
    }

    /// <summary>Who the task about to be made goes to. A null tag is the unassigned row.</summary>
    private async void OnQuickAddAssigneeChosen(object sender, RoutedEventArgs args)
    {
        QuickAddSettingsFlyout.Hide();
        if (sender is FrameworkElement element)
        {
            await Shell.Tasks.PickQuickAddAssigneeAsync(element.Tag as string);
        }
    }

    /// <summary>"Connect to use": the picker goes, and the settings open on agents (task dc2985af).</summary>
    private void OnConnectAgent(object sender, RoutedEventArgs args)
    {
        QuickAddSettingsFlyout.Hide();
        Shell.ShowAgentSettings();
    }

    private async void OnQuickAddKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter)
        {
            return;
        }
        args.Handled = true;
        await AddTypedTask();
    }

    private async Task AddTypedTask()
    {
        var title = QuickAddBox.Text;
        if (await Shell.Tasks.CreateTaskAsync(title))
        {
            // Cleared only on success, so a task that could not be created is not also a task the
            // user has to retype.
            QuickAddBox.Text = string.Empty;
            // Whether the new task opens is the core's answer (task 1c84c554). It opens in the pane
            // beside the list, and the focus comes back to the box for the next title.
            if (Shell.Tasks.Composer.OpensCreatedTask && Shell.Tasks.LastCreatedTaskId is { } created)
            {
                await Shell.OpenTaskAsync(created);
            }
            QuickAddBox.Focus(FocusState.Programmatic);
            // The notice stays as long as the web's toast does. A second add in the meantime
            // restarts the clock rather than having the first one's clock take the second down.
            var ticket = ++_addedNoticeTicket;
            await Task.Delay(NoticeShown);
            if (ticket == _addedNoticeTicket)
            {
                Shell.Tasks.ClearCreatedNotice();
            }
            return;
        }
        QuickAddBox.Focus(FocusState.Programmatic);
    }

    private int _addedNoticeTicket;

    /// <summary>How long a notice under quick add stays: the web toast's time.</summary>
    internal static readonly TimeSpan NoticeShown = TimeSpan.FromSeconds(2.5);

    /// <summary>
    /// The mark on a row, tapped.
    /// </summary>
    /// <remarks>
    /// One handler rather than the checked/unchecked pair a CheckBox gives, because the control is
    /// now an image: it draws the state the core reported and asks for the opposite. A repeating
    /// task does not finish here either way — it rolls forward — which is why this always goes
    /// through the complete command rather than writing a flag.
    ///
    /// Which of the three things it does is the core's answer, relayed (task 3c0dfb73). This read
    /// only <c>copy</c> and completed on everything else, so a row nobody owned finished on the
    /// click that was meant to ask whose it is.
    /// </remarks>
    private async void OnRowMarkClicked(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: string taskId } mark)
        {
            return;
        }
        if (await Shell.Tasks.ActivateLeadingAsync(taskId) == LeadingOutcome.OpenPicker)
        {
            LeadingPickerFlyout.ShowAt(mark, Shell.Tasks.LeadingPicker, Shell.ShowAgentSettings);
        }
    }

    private async Task SetCompleted(object sender, bool completed)
    {
        if (sender is FrameworkElement { Tag: string taskId })
        {
            // Always the complete command. A repeating task rolls forward rather than finishing,
            // and only that path does it — see astrid_core::services::task.
            await Shell.Tasks.SetCompletedAsync(taskId, completed);
        }
    }

    /// <summary>
    /// "Copy task id" on a row's menu (task 99da12e0): the key, on its own, ready to paste into a
    /// commit message or a comment.
    /// </summary>
    private void OnCopyRowIdentifier(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: string identifier })
        {
            ClipboardText.Copy(identifier);
        }
    }

    private async void OnDeleteRow(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: string taskId })
        {
            return;
        }
        // The menu of a row inside a selection of several acts on all of them, asking once with
        // the count (task ea9b2075). Any other row is deleted alone, as it always was.
        if (Shell.Tasks.SelectionCount > 1 && Shell.Tasks.IsSelected(taskId) && ApplyToSelection is { } apply)
        {
            await apply(SelectionAction.Delete());
            return;
        }
        await Shell.Tasks.DeleteTaskAsync(taskId);
    }

    /// <summary>
    /// Selecting a task opens it.
    /// </summary>
    /// <remarks>
    /// Selection and opening are one thing on web — a click sets <c>selectedTaskId</c>, and that
    /// is what the pane draws from, so moving with j and k opens each task in turn. This was a
    /// double-tap here, which made the pane the only screen a keyboard could not reach and asked
    /// for a gesture no other client asks for.
    /// </remarks>
    /// <summary>
    /// True while a selection change is the tail of a pointer press.
    /// </summary>
    /// <remarks>
    /// A click raises PointerPressed, then SelectionChanged, then ItemClick. Only the last of
    /// those can tell a tap on the ALREADY selected row from a tap on a new one, because tapping
    /// the selected row raises no selection change at all — so the click path owns the decision
    /// and the selection path stands down for it.
    /// </remarks>
    private bool _selectionFromPointer;

    private void OnRowsPointerPressed(object sender, PointerRoutedEventArgs args) =>
        _selectionFromPointer = true;

    /// <summary>
    /// Selection moved. Opens the task — which is how the pane is reachable from a keyboard.
    /// </summary>
    /// <remarks>
    /// Stands down for the pointer: <see cref="OnRowClicked"/> handles that, and both acting would
    /// open a task and then immediately close it again.
    /// </remarks>
    private async void OnRowSelected(object sender, SelectionChangedEventArgs args)
    {
        if (_mirroring)
        {
            return;
        }
        if (_selectionFromPointer)
        {
            _selectionFromPointer = false;
            return;
        }
        // The list moved its own selection — arrow keys inside it. That is a plain choice of one
        // row, which the view model turns back into a selection of one.
        if (TaskRows.SelectedItem is TaskRow chosen && !ReferenceEquals(chosen, Shell.Tasks.Selected))
        {
            Shell.Tasks.Selected = chosen;
        }
        if (Shell.Tasks.Selected is { } row)
        {
            // The view model tells a moved selection from a refresh re-selecting the same task.
            await Shell.SelectRowAsync(row.Id);
            RowActivated?.Invoke();
        }
    }

    /// <summary>
    /// How much of this row's title to show, from the "Task titles" setting (DS19, task 3d5cca89).
    /// </summary>
    /// <remarks>
    /// Per row rather than once on the list, because the ListView virtualises: a row scrolled into
    /// view half an hour after the setting changed is realised here and nowhere else. The number
    /// comes from the core — <c>MaxLines</c> is the shell's word for it and 0 is WinUI's "as many
    /// as it needs", which is the same default the XAML already carries, so a row realised before
    /// the setting has been read is right rather than briefly wrong.
    /// </remarks>
    private void OnRowContainerChanging(ListViewBase sender,
        ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue
            || args.ItemContainer?.ContentTemplateRoot is not FrameworkElement root)
        {
            return;
        }
        if (root.FindName("RowTitle") is TextBlock title)
        {
            title.MaxLines = Shell?.Settings.Appearance.TitleMaxLines ?? 0;
        }
        if (args.Item is TaskRow row && root.FindName("RowMark") is PriorityMark mark)
        {
            _completionPops.Drawn(row, mark);
        }
    }

    /// <summary>
    /// DS16's pop for the row whose task was just completed (tasks 787c7aa5, 4717a2fd): a
    /// completed row arrives as a new item, so only this list knows it was unfinished a moment ago.
    /// </summary>
    private readonly CompletionPopTracker _completionPops = new();

    /// <summary>
    /// The setting changed, so the rows already on screen have to be re-measured — the handler
    /// above only ever sees a row being realised, and the ones in view were realised already.
    /// </summary>
    internal void ApplyTitleDisplay()
    {
        var maxLines = Shell?.Settings.Appearance.TitleMaxLines ?? 0;
        foreach (var item in TaskRows.Items)
        {
            if (TaskRows.ContainerFromItem(item) is ListViewItem { ContentTemplateRoot: FrameworkElement root }
                && root.FindName("RowTitle") is TextBlock title)
            {
                title.MaxLines = maxLines;
            }
        }
    }

    /// <summary>The ScrollViewer a ListView's template wraps its items in, if it has one yet.</summary>
    private static ScrollViewer? ScrollViewerInside(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer found)
            {
                return found;
            }
            if (ScrollViewerInside(child) is { } deeper)
            {
                return deeper;
            }
        }
        return null;
    }

    /// <summary>A row was tapped. The view model decides whether that opens or closes.</summary>
    private async void OnRowClicked(object sender, ItemClickEventArgs args)
    {
        _selectionFromPointer = false;
        if (args.ClickedItem is not TaskRow row)
        {
            return;
        }
        // Shift+click extends, Ctrl+click toggles (task ea9b2075): gestures for the core's
        // selection rule, which the list then mirrors. The pane follows the focused task.
        var shift = Held(VirtualKey.Shift);
        if (shift || Held(VirtualKey.Control))
        {
            if (shift)
            {
                Shell.Tasks.ExtendSelectionTo(row.Id);
            }
            else
            {
                Shell.Tasks.ToggleSelection(row.Id);
            }
            MirrorSelection();
            if (Shell.Tasks.Selected is { } focus)
            {
                await Shell.SelectRowAsync(focus.Id);
            }
            RowActivated?.Invoke();
            return;
        }
        Shell.Tasks.Selected = row;
        MirrorSelection();
        await Shell.OpenOrCloseTaskAsync(row.Id);
        RowActivated?.Invoke();
    }
}
