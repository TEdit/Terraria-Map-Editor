using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using TEdit.Properties;
using TEdit5.Platform;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class MainWindow
{
#pragma warning disable CS0649 // Read by the shared update button, which stays hidden in the browser.
    private PortableRelease? _portableUpdate;
#pragma warning restore CS0649

    private void SetUpdateAvailable(bool visible) { }
    private void ApplyBackdrop() { }

    /// <summary>Removes commands that need an installed app, a native window or a folder outside the page.</summary>
    internal void RemoveDesktopCommands()
    {
        string[] removed = [Language.menu_file_update, Language.menu_file_exit, Language.menu_file_export_map_tiles,
            Language.menu_edit_export_map_tiles];
        Remove(MainMenu.Items);

        void Remove(ItemCollection items)
        {
            foreach (var item in items.OfType<MenuItem>().ToArray())
            {
                if (item.Header is string label && removed.Contains(label)) items.Remove(item);
                else Remove(item.Items);
            }
        }
    }

    internal async Task OfferLanguageRestartAsync(string label)
    {
        Page.SetLanguage(Model.Preferences.Language ?? "");
        if (!Model.IsIdle || Model.SelectedDocument?.Paste != null) return;
        if (!await DialogService.ConfirmAsync(this, Language.dialog_language_restart_title,
                string.Format(Language.dialog_language_restart_prompt, label))) return;
        if (!await CanReplaceAsync() || !await SidebarView.ConfirmDiscardAsync(this)) return;
        await BrowserFiles.SyncAsync();
        Page.Reload();
    }
}
