using System.ComponentModel;
using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Astrid.App.Views;

/// <summary>
/// The popup a <see cref="SuggestionPicker"/> is drawn in, over whichever box is being typed in
/// (tasks 3271a0c5 and dd6a4d23).
/// </summary>
/// <remarks>
/// One transient flyout for each picker. It never takes the focus, so typing carries on underneath
/// it, and the box hands it the keys it answers while it is open.
/// </remarks>
internal sealed class SuggestionFlyout
{
    private readonly SuggestionPicker _picker;
    private readonly ListView _list;
    private readonly Flyout _flyout;
    private TextBox? _box;

    public SuggestionFlyout(SuggestionPicker picker)
    {
        _picker = picker;
        _list = new ListView
        {
            ItemsSource = picker.Rows,
            ItemTemplate = (DataTemplate)Application.Current.Resources["SuggestionTemplate"],
            SelectionMode = ListViewSelectionMode.Single,
            IsItemClickEnabled = true,
            MinWidth = 220,
            MaxHeight = 260,
        };
        _list.ItemClick += async (_, clicked) =>
        {
            if (clicked.ClickedItem is Suggestion chosen && _box is { } box)
            {
                await ApplyAsync(box, chosen);
            }
        };
        _flyout = new Flyout
        {
            Content = _list,
            ShowMode = FlyoutShowMode.Transient,
            Placement = FlyoutPlacementMode.Top,
            ShouldConstrainToRootBounds = false,
        };
        picker.PropertyChanged += OnPickerChanged;
    }

    /// <summary>Offer what the box's text and caret ask for, or close when they ask for nothing.</summary>
    public async Task SuggestAsync(TextBox box)
    {
        if (await _picker.SuggestAsync(box.Text, box.SelectionStart))
        {
            Show(box);
        }
        else
        {
            Hide();
        }
    }

    /// <summary>
    /// The keys the popup takes while it is open: Up, Down, Return, Tab, Escape. Answers whether
    /// it took this one.
    /// </summary>
    public async Task<bool> HandleKeyAsync(TextBox box, KeyRoutedEventArgs args)
    {
        // Both: a click elsewhere closes the popup and leaves the rows, and Return must not then
        // pick something that is not on screen.
        if (!_picker.HasRows || !_flyout.IsOpen)
        {
            return false;
        }
        switch (args.Key)
        {
            case VirtualKey.Down:
                args.Handled = true;
                _picker.Move(1);
                return true;
            case VirtualKey.Up:
                args.Handled = true;
                _picker.Move(-1);
                return true;
            case VirtualKey.Enter:
            case VirtualKey.Tab:
                args.Handled = true;
                await ApplyAsync(box, null);
                return true;
            case VirtualKey.Escape:
                args.Handled = true;
                _picker.Clear();
                return true;
            default:
                return false;
        }
    }

    private void OnPickerChanged(object? sender, PropertyChangedEventArgs changed)
    {
        if (changed.PropertyName == nameof(SuggestionPicker.Index))
        {
            _list.SelectedIndex = _picker.Index;
        }
        else if (changed.PropertyName == nameof(SuggestionPicker.HasRows) && !_picker.HasRows)
        {
            // Emptied by something other than a key: another list or task was opened.
            Hide();
        }
    }

    private void Show(TextBox box)
    {
        _box = box;
        _list.SelectedIndex = _picker.Index;
        if (!_flyout.IsOpen || !ReferenceEquals(_flyout.Target, box))
        {
            _flyout.ShowAt(box, new FlyoutShowOptions { ShowMode = FlyoutShowMode.Transient });
        }
    }

    private void Hide()
    {
        if (_flyout.IsOpen)
        {
            _flyout.Hide();
        }
    }

    private async Task ApplyAsync(TextBox box, Suggestion? chosen)
    {
        var applied = await _picker.ApplyAsync(chosen, box.Text, box.SelectionStart);
        Hide();
        if (applied is null)
        {
            return;
        }
        box.Text = applied.Text;
        box.SelectionStart = Math.Min(applied.Caret, box.Text.Length);
        box.Focus(FocusState.Programmatic);
    }
}
