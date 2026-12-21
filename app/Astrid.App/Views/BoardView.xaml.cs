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
/// The board: dragging a card between columns, opening one in place, and the menu that moves one by keyboard.
/// </summary>
public sealed partial class BoardView : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(BoardView),
        new PropertyMetadata(null));

    /// <summary>What this control binds to. <see cref="ShellPage"/> sets it before the control loads.</summary>
    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    /// <summary>A card was opened or closed. The page repaints the detail's priority.</summary>
    internal event Action? CardOpened;

    /// <summary>
    /// The callout's host has loaded. The page moves its one detail pane into it.
    /// </summary>
    /// <remarks>
    /// Still one pane, as it was when this was an inline slot (task eb2684bb): the board shows the
    /// same detail the list does — fields, thread, comment box — without a second copy of any of
    /// it. Only where it is hosted changed.
    /// </remarks>
    internal event Action<ContentControl>? DetailSlotLoaded;

    public BoardView()
    {
        InitializeComponent();

        // The callout follows the open card, and follows the window (task eb2684bb). A placement
        // made against a viewport that has since changed is a callout hanging off the window edge,
        // which is the case the core's clamping exists to prevent — so a resize re-asks.
        SizeChanged += (_, _) => PlaceCardCallout();
        Loaded += (_, _) => WatchExpandedCard();
        // A board drawn while hidden has no width to scroll; it is opened when it is first shown.
        ColumnsScroller.SizeChanged += (_, _) => StartAtTheInbox();
    }

    /// <summary>The list whose board has been opened at its inbox column; null until one has.</summary>
    private string? _startedAtInboxFor;

    /// <summary>
    /// Open a board scrolled to its inbox column when it does not fit (task 8c543a42).
    /// </summary>
    /// <remarks>
    /// Waiting leads the board since core ADEV-128, ahead of the inbox. On a window wide enough
    /// for every column nothing moves; on a narrower one the board starts at the inbox, so Waiting
    /// is a scroll back rather than the first thing on screen. Once per board opened, never on a
    /// refresh: a reader who scrolled back to Waiting stays there.
    /// </remarks>
    private void StartAtTheInbox()
    {
        if (Shell is null || Shell.Board.ListId == _startedAtInboxFor
            || ColumnsScroller.ActualWidth <= 0 || Shell.Board.Columns.Count == 0)
        {
            return;
        }
        var inbox = Shell.Board.Columns.FirstOrDefault(column => column.Kind == "inbox");
        if (inbox is null || ColumnsHost.ContainerFromItem(inbox) is not FrameworkElement container
            || container.ActualWidth <= 0)
        {
            return;
        }
        _startedAtInboxFor = Shell.Board.ListId;
        if (ColumnsScroller.ScrollableWidth <= 0)
        {
            return;
        }
        var left = container.TransformToVisual(ColumnsHost).TransformPoint(default).X;
        ColumnsScroller.ChangeView(Math.Min(left, ColumnsScroller.ScrollableWidth), null, null, true);
    }

    private ShellViewModel? _watched;

    private void WatchExpandedCard()
    {
        if (ReferenceEquals(_watched, Shell) || Shell is null)
        {
            return;
        }
        _watched = Shell;
        // Several selected cards wear the outline, and the board says what a bulk action skipped
        // (task be3cfde9).
        Shell.Board.SelectionChanged += PaintOutlines;
        Shell.Board.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName is nameof(BoardViewModel.SelectionNotice))
            {
                ShowSelectionNotice();
            }
            if (changed.PropertyName is nameof(BoardViewModel.ExpandedTaskId)
                or nameof(BoardViewModel.Columns))
            {
                // Queued, not immediate: the board raises Columns before the new cards have been
                // laid out, and a card that is not yet realised cannot be measured. Low priority
                // puts this after that layout pass.
                DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    PlaceCardCallout);
            }
            if (changed.PropertyName is nameof(BoardViewModel.Columns))
            {
                DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    StartAtTheInbox);
            }
        };
        PlaceCardCallout();
    }

    /// <summary>
    /// The one line that says what a bulk move skipped, worded from the core's counts by the same
    /// words the list uses, for as long as the list's notice stays (task be3cfde9).
    /// </summary>
    private async void ShowSelectionNotice()
    {
        var notice = Shell.Board.SelectionNotice;
        SelectionNoticeText.Text = notice is null ? string.Empty : SelectionWords.Notice(notice);
        SelectionNoticeText.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
        if (notice is null)
        {
            return;
        }
        var ticket = ++_selectionNoticeTicket;
        await Task.Delay(TaskRowsView.NoticeShown);
        if (ticket == _selectionNoticeTicket)
        {
            Shell.Board.ClearSelectionNotice();
        }
    }

    private int _selectionNoticeTicket;

    /// <summary>
    /// Start dragging a card.
    /// </summary>
    /// <remarks>
    /// The task id travels as text on the clipboard package, which is how WinUI carries a drag. It
    /// is also what makes a card draggable out of the app into a text field — harmless, and better
    /// than a private format nothing else can read.
    /// </remarks>
    private void OnCardDragStarting(UIElement sender, DragStartingEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is not string taskId)
        {
            args.Cancel = true;
            return;
        }
        args.Data.SetText(taskId);
        args.Data.RequestedOperation = DataPackageOperation.Move;
    }

    /// <summary>A column will take a card.</summary>
    private void OnCardDragOver(object sender, DragEventArgs args)
    {
        args.AcceptedOperation = args.DataView.Contains(StandardDataFormats.Text)
            ? DataPackageOperation.Move
            : DataPackageOperation.None;
    }

    /// <summary>
    /// A card was dropped on a column.
    /// </summary>
    /// <remarks>
    /// What the move writes is the core's decision — a role, a completion, or neither — so this
    /// hands over two ids and nothing else. Dropping a card back where it came from is a no-op
    /// there rather than a write nobody asked for.
    /// </remarks>
    private async void OnCardDropped(object sender, DragEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is not string columnId
            || !args.DataView.Contains(StandardDataFormats.Text))
        {
            return;
        }
        // Taken before the await: the deferral keeps the package alive, and without it the view is
        // closed by the time the id comes back.
        var deferral = args.GetDeferral();
        try
        {
            var taskId = await args.DataView.GetTextAsync();
            if (!string.IsNullOrEmpty(taskId))
            {
                // A card inside a selection of several takes the selection with it (task be3cfde9).
                await Shell.Board.MoveCardAsync(taskId, columnId);
                await AskForWaitConditionAsync();
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>A card was tapped. The view model decides whether that opens or closes.</summary>
    /// <remarks>
    /// Shift+click extends the selection within the card's column and Ctrl+click toggles one card
    /// in or out (task be3cfde9): gestures for the core's selection rule, as the list's rows have.
    /// The callout follows the focused card, as the list's pane does.
    /// </remarks>
    private async void OnCardOpened(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.Tag is not string taskId)
        {
            return;
        }
        var shift = Held(VirtualKey.Shift);
        if (shift || Held(VirtualKey.Control))
        {
            if (shift)
            {
                Shell.Board.ExtendSelectionTo(taskId);
            }
            else
            {
                Shell.Board.ToggleSelection(taskId);
            }
            if (Shell.Board.FocusedCardId is { } focus)
            {
                await Shell.OpenCardAsync(focus);
            }
            CardOpened?.Invoke();
            return;
        }
        await Shell.ToggleCardAsync(taskId);
        CardOpened?.Invoke();
    }

    private static bool Held(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource
        .GetKeyStateForCurrentThread(key)
        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>
    /// A card's mark, which does what a row's does (task 6979e694): copies a task the reader
    /// cannot edit, and otherwise does whatever the core said this control does.
    /// </summary>
    /// <remarks>
    /// Which, on a board, is almost always "open the picker" — a card's mark sets the task's
    /// column, and finishing it outright from here is the trapdoor task 3c0dfb73 closed.
    /// </remarks>
    /// <summary>
    /// An empty column's frame that would not decode puts the brand mark back (task b9893539), so
    /// the art slot is never blank — the swap half of web's preload-then-swap.
    /// </summary>
    private void OnEmptyFrameFailed(object sender, ExceptionRoutedEventArgs args)
    {
        if (sender is Image image && !ReferenceEquals(image.Source, Brand.SmallMark))
        {
            image.Source = Brand.SmallMark;
        }
    }

    /// <summary>
    /// DS16's pop for the card whose task was just completed (task 27c773f5).
    /// </summary>
    /// <remarks>
    /// Finishing a card rebuilds the columns, so the card comes back in Done with a new mark that
    /// was ticked before it loaded, and the mark's own check rightly stays still. Only this board
    /// remembers that it drew the task unfinished a moment ago. The board's columns are an
    /// <c>ItemsControl</c>, which has no container event to hang this on, so it is the mark's own
    /// <c>Loaded</c> — after its bindings, so the row it reads is the one it draws.
    /// </remarks>
    private void OnCardMarkLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is PriorityMark { DataContext: TaskRow row } mark)
        {
            _completionPops.Drawn(row, mark);
        }
    }

    private readonly CompletionPopTracker _completionPops = new();

    private async void OnCardMarkClicked(object sender, RoutedEventArgs args)
    {
        if (sender is not FrameworkElement { Tag: string taskId } mark)
        {
            return;
        }
        if (await Shell.Board.ActivateLeadingAsync(taskId) == LeadingOutcome.OpenPicker)
        {
            LeadingPickerFlyout.ShowAt(mark, Shell.Board.LeadingPicker);
        }
    }

    /// <summary>
    /// Enter in a column's add field adds the card (task 95c7a68f).
    /// </summary>
    /// <remarks>
    /// The field's own text is read here rather than left to the binding: a <c>TextBox.Text</c>
    /// two-way binding does not push until focus leaves, and Enter does not move focus, so the
    /// first card typed into a column would have been created with an empty title. The view model
    /// trims it, ignores an empty one, and clears the draft before the write.
    /// </remarks>
    private async void OnAddCardKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter
            || sender is not TextBox field
            || field.DataContext is not BoardColumnView column)
        {
            return;
        }
        args.Handled = true;
        column.Draft = field.Text;
        await column.AddCardAsync();
        field.Text = column.Draft;
        await AskForWaitConditionAsync();
    }

    /// <summary>
    /// Ask what the task is waiting for, if the core said the move needs it (task 7462618e).
    /// </summary>
    /// <remarks>
    /// Called after every board write that can put a task in Waiting, rather than from the columns
    /// the view thinks are Waiting columns: which columns need a condition is the core's decision,
    /// and this asks only because it was told to. Cancelling drops the prompt and leaves the task
    /// where it was — nothing was written.
    /// </remarks>
    private async Task AskForWaitConditionAsync()
    {
        if (Shell.Board.WaitPrompt is not { } prompt)
        {
            return;
        }
        var condition = await WaitConditionDialog.AskAsync(
            XamlRoot, prompt, query => Shell.SearchTasksAsync(query));
        if (condition is null)
        {
            Shell.Board.CancelWaitPrompt();
            return;
        }
        await Shell.Board.ResolveWaitAsync(condition);
    }

    /// <summary>
    /// Moving a card. A menu rather than a drag, for now.
    /// </summary>
    /// <remarks>
    /// A drag is the gesture people expect from a board and it will come; a card that can ONLY be
    /// dragged is a card a keyboard cannot move at all, so the menu is the one that has to exist.
    /// The columns come from the board rather than from a list typed here — a board can be renamed
    /// and can have columns of its own.
    /// </remarks>
    private void OnCardRightTapped(object sender, RightTappedRoutedEventArgs args)
    {
        if (sender is not FrameworkElement card || card.Tag is not string taskId)
        {
            return;
        }
        var menu = new MenuFlyout();
        foreach (var column in Shell.Board.Columns)
        {
            var item = new MenuFlyoutItem { Text = column.Name, Tag = column.Id };
            item.Click += async (_, _) =>
            {
                await Shell.Board.MoveCardAsync(taskId, column.Id);
                await AskForWaitConditionAsync();
            };
            menu.Items.Add(item);
        }
        menu.ShowAt(card, args.GetPosition(card));
    }

    // ── Done's period (task c8be8a46, astrid-core ADEV-1043) ────────────────────────────────
    //
    // The rows, their order and which is ticked are the core's `viewOptions`; this draws them as a
    // menu and says them in this shell's words. A picked date names itself in the header.

    private void OnDoneSinceLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: BoardColumnView column } button || !column.HasDoneSince)
        {
            return;
        }
        button.Content = column.DoneSinceDate is { } day
            ? day.ToString("d", System.Globalization.CultureInfo.CurrentCulture)
            : column.DoneSinceTitleKey is { } key ? Strings.Get(key) : string.Empty;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
            button, Strings.Get(column.DoneSinceMenuTitleKey));
        ToolTipService.SetToolTip(button, Strings.Get(column.DoneSinceMenuTitleKey));
    }

    private void OnDoneSinceClicked(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: BoardColumnView column } button)
        {
            return;
        }
        var menu = new MenuFlyout();
        foreach (var pick in column.DoneSinceChoices)
        {
            var item = new ToggleMenuFlyoutItem { Text = Strings.Get(pick.TitleKey), IsChecked = pick.IsSelected };
            item.Click += async (_, _) =>
            {
                if (BoardColumnView.OpensDatePicker(pick))
                {
                    ShowDoneSinceCalendar(button, column);
                    return;
                }
                await column.ChooseDoneSinceAsync(pick.Kind);
            };
            menu.Items.Add(item);
        }
        menu.ShowAt(button);
    }

    /// <summary>Pick a date…: a calendar under the header, the chosen day counted from its start.</summary>
    private static void ShowDoneSinceCalendar(FrameworkElement anchor, BoardColumnView column)
    {
        var calendar = new CalendarView { SelectionMode = CalendarViewSelectionMode.Single };
        if (column.DoneSinceDate is { } picked)
        {
            calendar.SelectedDates.Add(new DateTimeOffset(picked.ToDateTime(TimeOnly.MinValue)));
        }
        var flyout = new Flyout { Content = calendar };
        calendar.SelectedDatesChanged += async (_, changed) =>
        {
            if (changed.AddedDates.Count == 0)
            {
                return;
            }
            flyout.Hide();
            await column.ChooseDoneSinceDateAsync(DateOnly.FromDateTime(changed.AddedDates[0].Date));
        };
        flyout.ShowAt(anchor);
    }

    // ── The column add field's pickers (task 71ad20a0) ──────────────────────────────────────
    //
    // The flyout lives inside the column DataTemplate, so there is no named field for it: every
    // column has its own instance. Which column a pick belongs to, and which flyout to dismiss,
    // are both taken from the settings button that opened it.

    private Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase? _openColumnFlyout;
    private BoardColumnView? _openColumn;

    /// <summary>
    /// Ask the core what a card born in this column would look like, before anything is picked.
    /// </summary>
    /// <remarks>
    /// So the mark is right the first time the column is drawn rather than only after a pick. The
    /// column's own defaults — the list's priority and assignee — are an answer, not an absence.
    /// </remarks>
    private async void OnColumnAddSettingsLoaded(object sender, RoutedEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is BoardColumnView column)
        {
            await column.LoadQuickAddDefaultsAsync();
        }
    }

    /// <summary>Remember whose pickers these are, and which flyout a pick should close.</summary>
    private void OnColumnAddSettingsOpened(object sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: BoardColumnView column } button)
        {
            _openColumn = column;
            _openColumnFlyout = button.Flyout;
        }
    }

    /// <summary>The priority the next card in this column is born with.</summary>
    private async void OnColumnPriorityPicked(object sender, RoutedEventArgs args)
    {
        _openColumnFlyout?.Hide();
        if (_openColumn is { } column
            && sender is FrameworkElement { Tag: string tag }
            && int.TryParse(tag, out var priority))
        {
            await column.PickQuickAddPriorityAsync(priority);
        }
    }

    /// <summary>Who it goes to. A null tag is the unassigned row.</summary>
    private async void OnColumnAssigneeChosen(object sender, RoutedEventArgs args)
    {
        _openColumnFlyout?.Hide();
        if (_openColumn is { } column && sender is FrameworkElement element)
        {
            await column.PickQuickAddAssigneeAsync(element.Tag as string);
        }
    }

    // ── The open card's callout (task eb2684bb) ─────────────────────────────────────────────
    //
    // The board used to splice an `InlineDetailSlot` into the column's item list and widen the
    // column to hold it, so detail arrived as another card-shaped block pushed in between cards.
    // There was no side to choose and no arrow to aim. It opens a real callout now, placed by
    // `astrid_rules::rows::callout::place` — the same rule the Mac, the iPad and the Android
    // tablet ask, so four clients cannot drift apart on where a callout goes.
    //
    // What is the shell's and not the core's: the callout's SIZE, and measuring the card. Where a
    // row sits on screen is geometry the view model cannot know, and how big a detail pane wants
    // to be is a design decision per platform — so this measures, then asks.

    /// <summary>
    /// How wide the callout is, and how tall it would like to be.
    /// </summary>
    /// <remarks>
    /// The pane's card width plus its border, and a height that shows a description and the top of
    /// the thread without reaching for the whole window. The core clamps both into the viewport, so
    /// these are a preference rather than a promise — a short window gets a shorter callout.
    /// </remarks>
    private const double CalloutWidth = 400;
    private const double CalloutHeight = 560;

    /// <summary>
    /// Half the arrow's 16px square: a rotated square is positioned by its corner, and the point
    /// the core named is where its MIDDLE belongs.
    /// </summary>
    private const double ArrowHalf = 8;

    /// <summary>
    /// The inset the frame carries on both sides, which is the room the arrow is drawn in.
    /// </summary>
    /// <remarks>
    /// A Popup clips its child to that child's own bounds, so the arrow cannot hang off the frame
    /// on a negative margin — it is laid out and reported to UI Automation but never drawn. The
    /// frame is inset instead, and the popup is opened this much to the left of where the core put
    /// the callout so that the FRAME lands on the core's answer.
    /// </remarks>
    private const double ArrowGutter = 12;

    /// <summary>
    /// The narrowest the callout is allowed to shrink to before it stops being worth opening
    /// beside the card.
    /// </summary>
    /// <remarks>
    /// Below this the pane's own rows — a title, an assignee chip, the four priority squares —
    /// start wrapping into something nobody can read, and a callout that covers its card is the
    /// better of two bad answers. So this is a floor, not a target: a board narrow enough to hit
    /// it gets the core's clamp, which is the behaviour as it was.
    /// </remarks>
    private const double MinCalloutWidth = 220;

    /// <summary>
    /// The box to ask the core to place: the panel plus the arrow's reach, narrowed to what will
    /// actually fit beside the card (task 914fe805).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The core decides the SIDE and then clamps the box into the viewport; it does not resize it,
    /// and should not — a rule that silently changed the size it was given would be deciding a
    /// thing each platform wants differently. So the shell has to hand it a size that can be
    /// placed, and the room beside the card is what that means: whichever side has more, less the
    /// clearance the core keeps from the window edge.
    /// </para>
    /// <para>
    /// The same comparison the core makes for the side, deliberately — if this measured room
    /// differently it could ask for a width that fits the side the core does not choose.
    /// </para>
    /// </remarks>
    private static double FittingWidth(CalloutRect anchor, CalloutRect viewport)
    {
        var onTheRight = viewport.Width - (anchor.Left + anchor.Width);
        var onTheLeft = anchor.Left;
        var room = Math.Max(onTheRight, onTheLeft) - ViewportGutter;
        return Math.Clamp(room, MinCalloutWidth + ArrowGutter, CalloutWidth + ArrowGutter);
    }

    /// <summary>
    /// The clearance the core keeps between a callout and the window's edge — its `ARROW_MARGIN`
    /// sibling, `contracts/fixtures/callout-placement.json`'s 8.
    /// </summary>
    /// <remarks>
    /// Written here because the width asked for has to leave it; the core is still the one that
    /// applies it. If the fixture's value moves, this is the second place to follow it, which is
    /// why it is named rather than an 8 in the middle of an expression.
    /// </remarks>
    private const double ViewportGutter = 8;

    private void OnCardCalloutHostLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is ContentControl host)
        {
            DetailSlotLoaded?.Invoke(host);
        }
    }

    /// <summary>
    /// Open, move or close the callout to match whichever card is expanded.
    /// </summary>
    /// <remarks>
    /// Called whenever the board says a different card is open, and again when the control is
    /// resized — a callout placed against a viewport that has since changed is a callout hanging
    /// off the window, which is the case the core's clamping exists to prevent.
    /// </remarks>
    private void PlaceCardCallout()
    {
        var taskId = Shell?.Board?.ExpandedTaskId;
        if (taskId is null)
        {
            CardCallout.IsOpen = false;
            OutlinePair(null);
            _revealedFor = null;
            return;
        }

        if (FindCardElement(taskId) is not { } card)
        {
            // The card is not realised — a column scrolled away, or the board still loading. Not
            // an error: the next placement pass finds it. The reveal is not forgotten: the task is
            // still the open one, and finding its card again is not opening it again.
            CardCallout.IsOpen = false;
            OutlinePair(null);
            return;
        }

        var viewport = new CalloutRect(0, 0, ActualWidth, ActualHeight);
        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            return;
        }

        var anchor = MeasureAgainstBoard(card);
        var height = Math.Min(CalloutHeight, Math.Max(0, viewport.Height - 16));
        // The width asked for INCLUDES the arrow's reach, because the core now puts the box's
        // near edge ON the card's edge (astrid-ios AITD-679, core ed8380c) — the 8px gutter is
        // only the clearance from the window edges. Ask for the panel's width alone and the box
        // that comes back is the panel's, so an arrow drawn outside it lands inside the card.
        //
        // And it is the width that FITS, which is the shell's decision and not the core's: the
        // core places a box of the size it is given and clamps it into the viewport, so a box
        // too wide for the room beside the card is clamped back OVER the card — correctly, and
        // uselessly. With the chat pane open this board is about 540 logical wide and a card
        // takes 270 of it, so a 412-wide callout had nowhere to go and covered the task it was
        // opened from. Asking for what fits is what makes "beside the card" true (task 914fe805).
        var placement = AstridClient.CalloutPlacement(
            anchor, viewport, FittingWidth(anchor, viewport), height);

        CardCalloutFrame.Width = Math.Max(0, placement.Width - ArrowGutter);
        CardCalloutFrame.Height = placement.Height;
        // Inset on the CARD's side only, which is the gutter the arrow is drawn in. Both sides
        // were inset while the width asked for was the panel's alone; now that the box carries
        // the arrow's reach, insetting the far side as well would make the panel a gutter
        // narrower than it asked to be. Set here rather than in the XAML because ArrowGutter is
        // the number, and writing 12 there too would be one constant living in two files.
        CardCalloutFrame.Margin = placement.OpensLeft
            ? new Thickness(0, 0, ArrowGutter, 0)
            : new Thickness(ArrowGutter, 0, 0, 0);

        // The arrow sits on the edge FACING the anchor, which is the opposite edge from the side
        // the callout opened on: a callout to the left of its card points rightward, at the card.
        CardCalloutArrow.HorizontalAlignment = placement.OpensLeft
            ? HorizontalAlignment.Right
            : HorizontalAlignment.Left;
        CardCalloutArrow.Margin = placement.OpensLeft
            ? new Thickness(0, 0, ArrowGutter - ArrowHalf, 0)
            : new Thickness(ArrowGutter - ArrowHalf, 0, 0, 0);
        // Which two sides of the rotated square are drawn: the two that face the anchor, as wide as
        // the frame's own outline so the arrow continues the panel's edge (task a069dc7f).
        var edge = CardCalloutFrame.BorderThickness.Left;
        CardCalloutArrow.BorderThickness = placement.OpensLeft
            ? new Thickness(0, edge, edge, 0)
            : new Thickness(edge, 0, 0, edge);
        CardCalloutArrowOffset.Y = placement.ArrowOffset - ArrowHalf;
        CardCalloutArrow.Visibility = Visibility.Visible;

        // Exactly where the rule put it. The popup's box IS the core's box now — the panel plus
        // the arrow's reach — so its near edge sits on the card's edge and the arrow inside it is
        // what meets the card, rather than the panel being docked against the card with its arrow
        // laid over the top.
        CardCallout.HorizontalOffset = placement.Left;
        CardCallout.VerticalOffset = placement.Top;
        CardCallout.IsOpen = true;
        OutlinePair(card);

        // The reveal runs when a callout OPENS — a new card, or the same one after a close — and
        // not on every re-placement: a resize or a refresh re-asks the core, and growing the panel
        // again each time would make it pulse under the reader's pointer.
        if (_revealedFor != taskId)
        {
            _revealedFor = taskId;
            RevealCardCallout(placement);
        }
    }

    /// <summary>The task whose callout has already played its reveal; null while none is open.</summary>
    private string? _revealedFor;

    /// <summary>The card whose callout is open, so the next card or a close can take its outline off.</summary>
    private string? _pairedCardId;

    /// <summary>
    /// Take the selection outline off the card that had it, and put it on <paramref name="card"/>
    /// — or on nothing, when the callout closes (DS32, after DS7; task a069dc7f).
    /// </summary>
    private void OutlinePair(FrameworkElement? card)
    {
        _pairedCardId = card?.Tag as string;
        PaintOutlines();
    }

    /// <summary>
    /// Every realised card's outline: on for the open card, and for each selected card while
    /// several are selected (task be3cfde9) — the existing selected-card style, not a new one.
    /// </summary>
    /// <remarks>
    /// The overlay is the card's sibling in <c>BoardCardTemplate</c>'s Grid, named
    /// <c>PairOutline</c>. Painted by walking the cards rather than remembering one overlay,
    /// because several can be on at once; a rebuilt column draws new cards with it collapsed, and
    /// the placement pass that follows every rebuild paints them again.
    /// </remarks>
    private void PaintOutlines()
    {
        if (Shell?.Board is { } board)
        {
            PaintOutlines(this, board);
        }
    }

    private void PaintOutlines(DependencyObject root, BoardViewModel board)
    {
        var children = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < children; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is BoardCard { Tag: string taskId } card)
            {
                if (VisualTreeHelper.GetParent(card) is Grid pair
                    && pair.Children.OfType<Border>()
                        .FirstOrDefault(border => border.Name == "PairOutline") is { } outline)
                {
                    var on = taskId == _pairedCardId
                        || (board.SelectionCount > 1 && board.IsSelected(taskId));
                    outline.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                }
                continue;
            }
            PaintOutlines(child, board);
        }
    }

    /// <summary>
    /// Grow the callout out of the edge its arrow is on, over <c>motion.panel</c> (DS32, after DS7;
    /// task a069dc7f). Pinned at the PLACED width, not a fixed one: the panel narrows to the room
    /// beside the card (task 914fe805), so a fixed centre would grow it from the wrong place.
    /// </summary>
    /// <remarks>
    /// The motion itself is <see cref="PanelReveal"/>, shared with the list's docked pane (task
    /// 0a8efae4): it reads "AstridCalloutRevealScale" and "AstridPanelMs" and honours
    /// Motion.Allowed (DS17).
    /// </remarks>
    private void RevealCardCallout(CalloutPlacement placement) =>
        PanelReveal.Grow(CardCalloutRoot, placement.OpensLeft, placement.Width, placement.Height);

    /// <summary>
    /// The card's rectangle in the board's own coordinates — which is the space the viewport is
    /// described in, so the core compares like with like.
    /// </summary>
    /// <remarks>
    /// Logical pixels. WinUI lays out in those already, which is why nothing here divides by a
    /// scale factor: the core deliberately does not take one, because a rule that took a scale
    /// factor is a rule that can get it wrong.
    /// </remarks>
    private CalloutRect MeasureAgainstBoard(FrameworkElement card)
    {
        try
        {
            var corner = card.TransformToVisual(this).TransformPoint(new Windows.Foundation.Point(0, 0));
            return new CalloutRect(corner.X, corner.Y, card.ActualWidth, card.ActualHeight);
        }
        catch (Exception)
        {
            // TransformToVisual throws when either element is not in the tree yet, which happens on
            // the first layout pass. An anchor at the origin is placed rather than crashed; the
            // next pass measures it properly.
            return new CalloutRect(0, 0, card.ActualWidth, card.ActualHeight);
        }
    }

    /// <summary>The element drawing the card with this id, if it is realised.</summary>
    /// <remarks>
    /// Walked rather than asked of the ItemsControl, because the cards are inside a column template
    /// inside the board's own ItemsControl — two generators deep, and the inner one is reachable
    /// only once its column's container exists. A walk answers the same question without depending
    /// on how many templates are between here and there.
    /// </remarks>
    private FrameworkElement? FindCardElement(string taskId) => FindCardElement(this, taskId);

    private static FrameworkElement? FindCardElement(DependencyObject root, string taskId)
    {
        var children = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < children; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is BoardCard card && card.Tag as string == taskId)
            {
                return card;
            }
            if (FindCardElement(child, taskId) is { } found)
            {
                return found;
            }
        }
        return null;
    }

}
