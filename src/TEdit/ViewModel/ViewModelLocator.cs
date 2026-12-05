using System.Threading;
using TEdit.Configuration;
using TEdit.Editor.Plugins;
using TEdit.Editor.Tools;

namespace TEdit.ViewModel;

public static class ViewModelLocator
{
    static ViewModelLocator()
    {
        _worldViewModel = CreateWorldViewModel();
    }

    private static WorldViewModel _worldViewModel;
    public static WorldViewModel WorldViewModel
    {
        get
        {
            if (_worldViewModel != null) return _worldViewModel;

            WorldViewModel temp = CreateWorldViewModel();
            Interlocked.CompareExchange(ref _worldViewModel, temp, null);
            return _worldViewModel;
        }
    }

    public static BestiaryViewModel GetBestiaryViewModel() => new BestiaryViewModel();
    public static BannerViewModel GetBannerViewModel() => new BannerViewModel();
    public static CreativePowersViewModel GetCreativePowersViewModel() => new CreativePowersViewModel();

    // Singleton instances for sidebar viewmodels that need to persist state
    private static FilterSidebarViewModel? _filterSidebarViewModel;
    private static FindSidebarViewModel? _findSidebarViewModel;
    private static ScriptingSidebarViewModel? _scriptingSidebarViewModel;
    private static PlayerEditorViewModel? _playerEditorViewModel;

    public static PlayerEditorViewModel PlayerEditorViewModel
    {
        get
        {
            _playerEditorViewModel ??= new PlayerEditorViewModel();
            return _playerEditorViewModel;
        }
    }

    public static FilterSidebarViewModel GetFilterSidebarViewModel()
    {
        _filterSidebarViewModel ??= new FilterSidebarViewModel(WorldViewModel);
        return _filterSidebarViewModel;
    }

    public static FindSidebarViewModel GetFindSidebarViewModel()
    {
        _findSidebarViewModel ??= new FindSidebarViewModel(WorldViewModel);
        return _findSidebarViewModel;
    }

    public static ScriptingSidebarViewModel GetScriptingSidebarViewModel()
    {
        _scriptingSidebarViewModel ??= new ScriptingSidebarViewModel(WorldViewModel);
        return _scriptingSidebarViewModel;
    }

    public static NbtExplorerViewModel GetNbtExplorerViewModel() => WorldViewModel.NbtExplorer;

    private static WorldViewModel CreateWorldViewModel()
    {
        var wvm = new WorldViewModel();
        var paintTools = UserSettingsService.Current.PaintTools;
        paintTools?.Brush?.Restore(wvm.Brush);
        paintTools?.Paint?.Restore(wvm.TilePicker, wvm.MaskSettings);
        wvm.Tools.Add(new PasteTool(wvm));
        var defaultTool = new ArrowTool(wvm);
        wvm.Tools.Add(defaultTool);
        wvm.Tools.Add(new SelectionTool(wvm));
        wvm.Tools.Add(new PickerTool(wvm));
        var pencil = new PencilTool(wvm);
        var brush = new BrushTool(wvm);
        wvm.Tools.Add(pencil);
        wvm.Tools.Add(brush);
        paintTools?.RestoreWireRouting(pencil, brush);
        wvm.Tools.Add(new HammerAreaTool(wvm));
        //wvm.Tools.Add(new BiomeTool(wvm));
        wvm.Tools.Add(new FillTool(wvm));
        wvm.Tools.Add(new PointTool(wvm));
        //wvm.Tools.Add(new SpriteTool(wvm));
        wvm.Tools.Add(new SpriteTool2(wvm));
        wvm.Tools.Add(new MorphTool(wvm));
        wvm.ActiveTool = defaultTool;
        defaultTool.IsActive = true;

        //Sorted by Plugin-Name
        wvm.Plugins.Add(new BlockShufflePlugin(wvm));
        wvm.Plugins.Add(new CleanseWorldPlugin(wvm));
        wvm.Plugins.Add(new HouseGenPlugin(wvm));
        wvm.Plugins.Add(new ImageToPixelartEditor(wvm));
        wvm.Plugins.Add(new PlayerMapRenderer(wvm));
        wvm.Plugins.Add(new RandomizerPlugin(wvm));
        wvm.Plugins.Add(new RemoveAllChestsPlugin(wvm));
        wvm.Plugins.Add(new RemoveAllUnlockedChestsPlugin(wvm));
        wvm.Plugins.Add(new RemoveTileWithPlugin(wvm));
        wvm.Plugins.Add(new ReplayPlugin(wvm));

        wvm.Plugins.Add(new SandSettlePlugin(wvm));
        wvm.Plugins.Add(new SimpleOreGeneratorPlugin(wvm));
        wvm.Plugins.Add(new SpriteDebuggerPlugin(wvm));
#if DEBUG
        wvm.Plugins.Add(new TextureExportDebugPlugin(wvm));
#endif
        wvm.Plugins.Add(new TextStatuePlugin(wvm));
        wvm.Plugins.Add(new UnlockAllChestsPlugin(wvm));

        return wvm;
    }
}
