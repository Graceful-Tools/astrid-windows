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

namespace Astrid.App.Views.Settings;

/// <summary>
/// The AI agents page: the agent rows — each Manage view holding its mode, its key in api mode
/// and the webhook in webhook mode (task f8dc67f2) — and the account's own agents.
/// </summary>
public sealed partial class AgentsSection : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(AgentsSection),
        new PropertyMetadata(null));

    /// <summary>What this control binds to. <see cref="ShellPage"/> sets it before the control loads.</summary>
    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    /// <summary>
    /// True while the settings flyout is being filled in.
    /// </summary>
    /// <remarks>
    /// A toggle raises its change event while being set from what was just loaded, and writing then
    /// saves the value back on every open — a settings screen that keeps sending the server what it
    /// already said. <see cref="SettingsView"/> sets it on every page it holds.
    /// </remarks>
    internal bool SettingsLoading { get; set; }

    public AgentsSection()
    {
        InitializeComponent();
    }

    /// <summary>
    /// A model was picked for @astrid (task 810e1876). The auto row carries no id, which is the
    /// web's cleared state. Only on a click: the radios are also set from what was loaded.
    /// </summary>
    private async void OnAstridModelChosen(object sender, RoutedEventArgs args)
    {
        if (SettingsLoading)
        {
            return;
        }
        var agentId = (sender as FrameworkElement)?.Tag as string;
        if (agentId == Shell.Settings.Agents.SelectedAstridModelId)
        {
            return;
        }
        await Shell.Settings.Agents.ChooseAstridModelAsync(agentId);
    }

    /// <summary>One word from the strings table. Its core name has no property on it for an x:Uid to use.</summary>
    internal static string Say(string key) => Strings.Get(key);

    internal static string Step(int number, string key) => $"{number}. {Strings.Get(key)}";

    /// <summary>
    /// Who answers Messages (task b3ac35c9). On Checked rather than Click, which a screen reader's
    /// Select does not raise. The pair is also set from what was loaded, and choosing what is
    /// already chosen sends nothing.
    /// </summary>
    private async void OnMessagesRunnerChosen(object sender, RoutedEventArgs args)
    {
        if (SettingsLoading)
        {
            return;
        }
        await Shell.Settings.Agents.ChooseMessagesRunnerAsync(ReferenceEquals(sender, MessagesSelfRuns));
    }

    /// <summary>A Copy button's name for a screen reader, which would otherwise hear "Copy" for each.</summary>
    internal static string CopyNamed(object header) => $"{Strings.Get("flows.copy")}, {header}";

    /// <summary>Make the pair the command asks for (task 0d73634d). The button goes, so the focus moves to the pair.</summary>
    private async void OnCreateComputerCredentials(object sender, RoutedEventArgs args)
    {
        if (await Shell.Settings.Agents.MintComputerCredentialsAsync())
        {
            ComputerClientId.Focus(FocusState.Programmatic);
        }
    }

    private void OnCopyComputerClientId(object sender, RoutedEventArgs args) =>
        ClipboardText.Copy(ComputerClientId.Text);

    private void OnCopyComputerClientSecret(object sender, RoutedEventArgs args) =>
        ClipboardText.Copy(ComputerClientSecret.Text);

    private void OnCopyComputerCommand(object sender, RoutedEventArgs args) =>
        ClipboardText.Copy(Shell.Settings.Agents.ComputerCommand);

    private async void OnTestComputer(object sender, RoutedEventArgs args) =>
        await Shell.Settings.Agents.TestComputerAsync();

    /// <summary>Register an agent, and show the credentials the server returns once.</summary>
    private async void OnRegisterCustomAgent(object sender, RoutedEventArgs args)
    {
        var secret = await Shell.Settings.Agents.RegisterAgentAsync(NewAgentNameBox.Text);
        NewAgentNameBox.Text = string.Empty;
        if (string.IsNullOrEmpty(secret))
        {
            return;
        }
        await new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = Strings.Get("agents.secret_title"),
            Content = secret,
            CloseButtonText = Strings.Get("dialog.close"),
        }.ShowAsync();
    }

    private async void OnDeleteCustomAgent(object sender, RoutedEventArgs args)
    {
        if (sender is Button { Tag: string agentId })
        {
            await Shell.Settings.Agents.DeleteAgentAsync(agentId);
        }
    }

    /// <summary>
    /// Connect opens Connect an agent, drawn from the core's catalog (task 864ff856): one question,
    /// then that choice's steps. Manage, and a custom agent's row, open the row's Manage view.
    /// </summary>
    private async void OnAgentRowAction(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string key })
        {
            return;
        }
        var agents = Shell.Settings.Agents;
        var row = agents.Rows.FirstOrDefault(candidate => candidate.Key == key);
        if (row is null || row.IsConnected || !row.HasConnectFlow)
        {
            agents.ToggleRow(key);
            return;
        }
        var flow = ConnectionFlowViewModel.ForAgent(
            AstridClient.ConnectionCatalog(BrandCopy.AppName, BrandDefaults.Domain),
            row.Label, row.PollMailbox, row.ServiceId, row.AstridCanRun,
            BrandDefaults.ServerOrigin, BrandDefaults.Domain, BrandDefaults.Wordmark,
            agents.OffersOwnAgent(row.PollMailbox), agents.OwnAgent(row.PollMailbox)?.ToString());
        await ConnectionFlowDialog.ShowAsync(Content.XamlRoot, flow, agents,
            mode => agents.StoreConnectChoiceAsync(row, mode));
        await agents.LoadAgentsAsync();
    }

    private async void OnAgentModeChosen(object sender, SelectionChangedEventArgs args)
    {
        if (SettingsLoading
            || sender is not ComboBox box
            || box.Tag is not string agentId
            || box.SelectedItem is not string mode)
        {
            return;
        }
        var current = Shell.Settings.Agents.Agents.FirstOrDefault(agent => agent.Id == agentId);
        if (current?.Mode == mode)
        {
            // The box is set from what was loaded; writing then would send the mode back to the
            // server on every open.
            return;
        }
        await Shell.Settings.Agents.SetAgentModeAsync(agentId, mode);
    }

    /// <summary>
    /// A key, saved on Enter.
    /// </summary>
    /// <remarks>
    /// On Enter rather than on every keystroke, which would send a dozen half-typed keys to the
    /// server and put one of them in a log somewhere. Cleared straight afterwards: the box shows
    /// nothing for a stored key, and leaving one on screen is a secret sitting in a window.
    /// </remarks>
    private async void OnCredentialKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key != VirtualKey.Enter
            || sender is not PasswordBox box
            || box.Tag is not string serviceId)
        {
            return;
        }
        args.Handled = true;
        if (await Shell.Settings.Agents.SaveCredentialAsync(serviceId, box.Password))
        {
            box.Password = string.Empty;
        }
    }
}
