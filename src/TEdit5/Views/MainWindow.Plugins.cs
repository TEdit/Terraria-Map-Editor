using TEdit.Editor.Session;
using TEdit.Editor.Edits;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using TEdit.Editor.Plugins;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;

namespace TEdit5.Views;

public partial class MainWindow
{
    partial void RegisterToolPlugins(Dictionary<string, Func<DocumentViewModel, Task>> actions);
    partial void RegisterMediaPlugins(Dictionary<string, Func<DocumentViewModel, Task>> actions);

    private void BuildPlugins(MenuItem plugins)
    {
        // Keys are stable even when two translated captions are identical.
        var actions = new Dictionary<string, Func<DocumentViewModel, Task>>
        {
            [nameof(Language.plugin_cleanseworld_menu)] = doc => EditAsync(doc, PluginEdits.CleanseAsync),
            [nameof(Language.plugin_playermap_menu)] = RenderPlayerMapAsync,
            [nameof(Language.plugin_removeallchests_menu)] = doc => RemoveChestsAsync(doc, false),
            [nameof(Language.plugin_removeunlockedchests_menu)] = doc => RemoveChestsAsync(doc, true),
            [nameof(Language.plugin_sandsettle_menu)] = doc => EditAsync(doc, PluginEdits.SettleAsync),
            [nameof(Language.plugin_spritedebugger_menu)] = doc => EditAsync(doc, PluginEdits.GenerateSpritesAsync),
            [nameof(Language.plugin_unlockallchests_menu)] = doc => EditAsync(doc, PluginEdits.UnlockAsync),
#if DEBUG
            [nameof(Language.plugin_textureexport_menu)] = ExportTexturesAsync,
#endif
        };
        RegisterToolPlugins(actions);
        RegisterMediaPlugins(actions);

        foreach (var key in new[] {
            nameof(Language.plugin_blockshuffle_title), nameof(Language.plugin_cleanseworld_menu),
            nameof(Language.plugin_housegen_menu), nameof(Language.plugin_pixelart_menu),
            nameof(Language.plugin_playermap_menu), nameof(Language.plugin_randomizer_menu),
            nameof(Language.plugin_removeallchests_menu), nameof(Language.plugin_removeunlockedchests_menu),
            nameof(Language.plugin_removetile_menu), nameof(Language.plugin_replay_title),
            nameof(Language.plugin_sandsettle_menu), nameof(Language.plugin_ore_title),
            nameof(Language.plugin_spritedebugger_menu),
#if DEBUG
            nameof(Language.plugin_textureexport_menu),
#endif
            nameof(Language.plugin_textstatue_menu), nameof(Language.plugin_unlockallchests_menu)
        })
        {
            var title = Language.ResourceManager.GetString(key, Language.Culture)!;
            var item = new MenuItem { Header = title };
            bool standalone = key == nameof(Language.plugin_pixelart_menu);
            actions.TryGetValue(key, out var action);
            bool Enabled() => action != null && Model.IsIdle &&
                (standalone || _current is { Paste: null });
            item.Click += async (_, _) =>
            {
                if (!Enabled()) return;
                await RunAsync(async () =>
                {
                    var doc = _current;
                    doc?.ToolSelection.FinishGesture();
                    using var operation = doc?.TryBeginOperation(title);
                    if (doc != null && operation == null) return;
                    await action!(doc!); // Pixel art can also start with no document.
                });
            };
            plugins.Items.Add(item);
            _actions.Add((item, Enabled));
        }
    }

    private async Task RemoveChestsAsync(DocumentViewModel doc, bool unlockedOnly)
    {
        var prompt = unlockedOnly ? Language.dialog_delete_all_unlocked_chests_prompt : Language.dialog_delete_all_chests_prompt;
        if (!await DialogService.ConfirmAsync(this, Language.dialog_delete_chests_title, prompt)) return;
        await EditAsync(doc, (d, token) => PluginEdits.RemoveChestsAsync(d, unlockedOnly, token));
    }

    private Task EditAsync(DocumentViewModel doc, Func<EditorSession, CancellationToken, Task> edit) =>
        RunPluginWorkAsync(doc.Operation!, token => PluginEdits.ApplyAsync(doc.Session, doc.Operation!, edit, token));

    private async Task RenderPlayerMapAsync(DocumentViewModel doc)
    {
        if (await PlatformHost.Current.TryRenderPlayerMapAsync(this, doc))
            return;

        var players = Path.Combine(Path.GetDirectoryName(WorldExplorerViewModel.DefaultWorldFolder())!, "Players");
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Language.dialog_select_player_file,
            SuggestedStartLocation = Directory.Exists(players) ? await StorageProvider.TryGetFolderFromPathAsync(players) : null,
            FileTypeFilter = [new FilePickerFileType(Language.player_editor_tooltip) { Patterns = ["*.plr"] }]
        });
        if (files.Count != 1 || files[0].TryGetLocalPath() is not { } player)
        {
            await DialogService.MessageAsync(this, Language.plugin_playermap_title, Language.plugin_playermap_no_file);
            return;
        }
        var folder = Path.Combine(Path.GetDirectoryName(player)!, Path.GetFileNameWithoutExtension(player));
        var target = Path.Combine(folder, PlayerMapFile.FileName(doc.World));
        if (File.Exists(target) && !await DialogService.ConfirmAsync(this, Language.plugin_pixelart_overwrite_existing, target)) return;
        Directory.CreateDirectory(folder);
        if (await RunPluginWorkAsync(Language.plugin_playermap_title,
                token => PlayerMapFile.BuildMapAsync(doc.World, folder, token)))
            await DialogService.MessageAsync(this, Language.plugin_playermap_title, Language.plugin_playermap_completed);
    }

#if DEBUG
    private async Task ExportTexturesAsync(DocumentViewModel doc)
    {
        if (!AppTextures.IsAvailable)
        {
            await DialogService.MessageAsync(this, Language.dialog_export_textures_title, Language.dialog_export_textures_not_loaded);
            return;
        }
        var folder = Path.GetFullPath("textures");
        int count = 0;
        if (await RunPluginWorkAsync(Language.dialog_export_textures_title,
                async token => count = await Task.Run(() => TextureExport.Write(folder, token), token)))
            await DialogService.MessageAsync(this, Language.dialog_export_textures_title,
                string.Format(Language.ResourceManager.GetString("dialog_export_textures_completed", Language.Culture)!, count, folder));
    }
#endif

    internal async Task<bool> RunPluginWorkAsync(string title, Func<CancellationToken, Task> work)
    {
        using var cancellation = new CancellationTokenSource();
        var cancel = new Button { Content = Language.common_cancel, HorizontalAlignment = HorizontalAlignment.Center };
        var window = new Window
        {
            Title = title, MinWidth = 320, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false,
            Content = new StackPanel
            {
                Margin = new Avalonia.Thickness(16), Spacing = 12,
                Children = { new ProgressBar { IsIndeterminate = true }, cancel }
            }
        };
        bool running = true;
        cancel.Click += (_, _) => window.Close();
        window.Closing += (_, e) =>
        {
            if (!running) return;
            e.Cancel = true;
            cancel.IsEnabled = false;
            cancellation.Cancel();
        };
        var closed = window.ShowDialog(this);
        try
        {
            await work(cancellation.Token);
            return true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { return false; }
        finally
        {
            running = false;
            window.Close();
            await closed;
        }
    }
}
