using Astrid.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Astrid.App.Views.Settings;

/// <summary>
/// Settings over the whole window: the web's hub of categories, and one page at a time beside it.
/// </summary>
public sealed partial class SettingsView : UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(SettingsView),
        new PropertyMetadata(null, (sender, _) => ((SettingsView)sender).OnShellChanged()));

    /// <summary>What this control binds to. <see cref="ShellPage"/> sets it before the control loads.</summary>
    public ShellViewModel Shell
    {
        get => (ShellViewModel)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    /// <summary>
    /// What each page is, as the web's hub says it: the line under the card and under the page's
    /// title, the icon, and the token brush it is drawn in. One table, so the card and the page cannot disagree.
    /// </summary>
    private static readonly Dictionary<string, (string TitleKey, string LineKey, string Glyph, string Brush)> Pages =
        new(StringComparer.Ordinal)
        {
            ["Account"] = ("settings.account", "settings.account_line", "", "AstridCategoryBlue"),
            ["Reminders"] = ("settings.reminders", "settings.reminders_line", "", "AstridCategoryOrange"),
            ["Tasks"] = ("smart.title", "settings.tasks_line", "", "AstridCategoryBlue"),
            ["Agents"] = ("settings.agents_connections", "settings.agents_connections_line", "", "AstridAgent"),
            ["Contacts"] = ("contacts.title", "settings.contacts_line", "", "AstridCategoryTeal"),
            ["Appearance"] = ("settings.appearance", "settings.appearance_line", "", "AstridCategoryPink"),
            ["Integrations"] = ("settings.integrations", "settings.integrations_line", "", "AstridCategoryGreen"),
            ["Data"] = ("settings.data", "settings.data_line", "", "AstridCategoryGreenInk"),
            ["Help"] = ("help.title", "settings.help_line", "", "AstridInfo"),
            ["Feedback"] = ("feedback.title", "settings.feedback_line", "", "AstridCategoryRed"),
            ["Privacy"] = ("privacy.title", "settings.privacy_line", "", "AstridTextMuted"),
            ["Terms"] = ("terms.title", "settings.terms_line", "", "AstridTextMuted"),
        };

    /// <summary>
    /// The brush the open page's icon is drawn in, kept so a theme change can redraw it: a brush
    /// set from code is resolved once, where a XAML <c>ThemeResource</c> follows the theme.
    /// </summary>
    private string _sectionBrush = Pages["Account"].Brush;

    public SettingsView()
    {
        InitializeComponent();
        SettingsSectionIcon.ActualThemeChanged += (_, _) =>
            SettingsSectionIcon.Foreground = ThemeBrushes.For(SettingsSectionIcon, _sectionBrush);
        // The hub's own words, from the strings table like everything else (tasks c0f3db19, 438494c7).
        TasksNavLabel.Text = Strings.Get("smart.title");
        ContactsNavLabel.Text = Strings.Get("contacts.title");
        HelpNavLabel.Text = Strings.Get("help.title");
        FeedbackNavLabel.Text = Strings.Get("feedback.title");
        PrivacyNavLabel.Text = Strings.Get("privacy.title");
        TermsNavLabel.Text = Strings.Get("terms.title");
        AccountCardLine.Text = Strings.Get(Pages["Account"].LineKey);
        RemindersCardLine.Text = Strings.Get(Pages["Reminders"].LineKey);
        TasksCardLine.Text = Strings.Get(Pages["Tasks"].LineKey);
        AgentsCardLine.Text = Strings.Get(Pages["Agents"].LineKey, BrandCopy.AppName);
        AgentsHeading.Text = Strings.Get("agents_connections.agents_title");
        AgentsHeadingLine.Text = Strings.Get("agents_connections.agents_line");
        ContactsCardLine.Text = Strings.Get(Pages["Contacts"].LineKey);
        AppearanceCardLine.Text = Strings.Get(Pages["Appearance"].LineKey);
        IntegrationsCardLine.Text = Strings.Get(Pages["Integrations"].LineKey);
        DataCardLine.Text = Strings.Get(Pages["Data"].LineKey);
        HelpCardLine.Text = Strings.Get(Pages["Help"].LineKey);
        FeedbackCardLine.Text = Strings.Get(Pages["Feedback"].LineKey);
        PrivacyCardLine.Text = Strings.Get(Pages["Privacy"].LineKey);
        TermsCardLine.Text = Strings.Get(Pages["Terms"].LineKey);
    }

    private void OnShellChanged()
    {
        AccountSection.Shell = Shell;
        TasksSection.Shell = Shell;
        ContactsSection.Shell = Shell;
        RemindersSection.Shell = Shell;
        AppearanceSection.Shell = Shell;
        AgentsSection.Shell = Shell;
        ConnectionsSection.Shell = Shell;
        IntegrationsSection.Shell = Shell;
        DataSection.Shell = Shell;
    }

    /// <summary>
    /// True while the pages are being filled in.
    /// </summary>
    /// <remarks>
    /// A toggle raises its change event while being set from what was just loaded, and writing then
    /// saves the value back on every open — a settings screen that keeps sending the server what it
    /// already said. Every page that reads the flag is told at once.
    /// </remarks>
    private bool SettingsLoading
    {
        set
        {
            TasksSection.SettingsLoading = value;
            RemindersSection.SettingsLoading = value;
            AppearanceSection.SettingsLoading = value;
            AgentsSection.SettingsLoading = value;
            IntegrationsSection.SettingsLoading = value;
        }
    }

    /// <summary>
    /// Load the account as the settings open, and put the times in the pickers.
    /// </summary>
    /// <remarks>
    /// The time pickers are set here rather than bound, because a two-way binding on a control that
    /// raises its change event while being populated writes the value straight back — which is a
    /// settings screen that saves what it just read, on every open.
    /// </remarks>
    internal async Task OpenedAsync()
    {
        SettingsLoading = true;
        try
        {
            // Opens on the first page every time, unless something asked for another. A screen that
            // reopens three pages deep in whatever was last poked at is a screen you have to
            // navigate out of before you can use. Before the loading, not after it: the page asked
            // for should not wait on the server, nor pull away somebody who has already moved on.
            var page = OpenOnAsync(Shell.SettingsPage);

            // The account reads from the cache before it asks the server, so the first page has
            // something to draw at once. The other answers are the server's, belong to pages
            // further down, and do not depend on each other — so they are asked for together
            // rather than one after another, which was four round trips of blank panel.
            var others = Task.WhenAll(
                Shell.Settings.Account.LoadPasskeysAsync(),
                Shell.Settings.Agents.LoadAgentsAsync(),
                Shell.Settings.Agents.LoadAstridModelAsync(),
                Shell.Settings.Integrations.LoadGoogleSyncModeAsync(),
                Shell.Settings.Integrations.LoadExternalAccountsAsync(),
                Shell.Settings.Agents.LoadWebhookAsync());
            await Shell.LoadSettingsAsync();
            await others;
            await page;
            RemindersSection.ShowLoaded();
        }
        finally
        {
            SettingsLoading = false;
        }
    }

    /// <summary>
    /// The screen is gone, so the plaintexts it was holding go with it.
    /// </summary>
    /// <remarks>
    /// A minted token lives for as long as the screen showing it and no longer. That is the whole
    /// of its storage policy, and it only holds if something actually forgets.
    /// </remarks>
    internal void Closed()
    {
        Shell.Settings.Connections.ForgetMintedCredentials();
        Shell.Settings.Agents.ForgetWebhookCredentials();
        Shell.Settings.Agents.ForgetComputerCredentials();
        Shell.Settings.Agents.ForgetCopilotToken();
    }

    /// <summary>The bar's arrow: back to the list, exactly as it was.</summary>
    private void OnBack(object sender, RoutedEventArgs args) => Shell.ShowSettings(false);

    private async void OnSettingsSectionChosen(object sender, SelectionChangedEventArgs args)
    {
        if (SettingsSections.SelectedItem is not FrameworkElement { Tag: string section })
        {
            return;
        }
        // Four entries are doors, not pages: the web's own Help, Privacy and Terms open in the
        // browser, so there is one copy of each (task 438494c7). The page on the right stays.
        //
        // Report an Issue is the fourth, and the only one this file does not know the address of
        // (task 68771137): which list a deployment files feedback into is the core's answer, so
        // the view model is asked. That is a round trip, which is why it is awaited separately
        // rather than inlined into the table above.
        //
        // Since task 6fc92134 the answer is a decision rather than an address, because there are
        // two kinds of door: the feedback list on a screen of its own when the core says this
        // reader may file in it, and the browser otherwise. Which of the two is not decided here
        // — the branch below carries out an answer, it does not work one out.
        if (section == "Feedback")
        {
            var destination = await Shell.Settings.FeedbackDestinationAsync(App.ServerOrigin);
            if (destination.ListId is { Length: > 0 } listId
                && await Shell.ShowPublicListAsync(listId))
            {
                return;
            }
            // Either the core sent us to the web, or the list would not open after all. A row is
            // a door, and the web is always a door.
            await Windows.System.Launcher.LaunchUriAsync(
                new Uri(destination.WebUrl ?? $"{App.ServerOrigin.TrimEnd('/')}/help"));
            return;
        }
        var door = section switch
        {
            "Help" => $"{App.ServerOrigin}/help",
            "Privacy" => $"{App.ServerOrigin}/privacy",
            "Terms" => $"{App.ServerOrigin}/terms",
            _ => null,
        };
        if (door is not null)
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri(door));
            return;
        }
        await ShowPageAsync(section);
    }

    /// <summary>Land on a page as the settings open, with its card chosen in the hub.</summary>
    private Task OpenOnAsync(string section)
    {
        var card = SettingsSections.Items.OfType<FrameworkElement>()
            .First(item => item.Tag as string == section);
        if (ReferenceEquals(SettingsSections.SelectedItem, card))
        {
            return ShowPageAsync(section);
        }
        // Choosing the card shows its page, the same as a click on it.
        SettingsSections.SelectedItem = card;
        return Task.CompletedTask;
    }

    private async Task ShowPageAsync(string section)
    {
        ShowSettingsSection(section);

        // Loaded when its page is opened rather than when the settings are: it is a network round
        // trip for a page most opens never reach, and opening already makes four.
        if (section == "Agents")
        {
            await Shell.Settings.Connections.LoadAsync();
        }
        if (section == "Contacts")
        {
            await Shell.Settings.Contacts.LoadContactsAsync();
        }
    }

    /// <summary>
    /// Show one settings page and hide the rest, under the header the web gives that page.
    /// </summary>
    /// <remarks>
    /// astrid-web navigates between pages behind its hub; this screen has nowhere to navigate to,
    /// so the pages are all here and one is visible. The hub card's tag names the page, so adding
    /// one is a <c>ListViewItem</c>, a panel with the same name, and a row in <see cref="Pages"/>.
    /// </remarks>
    private void ShowSettingsSection(string section)
    {
        var page = Pages.TryGetValue(section, out var known) ? known : Pages["Account"];
        SettingsSectionTitle.Text = Strings.Get(page.TitleKey);
        SettingsSectionLine.Text = Strings.Get(page.LineKey, BrandCopy.AppName);
        SettingsSectionIcon.Glyph = page.Glyph;
        _sectionBrush = page.Brush;
        SettingsSectionIcon.Foreground = ThemeBrushes.For(SettingsSectionIcon, _sectionBrush);

        AccountSection.Visibility = Visible("Account");
        TasksSection.Visibility = Visible("Tasks");
        ContactsSection.Visibility = Visible("Contacts");
        RemindersSection.Visibility = Visible("Reminders");
        AppearanceSection.Visibility = Visible("Appearance");
        AgentsConnectionsPage.Visibility = Visible("Agents");
        IntegrationsSection.Visibility = Visible("Integrations");
        DataSection.Visibility = Visible("Data");

        Visibility Visible(string name) =>
            name == section ? Visibility.Visible : Visibility.Collapsed;
    }
}
