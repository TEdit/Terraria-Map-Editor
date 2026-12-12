using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using TEdit.Configuration;
using System.Threading.Tasks;
using System.Windows;
using TEdit.Common;
using TEdit.Terraria;
using TEdit.Editor;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Render;
using TEdit.Utility;
using TEdit.View.Popups;
using ReactiveUI;

namespace TEdit.ViewModel;

public partial class WorldViewModel
{
    private WorldEditor _worldEditor;

    public void EditDelete()
    {
        using var operation = BeginWorldOperation("EditDelete");
        if (operation == null) return;
        ClearSelectedTiles(Properties.Language.menu_edit_delete);
    }

    private void ClearSelectedTiles(string undoLabel)
    {
        if (Selection.IsActive)
        {
            for (int x = Selection.SelectionArea.Left; x < Selection.SelectionArea.Right; x++)
            {
                for (int y = Selection.SelectionArea.Top; y < Selection.SelectionArea.Bottom; y++)
                {
                    UndoManager.SaveTile(x, y);
                    CurrentWorld.Tiles[x, y].Reset();

                    var curBgColor = new Color(GetBackgroundColor(y).PackedValue);
                    PixelMap.SetPixelColor(x, y, Render.PixelMap.GetTileColor(CurrentWorld.Tiles[x, y], curBgColor, _showWalls, _showTiles, _showLiquid, _showRedWires, _showBlueWires, _showGreenWires, _showYellowWires));
                }
            }

            foreach (var te in CurrentWorld.TileEntities.Where(te => Selection.SelectionArea.Contains(te.PosX, te.PosY)).ToList())
            {
                CurrentWorld.TileEntities.Remove(te);
            }
            foreach (var chest in CurrentWorld.Chests.Where(item => Selection.SelectionArea.Contains(item.X, item.Y)).ToList())
            {
                CurrentWorld.Chests.Remove(chest);
            }
            foreach (var sign in CurrentWorld.Signs.Where(item => Selection.SelectionArea.Contains(item.X, item.Y)).ToList())
            {
                CurrentWorld.Signs.Remove(sign);
            }

            UndoManager.SaveUndo(undoLabel);
        }
    }

    public void EditCopy()
    {
        using var operation = BeginWorldOperation("EditCopy", mutation: false);
        if (operation == null) return;
        if (!CanCopy())
            return;

        _clipboard.CopySelection(CurrentWorld, Selection.SelectionArea);
        this.SelectedTabIndex = (int)SidebarTab.Clipboard;
    }

    public void EditCut()
    {
        using var operation = BeginWorldOperation("EditCut");
        if (operation == null) return;
        if (!CanCopy())
            return;

        EditCopy();
        ClearSelectedTiles(Properties.Language.history_cut);
    }

    public async Task CropWorldAsync()
    {
        using var operation = BeginWorldOperation("CropWorldAsync");
        if (operation == null) return;
        if (CurrentWorld == null) return;
        if (!CanCopy())
            return;

        bool addBorders = false;

        var confirm = await App.DialogService.ShowConfirmationAsync(
            Properties.Language.dialog_crop_world_title,
            Properties.Language.dialog_crop_world_prompt);

        if (!confirm)
            return;

        addBorders = await App.DialogService.ShowConfirmationAsync(
            Properties.Language.dialog_crop_world_borders_title,
            Properties.Language.dialog_crop_world_borders_prompt);

        // Create clipboard
        //_clipboard.Buffer = _clipboard.GetSelectionBuffer();
        //_clipboard.LoadedBuffers.Add(_clipboard.Buffer);

        // addborders
        // 41 block buffer left and top for "off-screen" on all sides.
        // 42 block buffer right and bottom for "off-screen" on all sides.

        var area = Selection.SelectionArea;
        var sel = new RectangleInt32(
                      (int)area.Left,
                      (int)area.Top,
                      (int)area.Width,
                      (int)area.Height);

        int bL = addBorders ? 41 : 0;
        int bT = addBorders ? 41 : 0;
        int bR = addBorders ? 42 : 0;
        int bB = addBorders ? 42 : 0;

        // Remove existing selection.
        Selection.IsActive = false;

        // Generate New Worlds
        _loadTimer.Restart(); _loadTimer.Start(); _saveTimer.Stop();
        var uiProgress = new Progress<ProgressChangedEventArgs>(e => OnProgressChanged(this, e));
        var newWorld = await TransformWorldAsync(CurrentWorld, sel, bL, bT, bR, bB, uiProgress)
                              .ConfigureAwait(true);

        CurrentFile = null;
        CurrentWorld = newWorld;
        FinalizeLoad();
    }

    public async Task ExpandWorld()
    {
        using var operation = BeginWorldOperation("ExpandWorld");
        if (operation == null) return;
        if (CurrentWorld == null) return;

        var dlg = new ExpandWorldView(
            currentWidth: CurrentWorld.TilesWide,
            currentHeight: CurrentWorld.TilesHigh
        )
        {
            Owner = Application.Current.MainWindow
        };

        if (dlg.ShowDialog() != true)
            return;

        int newWidth = dlg._newWidth;
        int newHeight = dlg._newHeight;

        // Calculates the inset (border) values required to center a rectangle of size.
        var sel = new RectangleInt32(0, 0, CurrentWorld.TilesWide, CurrentWorld.TilesHigh);

        int deltaW = newWidth - sel.Width;
        int deltaH = newHeight - sel.Height;

        int bL = deltaW / 2;
        int bR = deltaW - bL;
        int bT = deltaH / 2;
        int bB = deltaH - bT;

        // Generate New Worlds
        _loadTimer.Restart(); _loadTimer.Start(); _saveTimer.Stop();
        var uiProgress = new Progress<ProgressChangedEventArgs>(e => OnProgressChanged(this, e));
        var newWorld = await TransformWorldAsync(CurrentWorld, sel, bL, bT, bR, bB, uiProgress)
                              .ConfigureAwait(true);

        CurrentFile = null;
        CurrentWorld = newWorld;
        FinalizeLoad();
    }

    private Task<World> TransformWorldAsync(
        World sourceWorld,
        RectangleInt32 selectionArea, // The region you want to keep.
        int borderLeft,
        int borderTop,
        int borderRight,
        int borderBottom,
        IProgress<ProgressChangedEventArgs> progress = null)
    {
        return Task.Factory.StartNew(() =>
        {
            World w = new World();

            // TODO: Header data needs to be copied.
            using (var memStream = new MemoryStream())
            {
                var writer = new BinaryWriter(memStream);
                World.SaveV2(sourceWorld, writer);
                memStream.Flush();
                var reader = new BinaryReader(memStream);
                w.Version = sourceWorld.Version;
                World.LoadV2(reader, w);
            }

            var tileArea = new Rectangle(borderLeft, borderTop, (int)selectionArea.Width, selectionArea.Height);

            int worldWidth = selectionArea.Width + borderLeft + borderRight;
            int worldHeight = selectionArea.Height + borderTop + borderBottom;

            // w.ResetTime();
            w.CreationTime = System.DateTime.Now.ToBinary();
            w.LastPlayed = System.DateTime.Now.ToBinary();
            w.TilesHigh = worldHeight;
            w.TilesWide = worldWidth;

            // Calc new ground heights.
            int topOffset = selectionArea.Top - borderTop;
            int leftOffset = selectionArea.Left - borderLeft;

            double groundLevel = w.GroundLevel - topOffset;
            double rockLevel = w.RockLevel - topOffset;

            if (groundLevel < 0 || groundLevel >= worldHeight) { groundLevel = Math.Min(350, worldHeight); }
            if (rockLevel < 0 || rockLevel >= worldHeight) { rockLevel = Math.Min(480, worldHeight); }

            w.GroundLevel = groundLevel;
            w.RockLevel = rockLevel;


            // Shift spawn point.
            int spawnX = w.SpawnX - leftOffset;
            int spawnY = w.SpawnY - topOffset;

            // Check out of bounds, and move.
            if (spawnX < tileArea.Left || spawnX > tileArea.Right) { spawnX = worldWidth / 2; };
            if (spawnY < tileArea.Top || spawnY > tileArea.Bottom) { spawnY = (int)groundLevel / 2; };

            w.SpawnX = spawnX;
            w.SpawnY = spawnY;

            // Shift dungeon point.
            int dungeonX = w.DungeonX - leftOffset;
            int dungeonY = w.DungeonY - topOffset;

            // Check out of bounds, and move.
            if (dungeonX < tileArea.Left || dungeonX > tileArea.Right) { dungeonX = worldWidth / 2; };
            if (dungeonY < tileArea.Top || dungeonY > tileArea.Bottom) { dungeonY = (int)groundLevel / 4; };

            w.DungeonX = dungeonX;
            w.DungeonY = dungeonY;

            // Calc size.
            w.BottomWorld = w.TilesHigh * 16;
            w.RightWorld = w.TilesWide * 16;

            // Generate empty tiles.
            var tiles = new Tile[w.TilesWide, w.TilesHigh];
            var tile = new Tile(); // Empty tile.
            for (int y = 0; y < w.TilesHigh; y++)
            {
                int percent = Calc.ProgressPercentage(y, w.TilesHigh);
                progress?.Report(new ProgressChangedEventArgs(percent, Properties.Language.progress_cloning_world));

                // Generate no extra tiles.
                for (int x = 0; x < w.TilesWide; x++)
                {
                    if (tileArea.Contains(x, y))
                    {
                        tiles[x, y] = w.Tiles[x + leftOffset, y + topOffset];
                    }
                    else
                    {
                        tiles[x, y] = tile;
                    }
                }
            }

            w.Tiles = tiles;

            // Move NPCs.
            foreach (var npc in w.NPCs.ToList()) // To list since we are removing out of bounds NPCs below.
            {
                npc.Home -= new Vector2Int32(leftOffset, topOffset);
                if (!tileArea.Contains(npc.Home.X, npc.Home.Y))
                {
                    if (npc.Name == "Old Man")
                    {
                        npc.Home = new Vector2Int32(w.DungeonX, w.DungeonY); // Move homeless old man to dungeon.
                    }
                    else
                    {
                        npc.Home = new Vector2Int32(w.SpawnX, w.SpawnY); // Move homeless npc to spawn.
                        npc.IsHomeless = true;
                    }
                }
            }

            // Move mobs.
            foreach (var mob in w.Mobs.ToList()) // To list since we are removing out of bounds NPCs below.
            {
                mob.Home -= new Vector2Int32(leftOffset, topOffset);
                if (!tileArea.Contains(mob.Home.X, mob.Home.Y))
                {
                    w.Mobs.Remove(mob); // Remove out of bounds.
                }
            }

            // Move chests.
            foreach (var chest in w.Chests.ToList())
            {
                chest.X -= leftOffset;
                chest.Y -= topOffset;
                if (!tileArea.Contains(chest.X, chest.Y))
                {
                    w.Chests.Remove(chest); // Remove out of bounds.
                }
            }

            // Move signs.
            foreach (var sign in w.Signs.ToList())
            {
                sign.X -= leftOffset;
                sign.Y -= topOffset;
                if (!tileArea.Contains(sign.X, sign.Y))
                {
                    w.Signs.Remove(sign); // Remove out of bounds.
                }
            }

            // Move tile entities.
            foreach (var te in w.TileEntities.ToList())
            {
                te.PosX -= (short)leftOffset;
                te.PosY -= (short)topOffset;
                if (!tileArea.Contains(te.PosX, te.PosY))
                {
                    w.TileEntities.Remove(te); // Remove out of bounds.
                }
            }

            // Move pressure plates.
            foreach (var item in w.PressurePlates.ToList()) // To list since we are removing out of bounds NPCs below.
            {
                item.PosX -= leftOffset;
                item.PosY -= topOffset;
                if (!tileArea.Contains(item.PosX, item.PosY))
                {
                    w.PressurePlates.Remove(item); // Remove out of bounds.
                }
            }


            // Move Town manager items.
            foreach (var room in w.PlayerRooms.ToList())
            {
                room.Home -= new Vector2Int32(leftOffset, topOffset);
                if (!tileArea.Contains(room.Home.X, room.Home.Y))
                {
                    w.PlayerRooms.Remove(room); // Remove out of bounds.
                }
            }

            return w;
        });
    }

    private void FinalizeLoad()
    {
        PixelMap = RenderEntireWorld();
        UpdateTitle();

        RefreshPoints();

        MinimapImage = RenderMiniMap.Render(CurrentWorld, showBackground: UserSettingsService.Current.MinimapBackground);

        _loadTimer.Stop();
        OnProgressChanged(this, new ProgressChangedEventArgs(0,
             string.Format(Properties.Language.progress_world_loaded_in_seconds, _loadTimer.Elapsed.TotalSeconds)));
        _saveTimer.Start();
    }

    public void EditPaste()
    {
        using var operation = BeginWorldOperation("EditPaste");
        if (operation == null) return;
        if (!CanPaste())
            return;

        this.SelectedTabIndex = (int)SidebarTab.Clipboard;
        var pasteTool = Tools.FirstOrDefault(t => t.Name == "Paste");
        if (pasteTool != null)
        {
            SetActiveTool(pasteTool);
            PreviewChange();
        }
    }

    public WorldEditor WorldEditor
    {
        get => _worldEditor;
        set
        {
            _worldEditor = value;
            this.RaisePropertyChanged(nameof(TilePicker));
        }
    }

    public void SetPixel(int x, int y, PaintMode? mode = null, bool? erase = null)
    {
        using var operation = BeginWorldOperation("SetPixel");
        if (operation == null) return;
        if (CurrentWorld == null) return;
        if (TilePicker == null) return;

        WorldEditor.SetPixel(x, y, mode, erase);
        UpdateRenderPixel(x, y);
    }

    /// <summary>
    /// Replace all tiles matching masks. Returns false if masks are all off.
    /// </summary>
    public bool ReplaceAll()
    {
        using var operation = BeginWorldOperation("ReplaceAll");
        if (operation == null) return false;
        if (CurrentWorld == null) return false;
        if (!WorldEditor.ReplaceAll(selectionOnly: false)) return false;
        UndoManager.SaveUndo(Properties.Language.palette_replace_all);
        return true;
    }

    /// <summary>
    /// Replace tiles matching masks within selection. Returns false if masks are all off.
    /// </summary>
    public bool ReplaceSelection()
    {
        using var operation = BeginWorldOperation("ReplaceSelection");
        if (operation == null) return false;
        if (CurrentWorld == null || !Selection.IsActive) return false;
        if (!WorldEditor.ReplaceAll(selectionOnly: true)) return false;
        UndoManager.SaveUndo(Properties.Language.palette_replace_selection);
        return true;
    }

    public void UpdateRenderWorld()
    {
        ObserveWorldTask(UpdateRenderWorldAsync());
    }

    public async Task UpdateRenderWorldAsync()
    {
        using var operation = BeginWorldOperation("Render world", mutation: false);
        if (operation == null) return;
        await Task.Run(
            () =>
            {
                if (CurrentWorld != null)
                {
                    for (int y = 0; y < CurrentWorld.TilesHigh; y++)
                    {
                        Color curBgColor = new Color(GetBackgroundColor(y).PackedValue);
                        OnProgressChanged(this, new ProgressChangedEventArgs(y.ProgressPercentage(CurrentWorld.TilesHigh), Properties.Language.progress_calculating_colors));
                        for (int x = 0; x < CurrentWorld.TilesWide; x++)
                        {
                            PixelMap.SetPixelColor(x, y, Render.PixelMap.GetTileColor(CurrentWorld.Tiles[x, y], curBgColor, _showWalls, _showTiles, _showLiquid, _showRedWires, _showBlueWires, _showGreenWires, _showYellowWires));
                        }
                    }
                }

                BuffTileCache.RebuildFromWorld(CurrentWorld);
                OnProgressChanged(this, new ProgressChangedEventArgs(100, Properties.Language.progress_render_complete));
            });
    }
    // Renders the PixelMap with Hide filter support. Darken is handled by the overlay.
    public void UpdateRenderWorldUsingFilter()
    {
        ObserveWorldTask(UpdateRenderWorldUsingFilterAsync());
    }

    public async Task UpdateRenderWorldUsingFilterAsync()
    {
        using var operation = BeginWorldOperation("Render filter", mutation: false);
        if (operation == null) return;
        await Task.Run(
            () =>
            {
                if (CurrentWorld != null)
                {
                    for (int y = 0; y < CurrentWorld.TilesHigh; y++)
                    {
                        Color curBgColor = new Color(GetBackgroundColor(y).PackedValue);
                        OnProgressChanged(this, new ProgressChangedEventArgs(y.ProgressPercentage(CurrentWorld.TilesHigh), Properties.Language.progress_calculating_colors));
                        for (int x = 0; x < CurrentWorld.TilesWide; x++)
                        {
                            bool showWalls      = _showWalls;
                            bool showTiles      = _showTiles;
                            bool showLiquids    = _showLiquid;
                            bool showRedWire    = _showRedWires;
                            bool showBlueWire   = _showBlueWires;
                            bool showGreenWire  = _showGreenWires;
                            bool showYellowWire = _showYellowWires;

                            // Hide mode: remove filtered elements from PixelMap entirely.
                            // Darken mode: overlay handles darkening separately — no DarkenColor in PixelMap.
                            if (FilterManager.CurrentFilterMode == FilterManager.FilterMode.Hide)
                            {
                                if (FilterManager.WallIsNotAllowed(CurrentWorld.Tiles[x, y].Wall))
                                    showWalls = false;

                                if (FilterManager.TileIsNotAllowed(CurrentWorld.Tiles[x, y].Type)
                                    && FilterManager.SpriteIsNotAllowed(CurrentWorld.Tiles[x, y].Type))
                                    showTiles = false;

                                if (FilterManager.LiquidIsNotAllowed(CurrentWorld.Tiles[x, y].LiquidType))
                                    showLiquids = false;

                                if (CurrentWorld.Tiles[x, y].HasWire)
                                {
                                    if (CurrentWorld.Tiles[x, y].WireRed && FilterManager.WireIsNotAllowed(FilterManager.WireType.Red))
                                        showRedWire = false;
                                    if (CurrentWorld.Tiles[x, y].WireBlue && FilterManager.WireIsNotAllowed(FilterManager.WireType.Blue))
                                        showBlueWire = false;
                                    if (CurrentWorld.Tiles[x, y].WireGreen && FilterManager.WireIsNotAllowed(FilterManager.WireType.Green))
                                        showGreenWire = false;
                                    if (CurrentWorld.Tiles[x, y].WireYellow && FilterManager.WireIsNotAllowed(FilterManager.WireType.Yellow))
                                        showYellowWire = false;
                                }
                            }

                            // Custom background mode.
                            if (FilterManager.CurrentBackgroundMode == FilterManager.BackgroundMode.Transparent)
                                curBgColor = Color.Transparent;
                            else if (FilterManager.CurrentBackgroundMode == FilterManager.BackgroundMode.Custom)
                                curBgColor = FilterManager.BackgroundModeCustomColor;

                            Color color = Render.PixelMap.GetTileColor(CurrentWorld.Tiles[x, y], curBgColor, showWalls, showTiles, showLiquids, showRedWire, showBlueWire, showGreenWire, showYellowWire);

                            PixelMap.SetPixelColor(x, y, color);
                        }
                    }
                }

                BuffTileCache.RebuildFromWorld(CurrentWorld);
                OnProgressChanged(this, new ProgressChangedEventArgs(100, Properties.Language.progress_render_complete));
            });
    }

    /// <summary>
    /// Refreshes all renderings: pixel map and minimap. Use this after applying filters.
    /// </summary>
    /// <param name="useFilter">If true, apply current FilterManager settings</param>
    public void RefreshAllRenderings(bool useFilter)
    {
        using var operation = BeginWorldOperation("RefreshAllRenderings", mutation: false);
        if (operation == null) return;
        if (CurrentWorld == null) return;

        bool showBg = UserSettingsService.Current.MinimapBackground;
        if (useFilter)
        {
            UpdateRenderWorldUsingFilter();
            MinimapImage = Render.RenderMiniMap.Render(CurrentWorld, true, showBg);
        }
        else
        {
            UpdateRenderWorld();
            MinimapImage = Render.RenderMiniMap.Render(CurrentWorld, showBackground: showBg);
        }
    }

    public void UpdateRenderPixel(Vector2Int32 p)
    {
        using var operation = BeginWorldOperation("UpdateRenderPixel", mutation: false);
        if (operation == null) return;
        UpdateRenderPixel(p.X, p.Y);
    }
    public void UpdateRenderPixel(int x, int y)
    {
        using var operation = BeginWorldOperation("UpdateRenderPixel", mutation: false);
        if (operation == null) return;
        if (CurrentWorld == null) return;
        Color curBgColor = new Color(GetBackgroundColor(y).PackedValue);
        PixelMap.SetPixelColor(x, y, Render.PixelMap.GetTileColor(CurrentWorld.Tiles[x, y], curBgColor, _showWalls, _showTiles, _showLiquid, _showRedWires, _showBlueWires, _showGreenWires, _showYellowWires));
        UpdateFilterOverlayPixel(x, y);
        BuffTileCache.UpdateTile(x, y, CurrentWorld.Tiles[x, y]);
    }

    public void UpdateRenderPixels(IReadOnlyList<Vector2Int32> tiles)
    {
        using var operation = BeginWorldOperation("UpdateRenderPixels", mutation: false);
        if (operation == null) return;
        if (CurrentWorld == null) return;

        // Always render synchronously to avoid reading stale tile data
        // from a background thread while undo/redo mutates tiles.
        UpdateRenderPixelsCore(tiles);
    }

    private void UpdateRenderPixelsCore(IReadOnlyList<Vector2Int32> tiles)
    {
        foreach (var tile in tiles)
        {
            int x = tile.X;
            int y = tile.Y;
            Color curBgColor = new Color(GetBackgroundColor(y).PackedValue);
            PixelMap.SetPixelColor(x, y, Render.PixelMap.GetTileColor(CurrentWorld.Tiles[x, y], curBgColor, _showWalls, _showTiles, _showLiquid, _showRedWires, _showBlueWires, _showGreenWires, _showYellowWires));
            UpdateFilterOverlayPixel(x, y);
            BuffTileCache.UpdateTile(x, y, CurrentWorld.Tiles[x, y]);
        }
    }

    /// <summary>
    /// Batched PixelMap + FilterOverlay + BuffTileCache update for a rectangular region.
    /// Optimized: GetBackgroundColor computed once per row instead of per tile.
    /// </summary>
    public void UpdateRenderRegionSync(int x, int y, int width, int height)
    {
        using var operation = BeginWorldOperation("UpdateRenderRegionSync", mutation: false);
        if (operation == null) return;
        if (CurrentWorld == null) return;

        int left = Math.Max(x, 0);
        int top = Math.Max(y, 0);
        int right = Math.Min(x + width, CurrentWorld.TilesWide);
        int bottom = Math.Min(y + height, CurrentWorld.TilesHigh);

        for (int ty = top; ty < bottom; ty++)
        {
            Color curBgColor = new Color(GetBackgroundColor(ty).PackedValue);
            for (int tx = left; tx < right; tx++)
            {
                PixelMap.SetPixelColor(tx, ty, Render.PixelMap.GetTileColor(CurrentWorld.Tiles[tx, ty], curBgColor, _showWalls, _showTiles, _showLiquid, _showRedWires, _showBlueWires, _showGreenWires, _showYellowWires));
                UpdateFilterOverlayPixel(tx, ty);
                BuffTileCache.UpdateTile(tx, ty, CurrentWorld.Tiles[tx, ty]);
            }
        }
    }

    /// <summary>
    /// Queue a UV cache reset for deferred processing by the render loop.
    /// Resets are coalesced into a single bounding rect.
    /// </summary>
    public void QueueUVCacheReset(int x, int y, int width, int height)
    {
        if (_pendingUVReset == null)
        {
            _pendingUVReset = (x, y, width, height);
        }
        else
        {
            var (px, py, pw, ph) = _pendingUVReset.Value;
            int left = Math.Min(px, x);
            int top = Math.Min(py, y);
            int right = Math.Max(px + pw, x + width);
            int bottom = Math.Max(py + ph, y + height);
            _pendingUVReset = (left, top, right - left, bottom - top);
        }
    }

    /// <summary>
    /// Pending UV cache reset region. Consumed by the XNA render loop.
    /// </summary>
    private (int X, int Y, int Width, int Height)? _pendingUVReset;

    /// <summary>
    /// Drains the pending UV cache reset and applies it. Called by the render loop.
    /// </summary>
    public void FlushPendingUVCacheReset()
    {
        if (_pendingUVReset == null) return;
        var (x, y, w, h) = _pendingUVReset.Value;
        _pendingUVReset = null;
        _renderBlender?.UpdateTile(x, y, w, h);
    }

    public void UpdateRenderRegion(RectangleInt32 area)
    {
        if (_manualOperation != null && WorldOperations.IsOwner)
        {
            // A stroke can receive another mouse event before a background render
            // finishes. Keep its preview read synchronous with the tile mutation.
            int left = Math.Max(0, area.Left), top = Math.Max(0, area.Top);
            int right = Math.Min(CurrentWorld.TilesWide, area.Right);
            int bottom = Math.Min(CurrentWorld.TilesHigh, area.Bottom);
            UpdateRenderRegionSync(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
            return;
        }
        ObserveWorldTask(UpdateRenderRegionAsync(area));
    }

    public async Task UpdateRenderRegionAsync(RectangleInt32 area)
    {
        using var operation = BeginWorldOperation("UpdateRenderRegion", mutation: false);
        if (operation == null) return;
        await Task.Run(
        (Action)(() =>
        {
            if (CurrentWorld == null) return;
            var bounded = new RectangleInt32(Math.Max(area.Left, 0),
                                              Math.Max(area.Top, 0),
                                              Math.Min((int)area.Width, CurrentWorld.TilesWide - Math.Max(area.Left, 0)),
                                              Math.Min(area.Height, CurrentWorld.TilesHigh - Math.Max(area.Top, 0)));
            if (CurrentWorld != null)
            {
                for (int y = bounded.Top; y < bounded.Bottom; y++)
                {
                    Color curBgColor = new Color(GetBackgroundColor(y).PackedValue);
                    OnProgressChanged(this, new ProgressChangedEventArgs(y.ProgressPercentage(CurrentWorld.TilesHigh), Properties.Language.progress_calculating_colors));
                    for (int x = bounded.Left; x < bounded.Right; x++)
                    {
                        PixelMap.SetPixelColor(x, y, Render.PixelMap.GetTileColor(CurrentWorld.Tiles[x, y], curBgColor, _showWalls, _showTiles, _showLiquid, _showRedWires, _showBlueWires, _showGreenWires, _showYellowWires));
                        BuffTileCache.UpdateTile(x, y, CurrentWorld.Tiles[x, y]);
                    }
                }
            }
            OnProgressChanged(this, new ProgressChangedEventArgs(100, Properties.Language.progress_render_complete));
        }));
    }



    private PixelMapManager RenderEntireWorld()
    {
        var pixels = new PixelMapManager();
        if (CurrentWorld != null)
        {
            pixels.InitializeBuffers(CurrentWorld.TilesWide, CurrentWorld.TilesHigh);

            // Initialize FilterOverlayMap with the same dimensions (single-channel byte mask)
            var overlay = new FilterOverlayBuffer();
            overlay.InitializeBuffers(CurrentWorld.TilesWide, CurrentWorld.TilesHigh);
            FilterOverlayMap = overlay;

            for (int y = 0; y < CurrentWorld.TilesHigh; y++)
            {
                Color curBgColor = new Color(GetBackgroundColor(y).PackedValue);
                OnProgressChanged(this, new ProgressChangedEventArgs(y.ProgressPercentage(CurrentWorld.TilesHigh), Properties.Language.progress_calculating_colors));
                for (int x = 0; x < CurrentWorld.TilesWide; x++)
                {
                    if (y > CurrentWorld.TilesHigh || x > CurrentWorld.TilesWide)
                        throw new IndexOutOfRangeException(
                            $"Error with world format tile [{x},{y}] is not a valid location. World file version: {CurrentWorld.Version}");
                    pixels.SetPixelColor(x, y, Render.PixelMap.GetTileColor(CurrentWorld.Tiles[x, y], curBgColor, _showWalls, _showTiles, _showLiquid, _showRedWires, _showBlueWires, _showGreenWires, _showYellowWires));
                }
            }
        }

        BuffTileCache.RebuildFromWorld(CurrentWorld);
        OnProgressChanged(this, new ProgressChangedEventArgs(100, Properties.Language.progress_render_complete));
        return pixels;
    }

    /// <summary>
    /// Computes the filter mask for a single tile and updates the FilterOverlayMap.
    /// </summary>
    public void UpdateFilterOverlayPixel(int x, int y)
    {
        if (FilterOverlayMap == null || CurrentWorld == null) return;
        FilterOverlayMap.SetMask(x, y, ComputeFilterMask(x, y, CurrentWorld.Tiles[x, y]));
    }

    /// <summary>
    /// Returns binary mask: 0 = tile passes filter/find (no darkening), 255 = tile is darkened.
    /// Handles both filter mode (by tile type) and find mode (by position).
    /// DarkenAmount/DesaturateAmount are applied at draw time via shader uniforms.
    /// </summary>
    private static byte ComputeFilterMask(int x, int y, Tile tile)
    {
        // Find overlay: found positions are clear, everything else darkened
        if (FilterManager.FindOverlayActive)
        {
            return FilterManager.FindResultPositions.Contains(FilterManager.PackPosition(x, y))
                ? (byte)0
                : byte.MaxValue;
        }

        // Filter overlay: selected types are clear, everything else darkened
        if (!FilterManager.AnyFilterActive || FilterManager.CurrentFilterMode != FilterManager.FilterMode.Darken)
            return 0;

        bool hasAllowed = false;
        if (tile.Wall > 0 && !FilterManager.WallIsNotAllowed(tile.Wall)) hasAllowed = true;
        if (tile.IsActive && (!FilterManager.TileIsNotAllowed(tile.Type) || !FilterManager.SpriteIsNotAllowed(tile.Type))) hasAllowed = true;
        if (tile.LiquidAmount > 0 && !FilterManager.LiquidIsNotAllowed(tile.LiquidType)) hasAllowed = true;
        if (tile.HasWire)
        {
            if (tile.WireRed && !FilterManager.WireIsNotAllowed(FilterManager.WireType.Red)) hasAllowed = true;
            if (tile.WireBlue && !FilterManager.WireIsNotAllowed(FilterManager.WireType.Blue)) hasAllowed = true;
            if (tile.WireGreen && !FilterManager.WireIsNotAllowed(FilterManager.WireType.Green)) hasAllowed = true;
            if (tile.WireYellow && !FilterManager.WireIsNotAllowed(FilterManager.WireType.Yellow)) hasAllowed = true;
        }

        return hasAllowed ? (byte)0 : byte.MaxValue;
    }

    /// <summary>
    /// Rebuilds the entire filter overlay map. Runs on a background thread.
    /// Uses binary byte mask (0 or 255) with per-chunk ChunkStatus classification.
    /// </summary>
    public void RebuildFilterOverlay() => ObserveWorldTask(RebuildFilterOverlayAsync());

    public async Task RebuildFilterOverlayAsync()
    {
        using var operation = BeginWorldOperation("RebuildFilterOverlay", mutation: false);
        if (operation == null) return;
        if (CurrentWorld == null) return;

        var overlay = FilterOverlayMap;
        if (overlay == null)
        {
            overlay = new FilterOverlayBuffer();
            overlay.InitializeBuffers(CurrentWorld.TilesWide, CurrentWorld.TilesHigh);
            FilterOverlayMap = overlay;
        }

        await Task.Run(() =>
        {
            bool filterActive = (FilterManager.AnyFilterActive && FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) || FilterManager.FindOverlayActive;

            for (int chunkIdx = 0; chunkIdx < overlay.TilesX * overlay.TilesY; chunkIdx++)
            {
                int chunkCol = chunkIdx % overlay.TilesX;
                int chunkRow = chunkIdx / overlay.TilesX;
                int startX = chunkCol * overlay.TileWidth;
                int startY = chunkRow * overlay.TileHeight;
                int endX = Math.Min(startX + overlay.TileWidth, CurrentWorld.TilesWide);
                int endY = Math.Min(startY + overlay.TileHeight, CurrentWorld.TilesHigh);

                int clearCount = 0;
                int darkenCount = 0;
                int totalPixels = overlay.TileWidth * overlay.TileHeight;

                for (int y = startY; y < endY; y++)
                {
                    for (int x = startX; x < endX; x++)
                    {
                        byte mask = filterActive ? ComputeFilterMask(x, y, CurrentWorld.Tiles[x, y]) : (byte)0;
                        overlay.SetMask(x, y, mask);

                        if (mask == 0) clearCount++;
                        else darkenCount++;
                    }
                }

                if (clearCount == totalPixels)
                    overlay.ChunkStates[chunkIdx] = ChunkStatus.AllClear;
                else if (darkenCount == totalPixels)
                    overlay.ChunkStates[chunkIdx] = ChunkStatus.AllDarkened;
                else
                    overlay.ChunkStates[chunkIdx] = ChunkStatus.Mixed;
            }
        });
    }

    public TEditColor GetBackgroundColor(int y)
    {
        if (CurrentWorld == null)
            return WorldConfiguration.GlobalColors["Sky"];
        if (y < 80)
            return WorldConfiguration.GlobalColors["Space"];
        else if (y > CurrentWorld.TilesHigh - 192)
            return WorldConfiguration.GlobalColors["Hell"];
        else if (y > CurrentWorld.RockLevel)
            return WorldConfiguration.GlobalColors["Rock"];
        else if (y > CurrentWorld.GroundLevel)
            return WorldConfiguration.GlobalColors["Earth"];
        else
            return WorldConfiguration.GlobalColors["Sky"];
    }
}
