using System.ComponentModel;
using Astrid.App.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Astrid.App.Views.Settings;

/// <summary>
/// Connect an agent and Add a connection, drawn (task 864ff856). Every stage, step, test and
/// snippet is <see cref="ConnectionFlowViewModel"/>'s, which has them from the core's catalog; this
/// lays them out and sends the choice, the key or the mint through <see cref="AgentSettingsViewModel"/>.
/// </summary>
internal sealed class ConnectionFlowDialog
{
    private readonly ConnectionFlowViewModel _flow;
    private readonly AgentSettingsViewModel _agents;
    private readonly Func<string, Task>? _onChoose;
    private readonly ContentDialog _dialog;
    private readonly StackPanel _body = new() { Spacing = 10 };

    private ConnectionFlowDialog(XamlRoot root, ConnectionFlowViewModel flow, AgentSettingsViewModel agents,
        Func<string, Task>? onChoose)
    {
        _flow = flow;
        _agents = agents;
        _onChoose = onChoose;
        _dialog = new ContentDialog
        {
            XamlRoot = root,
            Content = new ScrollViewer { Content = _body, MaxHeight = 560 },
            CloseButtonText = Strings.Get("flows.done"),
        };
        flow.PropertyChanged += OnFlowChanged;
        Render();
    }

    /// <summary>Show a flow; resolves when it is closed.</summary>
    /// <param name="onChoose">Connect an agent: stores the chosen mode on the row.</param>
    public static async Task ShowAsync(XamlRoot root, ConnectionFlowViewModel flow, AgentSettingsViewModel agents,
        Func<string, Task>? onChoose = null)
    {
        var dialog = new ConnectionFlowDialog(root, flow, agents, onChoose);
        await dialog._dialog.ShowAsync();
        flow.PropertyChanged -= dialog.OnFlowChanged;
    }

    private void OnFlowChanged(object? sender, PropertyChangedEventArgs args)
    {
        // A new stage is a new page. The search box changes only the list, so it keeps its focus.
        if (args.PropertyName is nameof(ConnectionFlowViewModel.Stage))
        {
            Render();
        }
    }

    private void Render()
    {
        _dialog.Title = Title();
        _body.Children.Clear();
        Add(Muted(Description()));
        if (_flow.CanGoBack)
        {
            var back = new Button { Content = Strings.Get("flows.back") };
            back.Click += (_, _) => _flow.Back();
            Add(back);
        }
        switch (_flow.Stage)
        {
            case ConnectionFlowStage.Choose:
                Add(Choice(Strings.Get("flows.self_runs"),
                    Strings.Get("flows.connect_agent.self_description", _flow.AgentLabel, BrandCopy.AppName),
                    () => Choose(_flow.ChooseSelf)));
                if (_flow.AstridCanRun)
                {
                    Add(Choice(Strings.Get("flows.astrid_runs", BrandCopy.AppName),
                        Strings.Get("flows.connect_agent.astrid_description", BrandCopy.AppName),
                        () => Choose(_flow.ChooseAstrid)));
                }
                break;
            case ConnectionFlowStage.Whose:
                RenderWhose();
                break;
            case ConnectionFlowStage.Pick:
                RenderPick();
                break;
            case ConnectionFlowStage.WorksAs:
                if (_flow.WorksAsUser)
                {
                    Add(Choice(Strings.Get("flows.works_as.me"), Strings.Get("flows.works_as.me_description"),
                        () => _flow.ChooseWorksAs(null)));
                }
                foreach (var mailbox in _flow.WorksAsAgents)
                {
                    Add(Choice(Strings.Get("flows.works_as.agent", _flow.AddressOf(mailbox)),
                        Strings.Get("flows.works_as.agent_description"), () => _flow.ChooseWorksAs(mailbox)));
                }
                break;
            case ConnectionFlowStage.Steps:
            case ConnectionFlowStage.Key:
                RenderSteps();
                break;
        }
    }

    private string Title() => _flow switch
    {
        { IsAdd: false } => Strings.Get("flows.connect_agent.title", _flow.AgentLabel),
        { Title: { } name } => Strings.Get("flows.add.connect", name),
        { Direction: "inbound" } => Strings.Get("flows.add.title_inbound", BrandCopy.AppName),
        _ => Strings.Get("flows.add.title_outbound", BrandCopy.AppName),
    };

    private string Description() => _flow switch
    {
        { IsWorksAs: true, Title: { } name } => Strings.Get("flows.works_as.title", name),
        { IsAdd: false, IsChoose: true } => Strings.Get("flows.connect_agent.description", _flow.AgentLabel, _flow.AgentAddress),
        { Current: { } entry } => entry.Description,
        { IsAdd: false } => string.Empty,
        { Direction: "inbound" } => Strings.Get("flows.add.description_inbound", BrandCopy.AppName),
        _ => Strings.Get("flows.add.description_outbound", BrandCopy.AppName),
    };

    private async void Choose(Action choose)
    {
        choose();
        if (_onChoose is not null && _flow.ChosenMode is { } mode)
        {
            await _onChoose(mode);
        }
    }

    /// <summary>"Just mine", or the agent everyone shares (task 72241d08), in web's order.</summary>
    private void RenderWhose()
    {
        var failed = Muted(string.Empty);
        Button? mine = null;
        mine = Choice(Strings.Get("agents.personal.setup.mine"), Strings.Get("agents.personal.setup.mine_hint"), async () =>
        {
            // One press, one agent.
            mine!.IsEnabled = false;
            var made = await _agents.CreateOwnAgentAsync(_flow.AgentMailbox);
            if (made is not null)
            {
                _flow.ChooseMine(made.ToString());
                return;
            }
            mine.IsEnabled = true;
            failed.Text = _agents.ErrorMessage ?? string.Empty;
            failed.Visibility = Visibility.Visible;
        });
        Add(mine);
        Add(Choice(Strings.Get("agents.personal.setup.shared", _flow.AgentLabel),
            Strings.Get("agents.personal.setup.shared_hint", _flow.AgentLabel, _flow.AgentAddress), _flow.ChooseShared));
        Add(failed);
    }

    private void RenderPick()
    {
        var search = new TextBox { PlaceholderText = Strings.Get("flows.add.search_placeholder"), Text = _flow.Query };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(search, Strings.Get("flows.add.search_placeholder"));
        var list = new StackPanel { Spacing = 6 };
        search.TextChanged += (_, _) =>
        {
            _flow.Query = search.Text;
            FillList(list);
        };
        Add(search);
        Add(list);
        FillList(list);
    }

    private void FillList(StackPanel list)
    {
        list.Children.Clear();
        foreach (var entry in _flow.Listed)
        {
            list.Children.Add(Choice(entry.Name, entry.Description, () => _flow.Pick(entry.Id)));
        }
        if (_flow.HasElsewhere)
        {
            list.Children.Add(new TextBlock
            {
                Text = Strings.Get("flows.something_else.title"),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 6, 0, 0),
            });
            list.Children.Add(Muted(Strings.Get("flows.something_else.description")));
            foreach (var entry in _flow.Elsewhere)
            {
                list.Children.Add(Choice(entry.Name, entry.Description, () => _flow.Pick(entry.Id)));
            }
        }
        if (_flow.IsEmptyResult)
        {
            list.Children.Add(Muted(Strings.Get("flows.add.empty")));
        }
    }

    private void RenderSteps()
    {
        if (_flow.IsKey)
        {
            var stored = _agents.Credentials.Any(c => c.ServiceId == _flow.KeyServiceId && c.Configured);
            Add(Muted(stored
                ? Strings.Get("flows.connect_agent.key_in_use", _flow.AgentLabel, BrandCopy.AppName)
                : Strings.Get("flows.connect_agent.key_needed", _flow.AgentLabel, BrandCopy.AppName)));
        }
        if (_flow.HasNoSteps)
        {
            Add(Muted(Strings.Get("flows.connect_agent.no_steps", _flow.AgentLabel)));
        }
        if (_flow.WorksAsAddress is { } address && _flow.Current is not null)
        {
            Add(Muted(Strings.Get("flows.works_as.agent", address)));
        }
        foreach (var step in _flow.Steps)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap };
            line.Inlines.Add(new Run { Text = $"{step.Number}. ", FontWeight = FontWeights.SemiBold });
            if (step.IsTest)
            {
                line.Inlines.Add(new Run { Text = $"{Strings.Get("flows.test")} · ", FontWeight = FontWeights.SemiBold });
            }
            line.Inlines.Add(new Run { Text = step.Text });
            Add(line);
        }
        if (_flow.Snippet is { } snippet)
        {
            Add(Copyable(Strings.Get("flows.snippet"), snippet));
        }
        if (_flow.IsNewOwnAgent && _flow.IsSteps)
        {
            Add(Muted(Strings.Get("agents.personal.setup.add_to_list")));
        }
        if (_flow.TakesKey)
        {
            var box = new PasswordBox { PlaceholderText = Strings.Get("flows.paste_key") };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, Strings.Get("flows.paste_key"));
            var state = Muted(string.Empty);
            box.KeyDown += async (_, args) =>
            {
                if (args.Key != VirtualKey.Enter || _flow.KeyServiceId is not { } service)
                {
                    return;
                }
                args.Handled = true;
                if (await _agents.SaveCredentialAsync(service, box.Password))
                {
                    // Cleared at once: a key left on screen is a secret sitting in a window.
                    box.Password = string.Empty;
                    state.Text = Strings.Get("flows.key_saved");
                }
            };
            Add(box);
            Add(state);
        }
        if (_flow.Mints)
        {
            var mint = new Button { Content = Strings.Get("flows.create_key") };
            var shown = new StackPanel { Spacing = 6 };
            mint.Click += async (_, _) =>
            {
                if (_flow.MintPreset is not { } preset
                    || await _agents.MintCredentialsAsync(preset, _flow.MintMailbox) is not { } minted)
                {
                    return;
                }
                shown.Children.Clear();
                shown.Children.Add(Muted(Strings.Get("flows.secret_once")));
                shown.Children.Add(Copyable(string.Empty,
                    $"ASTRID_OAUTH_CLIENT_ID={minted.ClientId}{Environment.NewLine}ASTRID_OAUTH_CLIENT_SECRET={minted.ClientSecret}"));
            };
            Add(mint);
            Add(shown);
        }
    }

    private void Add(UIElement element) => _body.Children.Add(element);

    private static TextBlock Muted(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12,
        Foreground = ThemeBrushes.For("AstridTextMuted"),
        Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible,
    };

    /// <summary>One choice: a title, a line under it, the whole width a button — web's FlowChoice.</summary>
    private static Button Choice(string title, string description, Action onClick)
    {
        var content = new StackPanel { Spacing = 2 };
        content.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (description.Length > 0)
        {
            content.Children.Add(Muted(description));
        }
        var button = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 8, 12, 8),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, title);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Text to paste, read-only and selectable, with a Copy button.</summary>
    private static StackPanel Copyable(string label, string text)
    {
        var panel = new StackPanel { Spacing = 4 };
        if (label.Length > 0)
        {
            panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, FontSize = 12 });
        }
        panel.Children.Add(new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
        });
        var copy = new Button { Content = Strings.Get("flows.copy") };
        copy.Click += (_, _) => ClipboardText.Copy(text);
        panel.Children.Add(copy);
        return panel;
    }
}
