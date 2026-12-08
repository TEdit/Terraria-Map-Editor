using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;
using System.Windows;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Terraria;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Plugins;
using TEdit.Editor.Tools;
using TEdit.Editor.Undo;
using TEdit.Framework.Events;
using TEdit.Geometry;
using TEdit.Helper;
using TEdit.Configuration;
using TEdit.UI.Xaml.Dialog;

namespace TEdit.ViewModel;

public partial class WorldViewModel
{



    private IObservable<bool> CanSwapTileTargetAndMask => this.WhenAnyValue(
        vm => vm.TilePicker.PaintMode, vm => vm.TilePicker.IsEraser,
        vm => vm.TilePicker.Tile, vm => vm.MaskSettings.TileMaskMode, vm => vm.MaskSettings.TileMaskValue)
        .Select(_ => TilePicker.CanSwapTargetAndMask(MaskSettings, wall: false));

    private IObservable<bool> CanSwapWallTargetAndMask => this.WhenAnyValue(
        vm => vm.TilePicker.PaintMode, vm => vm.TilePicker.IsEraser,
        vm => vm.TilePicker.Wall, vm => vm.MaskSettings.WallMaskMode, vm => vm.MaskSettings.WallMaskValue)
        .Select(_ => TilePicker.CanSwapTargetAndMask(MaskSettings, wall: true));

    [ReactiveCommand(CanExecute = nameof(CanSwapTileTargetAndMask))]
    private void SwapTileTargetAndMask() => TilePicker.TrySwapTargetAndMask(MaskSettings, wall: false);

    [ReactiveCommand(CanExecute = nameof(CanSwapWallTargetAndMask))]
    private void SwapWallTargetAndMask() => TilePicker.TrySwapTargetAndMask(MaskSettings, wall: true);

    public event EventHandler<EventArgs<bool>> RequestZoomEvent;
    public event EventHandler<EventArgs<bool>> RequestPanEvent;
    public event EventHandler<ScrollEventArgs> RequestScrollEvent;

    protected virtual void OnRequestZoom(object sender, EventArgs<bool> e)
    {
        RequestZoomEvent?.Invoke(sender, e);
    }

    protected virtual void OnRequestPan(object sender, EventArgs<bool> e)
    {
        RequestPanEvent?.Invoke(sender, e);
    }

    protected virtual void OnRequestScroll(object sender, ScrollEventArgs e)
    {
        RequestScrollEvent?.Invoke(sender, e);
    }

    [ReactiveCommand]
    private void ClearSpriteSelection()
    {
        SpriteFilter = string.Empty;
        SelectedSpriteSheet = null;
        SpriteStylesView.Refresh();
    }

    [ReactiveCommand]
    private void RequestPan(bool value) => OnRequestPan(this, new EventArgs<bool>(value));

    [ReactiveCommand]
    private void RequestZoom(bool value) => OnRequestZoom(this, new EventArgs<bool>(value));

    [ReactiveCommand]
    private void RequestScroll(ScrollEventArgs args) => OnRequestScroll(this, new ScrollEventArgs(args.Direction, args.Amount));

    [ReactiveCommand]
    private void NpcAdd(int npcId)
    {
        using var operation = BeginWorldOperation("NpcAdd");
        if (operation == null) return;
        if (CurrentWorld == null || !WorldConfiguration.NpcNames.ContainsKey(npcId))
            return;

        string name = WorldConfiguration.NpcNames[npcId];
        if (CurrentWorld.NPCs.Any(n => n.SpriteId == npcId))
            return;

        var spawn = new Vector2Int32(CurrentWorld.SpawnX, CurrentWorld.SpawnY);
        var npc = new NPC
        {
            Home = spawn,
            IsHomeless = true,
            DisplayName = name,
            Name = name,
            Position = new Vector2FloatObservable(spawn.X * 16, spawn.Y * 16),
            SpriteId = npcId
        };
        CurrentWorld.NPCs.Add(npc);
        Points.Add(new PointItem(name, WorldConfiguration.NpcById.TryGetValue(npcId, out var addedNpc) ? addedNpc.LocalizedName : name));

        var listItem = AllNpcs.FirstOrDefault(i => i.SpriteId == npcId);
        if (listItem != null)
            listItem.WorldNpc = npc;

        AllNpcsView.Refresh();
        ActivateNpcPointTool(name);
    }

    [ReactiveCommand]
    private void NpcRemove(object parameter)
    {
        using var operation = BeginWorldOperation("NpcRemove");
        if (operation == null) return;
        if (CurrentWorld == null)
            return;

        NPC npc;
        if (parameter is NpcListItem listItem)
        {
            // Remove the specific NPC instance bound to this list item
            npc = listItem.WorldNpc;
        }
        else if (parameter is int npcId)
        {
            // Legacy: remove first NPC of this type
            npc = CurrentWorld.NPCs.FirstOrDefault(n => n.SpriteId == npcId);
        }
        else
        {
            return;
        }

        if (npc == null)
            return;

        CurrentWorld.NPCs.Remove(npc);
        var removedPoint = Points.FirstOrDefault(p => p.Name == npc.Name);
        if (removedPoint != null)
            Points.Remove(removedPoint);

        RefreshAllNpcs();
    }

    [ReactiveCommand]
    private void NpcSelect(NpcListItem item)
    {
        if (item?.IsOnMap == true)
        {
            ActivateNpcPointTool(item.WorldNpc.Name);
        }
    }

    [ReactiveCommand]
    private void NpcGoTo(NpcListItem item)
    {
        if (item?.IsOnMap != true) return;

        int tileX = (int)(item.WorldNpc.Position.X / 16);
        int tileY = (int)(item.WorldNpc.Position.Y / 16);
        ZoomFocus?.Invoke(tileX, tileY);
    }

    private void ActivateNpcPointTool(string npcName)
    {
        var pointTool = Tools.FirstOrDefault(t => t is PointTool);
        if (pointTool != null)
        {
            SetActiveTool(pointTool);
            SelectedPoint = npcName;
        }
    }

    [ReactiveCommand]
    private void SaveSign(bool save) => ExecuteSaveSign(save);

    [ReactiveCommand]
    private void SaveXmas(bool save) => SaveXmasTree(save);

    [ReactiveCommand]
    private void SaveTileEntity(bool save) => ExecuteSaveTileEntity(save);

    [ReactiveCommand]
    private Task ImportBestiary() => ImportKillsAndBestiaryAsync();

    private void ExecuteSaveTileEntity(bool save)
    {
        using var operation = BeginWorldOperation("ExecuteSaveTileEntity");
        if (operation == null) return;
        if (save)
        {
            if (SelectedTileEntity != null)
            {
                if (SelectedTileEntity.NetId != 0 && SelectedTileEntity.StackSize == 0) { SelectedTileEntity.StackSize = 1; }
                foreach (var item in SelectedTileEntity.Items)
                {
                    if (item.Id != 0 && item.StackSize == 0)
                    {
                        item.StackSize = 1;
                    }
                }
                foreach (var item in SelectedTileEntity.Dyes)
                {
                    if (item.Id != 0 && item.StackSize == 0)
                    {
                        item.StackSize = 1;
                    }
                }
                TileEntity.PlaceEntity(SelectedTileEntity, this.CurrentWorld);
            }
        }
        else
        {
            SelectedSpecialTile = -1;
        }
    }

    private void SaveXmasTree(bool save)
    {
        using var operation = BeginWorldOperation("SaveXmasTree");
        if (operation == null) return;
        if (save)
        {
            if (SelectedXmas != null)
            {
                int tree = SelectedXmasStar;
                tree += (SelectedXmasGarland << 3);
                tree += (SelectedXmasBulb << 6);
                tree += (SelectedXmasLight << 10);
                CurrentWorld.Tiles[SelectedXmas.X, SelectedXmas.Y].V = (short)tree;
            }
        }
        else
        {
            SelectedSpecialTile = -1;
        }
    }

    private void ExecuteSaveSign(bool save)
    {
        using var operation = BeginWorldOperation("ExecuteSaveSign");
        if (operation == null) return;
        if (save)
        {
            if (SelectedSign != null)
            {
                var worldSign = CurrentWorld.GetSignAtTile(SelectedSign.X, SelectedSign.Y);
                if (worldSign != null)
                {
                    worldSign.Text = SelectedSign.Text;
                }
            }
        }
        else
        {
            SelectedSign = null;
            SelectedSpecialTile = -1;
        }
    }

    [ReactiveCommand]
    private void SaveChest(bool save)
    {
        using var operation = BeginWorldOperation("SaveChest");
        if (operation == null) return;
        if (save)
        {
            if (SelectedChest != null)
            {
                var worldChest = CurrentWorld.GetChestAtTile(SelectedChest.X, SelectedChest.Y);
                if (worldChest != null)
                {
                    int index = CurrentWorld.Chests.IndexOf(worldChest);
                    CurrentWorld.Chests[index] = SelectedChest.Copy();
                }
                //SelectedChest = null;
            }
        }
        else
        {
            SelectedChest = null;
            SelectedSpecialTile = -1;
        }
    }

    [ReactiveCommand]
    private async Task Update()
    {
        try
        {
            var updateService = new Services.UpdateService(UserSettingsService.Current.UpdateChannel);

            if (!updateService.IsInstalled)
            {
                // Not a Velopack install (portable zip user) — open download page
                var process = new System.Diagnostics.ProcessStartInfo("https://github.com/TEdit/Terraria-Map-Editor/releases");
                process.UseShellExecute = true;
                System.Diagnostics.Process.Start(process);
                return;
            }

            App.SnackbarService.ShowInfo(
                Properties.Language.update_checking,
                Properties.Language.update_title);

            bool downloaded = await updateService.CheckAndDownloadAsync();
            if (downloaded)
            {
                IsUpdateAvailable = true;
                var result = await App.DialogService.ShowMessageAsync(
                    Properties.Language.update_restart_prompt,
                    Properties.Language.update_title,
                    UI.Xaml.Dialog.DialogButton.YesNo,
                    UI.Xaml.Dialog.DialogImage.Question);

                if (result == UI.Xaml.Dialog.DialogResponse.Yes)
                {
                    updateService.ApplyAndRestart();
                }
            }
            else
            {
                App.SnackbarService.ShowSuccess(
                    Properties.Language.update_up_to_date,
                    Properties.Language.update_title);
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
            App.SnackbarService.ShowWarning(
                Properties.Language.update_check_failed,
                Properties.Language.update_title);
        }
    }

    [ReactiveCommand]
    private async Task RunPlugin(IPlugin plugin)
    {
        using var operation = BeginWorldOperation("Plugin");
        if (operation == null) return;
        await plugin.ExecuteAsync();
    }

    // Command wrappers for methods defined in other files
    [ReactiveCommand]
    private void Open() => OpenWorld();

    [ReactiveCommand]
    private Task Save() => SaveWorldAsync();

    [ReactiveCommand]
    private Task SaveAs() => SaveWorldAsAsync();

    [ReactiveCommand]
    private Task SaveAsVersion() => SaveWorldAsVersionAsync();

    [ReactiveCommand]
    private Task Reload() => ReloadWorldAsync();

    [ReactiveCommand]
    private void Copy() => EditCopy();

    [ReactiveCommand]
    private void Cut() => EditCut();

    [ReactiveCommand]
    private void Paste() => EditPaste();

    [ReactiveCommand]
    private void Delete() => EditDelete();

    [ReactiveCommand]
    private Task Crop() => CropWorldAsync();

    [ReactiveCommand]
    private Task Expand() => ExpandWorld();

    [ReactiveCommand]
    private Task Redo() => ReplayUndoHistory("Redo", offset: 1);

    [ReactiveCommand]
    private Task Undo() => ReplayUndoHistory("Undo", offset: -1);

    [ReactiveCommand]
    private Task NavigateUndoHistory(int position) => ReplayUndoHistory("History", position: position);

    private async Task ReplayUndoHistory(string name, int? position = null, int offset = 0)
    {
        var undo = UndoManager;
        var world = CurrentWorld;
        if (undo == null || world == null) return;

        var target = position ?? (undo.CurrentIndex + offset);
        if (target < 0 || target > undo.History.Count || target == undo.CurrentIndex) return;

        using var operation = BeginWorldOperation(name);
        if (operation == null) return;

        var changed = new HashSet<Vector2Int32>();
        try
        {
            while (undo.CurrentIndex != target)
            {
                var previous = undo.CurrentIndex;
                var tiles = previous < target ? await undo.RedoAsync(world) : await undo.UndoAsync(world);
                changed.UnionWith(tiles);
                if (undo.CurrentIndex == previous)
                    break;
            }
        }
        finally
        {
            if (changed.Count > 0)
            {
                var tiles = changed.ToArray();
                UpdateRenderPixels(tiles);
                _renderBlender?.UpdateTiles(tiles);
            }
        }
    }

    private bool CanCopy()
    {
        return _selection.IsActive;
    }

    private bool CanCut()
    {
        return _selection.IsActive;
    }

    private bool CanPaste()
    {
        return Clipboard != null && _clipboard.Buffer != null;
    }

    [ReactiveCommand]
    private void CloseApplication() => Application.Current.MainWindow?.Close();

    [ReactiveCommand]
    private void SetTool(ITool tool) => SetActiveTool(tool);

    [ReactiveCommand]
    private async Task SetLanguage(LanguageSelection language)
    {
        CurrentLanguage = language;
        UserSettingsService.Current.Language = language;

        var result = await App.DialogService.ShowMessageAsync(
            string.Format(Properties.Language.dialog_language_restart_prompt, SettingEnumValueConverter.GetLocalizedName(language)),
            Properties.Language.dialog_language_restart_title,
            DialogButton.YesNo,
            DialogImage.Question);

        if (result == DialogResponse.Yes)
        {
            System.Windows.Forms.Application.Restart();
            System.Windows.Application.Current.Shutdown();
        }
    }

    private LanguageSelection _currentLanguage;

    public LanguageSelection CurrentLanguage
    {
        get { return _currentLanguage; }
        set
        {
            this.RaiseAndSetIfChanged(ref _currentLanguage, value);
            UpdateRenderWorld();
        }
    }

    // Chest Commands

    [ReactiveCommand]
    private void CopyChestItem(object container) => CopyChestItems(container);

    [ReactiveCommand]
    private void PasteChestItem(object parameter) => PasteChestItems(parameter);

    [ReactiveCommand]
    private void ChestItemSetToMaxStack(object container) => ChestItemMaxStack(container);

    [ReactiveCommand]
    private void ClearChest()
    {
        if (SelectedChest == null) return;

        foreach (var item in SelectedChest.Items)
        {
            item.NetId = 0;
            item.StackSize = 0;
            item.Prefix = 0;
            item.ModName = null;
            item.ModItemName = null;
            item.ModItemData = null;
            item.ModGlobalData = null;
            item.ModPrefixMod = null;
            item.ModPrefixName = null;
        }
    }

    internal static Item ItemClipboard { get; set; }

    private void CopyChestItems(object container)
    {
        if (container is Item item)
        {
            CopyChestItem(item);
        }
        else if (container is TileEntity te)
        {
            if ((te.EntityType == TileEntityType.ItemFrame ||
                 te.EntityType == TileEntityType.WeaponRack ||
                 te.EntityType == TileEntityType.FoodPlatter ||
                 te.EntityType == TileEntityType.DeadCellsDisplayJar) &&
                (te.StackSize > 0 || te.IsModItem))
            {
                CopyChestItem(te.ToItem());
            }
        }
    }

    private void CopyChestItem(Item item)
    {
        ItemClipboard = item?.Copy();
    }

    private void PasteChestItems(object parameter)
    {
        if (parameter is System.Collections.IList selectedItems)
        {
            foreach (var obj in selectedItems)
            {
                if (obj is Item item)
                {
                    PasteChestItem(item);
                }
            }
        }
        else if (parameter is Item item)
        {
            PasteChestItem(item);
        }
        else if (parameter is TileEntity te)
        {
            if (te.EntityType == TileEntityType.ItemFrame ||
                te.EntityType == TileEntityType.WeaponRack ||
                te.EntityType == TileEntityType.FoodPlatter ||
                te.EntityType == TileEntityType.DeadCellsDisplayJar)
            {
                if (ItemClipboard != null)
                {
                    te.FromItem(ItemClipboard);
                }
                else
                {
                    te.NetId = 0;
                    te.Prefix = 0;
                    te.StackSize = 0;
                }
            }
        }
    }

    private void PasteChestItem(Item item)
    {
        if (ItemClipboard != null)
        {
            item.NetId = ItemClipboard.NetId;
            item.Prefix = ItemClipboard.Prefix;
            item.StackSize = ItemClipboard.StackSize;
            item.ModName = ItemClipboard.ModName;
            item.ModItemName = ItemClipboard.ModItemName;
            item.ModPrefixMod = ItemClipboard.ModPrefixMod;
            item.ModPrefixName = ItemClipboard.ModPrefixName;
            item.ModItemData = ItemClipboard.ModItemData;
            item.ModGlobalData = ItemClipboard.ModGlobalData;
        }
        else
        {
            item.NetId = 0;
        }
    }

    private void ChestItemMaxStack(object container)
    {
        if (container == null) return;

        if (container is System.Collections.IList selectedItems)
        {
            foreach (var obj in selectedItems)
            {
                if (obj is Item listItem)
                    SetItemMaxStack(listItem);
            }
        }
        else if (container is Item item)
        {
            SetItemMaxStack(item);
        }
        else if (container is TileEntity te &&
                 (te.EntityType == TileEntityType.ItemFrame ||
                  te.EntityType == TileEntityType.WeaponRack ||
                  te.EntityType == TileEntityType.FoodPlatter ||
                  te.EntityType == TileEntityType.DeadCellsDisplayJar))
        {
            var teItem = te.ToItem();
            SetItemMaxStack(teItem);
            te.StackSize = (short)teItem.StackSize;
        }
    }

    private static void SetItemMaxStack(Item item)
    {
        if (WorldConfiguration.ItemLookupTable.TryGetValue(item.NetId, out var props) && props.MaxStackSize > 0)
        {
            item.StackSize = props.MaxStackSize;
        }
        else
        {
            item.StackSize = 9999;
        }
    }

    #region Paste Layer

    [ReactiveCommand]
    private void PasteAccept()
    {
        using var operation = BeginWorldOperation("PasteAccept");
        if (operation == null) return;
        if (ActiveTool is TEdit.Editor.Tools.PasteTool pt && pt.IsFloatingPaste)
            pt.AcceptPaste();
    }

    [ReactiveCommand]
    private void PasteCancel()
    {
        using var operation = BeginWorldOperation("PasteCancel");
        if (operation == null) return;
        if (ActiveTool is TEdit.Editor.Tools.PasteTool pt && pt.IsFloatingPaste)
        {
            pt.CancelPaste();
            Clipboard.Buffer = null;
            var arrowTool = Tools.FirstOrDefault(t => t.Name == "Arrow");
            if (arrowTool != null) SetActiveTool(arrowTool);
        }
    }

    [ReactiveCommand]
    private void PasteRotateCW()
    {
        using var operation = BeginWorldOperation("PasteRotateCW");
        if (operation == null) return;
        if (ActiveTool is TEdit.Editor.Tools.PasteTool pt && pt.IsFloatingPaste)
            pt.RotateCW();
    }

    [ReactiveCommand]
    private void PasteRotateCCW()
    {
        using var operation = BeginWorldOperation("PasteRotateCCW");
        if (operation == null) return;
        if (ActiveTool is TEdit.Editor.Tools.PasteTool pt && pt.IsFloatingPaste)
            pt.RotateCCW();
    }

    [ReactiveCommand]
    private void PasteFlipH()
    {
        using var operation = BeginWorldOperation("PasteFlipH");
        if (operation == null) return;
        if (ActiveTool is TEdit.Editor.Tools.PasteTool pt && pt.IsFloatingPaste)
            pt.FlipH();
    }

    [ReactiveCommand]
    private void PasteFlipV()
    {
        using var operation = BeginWorldOperation("PasteFlipV");
        if (operation == null) return;
        if (ActiveTool is TEdit.Editor.Tools.PasteTool pt && pt.IsFloatingPaste)
            pt.FlipV();
    }

    #endregion

    #region Clipboard

    [ReactiveCommand]
    private void ClipboardSetActive(ClipboardBufferPreview item) => ActivateBuffer(item);

    [ReactiveCommand]
    private void RemoveSchematic(ClipboardBufferPreview buffer) => _clipboard?.Remove(buffer);

    [ReactiveCommand]
    private Task ExportSchematic(ClipboardBufferPreview buffer) => ExportSchematicAsync(buffer);

    [ReactiveCommand]
    private Task ImportSchematic(bool isFalseColor) => ImportSchematicAsync(isFalseColor);

    [ReactiveCommand]
    private void EmptyClipboard() => _clipboard?.ClearBuffers();

    [ReactiveCommand]
    private void ClipboardFlipX(ClipboardBufferPreview buffer)
    {
        _clipboard.FlipX(buffer);
        this.PreviewChange();
    }

    [ReactiveCommand]
    private void ClipboardFlipY(ClipboardBufferPreview buffer)
    {
        _clipboard.FlipY(buffer);
        this.PreviewChange();
    }

    [ReactiveCommand]
    private void ClipboardRotate(ClipboardBufferPreview buffer)
    {
        _clipboard.Rotate(buffer);
        this.PreviewChange();
    }

    private void ActivateBuffer(ClipboardBufferPreview item)
    {
        _clipboard.Buffer = item;
        EditPaste();
    }

    private async Task ImportKillsAndBestiaryAsync()
    {
        using var operation = BeginWorldOperation("Import bestiary");
        if (operation == null) return;
        if (CurrentWorld == null) return;

        var confirmResult = await App.DialogService.ShowMessageAsync(
            Properties.Language.dialog_load_bestiary_prompt,
            Properties.Language.dialog_load_bestiary_title,
            DialogButton.YesNo,
            DialogImage.Question);

        if (confirmResult != DialogResponse.Yes)
            return;

        var ofd = new OpenFileDialog();
        ofd.Filter = "Terraria World File|*.wld";
        ofd.DefaultExt = "Terraria World File| *.wld";
        ofd.Title = Properties.Language.dialog_import_bestiary;
        ofd.InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\Terraria\Schematics");
        if (!Directory.Exists(ofd.InitialDirectory))
            Directory.CreateDirectory(ofd.InitialDirectory);
        ofd.Multiselect = false;
        if ((bool)ofd.ShowDialog())
        {
            var world = CurrentWorld;

            // make a backup
            var bestiary = world.Bestiary.Copy(CurrentWorld.Version);
            var killTally = world.KilledMobs.ToArray();
            try
            {
                World.ImportKillsAndBestiary(world, ofd.FileName);
                TallyCount = KillTally.LoadTally(CurrentWorld);
            }
            catch (Exception ex)
            {
                ErrorLogging.LogException(ex);
                world.Bestiary = bestiary;
                world.KilledMobs.Clear();
                world.KilledMobs.AddRange(killTally);
                await App.DialogService.ShowMessageAsync(
                    string.Format(Properties.Language.dialog_import_bestiary_error, ofd.FileName, ex.Message),
                    Properties.Language.dialog_import_error_title,
                    DialogButton.OK,
                    DialogImage.Error);
            }
        }
    }

    private async Task ImportSchematicAsync(bool isFalseColor)
    {
        var ofd = new OpenFileDialog
        {
            Filter = "TEdit Schematic File|*.TEditSch|Png Image (Real TileColor)|*.png|Bitmap Image (Real TileColor)|*.bmp",
            DefaultExt = "TEdit Schematic File|*.TEditSch",
            Title = Properties.Language.dialog_import_schematic,
            InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\Terraria\Schematics"),
            Multiselect = true
        };

        if (!Directory.Exists(ofd.InitialDirectory))
            Directory.CreateDirectory(ofd.InitialDirectory);

        if ((bool)ofd.ShowDialog())
        {
            foreach (var file in ofd.FileNames)
            {
                try
                {
                    _clipboard.Import(file, this.CurrentWorld?.TwldData);
                }
                catch (Exception ex)
                {
                    ErrorLogging.LogException(ex);
                    await App.DialogService.ShowExceptionAsync(ex.Message);
                }
            }
        }
    }

    private async Task ExportSchematicAsync(ClipboardBufferPreview buffer)
    {
        var sfd = new SaveFileDialog();
        sfd.Filter = "TEdit Schematic File|*.TEditSch|Png Image (Real TileColor)|*.png";
        sfd.Title = Properties.Language.dialog_export_schematic;
        sfd.InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\Terraria\Schematics");
        if (!Directory.Exists(sfd.InitialDirectory))
            Directory.CreateDirectory(sfd.InitialDirectory);

        if ((bool)sfd.ShowDialog())
        {
            try
            {
                buffer.Buffer.Save(sfd.FileName, this.CurrentWorld?.Version ?? WorldConfiguration.CompatibleVersion, this.CurrentWorld?.TwldData);
            }
            catch (Exception ex)
            {
                ErrorLogging.LogException(ex);
                await App.DialogService.ShowExceptionAsync(ex.Message);
            }
        }
    }

    #endregion

    #region Selection

    [ReactiveCommand]
    private void Deselect() => ClearSelection();

    internal void ClearSelection() => ChangeSelection(() => Selection.IsActive = false);

    internal void SelectEntireWorld() => ChangeSelection(() => Selection.SetRectangle(
        new Vector2Int32(0, 0), new Vector2Int32(CurrentWorld.TilesWide - 1, CurrentWorld.TilesHigh - 1)));

    internal void ChangeSelection(Action change)
    {
        using var operation = BeginWorldOperation("Selection", mutation: false);
        if (operation == null || UndoManager == null) return;

        var before = SelectionHistoryState.Capture(Selection);
        var started = Stopwatch.GetTimestamp();
        change();
        UndoManager.RecordSelectionChange(Selection, before, Stopwatch.GetElapsedTime(started));
    }

    [ReactiveCommand]
    private async Task ExportSelectionAsPng(int scale)
    {
        using var operation = BeginWorldOperation("ExportSelectionAsPng", mutation: false);
        if (operation == null) return;
        if (!Selection.IsActive) return;

        var area = Selection.SelectionArea;
        long outputW = (long)area.Width * scale;
        long outputH = (long)area.Height * scale;
        long megapixels = outputW * outputH / 1_000_000;

        if (megapixels > 100)
        {
            // Estimate PNG file size: raw is 4 bytes/pixel, PNG compresses game tiles to ~25-50% of raw
            long rawBytes = outputW * outputH * 4;
            string estimatedSize = $"{TEdit.Common.FilePathUtility.FormatFileSize(rawBytes / 4)}–{TEdit.Common.FilePathUtility.FormatFileSize(rawBytes / 2)}";

            var result = MessageBox.Show(
                string.Format(
                    Properties.Language.export_size_warning ?? "The export will be {0}×{1} pixels ({2} megapixels, estimated {3}). This may take a while. Continue?",
                    outputW, outputH, megapixels, estimatedSize),
                Properties.Language.export_size_warning_title ?? "Large Export Warning",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes) return;
        }

        var worldName = string.Join("-", (CurrentWorld?.Title ?? "export").Split(Path.GetInvalidFileNameChars()));
        var dlg = new SaveFileDialog
        {
            Filter = "PNG Image|*.png",
            DefaultExt = ".png",
            FileName = $"{worldName}_{area.Width}x{area.Height}_{scale}x"
        };

        if (dlg.ShowDialog() != true) return;

        var progress = new Progress<ProgressChangedEventArgs>(e => TaskProgress = e);
        IsTaskRunning = true;
        try
        {
            if (ExportSelection != null)
                await ExportSelection(dlg.FileName, scale, progress);
        }
        finally
        {
            IsTaskRunning = false;
        }

        var exportMessage = string.Format(
            Properties.Language.export_complete ?? "Selection exported to {0}",
            Path.GetFileName(dlg.FileName));

        OnProgressChanged(this, new ProgressChangedEventArgs(0, exportMessage));

        App.SnackbarService.Show(
            Properties.Language.export_size_warning_title ?? "Export",
            exportMessage);
    }

    [ReactiveCommand]
    private async Task ExportMapTiles()
    {
        using var operation = BeginWorldOperation("ExportMapTiles", mutation: false);
        if (operation == null) return;
        if (CurrentWorld == null) return;

        // Determine area: selection if active, otherwise full world
        RectangleInt32 area;
        if (Selection.IsActive)
        {
            area = Selection.SelectionArea;
        }
        else
        {
            area = new RectangleInt32(0, 0, CurrentWorld.TilesWide, CurrentWorld.TilesHigh);
        }

        if (area.Width <= 0 || area.Height <= 0) return;

        // Count total tiles for warning
        int totalTiles = Export.LeafletTileExporter.CountTotalTiles(area);
        int zoomLevels = Export.LeafletTileExporter.PixelMapZoomLevels.Length
                       + Export.LeafletTileExporter.TexturedZoomLevels.Length;

        var result = MessageBox.Show(
            string.Format(
                Properties.Language.export_tiles_warning ?? "This will export {0} tiles across {1} zoom levels. Continue?",
                totalTiles, zoomLevels),
            Properties.Language.export_tiles_warning_title ?? "Map Tile Export",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        // Folder browser dialog
        var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = Properties.Language.dialog_select_output_folder,
            UseDescriptionForTitle = true,
        };

        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        var progress = new Progress<ProgressChangedEventArgs>(e => TaskProgress = e);
        IsTaskRunning = true;
        try
        {
            if (ExportMapTilesAction == null || !await ExportMapTilesAction(dlg.SelectedPath, area, progress))
                return;
        }
        finally
        {
            IsTaskRunning = false;
        }

        var exportMessage = string.Format(
            Properties.Language.export_tiles_complete ?? "Map tiles exported to {0}",
            dlg.SelectedPath);

        OnProgressChanged(this, new ProgressChangedEventArgs(0, exportMessage));
        App.SnackbarService.Show(
            Properties.Language.export_tiles_warning_title ?? "Map Tile Export",
            exportMessage);
    }

    #endregion
}

public enum WindowLaunchMode
{
    Default,        // OS-determined placement
    CenterScreen,   // Center on primary monitor
    Maximized,      // Start maximized
    RememberLastPosition
}

public enum UpdateMode
{
    Disabled,       // Never check for updates
    NotifyOnly,     // Check on startup, badge + toast, no download
    AutoDownload,   // Check, download, badge + toast, prompt restart
    AutoInstall     // Check, download, prompt restart immediately
}

public enum UpdateChannel
{
    Stable,
    Beta,
    Alpha
}

public enum PixelMapColorMode
{
    Default,
    Realistic,
    Minimap
}

public enum LanguageSelection
{
    Automatic,
    English,
    Russian,
    Arabic,
    Chinese,
    ChineseTraditional,
    Polish,
    German,
    French,
    Italian,
    Japanese,
    Korean,
    Portuguese,
    Spanish
}
