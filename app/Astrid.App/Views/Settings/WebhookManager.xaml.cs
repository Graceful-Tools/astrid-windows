using Astrid.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Astrid.App.Views.Settings;

/// <summary>
/// The webhook settings, in the Manage view of an agent row in webhook mode (task f8dc67f2).
/// Renders and dispatches; every decision is the view model's.
/// </summary>
public sealed partial class WebhookManager : UserControl
{
    public static readonly DependencyProperty AgentsProperty = DependencyProperty.Register(
        nameof(Agents), typeof(AgentSettingsViewModel), typeof(WebhookManager),
        new PropertyMetadata(null, (control, _) => ((WebhookManager)control).Bindings.Update()));

    /// <summary>The page's agent settings, carried in on the row (<see cref="AgentRowView.WebhookHost"/>).</summary>
    public AgentSettingsViewModel? Agents
    {
        get => (AgentSettingsViewModel?)GetValue(AgentsProperty);
        set => SetValue(AgentsProperty, value);
    }

    public WebhookManager()
    {
        InitializeComponent();
    }

    private async void OnSaveWebhook(object sender, RoutedEventArgs args)
    {
        if (Agents is { } agents)
        {
            await agents.SaveWebhookAsync();
        }
    }

    /// <summary>Save, and ask for a new signing secret while doing it.</summary>
    /// <remarks>
    /// Its own button rather than a checkbox beside Save: rotating the secret stops every delivery
    /// until the other end is updated, which is not something to do by leaving a box ticked.
    /// </remarks>
    private async void OnRegenerateWebhookSecret(object sender, RoutedEventArgs args)
    {
        if (Agents is { } agents)
        {
            await agents.SaveWebhookAsync(regenerateSecret: true);
        }
    }

    private async void OnTestWebhook(object sender, RoutedEventArgs args)
    {
        if (Agents is { } agents)
        {
            await agents.TestWebhookAsync();
        }
    }

    private async void OnDeleteWebhook(object sender, RoutedEventArgs args)
    {
        if (Agents is { } agents)
        {
            await agents.DeleteWebhookAsync();
        }
    }

    /// <summary>Mint the pair the webhook server calls back with. Shown once, below the button.</summary>
    private async void OnMintWebhookCredentials(object sender, RoutedEventArgs args)
    {
        if (Agents is { } agents)
        {
            await agents.MintWebhookCredentialsAsync();
        }
    }

    /// <summary>Both halves at once, labelled, because the pair is useless one at a time.</summary>
    private void OnCopyWebhookCredentials(object sender, RoutedEventArgs args)
    {
        if (Agents?.WebhookCredentials is not { } minted)
        {
            return;
        }
        ClipboardText.Copy(
            $"ASTRID_OAUTH_CLIENT_ID={minted.ClientId}{Environment.NewLine}"
            + $"ASTRID_OAUTH_CLIENT_SECRET={minted.ClientSecret}");
    }
}
