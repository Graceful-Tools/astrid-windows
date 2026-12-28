using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using Xunit;

namespace Astrid.App.UITests;

/// <summary>
/// Every field in List settings ends inside the panel (task 6bd9e8e8, ADEV-1387). One long line on
/// the Admin tab made the content wider than a flyout may be, so the boxes and the drop-downs'
/// arrows were cut off at the right.
/// </summary>
public partial class ListSettingsWidthTests
{
    [Fact]
    public void No_field_in_list_settings_is_cut_off_task_6bd9e8e8()
    {
        using var app = AstridApp.Launch(signedIn: true, seed: Seeds.BoardWithEveryMark);
        app.Select(Seeds.BoardListName);
        app.Invoke("List settings");

        // A flyout is 456 wide at most, with 16 of padding each side; the favourite switch above the
        // tabs starts at the left of what is between. The popup itself reports no size.
        var scale = GetDpiForWindow(new IntPtr(app.Window.Current.NativeWindowHandle)) / 96.0;
        var edge = app.Require("Favourite").Current.BoundingRectangle.Left + ((456 - 32) * scale);

        foreach (var tab in new[] { "Members", "Insights", "Admin", "Project & Agents" })
        {
            app.Select(tab);
            Thread.Sleep(400);
            var fields = app.Window.FindAll(TreeScope.Descendants, new OrCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox)))
                .Cast<AutomationElement>()
                .Where(field => !field.Current.BoundingRectangle.IsEmpty && InPopup(field))
                .ToList();
            Assert.True(tab != "Admin" || fields.Count > 2, "the Admin tab drew no fields, so nothing was measured");
            Assert.All(fields, field => Assert.True(field.Current.BoundingRectangle.Right <= edge + 1,
                $"{tab}: '{field.Current.Name}' ends at {field.Current.BoundingRectangle.Right}, the panel's room at {edge}"));
        }
    }

    private static bool InPopup(AutomationElement element)
    {
        for (var at = element; at is not null; at = TreeWalker.RawViewWalker.GetParent(at))
        {
            if (at.Current.ClassName == "Popup")
            {
                return true;
            }
        }
        return false;
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(IntPtr window);
}
