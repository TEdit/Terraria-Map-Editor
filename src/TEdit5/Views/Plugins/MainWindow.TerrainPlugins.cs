using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.Views.Plugins;

namespace TEdit5.Views;

public partial class MainWindow
{
    private HouseGeneratorWindow? _houseGenerator;

    partial void RegisterToolPlugins(Dictionary<string, Func<DocumentViewModel, Task>> actions)
    {
        actions[nameof(Language.plugin_blockshuffle_title)] = doc => TerrainDialogs.ShuffleAsync(this, doc);
        actions[nameof(Language.plugin_randomizer_menu)] = doc => TerrainDialogs.RandomizeAsync(this, doc);
        actions[nameof(Language.plugin_ore_title)] = doc => TerrainDialogs.GenerateOreAsync(this, doc);
        actions[nameof(Language.plugin_removetile_menu)] = doc => TerrainDialogs.RemoveAsync(this, doc);
        actions[nameof(Language.plugin_textstatue_menu)] = doc => StatueDialog.ShowAsync(this, doc);
        actions[nameof(Language.plugin_housegen_menu)] = doc =>
        {
            doc.OpenPanel(SidebarTab.Clipboard);
            _houseGenerator ??= new HouseGeneratorWindow(() => Model.CanEdit ? _current : null);
            if (!_houseGenerator.IsVisible) _houseGenerator.Show(this);
            _houseGenerator.Activate();
            return Task.CompletedTask;
        };
    }
}
