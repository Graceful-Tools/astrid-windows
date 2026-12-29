using Astrid.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Astrid.App;

/// <summary>
/// Draws a Sort &amp; Filters group by its kind: radio buttons, or check boxes for a multi-select
/// (task d5c40949). By kind and never by field, so a filter the core adds needs no change here.
/// </summary>
public sealed partial class FilterGroupTemplates : DataTemplateSelector
{
    public DataTemplate? Single { get; set; }

    public DataTemplate? Multi { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) =>
        item is FilterGroupView { IsMulti: true } ? Multi : Single;

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) =>
        SelectTemplateCore(item);
}
