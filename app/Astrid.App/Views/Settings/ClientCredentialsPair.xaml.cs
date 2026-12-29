using Astrid.Core.Bindings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Astrid.App.Views.Settings;

/// <summary>A client id and secret, shown once, each with its own Copy (task 2f501aa8).</summary>
public sealed partial class ClientCredentialsPair : UserControl
{
    public static readonly DependencyProperty CredentialsProperty = DependencyProperty.Register(
        nameof(Credentials), typeof(MintedClient), typeof(ClientCredentialsPair),
        new PropertyMetadata(null));

    /// <summary>The pair to show.</summary>
    public MintedClient? Credentials
    {
        get => (MintedClient?)GetValue(CredentialsProperty);
        set => SetValue(CredentialsProperty, value);
    }

    /// <summary>
    /// Where this pair is, which starts its automation ids: two can be on screen at once. Set before
    /// the control loads.
    /// </summary>
    public string Surface { get; set; } = string.Empty;

    public ClientCredentialsPair()
    {
        InitializeComponent();
    }

    /// <summary>Put the focus on the first of the two, which a screen reader then reads out.</summary>
    internal void FocusFirst() => IdBox.Focus(FocusState.Programmatic);

    internal string AutomationIdOf(string part) => Surface + part;

    internal string CopyAutomationIdOf(string part) => $"Copy{Surface}{part}";

    /// <summary>A Copy button's name for a screen reader, which would otherwise hear "Copy" for each.</summary>
    internal static string CopyNamed(object header) => $"{Strings.Get("flows.copy")}, {header}";

    private void OnCopyId(object sender, RoutedEventArgs args) => ClipboardText.Copy(IdBox.Text);

    private void OnCopySecret(object sender, RoutedEventArgs args) => ClipboardText.Copy(SecretBox.Text);
}
