using Astrid.App.ViewModels;
using Astrid.Core.Bindings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Astrid.App.Views;

/// <summary>
/// The line that says where an agent's answer is, for a chat and for a task's comments (task 7ef844c8).
/// </summary>
/// <remarks>The pane that draws it hides it when there is nothing to say, so it leaves no gap.</remarks>
public sealed partial class ReplyStatusLine : UserControl
{
    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(ChatReplyStatus), typeof(ReplyStatusLine),
        new PropertyMetadata(null));

    public ChatReplyStatus Status
    {
        get => (ChatReplyStatus)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public ReplyStatusLine()
    {
        InitializeComponent();
    }

    /// <summary>The status in words. An agent the server did not name is Astrid.</summary>
    internal static string Words(string? key, string? agentName) =>
        key is null
            ? string.Empty
            : Strings.Get(key, string.IsNullOrEmpty(agentName) ? BrandDefaults.AgentName : agentName);
}
