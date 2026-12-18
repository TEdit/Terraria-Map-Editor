using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.Views.Tools;

namespace TEdit5.Views;

/// <summary>
/// Android counterparts for excluded desktop <see cref="MainWindow"/> partials
/// (<c>MainWindow.Placement.cs</c>, <c>MainWindow.Update.cs</c>, <c>MainWindow.Language.cs</c>),
/// plus runtime pruning of desktop-only menu commands.
/// </summary>
public partial class MainWindow
{
#pragma warning disable CS0649 // Read by MainWindow.axaml.cs CheckForUpdates handler; UpdateBadge stays hidden on mobile.
    private PortableRelease? _portableUpdate;
#pragma warning restore CS0649

    internal void RestorePlacement(EditorPreferences preferences) { }

    private void ApplyBackdrop() { }

    internal void SetUpdateAvailable(bool visible)
    {
        UpdateBadge.IsVisible = false;
    }

    internal void ShowPortableUpdate(PortableRelease release) { }

    internal void ShowUpdateNotice(string message, Action? onClick = null) { }

    internal Task RestartForUpdateAsync(Action scheduleRestart) => Task.CompletedTask;

    internal Task OfferLanguageRestartAsync(string label) =>
        DialogService.MessageAsync(
            this,
            Language.dialog_language_restart_title,
            string.Format(Language.dialog_language_restart_prompt, label));

    /// <summary>Hides desktop-only menu entries (updates, exit, web tile export) on mobile.</summary>
    internal void RemoveDesktopCommands()
    {
        UpdateBadge.IsVisible = false;

        string[] removed =
        [
            Language.menu_file_update,
            Language.menu_file_exit,
            Language.menu_file_export_map_tiles,
            Language.menu_edit_export_map_tiles
        ];

        void PruneItems(ItemCollection items)
        {
            foreach (var item in items.OfType<MenuItem>().ToArray())
            {
                if (item.Header is string label && removed.Contains(label))
                    items.Remove(item);
                else
                    PruneItems(item.Items);
            }

            // Trim trailing/duplicate separators created by removed items.
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (items[i] is Separator && (i == items.Count - 1 || i == 0 || items[i - 1] is Separator))
                    items.RemoveAt(i);
            }
        }

        PruneItems(MainMenu.Items);

        foreach (var strip in this.GetLogicalDescendants().OfType<ContextStripView>())
            PruneFlyouts(strip, removed);
    }

    private static void PruneFlyouts(Control root, string[] removed)
    {
        foreach (var button in root.GetLogicalDescendants().OfType<Button>())
        {
            if (button.Flyout is MenuFlyout flyout)
            {
                foreach (var item in flyout.Items.OfType<MenuItem>().ToArray())
                {
                    if (item.Header is string label && removed.Contains(label))
                        flyout.Items.Remove(item);
                }
                for (int i = flyout.Items.Count - 1; i >= 0; i--)
                {
                    if (flyout.Items[i] is Separator &&
                        (i == flyout.Items.Count - 1 || i == 0 || flyout.Items[i - 1] is Separator))
                        flyout.Items.RemoveAt(i);
                }
            }
        }
    }
}
