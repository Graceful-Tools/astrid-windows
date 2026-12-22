using Astrid.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Astrid.App.Views;

/// <summary>
/// Done's period control, on the list board's column header and the project board's (tasks c8be8a46
/// and e68cd584, astrid-core ADEV-1043).
/// </summary>
/// <remarks>
/// The rows, their order and which is ticked are the core's <c>viewOptions</c>; this draws them as a
/// menu and says them in this shell's words. A picked date names itself in the header.
/// </remarks>
internal static class DoneSinceMenu
{
    /// <summary>Put the chosen period's words on the header's button.</summary>
    public static void Say(object sender)
    {
        if (sender is not Button { DataContext: IDoneSinceHeader { HasDoneSince: true } header } button)
        {
            return;
        }
        var period = header.DoneSinceDate is { } day
            ? day.ToString("d", System.Globalization.CultureInfo.CurrentCulture)
            : header.DoneSinceTitleKey is { } key ? Strings.Get(key) : string.Empty;
        button.Content = period;
        AutomationProperties.SetName(button, Strings.Get(header.DoneSinceMenuTitleKey));
        // The name says what the control is, and hides its content from a screen reader; the status
        // says which period is chosen.
        AutomationProperties.SetItemStatus(button, period);
        ToolTipService.SetToolTip(button, Strings.Get(header.DoneSinceMenuTitleKey));
    }

    /// <summary>Open the core's six rows under the header.</summary>
    public static void Open(object sender)
    {
        if (sender is not Button { DataContext: IDoneSinceHeader header } button)
        {
            return;
        }
        var menu = new MenuFlyout();
        foreach (var pick in header.DoneSinceChoices)
        {
            var item = new ToggleMenuFlyoutItem { Text = Strings.Get(pick.TitleKey), IsChecked = pick.IsSelected };
            item.Click += async (_, _) =>
            {
                if (BoardColumnView.OpensDatePicker(pick))
                {
                    ShowCalendar(button, header);
                    return;
                }
                await header.ChooseDoneSinceAsync(pick.Kind);
            };
            menu.Items.Add(item);
        }
        menu.ShowAt(button);
    }

    /// <summary>Pick a date…: a calendar under the header, the chosen day counted from its start.</summary>
    private static void ShowCalendar(FrameworkElement anchor, IDoneSinceHeader header)
    {
        var calendar = new CalendarView { SelectionMode = CalendarViewSelectionMode.Single };
        if (header.DoneSinceDate is { } picked)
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
            await header.ChooseDoneSinceDateAsync(DateOnly.FromDateTime(changed.AddedDates[0].Date));
        };
        flyout.ShowAt(anchor);
    }
}
