using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Astrid.App.Views;

/// <summary>
/// A sidebar section's heading as the button that hides and shows the section (task b1e3c144,
/// core D79 §6).
/// </summary>
/// <remarks>
/// A plain button says only that it can be pressed. This one also says whether its section is open,
/// through the <c>ExpandCollapse</c> automation pattern, and its name is what pressing it will do.
/// </remarks>
public sealed partial class SidebarSectionToggle : Button
{
    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register(
        nameof(IsExpanded), typeof(bool), typeof(SidebarSectionToggle),
        new PropertyMetadata(true, (sender, args) =>
            ((SidebarSectionToggle)sender).OnExpandedChanged((bool)args.OldValue, (bool)args.NewValue)));

    private string _section = string.Empty;

    /// <summary>Whether the section's rows are showing.</summary>
    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    /// <summary>The heading's own words, which the button's name is made from.</summary>
    public string Section
    {
        get => _section;
        set
        {
            _section = value;
            SayWhatPressingDoes();
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private void OnExpandedChanged(bool was, bool now)
    {
        SayWhatPressingDoes();
        (FrameworkElementAutomationPeer.FromElement(this) as Peer)?.RaisePropertyChangedEvent(
            ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, StateOf(was), StateOf(now));
    }

    private void SayWhatPressingDoes()
    {
        var words = Strings.Get(IsExpanded ? "navigation_hide_section" : "navigation_show_section", _section);
        AutomationProperties.SetName(this, words);
        ToolTipService.SetToolTip(this, words);
    }

    private static ExpandCollapseState StateOf(bool expanded) =>
        expanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    private sealed partial class Peer(SidebarSectionToggle owner)
        : ButtonAutomationPeer(owner), IExpandCollapseProvider
    {
        public ExpandCollapseState ExpandCollapseState => StateOf(owner.IsExpanded);

        public void Expand()
        {
            if (!owner.IsExpanded)
            {
                Invoke();
            }
        }

        public void Collapse()
        {
            if (owner.IsExpanded)
            {
                Invoke();
            }
        }

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);
    }
}
