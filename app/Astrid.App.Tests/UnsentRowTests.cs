using System.Xml.Linq;
using Astrid.Core.Bindings;
using Xunit;

namespace Astrid.App.Tests;

/// <summary>
/// An unsent change is marked on no task row, as on the Mac (task 0e8dd472, ADEV-1114).
/// </summary>
/// <remarks>
/// Jon's decision on ADEV-1095. That there is something still to send is said once, in the list
/// header, and a refused write says so itself.
/// </remarks>
public sealed class UnsentRowTests
{
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static XElement View(string file) =>
        XDocument.Load(Path.Combine(LocalisationTests.AppDirectory(), "Views", file)).Root!;

    [Fact]
    public void An_unsent_task_grows_no_second_line_task_0e8dd472()
    {
        Assert.False(new TaskRow { IsPending = true }.HasSecondLine);

        // What does belong on the line still draws it, sent or not.
        Assert.True(new TaskRow { IsPending = true, ListChips = [new ListChip()] }.HasSecondLine);
    }

    [Theory]
    [InlineData("TaskRowsView.xaml")]
    [InlineData("BoardView.xaml")]
    [InlineData("ProjectBoardView.xaml")]
    public void No_task_row_or_card_marks_an_unsent_change_task_0e8dd472(string file)
    {
        var elements = View(file).DescendantsAndSelf().ToList();

        Assert.DoesNotContain(elements, element => (string?)element.Attribute(Xaml + "Uid") == "not_synced_yet");
        Assert.DoesNotContain(
            elements.SelectMany(element => element.Attributes()),
            attribute => attribute.Value.Contains("IsPending", StringComparison.Ordinal));
    }

    [Fact]
    public void The_list_header_still_says_there_is_something_to_send_task_0e8dd472()
    {
        var status = View("ListHeaderView.xaml").Descendants()
            .Single(element => (string?)element.Attribute(Xaml + "Uid") == "not_synced_yet");

        Assert.Contains("HasUnsentWork", (string?)status.Attribute("Visibility"));
    }
}
