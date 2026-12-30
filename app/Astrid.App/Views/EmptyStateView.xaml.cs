using Astrid.Core.Bindings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Astrid.App.Views;

/// <summary>
/// What an empty list or project says: the character beside a speech bubble (task 2a34590c).
/// </summary>
/// <remarks>
/// The words are the core's <c>emptyState</c> answer. The view that draws this hides it when there
/// is a row to show.
/// </remarks>
public sealed partial class EmptyStateView : UserControl
{
    public static readonly DependencyProperty AnswerProperty = DependencyProperty.Register(
        nameof(Answer), typeof(EmptyState), typeof(EmptyStateView),
        new PropertyMetadata(null));

    public EmptyState Answer
    {
        get => (EmptyState)GetValue(AnswerProperty);
        set => SetValue(AnswerProperty, value);
    }

    public EmptyStateView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// The answer's key in words, with the list's name where the key is the one that names it
    /// (task 414a5c4c).
    /// </summary>
    internal static string Words(EmptyState? answer) => answer switch
    {
        null => string.Empty,
        { ListName: { Length: > 0 } name } => Strings.Get(answer.MessageKey, name),
        _ => Strings.Get(answer.MessageKey),
    };
}
