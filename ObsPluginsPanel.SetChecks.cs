using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using TimStreamTools.Services;

namespace TimStreamTools;

internal sealed partial class ObsPluginsPanel
{
    internal static void CheckPluginSet(string directory)
    {
        Directory.CreateDirectory(directory);
        var panel = new ObsPluginsPanel { _loaded = true };
        var first = new Row(new(ObsPluginManager.Catalog[0], "fixture-only.dll", "1.0.0"));
        var missing = new Row(new(ObsPluginManager.Catalog[1], null, ""));
        var manual = new Row(new(new("Manual fixture", "manual-fixture.dll", "", ""), null, "2.0"));
        panel._rows.Add(first); panel._rows.Add(missing); panel._rows.Add(manual);
        panel._pluginSet = ObsPluginSetStore.Observe(ObsPluginSetStore.Empty(), [first.Installation], DateTimeOffset.UtcNow);
        panel._setStore.Save(panel._pluginSet); panel.ApplySetToRows();
        void Require(bool value, string label) { if (!value) throw new InvalidOperationException(label); }
        Require(!first.InSet && !missing.InSet, "Automatic selection was not allowed.");
        panel.Width = 1150; panel.Height = 1000;
        panel.Measure(new Size(1150, 1000)); panel.Arrange(new Rect(0, 0, 1150, 1000)); panel.UpdateLayout();
        static Button FindToggle(DependencyObject item)
        {
            if (item is Button { Tag: "TogglePluginSet" } button) return button;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(item); i++)
            {
                try { return FindToggle(VisualTreeHelper.GetChild(item, i)); } catch (InvalidOperationException) { }
            }
            throw new InvalidOperationException("Per-card set button missing.");
        }
        var card = (ListBoxItem)panel._grid.ItemContainerGenerator.ContainerFromIndex(0);
        FindToggle(card).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(first.InSet && !missing.InSet && panel._setStore.Load().Plugins.Single().Restore, "Real card button did not add only its own plugin. Status: " + panel._status.Text);
        panel.TogglePluginInSet(missing); panel.TogglePluginInSet(manual);
        Require(panel._pluginSet.Plugins.Count(entry => entry.Restore) == 3 && !manual.HasOfficialSource, "Individual manual addition failed.");
        panel._installedOnly.IsChecked = false; panel._setOnly.IsChecked = true; panel._missingOnly.IsChecked = true; panel.FilterRows();
        Require(CollectionViewSource.GetDefaultView(panel._rows).Cast<Row>().Count() == 2, "Missing set filter failed.");
        panel.TogglePluginInSet(missing);
        Require(CollectionViewSource.GetDefaultView(panel._rows).Cast<Row>().Single() == manual, "Removing a set entry did not update the view.");
        Require(panel._pluginSet.Plugins.Any(entry => entry.Dll == missing.Installation.Definition.Dll), "Removing from set erased history.");
        var exported = Path.Combine(directory, "set.json");
        ObsPluginSetStore.Export(exported, panel._pluginSet);
        var imported = ObsPluginSetStore.Merge(ObsPluginSetStore.Empty(), ObsPluginSetStore.Read(exported));
        Require(imported.Plugins.Count == 3 && imported.Plugins.Count(entry => entry.Restore) == 2, "Export/import lost manual choices.");
        var extraKnown = new Row(new(ObsPluginManager.Catalog[2], "extra-fixture.dll", "3.0"));
        var extraUnknown = new Row(new(new("Extra custom", "extra-custom.dll", "", ""), "custom-fixture.dll", "4.0"));
        panel._rows.Add(extraKnown); panel._rows.Add(extraUnknown); panel.FilterRows(); panel.UpdateButtons();
        Require(panel._addAllInstalled.IsEnabled, "Bulk add button disabled for new installed plugins.");
        panel._addAllInstalled.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(extraKnown.InSet && extraUnknown.InSet && first.InSet && manual.InSet && !missing.InSet, "Bulk add did not preserve missing/manual selections or ignored hidden installed plugins.");
        var count = panel._pluginSet.Plugins.Count;
        panel.AddAllInstalledToSet();
        Require(panel._pluginSet.Plugins.Count == count && !panel._addAllInstalled.IsEnabled, "Bulk add duplicated entries or stayed enabled after all installed plugins were added.");
        Require(panel._setStore.Load().Plugins.Count(entry => entry.Restore) == 4, "Bulk addition was not persisted.");
        Require(panel._pluginFilters.Count == 4 && panel._pluginSetMenus.Count == 2, "Grouped plugin toolbar missing.");
        Require(panel._updateAll.Parent is WrapPanel { Parent: Grid listToolbar } && listToolbar.Children.Contains((UIElement)panel._pluginFilters[0].Parent), "Global update action is not beside the list filters.");
        panel._pluginFilters[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(panel._installedOnly.IsChecked == false && panel._setOnly.IsChecked == false && CollectionViewSource.GetDefaultView(panel._rows).Cast<Row>().Count() == panel._rows.Count, "All filter button failed.");
        panel._pluginFilters[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(panel._setOnly.IsChecked == true && CollectionViewSource.GetDefaultView(panel._rows).Cast<Row>().Count() == 4, "Set filter button failed.");
        panel.TogglePluginInSet(extraKnown);
        var menuItem = (MenuItem)panel._pluginSetMenus[0].ContextMenu!.Items[1];
        menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(extraKnown.InSet, "Grouped add-all menu did not forward the action.");
        panel._busy = true; panel.UpdateButtons();
        Require(panel._pluginFilters.All(button => !button.IsEnabled), "Filters stayed interactive while installing.");
        Require(!((MenuItem)panel._pluginSetMenus[0].ContextMenu!.Items[0]).IsEnabled, "Menu enabled state not synchronized.");
        File.WriteAllText(Path.Combine(directory, "result.txt"), "PASS: per-card selection; missing filter; export/import; bulk add; grouped action menu; filter buttons; busy states; history preservation. No network or OBS changes.");
    }
}
