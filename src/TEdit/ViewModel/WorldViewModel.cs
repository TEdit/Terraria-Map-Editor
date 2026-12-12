using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Timers;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Common;
using TEdit.Terraria;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Plugins;
using TEdit.Editor.Tools;
using TEdit.Editor.Undo;
using TEdit.Framework.Threading;
using TEdit.Geometry;
using TEdit.Configuration;
using TEdit.Render;
using TEdit.Terraria.Objects;
using TEdit.Terraria.TModLoader;
using TEdit.UI;
using TEdit.UI.Xaml;
using TEdit.Utility;
using TEdit.View.Popups;
using TEdit.UI.Xaml.Dialog;
using Application = System.Windows.Application;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using Timer = System.Timers.Timer;

namespace TEdit.ViewModel;



public partial class WorldViewModel : ReactiveObject
{
    private readonly BrushSettings _brush = new BrushSettings();
    private readonly Stopwatch _loadTimer = new Stopwatch();
    private readonly MouseTile _mouseOverTile = new MouseTile();
    private readonly ObservableCollection<IPlugin> _plugins = new ObservableCollection<IPlugin>();
    private readonly ObservableCollection<PointItem> _points = new ObservableCollection<PointItem>();
    private readonly ObservableCollection<NpcListItem> _allNpcs = new ObservableCollection<NpcListItem>();
    private string _npcSearchText = string.Empty;
    private readonly Timer _saveTimer = new Timer();
    private readonly Selection _selection = new Selection();
    private readonly MorphToolOptions _MorphToolOptions = new MorphToolOptions();
    private readonly ObservableCollection<ITool> _tools = new ObservableCollection<ITool>();
    private UndoManager _undoManager;
    private RenderBlender _renderBlender;
    public int[] CheckTiles;
    public int CheckTileGeneration = 1;
    private ITool _activeTool;
    [Reactive] private string _drawingModeText = "";
    [Reactive] private bool _isPasteFloating;
    [Reactive] private int _pasteAnchorX;
    [Reactive] private int _pasteAnchorY;
    [Reactive] private int _pasteSizeW;
    [Reactive] private int _pasteSizeH;
    private UpdateMode _updateMode;
    private WindowLaunchMode _windowLaunchMode;
    private bool _isUpdateAvailable;
    private string _currentFile;
    private bool _loadedFromBackup;
    private string _originalBackupPath;
    public static World _currentWorld;
    private ClipboardManager _clipboard;
    private bool _isAutoSaveEnabled = true;
    private WriteableBitmap _minimapImage;
    private string _morphBiomeTarget;
    private PixelMapManager _pixelMap;
    private FilterOverlayBuffer _filterOverlayMap;
    public BuffTileCache BuffTileCache { get; } = new BuffTileCache();
    private ProgressChangedEventArgs _progress;
    private ProgressChangedEventArgs _taskProgress;
    private bool _isTaskRunning;
    private Chest _selectedChest;
    private Item _selectedChestItem;
    private string _selectedPoint;
    private Sign _selectedSign;
    private SpriteItemPreview _selectedSpriteItem;
    private SpriteSheet _selectedSpriteSheet;
    private Vector2Int32 _selectedXmas;
    private int _selectedXmasStar;
    private int _selectedXmasGarland;
    private int _selectedXmasBulb;
    private int _selectedXmasLight;

    private int _selectedTabIndex;
    private int _selectedSpecialTile = -1;
    private bool _showGrid = true;
    private bool _showLiquid = true;
    private bool _showPoints = true;
    private bool _showTextures = UserSettingsService.Current.ShowTextures;
    private bool _showTiles = true;
    private bool _showCoatings = true;
    private bool _showWalls = true;
    private bool _showBackgrounds = true;
    private bool _showActuators = true;
    private bool _showRedWires = true;
    private bool _showBlueWires = true;
    private bool _showGreenWires = true;
    private bool _showYellowWires = true;
    private bool _showAllWires = true;
    private bool _showWorldBorder = UserSettingsService.Current.ShowWorldBorder;
    private bool _worldBorderOverlay = false;
    private bool _showNbtOverlay = false;
    private NbtExplorerViewModel? _nbtExplorer;
    internal NbtExplorerViewModel NbtExplorer => _nbtExplorer ??= new NbtExplorerViewModel(this);
    private bool _showWireTransparency = true;
    private HashSet<Vector2Int32> _wireTraceHighlight;
    private int _wireTraceColor; // 0=none, 1=red, 2=blue, 3=green, 4=yellow
    private string _spriteFilter;
    private bool _showModSprites;
    private bool _showVanillaSprites = true;
    private bool _hasTwldData;
    private ushort _spriteTileFilter;
    private ListCollectionView _spriteSheetView;
    private ListCollectionView _spriteStylesView;
    private string _windowTitle;
    private int? _selectedBiomeVariantIndex; // null = Auto (follows cursor), 0+ = manual selection
    private int _currentAutoBiomeIndex; // Tracks biome at cursor position
    private int _lastSavedUndoIndex = 0;
    private bool _hasUnsavedPropertyChanges = false;
    private int _lastUserSavedUndoIndex = 0;
    private bool _hasUnsavedUserPropertyChanges = false;

    // Style preview collections for world properties comboboxes
    public ObservableCollection<StylePreviewItem> TreeStylePreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> ForestBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> SnowBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> JungleBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> CorruptionBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> CrimsonBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> HallowBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> DesertBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> OceanBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> MushroomBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> UnderworldBgPreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> CaveStylePreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> IceBackStylePreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> JungleBackStylePreviews { get; } = new();
    public ObservableCollection<StylePreviewItem> HellBackStylePreviews { get; } = new();

    /// <summary>
    /// Action to export all textures to PNG files. Set by WorldRenderXna when textures are loaded.
    /// Only available in DEBUG builds.
    /// </summary>
    public Action? ExportTexturesAction { get; set; }

    /// <summary>
    /// The texture dictionary from WorldRenderXna. Set after content is loaded.
    /// </summary>
    public Textures? Textures { get; set; }

    /// <summary>
    /// Action to zoom and focus on a specific tile coordinate. Set by MainWindow to delegate to MapView.
    /// </summary>
    public Action<int, int>? ZoomFocus { get; set; }

    /// <summary>
    /// Action to pan (center) on a specific tile coordinate without changing zoom. Set by MainWindow to delegate to MapView.
    /// </summary>
    public Action<int, int>? PanTo { get; set; }
    internal Func<TEdit.View.WorldRenderXna?>? GetMapView { get; set; }

    /// <summary>
    /// Action to export the current selection to a PNG file. Set by MainWindow to delegate to MapView.
    /// Parameters: filename, scale (1=pixel map, 4/8/16=textured), progress reporter.
    /// </summary>
    public Func<string, int, IProgress<ProgressChangedEventArgs>, Task>? ExportSelection { get; set; }

    /// <summary>
    /// Action to export map tiles to a folder. Set by MainWindow to delegate to MapView.
    /// Parameters: outputDir, area, progress reporter.
    /// </summary>
    public Func<string, RectangleInt32, IProgress<ProgressChangedEventArgs>, Task<bool>>? ExportMapTilesAction { get; set; }

    static WorldViewModel()
    {
        // Ensure all AppData subdirectories exist before any component tries to use them.
        // Missing folders cause startup failures for users with a fresh install or cleared AppData.
        Directory.CreateDirectory(TempPath);
        Directory.CreateDirectory(AutoSavePath);
        Directory.CreateDirectory(BackupPath);
        Directory.CreateDirectory(Path.Combine(TempPath, "Logs"));
        Directory.CreateDirectory(Path.Combine(TempPath, "undo"));
        Directory.CreateDirectory(Path.Combine(TempPath, "previews"));
        Directory.CreateDirectory(Path.Combine(TempPath, "Scripts"));
    }

    public WorldViewModel()
    {
        if (DesignerProperties.GetIsInDesignMode(new DependencyObject())) { return; }
        InitializeWorldOperations();

        _updateMode = UserSettingsService.Current.UpdateMode;
        _windowLaunchMode = UserSettingsService.Current.WindowLaunchMode;


        IsAutoSaveEnabled = UserSettingsService.Current.Autosave;

        // Load tool option settings
        TilePicker.TrackTunnelEnabled = UserSettingsService.Current.TrackTunnelEnabled;
        TilePicker.WhenAnyValue(x => x.TrackTunnelEnabled)
            .Subscribe(v => UserSettingsService.Current.TrackTunnelEnabled = v);

        World.ProgressChanged += OnProgressChanged;
        Brush.BrushChanged += OnPreviewChanged;
        UpdateTitle();

        // Push paste position edits back to PasteTool
        this.WhenAnyValue(x => x.PasteAnchorX, x => x.PasteAnchorY)
            .Subscribe(t =>
            {
                if (ActiveTool is TEdit.Editor.Tools.PasteTool pt && pt.IsFloatingPaste)
                    pt.SetAnchor(t.Property1, t.Property2);
            });

        // Push paste size edits back to PasteTool
        this.WhenAnyValue(x => x.PasteSizeW, x => x.PasteSizeH)
            .Subscribe(t =>
            {
                if (ActiveTool is TEdit.Editor.Tools.PasteTool pt && pt.IsFloatingPaste)
                    pt.ResizeFromUI(t.Property1, t.Property2);
            });

        // Build sprites from tile config (Frames data), not from textures
        BuildSpritesFromConfig();

        InitSpriteViews();

        _saveTimer.AutoReset = true;
        _saveTimer.Elapsed += SaveTimerTick;
        // 3 minute save timer
        _saveTimer.Interval = 3 * 60 * 1000;

        // Populate NPC list from static config (world-specific state synced on load)
        RefreshAllNpcs();

    }

    /// <summary>
    /// Build SpriteSheet objects from TileProperty.Frames config data (not from textures).
    /// Preview images are set later when textures are loaded.
    /// </summary>
    public void BuildSpritesFromConfig()
    {
        lock (WorldConfiguration.Sprites2Lock)
        {
            WorldConfiguration.Sprites2.Clear();

            // Debug: Log how many framed tiles we have
            var framedTiles = WorldConfiguration.TileProperties.Where(t => t.IsFramed).ToList();
            var framedWithFrames = framedTiles.Where(t => t.Frames != null && t.Frames.Count > 0).ToList();
            ErrorLogging.LogDebug($"BuildSpritesFromConfig: {framedTiles.Count} framed tiles, {framedWithFrames.Count} with frames data");

            if (framedWithFrames.Count == 0 && framedTiles.Count > 0)
            {
                // Log first few framed tiles to see their state
                foreach (var t in framedTiles.Take(5))
                {
                    ErrorLogging.LogDebug($"  Tile {t.Id} ({t.Name}): IsFramed={t.IsFramed}, Frames={t.Frames?.Count ?? -1}");
                }
            }

            foreach (var tile in WorldConfiguration.TileProperties.Where(t => t.IsFramed && t.Frames != null && t.Frames.Count > 0))
            {
                var sprite = new SpriteSheet
                {
                    Tile = (ushort)tile.Id,
                    Name = tile.Name,
                    LocalizedName = tile.LocalizedName,
                    SizeTiles = tile.FrameSize,
                    SizePixelsRender = tile.TextureGrid,
                    SizePixelsInterval = tile.TextureGrid + tile.FrameGap,
                    IsAnimated = tile.IsAnimated
                };

                // Add a SpriteItemPreview for each frame from config
                int styleIndex = 0;
                foreach (var frame in tile.Frames)
                {
                    var spriteItem = new SpriteItemPreview
                    {
                        Tile = sprite.Tile,
                        Style = styleIndex++,
                        Name = frame.ToString(),
                        LocalizedName = WorldConfiguration.GetLocalizedFrameName(tile, frame),
                        UV = frame.UV,
                        SizeTiles = frame.Size.X > 0 && frame.Size.Y > 0 ? frame.Size : tile.FrameSize[0],
                        SizePixelsInterval = sprite.SizePixelsInterval,
                        Anchor = frame.Anchor,
                        StyleColor = frame.Color.A > 0 ? frame.Color : tile.Color,
                        Preview = null // Set later when textures load
                    };

                    // Set custom preview config for special tiles
                    ConfigureSpecialTilePreview(spriteItem, tile, frame);

                    sprite.Styles.Add(spriteItem);
                }

                WorldConfiguration.Sprites2.Add(sprite);
            }
        }

        ErrorLogging.LogDebug($"BuildSpritesFromConfig: {WorldConfiguration.Sprites2.Count} sprite sheets created from config");
    }

    /// <summary>
    /// Rebuilds the SpriteSheet entry for a single tile without touching other tiles.
    /// Use after saving frame overrides from the sprite editor.
    /// </summary>
    public void RebuildSpriteForTile(int tileId)
    {
        if (tileId >= WorldConfiguration.TileProperties.Count) return;
        var tile = WorldConfiguration.TileProperties[tileId];
        if (!tile.IsFramed || tile.Frames == null || tile.Frames.Count == 0) return;

        var newSprite = new SpriteSheet
        {
            Tile = (ushort)tile.Id,
            Name = tile.Name,
            LocalizedName = tile.LocalizedName,
            SizeTiles = tile.FrameSize,
            SizePixelsRender = tile.TextureGrid,
            SizePixelsInterval = tile.TextureGrid + tile.FrameGap,
            IsAnimated = tile.IsAnimated,
        };

        int styleIndex = 0;
        foreach (var frame in tile.Frames)
        {
            var spriteItem = new SpriteItemPreview
            {
                Tile = newSprite.Tile,
                Style = styleIndex++,
                Name = frame.ToString(),
                LocalizedName = WorldConfiguration.GetLocalizedFrameName(tile, frame),
                UV = frame.UV,
                SizeTiles = frame.Size.X > 0 && frame.Size.Y > 0 ? frame.Size : tile.FrameSize[0],
                SizePixelsInterval = newSprite.SizePixelsInterval,
                Anchor = frame.Anchor,
                StyleColor = frame.Color.A > 0 ? frame.Color : tile.Color,
                Preview = null,
            };
            ConfigureSpecialTilePreview(spriteItem, tile, frame);
            newSprite.Styles.Add(spriteItem);
        }

        lock (WorldConfiguration.Sprites2Lock)
        {
            var existing = WorldConfiguration.Sprites2.FirstOrDefault(s => s.Tile == tileId);
            if (existing != null)
            {
                int idx = WorldConfiguration.Sprites2.IndexOf(existing);
                WorldConfiguration.Sprites2[idx] = newSprite;
            }
            else
            {
                WorldConfiguration.Sprites2.Add(newSprite);
            }
        }

        ErrorLogging.LogDebug($"RebuildSpriteForTile: Rebuilt sprite sheet for tile {tileId} ({tile.Name}) with {newSprite.Styles.Count} styles");
    }

    /// <summary>
    /// Regenerates preview bitmaps for a specific tile's sprite sheet styles.
    /// Call after editing frame data to update the sprite picker and style list.
    /// Must be called on the UI thread.
    /// </summary>
    public void RegeneratePreviewsForTile(int tileId)
    {
        if (Textures == null) return;
        if (!Textures.Tiles.TryGetValue(tileId, out var tex2d) || tex2d == null) return;

        SpriteSheet? sprite;
        lock (WorldConfiguration.Sprites2Lock)
        {
            sprite = WorldConfiguration.Sprites2.FirstOrDefault(s => s.Tile == tileId);
        }
        if (sprite == null) return;

        sprite.SizeTexture = new Geometry.Vector2Short((short)tex2d.Width, (short)tex2d.Height);

        int regenerated = 0;
        foreach (var style in sprite.Styles.OfType<SpriteItemPreview>())
        {
            try
            {
                var uv = TileProperty.GetRenderUV((ushort)tileId, style.UV.X, style.UV.Y);
                var sizeTiles = style.SizeTiles;
                if (sizeTiles.X <= 0 || sizeTiles.Y <= 0 ||
                    sprite.SizePixelsRender.X <= 0 || sprite.SizePixelsRender.Y <= 0)
                    continue;

                int previewW = sizeTiles.X * sprite.SizePixelsRender.X;
                int previewH = sizeTiles.Y * sprite.SizePixelsRender.Y;
                if (previewW <= 0 || previewH <= 0) continue;

                // Extract pixel data from the XNA texture
                var fullBmp = tex2d.Texture2DToWriteableBitmap();
                var preview = new WriteableBitmap(previewW, previewH, 96, 96,
                    System.Windows.Media.PixelFormats.Bgra32, null);

                // Copy tile-by-tile from source texture to preview
                for (int tx = 0; tx < sizeTiles.X; tx++)
                {
                    for (int ty = 0; ty < sizeTiles.Y; ty++)
                    {
                        int srcX = uv.X + tx * sprite.SizePixelsInterval.X;
                        int srcY = uv.Y + ty * sprite.SizePixelsInterval.Y;
                        int dstX = tx * sprite.SizePixelsRender.X;
                        int dstY = ty * sprite.SizePixelsRender.Y;
                        int copyW = sprite.SizePixelsRender.X;
                        int copyH = sprite.SizePixelsRender.Y;

                        // Bounds check
                        if (srcX < 0 || srcY < 0 ||
                            srcX + copyW > fullBmp.PixelWidth ||
                            srcY + copyH > fullBmp.PixelHeight)
                            continue;

                        // Copy pixel region
                        var stride = copyW * 4;
                        var pixels = new byte[stride * copyH];
                        fullBmp.CopyPixels(new System.Windows.Int32Rect(srcX, srcY, copyW, copyH),
                            pixels, stride, 0);
                        preview.WritePixels(new System.Windows.Int32Rect(dstX, dstY, copyW, copyH),
                            pixels, stride, 0);
                    }
                }

                preview.Freeze();
                style.Preview = preview;
                regenerated++;
            }
            catch (Exception ex)
            {
                ErrorLogging.LogDebug($"RegeneratePreviewsForTile: Failed for tile {tileId} style {style.Style}: {ex.Message}");
            }
        }

        ErrorLogging.LogDebug($"RegeneratePreviewsForTile: Regenerated {regenerated} previews for tile {tileId}");
    }

    /// <summary>
    /// Applies autoframe heuristic to a mod tile based on texture dimensions.
    /// Updates TileProperty frames and the SpriteSheet in Sprites2.
    /// Returns 1 if applied, 0 if skipped.
    /// </summary>
    private int ApplyAutoFrameToTile(ushort virtualId, int texWidth, int texHeight, TEditColor color,
        byte[] texData = null, bool isRawImg = false, short[] coordinateHeights = null, bool isAnimated = false)
    {
        if (virtualId >= WorldConfiguration.TileProperties.Count) return 0;
        var prop = WorldConfiguration.TileProperties[virtualId];
        if (!prop.IsFramed) return 0;

        // Use current grid/gap settings (default 16+2)
        int gridX = prop.TextureGrid.X > 0 ? prop.TextureGrid.X : 16;
        int gridY = prop.TextureGrid.Y > 0 ? prop.TextureGrid.Y : 16;
        int gapX = prop.FrameGap.X;
        int gapY = prop.FrameGap.Y;
        int intervalX = gridX + gapX;
        int intervalY = gridY + gapY;

        int cols = intervalX > 0 ? (texWidth + gapX) / intervalX : 1;
        int rows = intervalY > 0 ? (texHeight + gapY) / intervalY : 1;
        if (cols < 1) cols = 1;
        if (rows < 1) rows = 1;

        short fw, fh;
        string reason;

        // Pixel-based frame size detection: check if content bridges cell boundaries.
        // Falls back to dimension heuristic when no pixel data is available.
        if (texData != null && isRawImg && (cols > 1 || rows > 1))
        {
            (fw, fh) = TmodTextureExtractor.DetectFrameSize(
                texData, isRawImg, gridX, gridY, gapX, gapY, cols, rows);
            reason = $"pixel-detected {fw}x{fh}";
        }
        else
        {
            SpriteSheetEditorViewModel.AutoFrameHeuristic(cols, rows, out fw, out fh, out reason);
        }

        // Compute frame dimensions and stride.
        // Priority: 1) explicit CoordinateHeights  2) pixel detection  3) uniform grid
        int strideX = intervalX * fw;
        int strideY;
        int frameW = fw * gridX + (fw - 1) * gapX;
        int frameH;

        if (coordinateHeights != null && coordinateHeights.Length == fh)
        {
            strideY = TmodTextureExtractor.ComputeStrideFromCoordinateHeights(coordinateHeights, gapY);
            frameH = TmodTextureExtractor.ComputeFrameHeightFromCoordinateHeights(coordinateHeights, gapY);
        }
        else if (texData != null && fh > 1)
        {
            strideY = TmodTextureExtractor.DetectVerticalFrameStride(texData, isRawImg, gridY, gapY, fh);
            frameH = fh * gridY + (fh - 1) * gapY;
        }
        else
        {
            strideY = intervalY * fh;
            frameH = fh * gridY + (fh - 1) * gapY;
        }
        var frames = new List<FrameProperty>();
        int index = 0;
        // For animated tiles, only use the first row — animation frames are stacked vertically.
        int maxY = isAnimated ? frameH : texHeight + gapY;
        // Allow tolerance of one gap to handle textures without trailing gap
        for (int y = 0; y + frameH <= maxY; y += strideY)
        {
            for (int x = 0; x + frameW <= texWidth + gapX; x += strideX)
            {
                frames.Add(new FrameProperty
                {
                    Name = $"Frame {index}",
                    UV = new Vector2Short((short)x, (short)y),
                    Size = new Vector2Short(fw, fh),
                });
                index++;
            }
        }

        if (frames.Count == 0) return 0;

        // Update TileProperty
        prop.FrameSize = [new Vector2Short(fw, fh)];
        prop.Frames = frames;

        // Update SpriteSheet in Sprites2
        var grid = new Vector2Short((short)gridX, (short)gridY);
        var interval = grid + prop.FrameGap;
        lock (WorldConfiguration.Sprites2Lock)
        {
            var existing = WorldConfiguration.Sprites2.FirstOrDefault(s => s.Tile == virtualId);
            if (existing != null)
            {
                existing.SizeTiles = prop.FrameSize;
                existing.SizePixelsRender = grid;
                existing.SizePixelsInterval = interval;
                existing.Styles.Clear();

                int styleIndex = 0;
                foreach (var frame in frames)
                {
                    existing.Styles.Add(new SpriteItemPreview
                    {
                        Tile = virtualId,
                        Style = styleIndex++,
                        Name = frame.ToString(),
                        LocalizedName = frame.ToString(),
                        UV = frame.UV,
                        SizeTiles = frame.Size,
                        SizePixelsInterval = interval,
                        Anchor = frame.Anchor,
                        StyleColor = color,
                        Preview = null,
                    });
                }
            }
        }

        ErrorLogging.LogTrace($"AutoFrame: {prop.Name} → {fw}x{fh} ({frames.Count} frames, {reason})");
        return 1;
    }

    /// <summary>
    /// Generates preview bitmaps for a mod tile's sprite styles from a loaded Texture2D.
    /// Called on the graphics thread; dispatches WriteableBitmap creation to the UI thread.
    /// </summary>
    private void GenerateModTilePreviews(ushort virtualId, Microsoft.Xna.Framework.Graphics.Texture2D texture)
    {
        SpriteSheet? sprite;
        lock (WorldConfiguration.Sprites2Lock)
        {
            sprite = WorldConfiguration.Sprites2.FirstOrDefault(s => s.Tile == virtualId);
        }
        if (sprite == null) return;

        sprite.SizeTexture = new Vector2Short((short)texture.Width, (short)texture.Height);
        int renderX = sprite.SizePixelsRender.X;
        int renderY = sprite.SizePixelsRender.Y;
        int intervalX = sprite.SizePixelsInterval.X;
        int intervalY = sprite.SizePixelsInterval.Y;

        foreach (var style in sprite.Styles.OfType<SpriteItemPreview>())
        {
            if (style.Preview != null) continue;

            var sizeTiles = style.SizeTiles;
            if (sizeTiles.X <= 0 || sizeTiles.Y <= 0 || renderX <= 0 || renderY <= 0) continue;

            int previewW = sizeTiles.X * renderX;
            int previewH = sizeTiles.Y * renderY;
            if (previewW <= 0 || previewH <= 0) continue;

            try
            {
                // Build composite preview from grid cells
                var previewPixels = new int[previewW * previewH];
                var uv = style.UV;
                bool hasData = false;

                for (int tx = 0; tx < sizeTiles.X; tx++)
                {
                    for (int ty = 0; ty < sizeTiles.Y; ty++)
                    {
                        int srcX = uv.X + tx * intervalX;
                        int srcY = uv.Y + ty * intervalY;
                        int dstX = tx * renderX;
                        int dstY = ty * renderY;

                        if (srcX < 0 || srcY < 0 || srcX + renderX > texture.Width || srcY + renderY > texture.Height)
                            continue;

                        var cellColors = new Microsoft.Xna.Framework.Color[renderX * renderY];
                        var srcRect = new Microsoft.Xna.Framework.Rectangle(srcX, srcY, renderX, renderY);
                        texture.GetData(0, srcRect, cellColors, 0, cellColors.Length);

                        for (int py = 0; py < renderY; py++)
                        {
                            for (int px = 0; px < renderX; px++)
                            {
                                var c = cellColors[py * renderX + px];
                                if (c.A > 0) hasData = true;
                                // BGRA for WriteableBitmap
                                previewPixels[(dstY + py) * previewW + (dstX + px)] =
                                    (c.A << 24) | (c.R << 16) | (c.G << 8) | c.B;
                            }
                        }
                    }
                }

                if (!hasData) continue;

                var capturedPixels = previewPixels;
                var capturedW = previewW;
                var capturedH = previewH;
                var capturedStyle = style;
                DispatcherHelper.CheckBeginInvokeOnUI(() =>
                {
                    var bmp = new WriteableBitmap(capturedW, capturedH, 96, 96,
                        System.Windows.Media.PixelFormats.Bgra32, null);
                    bmp.WritePixels(new System.Windows.Int32Rect(0, 0, capturedW, capturedH),
                        capturedPixels, capturedW * 4, 0);
                    bmp.Freeze();
                    capturedStyle.Preview = bmp;
                });
            }
            catch (Exception ex)
            {
                ErrorLogging.LogDebug($"GenerateModTilePreviews: Failed for tile {virtualId} style {style.Style}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Registers mod framed tiles as placeholder SpriteSheet entries in Sprites2.
    /// Must be called on the UI thread after RegisterModProperties.
    /// </summary>
    public void RegisterModSprites(TwldData data)
    {
        if (data == null) return;

        var configStore = new ModTileConfigStore(AppDataPaths.DataDir);
        int added = 0;
        int overrideCount = 0;
        lock (WorldConfiguration.Sprites2Lock)
        {
            for (int i = 0; i < data.TileMap.Count; i++)
            {
                var entry = data.TileMap[i];
                if (!entry.FrameImportant) continue;
                if (!data.MapIndexToVirtualTileId.TryGetValue(i, out ushort virtualId)) continue;

                // Skip if already registered
                if (WorldConfiguration.Sprites2.Any(s => s.Tile == virtualId)) continue;

                var prop = virtualId < WorldConfiguration.TileProperties.Count
                    ? WorldConfiguration.TileProperties[virtualId]
                    : null;

                var color = prop?.Color ?? TwldFile.GenerateModColor(entry.FullName);

                // Check for user override
                var modName = entry.FullName.Contains(':') ? entry.FullName[..entry.FullName.IndexOf(':')] : entry.FullName;
                var tileName = entry.FullName.Contains(':') ? entry.FullName[(entry.FullName.IndexOf(':') + 1)..] : entry.FullName;
                var tileOverride = configStore.GetTileOverride(modName, tileName);

                if (tileOverride?.Frames != null && tileOverride.Frames.Count > 0)
                {
                    // Build sprite sheet from user override data
                    var sprite = new SpriteSheet
                    {
                        Tile = virtualId,
                        Name = entry.FullName,
                        LocalizedName = entry.FullName,
                        SizeTiles = tileOverride.FrameSize ?? [new Geometry.Vector2Short(1, 1)],
                        SizePixelsRender = tileOverride.TextureGrid,
                        SizePixelsInterval = tileOverride.TextureGrid + tileOverride.FrameGap,
                        IsAnimated = tileOverride.IsAnimated,
                    };

                    int styleIndex = 0;
                    foreach (var frame in tileOverride.Frames)
                    {
                        var sizeTiles = (frame.Size.X > 0 && frame.Size.Y > 0)
                            ? frame.Size
                            : (tileOverride.FrameSize?.Length > 0 ? tileOverride.FrameSize[0] : new Geometry.Vector2Short(1, 1));

                        sprite.Styles.Add(new SpriteItemPreview
                        {
                            Tile = virtualId,
                            Style = styleIndex++,
                            Name = frame.ToString(),
                            LocalizedName = frame.ToString(),
                            UV = frame.UV,
                            SizeTiles = sizeTiles,
                            SizePixelsInterval = sprite.SizePixelsInterval,
                            Anchor = frame.Anchor,
                            StyleColor = frame.Color.A > 0 ? frame.Color : color,
                            Preview = null, // Set later when textures load
                        });
                    }

                    WorldConfiguration.Sprites2.Add(sprite);
                    added++;
                    overrideCount++;
                }
                else
                {
                    // Create a placeholder preview bitmap (16x16 colored square)
                    var preview = CreateColoredPreview(color);

                    var spriteItem = new SpriteItemPreview
                    {
                        Tile = virtualId,
                        Style = 0,
                        Name = entry.FullName,
                        LocalizedName = entry.FullName,
                        UV = new Geometry.Vector2Short(0, 0),
                        SizeTiles = new Geometry.Vector2Short(1, 1),
                        SizeTexture = new Geometry.Vector2Short(16, 16),
                        SizePixelsInterval = new Geometry.Vector2Short(18, 18),
                        Preview = preview,
                    };

                    var sprite = new SpriteSheet
                    {
                        Tile = virtualId,
                        Name = entry.FullName,
                        LocalizedName = entry.FullName,
                        SizeTiles = new[] { new Geometry.Vector2Short(1, 1) },
                        SizePixelsRender = new Geometry.Vector2Short(16, 16),
                        SizePixelsInterval = new Geometry.Vector2Short(18, 18),
                        SizeTexture = new Geometry.Vector2Short(16, 16),
                    };
                    sprite.Styles.Add(spriteItem);

                    WorldConfiguration.Sprites2.Add(sprite);
                    added++;
                }
            }
        }

        if (added > 0)
        {
            ErrorLogging.LogDebug($"RegisterModSprites: {added} mod framed tile sprites added ({overrideCount} with user overrides)");
            // Reinitialize sprite views so the new entries appear
            InitSpriteViews();
        }
    }

    /// <summary>
    /// Creates a 16x16 WriteableBitmap filled with the given color. Must be called on UI thread.
    /// </summary>
    private static System.Windows.Media.Imaging.WriteableBitmap CreateColoredPreview(TEditColor color)
    {
        const int size = 16;
        var bmp = new System.Windows.Media.Imaging.WriteableBitmap(size, size, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null);
        bmp.Lock();
        unsafe
        {
            var pixels = (int*)bmp.BackBuffer;
            int bgra = (color.A << 24) | (color.R << 16) | (color.G << 8) | color.B;
            for (int i = 0; i < size * size; i++)
                pixels[i] = bgra;
        }
        bmp.AddDirtyRect(new System.Windows.Int32Rect(0, 0, size, size));
        bmp.Unlock();
        return bmp;
    }

    /// <summary>
    /// Finds .tmod files for mods used by the world, extracts tile/wall textures,
    /// and queues them for loading into the texture dictionary on the graphics thread.
    /// Call on the UI thread after RegisterModProperties + RegisterModSprites.
    /// </summary>
    public void LoadModTextures(TwldData data)
    {
        if (data == null || Textures == null)
        {
            ErrorLogging.LogDebug("LoadModTextures: Skipped — data or Textures is null");
            return;
        }

        var configStore = new ModTileConfigStore(AppDataPaths.DataDir);
        var usedMods = TwldFile.GetUsedModNames(data);
        if (usedMods.Count == 0)
        {
            ErrorLogging.LogDebug("LoadModTextures: No mods referenced in .twld header");
            return;
        }

        ErrorLogging.LogDebug($"LoadModTextures: World references {usedMods.Count} mod(s): {string.Join(", ", usedMods)}");

        var tileNameToId = TwldFile.BuildTileNameToVirtualIdMap(data);
        var wallNameToId = TwldFile.BuildWallNameToVirtualIdMap(data);
        ErrorLogging.LogDebug($"LoadModTextures: {tileNameToId.Count} tile mappings, {wallNameToId.Count} wall mappings");

        // Collect mod item names referenced in world chests for item texture loading
        var modItemNames = new HashSet<(string ModName, string ItemName)>();
        if (CurrentWorld?.Chests != null)
        {
            foreach (var chest in CurrentWorld.Chests)
            {
                if (chest?.Items == null) continue;
                foreach (var item in chest.Items)
                {
                    if (item.IsModItem)
                        modItemNames.Add((item.ModName, item.ModItemName));
                }
            }
        }

        if (tileNameToId.Count == 0 && wallNameToId.Count == 0 && modItemNames.Count == 0)
        {
            ErrorLogging.LogDebug("LoadModTextures: No tile/wall/item mappings — nothing to load");
            return;
        }

        ErrorLogging.LogDebug($"LoadModTextures: {modItemNames.Count} unique mod items referenced in chests");

        // Search for .tmod files
        var searchPaths = GetTmodSearchPaths();
        ErrorLogging.LogDebug($"LoadModTextures: Search paths: {string.Join("; ", searchPaths)}");

        int totalTiles = 0, totalWalls = 0, totalItems = 0;
        int modsFound = 0, modsNotFound = 0;
        var missingMods = new List<string>();

        ModItemPreviewCache.Clear();

        foreach (var modName in usedMods)
        {
            string tmodPath = FindTmodFile(modName, searchPaths);
            if (tmodPath == null)
            {
                ErrorLogging.LogDebug($"LoadModTextures: .tmod not found for mod '{modName}'");
                modsNotFound++;
                missingMods.Add(modName);
                continue;
            }

            ErrorLogging.LogDebug($"LoadModTextures: Found {modName} at {tmodPath}");
            modsFound++;

            try
            {
                var extractor = TmodTextureExtractor.Open(tmodPath);

                // Extract and queue tile textures
                var tileTextures = extractor.ExtractTileTextures();
                int modTileMatches = 0, modTileSkipped = 0;
                int autoFramed = 0;
                foreach (var (tileName, tex) in tileTextures)
                {
                    if (!tileNameToId.TryGetValue((modName, tileName), out ushort virtualId))
                    {
                        modTileSkipped++;
                        continue;
                    }

                    // Sample color from first frame of texture data
                    var sampledColor = TmodTextureExtractor.SampleFirstFrameColor(tex.Data, tex.IsRawImg);
                    if (sampledColor.HasValue && virtualId < WorldConfiguration.TileProperties.Count)
                    {
                        WorldConfiguration.TileProperties[virtualId].Color = sampledColor.Value;
                    }

                    // Apply autoframe heuristic for tiles without explicit frame overrides.
                    // If override has CoordinateHeights but no Frames, use those heights for stride.
                    var tileOverride = configStore.GetTileOverride(modName, tileName);
                    if (tileOverride == null || (tileOverride.Frames == null && tileOverride.CoordinateHeights != null))
                    {
                        var dims = TmodTextureExtractor.ReadTextureDimensions(tex.Data, tex.IsRawImg);
                        if (dims.HasValue)
                            autoFramed += ApplyAutoFrameToTile(virtualId, dims.Value.Width, dims.Value.Height,
                                sampledColor ?? TEditColor.White, tex.Data, tex.IsRawImg,
                                tileOverride?.CoordinateHeights, tileOverride?.IsAnimated ?? false);
                    }

                    // Pre-populate the dictionary with the default texture as placeholder
                    // so GetTile won't try to load a non-existent .xnb file
                    if (!Textures.Tiles.ContainsKey(virtualId))
                        Textures.Tiles[virtualId] = Textures.DefaultTexture;

                    // Queue actual texture creation for the graphics thread
                    var capturedTex = tex;
                    var capturedId = virtualId;
                    var capturedName = $"{modName}:{tileName}";
                    Textures.QueueTextureCreation(() =>
                    {
                        var texture2d = capturedTex.IsRawImg
                            ? LoadRawImgTexture(capturedTex.Data)
                            : Textures.LoadTextureFromPngBytes(capturedTex.Data);

                        if (texture2d != null && texture2d != Textures.DefaultTexture)
                        {
                            Textures.Tiles[capturedId] = texture2d;
                            ErrorLogging.LogTrace($"LoadModTextures: Loaded tile texture {capturedName} → virtualId={capturedId} ({texture2d.Width}x{texture2d.Height})");

                            // Generate sprite previews now that texture is available
                            GenerateModTilePreviews(capturedId, texture2d);
                        }
                        else
                        {
                            ErrorLogging.LogDebug($"LoadModTextures: Failed to create Texture2D for tile {capturedName} (rawimg={capturedTex.IsRawImg}, bytes={capturedTex.Data.Length})");
                        }
                    });
                    modTileMatches++;
                    totalTiles++;
                }

                // Reverse lookup: find tile map entries that had no matching texture,
                // trying fuzzy name matching (Tile suffix, etc.)
                var matchedVirtualIds = new HashSet<ushort>();
                foreach (var (tileName, _) in tileTextures)
                {
                    if (tileNameToId.TryGetValue((modName, tileName), out ushort vid))
                        matchedVirtualIds.Add(vid);
                }

                foreach (var ((mapModName, mapTileName), mapVirtualId) in tileNameToId)
                {
                    if (!string.Equals(mapModName, modName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (matchedVirtualIds.Contains(mapVirtualId)) continue;

                    // Try common naming variations
                    var candidateList = new List<string>
                    {
                        mapTileName + "Tile",                    // AbyssCoral → AbyssCoralTile
                        mapTileName + "Block",                   // SulphurousSand → SulphurousSandBlock
                    };
                    if (mapTileName.EndsWith("Tile", StringComparison.Ordinal))
                        candidateList.Add(mapTileName[..^4]);    // AbyssCoralTile → AbyssCoral
                    if (mapTileName.EndsWith("Block", StringComparison.Ordinal))
                        candidateList.Add(mapTileName[..^5]);
                    // Hostile* → Player* (turrets sharing textures with player variants)
                    if (mapTileName.StartsWith("Hostile", StringComparison.Ordinal))
                        candidateList.Add("Player" + mapTileName[7..]);
                    // DraedonLabTurret → PlayerLabTurret
                    if (mapTileName.StartsWith("Draedon", StringComparison.Ordinal))
                        candidateList.Add("Player" + mapTileName[7..]);
                    string[] candidates = candidateList.ToArray();

                    ExtractedTexture? matchedTex = null;
                    string? matchedName = null;
                    foreach (var candidate in candidates)
                    {
                        if (candidate != null && tileTextures.TryGetValue(candidate, out var candidateTex))
                        {
                            matchedTex = candidateTex;
                            matchedName = candidate;
                            break;
                        }
                    }

                    if (matchedTex != null)
                    {
                        // Process this fuzzy-matched tile
                        var tex = matchedTex;
                        var sampledColor = TmodTextureExtractor.SampleFirstFrameColor(tex.Data, tex.IsRawImg);
                        if (sampledColor.HasValue && mapVirtualId < WorldConfiguration.TileProperties.Count)
                            WorldConfiguration.TileProperties[mapVirtualId].Color = sampledColor.Value;

                        var tileOvr = configStore.GetTileOverride(modName, mapTileName);
                        if (tileOvr == null || (tileOvr.Frames == null && tileOvr.CoordinateHeights != null))
                        {
                            var dims = TmodTextureExtractor.ReadTextureDimensions(tex.Data, tex.IsRawImg);
                            if (dims.HasValue)
                                autoFramed += ApplyAutoFrameToTile(mapVirtualId, dims.Value.Width, dims.Value.Height,
                                    sampledColor ?? TEditColor.White, tex.Data, tex.IsRawImg,
                                    tileOvr?.CoordinateHeights, tileOvr?.IsAnimated ?? false);
                        }

                        if (!Textures.Tiles.ContainsKey(mapVirtualId))
                            Textures.Tiles[mapVirtualId] = Textures.DefaultTexture;

                        var capturedTex = tex;
                        var capturedId = mapVirtualId;
                        var capturedName = $"{modName}:{mapTileName}";
                        Textures.QueueTextureCreation(() =>
                        {
                            var texture2d = capturedTex.IsRawImg
                                ? LoadRawImgTexture(capturedTex.Data)
                                : Textures.LoadTextureFromPngBytes(capturedTex.Data);
                            if (texture2d != null && texture2d != Textures.DefaultTexture)
                            {
                                Textures.Tiles[capturedId] = texture2d;
                                ErrorLogging.LogTrace($"LoadModTextures: Loaded tile texture {capturedName} (fuzzy: {matchedName}) → virtualId={capturedId} ({texture2d.Width}x{texture2d.Height})");
                                GenerateModTilePreviews(capturedId, texture2d);
                            }
                        });
                        modTileMatches++;
                        totalTiles++;
                        matchedVirtualIds.Add(mapVirtualId);
                        ErrorLogging.LogTrace($"LoadModTextures: Fuzzy-matched tile '{mapModName}:{mapTileName}' → texture '{matchedName}'");
                    }
                    else
                    {
                        ErrorLogging.LogDebug($"LoadModTextures: Unmatched tile '{mapModName}:{mapTileName}' (virtualId={mapVirtualId}) — no texture found in .tmod");
                    }
                }

                // Extract and queue wall textures
                // Iterate over .twld wall entries and find matching textures.
                // tModLoader "Unsafe" walls share textures with their Safe counterparts,
                // so try stripping "Unsafe" prefix if exact match fails.
                var wallTextures = extractor.ExtractWallTextures();
                int modWallMatches = 0, modWallSkipped = 0;
                var wallsQueued = new HashSet<ushort>();
                foreach (var (key, virtualId) in wallNameToId)
                {
                    if (!string.Equals(key.ModName, modName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string wallName = key.WallName;
                    if (!wallTextures.TryGetValue(wallName, out var tex))
                    {
                        // Try stripping "Unsafe" prefix — Unsafe walls share textures with Safe variants
                        if (wallName.StartsWith("Unsafe", StringComparison.OrdinalIgnoreCase))
                        {
                            string baseName = wallName.Substring(6);
                            wallTextures.TryGetValue(baseName, out tex);
                        }
                        // Try stripping "Safe" prefix — Safe walls may share textures with base name
                        else if (wallName.StartsWith("Safe", StringComparison.OrdinalIgnoreCase))
                        {
                            string baseName = wallName.Substring(4);
                            wallTextures.TryGetValue(baseName, out tex);
                        }
                    }

                    if (tex == null)
                    {
                        modWallSkipped++;
                        ErrorLogging.LogDebug($"LoadModTextures: Unmatched wall '{modName}:{wallName}' (virtualId={virtualId})");
                        continue;
                    }

                    if (!wallsQueued.Add(virtualId))
                        continue; // already queued this virtual ID

                    // Sample color from first frame of wall texture data
                    var sampledColor = TmodTextureExtractor.SampleFirstFrameColor(tex.Data, tex.IsRawImg);
                    if (sampledColor.HasValue && virtualId < WorldConfiguration.WallProperties.Count)
                    {
                        WorldConfiguration.WallProperties[virtualId].Color = sampledColor.Value;
                    }

                    if (!Textures.Walls.ContainsKey(virtualId))
                        Textures.Walls[virtualId] = Textures.DefaultTexture;

                    var capturedTex = tex;
                    var capturedId = virtualId;
                    var capturedName = $"{modName}:{wallName}";
                    Textures.QueueTextureCreation(() =>
                    {
                        var texture2d = capturedTex.IsRawImg
                            ? LoadRawImgTexture(capturedTex.Data)
                            : Textures.LoadTextureFromPngBytes(capturedTex.Data);

                        if (texture2d != null && texture2d != Textures.DefaultTexture)
                        {
                            Textures.Walls[capturedId] = texture2d;
                            ErrorLogging.LogTrace($"LoadModTextures: Loaded wall texture {capturedName} → virtualId={capturedId} ({texture2d.Width}x{texture2d.Height})");
                        }
                        else
                        {
                            ErrorLogging.LogDebug($"LoadModTextures: Failed to create Texture2D for wall {capturedName} (rawimg={capturedTex.IsRawImg}, bytes={capturedTex.Data.Length})");
                        }
                    });
                    modWallMatches++;
                    totalWalls++;
                }

                // Extract item textures for mod items referenced in chests
                var modItemsForThisMod = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (mn, itemName) in modItemNames)
                {
                    if (string.Equals(mn, modName, StringComparison.OrdinalIgnoreCase))
                        modItemsForThisMod.Add(itemName);
                }

                int modItemMatches = 0;
                if (modItemsForThisMod.Count > 0)
                {
                    var itemTextures = extractor.ExtractItemTextures();
                    foreach (var itemName in modItemsForThisMod)
                    {
                        if (!itemTextures.TryGetValue(itemName, out var tex))
                            continue;

                        var capturedTex = tex;
                        var capturedModName = modName;
                        var capturedItemName = itemName;
                        DispatcherHelper.CheckBeginInvokeOnUI(() =>
                        {
                            var preview = CreateModItemPreview(capturedTex);
                            if (preview != null)
                            {
                                ModItemPreviewCache.SetPreview(capturedModName, capturedItemName, preview);
                            }
                        });
                        modItemMatches++;
                        totalItems++;
                    }
                }

                ErrorLogging.LogDebug($"LoadModTextures: {modName} — tiles: {modTileMatches} matched ({autoFramed} auto-framed), {modTileSkipped} unmatched of {tileTextures.Count} extracted; walls: {modWallMatches} matched, {modWallSkipped} unmatched of {wallTextures.Count} extracted; items: {modItemMatches} of {modItemsForThisMod.Count} needed");
            }
            catch (Exception ex)
            {
                ErrorLogging.LogWarn($"LoadModTextures: Error processing {modName}: {ex.Message}");
                ErrorLogging.LogException(ex);
            }
        }

        ErrorLogging.LogDebug($"LoadModTextures: Complete — {modsFound}/{usedMods.Count} mods found, {totalTiles} tile textures queued, {totalWalls} wall textures queued, {totalItems} item previews queued, {modsNotFound} mods not found on disk");

        if (missingMods.Count > 0)
        {
            var modList = string.Join(", ", missingMods);
            ErrorLogging.LogWarn($"Missing .tmod files for: {modList}");
            App.SnackbarService?.Show(
                "Missing Mod Files",
                $"{missingMods.Count} mod(s) not found on disk: {modList}. Mod tiles and items from these mods will not render correctly.",
                Wpf.Ui.Controls.ControlAppearance.Caution,
                Wpf.Ui.Controls.SymbolRegular.Warning20,
                System.TimeSpan.FromSeconds(10));
        }
    }

    private Microsoft.Xna.Framework.Graphics.Texture2D LoadRawImgTexture(byte[] rawImgData)
    {
        var decoded = TmodTextureExtractor.DecodeRawImg(rawImgData);
        if (decoded == null)
        {
            ErrorLogging.LogDebug($"LoadModTextures: rawimg decode failed ({rawImgData.Length} bytes)");
            return Textures.DefaultTexture;
        }

        var (width, height, rgba) = decoded.Value;
        return Textures.LoadTextureFromRgba(width, height, rgba);
    }

    /// <summary>
    /// Creates a 24x24 WPF WriteableBitmap preview from an extracted mod item texture.
    /// Must be called on the UI thread.
    /// </summary>
    private static WriteableBitmap CreateModItemPreview(ExtractedTexture tex)
    {
        const int PreviewSize = 24;

        try
        {
            if (tex.IsRawImg)
            {
                var decoded = TmodTextureExtractor.DecodeRawImg(tex.Data);
                if (decoded == null) return null;

                var (width, height, rgba) = decoded.Value;
                return CreateScaledPreviewFromRgba(rgba, width, height, PreviewSize);
            }
            else
            {
                // PNG — decode via WPF BitmapImage
                using var ms = new MemoryStream(tex.Data);
                var bitmapImage = new BitmapImage();
                bitmapImage.BeginInit();
                bitmapImage.StreamSource = ms;
                bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                bitmapImage.EndInit();
                bitmapImage.Freeze();

                int width = bitmapImage.PixelWidth;
                int height = bitmapImage.PixelHeight;
                if (width <= 0 || height <= 0) return null;

                // Convert to BGRA pixel array
                var stride = width * 4;
                var pixels = new byte[height * stride];
                bitmapImage.CopyPixels(pixels, stride, 0);

                // Convert BGRA to RGBA for our helper
                var rgba = new byte[pixels.Length];
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    rgba[i] = pixels[i + 2];     // R from B
                    rgba[i + 1] = pixels[i + 1]; // G
                    rgba[i + 2] = pixels[i];     // B from R
                    rgba[i + 3] = pixels[i + 3]; // A
                }

                return CreateScaledPreviewFromRgba(rgba, width, height, PreviewSize);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"CreateModItemPreview: Failed — {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Creates a scaled WriteableBitmap from RGBA pixel data, fitting within maxSize x maxSize.
    /// </summary>
    private static WriteableBitmap CreateScaledPreviewFromRgba(byte[] rgba, int srcWidth, int srcHeight, int maxSize)
    {
        double scale = 1.0;
        if (srcWidth > maxSize || srcHeight > maxSize)
            scale = Math.Min((double)maxSize / srcWidth, (double)maxSize / srcHeight);

        int dstWidth = Math.Max(1, (int)(srcWidth * scale));
        int dstHeight = Math.Max(1, (int)(srcHeight * scale));
        int offsetX = (maxSize - dstWidth) / 2;
        int offsetY = (maxSize - dstHeight) / 2;

        var output = new int[maxSize * maxSize];

        for (int dy = 0; dy < dstHeight; dy++)
        {
            int srcY = Math.Min((int)(dy / scale), srcHeight - 1);
            for (int dx = 0; dx < dstWidth; dx++)
            {
                int srcX = Math.Min((int)(dx / scale), srcWidth - 1);
                int srcOff = (srcY * srcWidth + srcX) * 4;

                byte r = rgba[srcOff];
                byte g = rgba[srcOff + 1];
                byte b = rgba[srcOff + 2];
                byte a = rgba[srcOff + 3];

                // BGRA format for WriteableBitmap
                output[(offsetY + dy) * maxSize + (offsetX + dx)] = (a << 24) | (r << 16) | (g << 8) | b;
            }
        }

        var bmp = new WriteableBitmap(maxSize, maxSize, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        bmp.Lock();
        unsafe
        {
            var pixels = (int*)bmp.BackBuffer;
            for (int i = 0; i < output.Length; i++)
                pixels[i] = output[i];
        }
        bmp.AddDirtyRect(new System.Windows.Int32Rect(0, 0, maxSize, maxSize));
        bmp.Unlock();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>
    /// Returns search paths for .tmod files, in priority order.
    /// </summary>
    private static List<string> GetTmodSearchPaths()
    {
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddIfExists(string path)
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path) && seen.Add(Path.GetFullPath(path)))
                paths.Add(Path.GetFullPath(path));
        }

        // tModLoader Mods folder
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        AddIfExists(Path.Combine(userProfile, "Documents", "My Games", "Terraria", "tModLoader", "Mods"));

        // User-configured Steam Workshop path (highest priority for workshop)
        string userWorkshopPath = UserSettingsService.Current?.SteamWorkshopPath;
        AddIfExists(userWorkshopPath);

        // Autodetect from Steam library folders (registry + libraryfolders.vdf)
        string autoWorkshopPath = DependencyChecker.AutodetectSteamWorkshopPath();
        AddIfExists(autoWorkshopPath);

        return paths;
    }

    /// <summary>
    /// Finds a .tmod file for the given mod name, searching in priority order.
    /// </summary>
    private static string FindTmodFile(string modName, List<string> searchPaths)
    {
        string tmodFileName = modName + ".tmod";

        foreach (var searchPath in searchPaths)
        {
            // Direct match: {searchPath}/{modName}.tmod
            string directPath = Path.Combine(searchPath, tmodFileName);
            if (File.Exists(directPath))
                return directPath;

            if (!Directory.Exists(searchPath))
                continue;

            try
            {
                // Workshop-style: {searchPath}/{workshopId}/{version}/{modName}.tmod
                // Steam workshop mods have numbered subdirectories with version subfolders
                foreach (var workshopIdDir in Directory.EnumerateDirectories(searchPath))
                {
                    // Check directly in workshopId folder
                    string workshopPath = Path.Combine(workshopIdDir, tmodFileName);
                    if (File.Exists(workshopPath))
                        return workshopPath;

                    // Check version subdirectories (e.g., "2025.12", "2025.4")
                    // Sort descending to prefer the latest version
                    string bestMatch = null;
                    string bestVersion = null;
                    Version bestParsed = null;
                    foreach (var versionDir in Directory.EnumerateDirectories(workshopIdDir))
                    {
                        string versionPath = Path.Combine(versionDir, tmodFileName);
                        if (File.Exists(versionPath))
                        {
                            string versionName = Path.GetFileName(versionDir);
                            // Use Version.TryParse for proper numeric comparison
                            // (e.g. "2025.12" > "2025.9", not string compare where "9" > "1")
                            if (Version.TryParse(versionName, out var parsed))
                            {
                                if (bestParsed == null || parsed > bestParsed)
                                {
                                    bestMatch = versionPath;
                                    bestVersion = versionName;
                                    bestParsed = parsed;
                                }
                            }
                            else if (bestMatch == null || string.Compare(versionName, bestVersion, StringComparison.OrdinalIgnoreCase) > 0)
                            {
                                bestMatch = versionPath;
                                bestVersion = versionName;
                            }
                        }
                    }
                    if (bestMatch != null)
                    {
                        ErrorLogging.LogTrace($"FindTmodFile: {modName} found in workshop version {bestVersion}");
                        return bestMatch;
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLogging.LogWarn($"LoadModTextures: Error searching path {searchPath}: {ex.Message}");
            }
        }

        return null;
    }

    /// <summary>
    /// Configure custom preview settings for special tiles that need non-standard preview rendering.
    /// </summary>
    private static void ConfigureSpecialTilePreview(SpriteItemPreview spriteItem, TileProperty tile, FrameProperty frame)
    {
        // DeadCellsDisplayJar (tile 698) - texture has 3 layers stacked vertically
        // Y=0: Main jar (36x44px), Y=46: Foreground border, Y=92: Background glow
        // Preview should only show the main jar layer (Y=0)
        // Tile UV.X values are 0, 18, 36 for variants 0, 1, 2
        // But jar texture has variants at X=0, 38, 76 (each 38px apart)
        if (tile.Id == (int)TileType.DeadCellsDisplayJar)
        {
            int variant = frame.UV.X / 18;  // 0, 18, 36 -> 0, 1, 2
            int sourceX = variant * 38;      // 0, 1, 2 -> 0, 38, 76
            spriteItem.PreviewConfig = new PreviewConfig
            {
                TextureType = PreviewTextureType.Tile,
                SourceRect = new System.Drawing.Rectangle(sourceX, 0, 36, 44),
                Offset = new Geometry.Vector2Short(-10, 0) // Jar renders with -10px X offset
            };
        }
        // Sleeping Digtoise (tile 751) - 56x46 texture with 7 animation frames
        // Only render from anchor tile (frameX == 0 && frameY == 0)
        // Center 56x46 sprite over 32x32 tile area: offset -12px X, -7px Y
        else if (tile.Id == 751)
        {
            spriteItem.PreviewConfig = new PreviewConfig
            {
                TextureType = PreviewTextureType.Tile,
                SourceRect = new System.Drawing.Rectangle(0, 0, 56, 46),
                Offset = new Geometry.Vector2Short(-12, -7)
            };
        }
        // Chillet Egg (tile 752) - 36x38 texture
        // Only render from anchor tile (frameX == 0 && frameY == 0)
        // Offset: -2px X, +5px Y
        else if (tile.Id == 752)
        {
            spriteItem.PreviewConfig = new PreviewConfig
            {
                TextureType = PreviewTextureType.Tile,
                SourceRect = new System.Drawing.Rectangle(0, 0, 36, 38),
                Offset = new Geometry.Vector2Short(-2, 2)
            };
        }
        // Tree tiles (tile 5) - identify tree tops and branches logic:
        // frameY >= 198 AND frameX >= 22 triggers tree foliage rendering
        // frameX == 22: tree top (uses Tree_Tops texture)
        // frameX == 44: left branch (uses Tree_Branches texture)
        // frameX == 66: right branch (uses Tree_Branches texture)
        // Variant index = (frameY - 198) / 22 gives 0, 1, or 2 for variants A, B, C
        else if (tile.Id == 5)
        {
            int frameX = frame.UV.X;
            int frameY = frame.UV.Y;

            // Tree foliage: frameY >= 198 AND frameX >= 22
            if (frameY >= 198 && frameX >= 22)
            {
                // Calculate variant index from frameY (0, 1, or 2)
                int variant = (frameY - 198) / 22;

                if (frameX == 22)
                {
                    // Tree top - use Tree_Tops_0 texture
                    // Variants are arranged horizontally at 82px intervals (80px width + 2px gap)
                    // Offset: Bottom anchor - center X, anchor Y at bottom of tile
                    // X = (16-80)/2 = -32, Y = (16-80) = -64
                    spriteItem.PreviewConfig = new PreviewConfig
                    {
                        TextureType = PreviewTextureType.TreeTops,
                        TextureStyle = 0, // Forest tree style
                        SourceRect = new System.Drawing.Rectangle(variant * 82, 0, 80, 80),
                        Offset = new Geometry.Vector2Short(-32, -64)
                    };
                }
                else if (frameX == 44)
                {
                    // Left branch - use Tree_Branches_0 texture, left side (X=0)
                    // Variants are arranged vertically at 42px intervals (40px height + 2px gap)
                    // Offset: Right anchor - anchor X at right of tile, center Y
                    // X = (16-40) = -24, Y = (16-40)/2 = -12
                    spriteItem.PreviewConfig = new PreviewConfig
                    {
                        TextureType = PreviewTextureType.TreeBranch,
                        TextureStyle = 0,
                        SourceRect = new System.Drawing.Rectangle(0, variant * 42, 40, 40),
                        Offset = new Geometry.Vector2Short(-24, -12)
                    };
                }
                else if (frameX == 66)
                {
                    // Right branch - use Tree_Branches_0 texture, right side (X=42)
                    // Variants are arranged vertically at 42px intervals (40px height + 2px gap)
                    // Offset: Left anchor - anchor X at left of tile, center Y
                    // X = 0, Y = (16-40)/2 = -12
                    spriteItem.PreviewConfig = new PreviewConfig
                    {
                        TextureType = PreviewTextureType.TreeBranch,
                        TextureStyle = 0,
                        SourceRect = new System.Drawing.Rectangle(42, variant * 42, 40, 40),
                        Offset = new Geometry.Vector2Short(0, -12)
                    };
                }
            }
            else
            {
                // Tree trunk tiles - use Tiles_5_{treeType} texture based on biome
                // SourceRect uses the tile's UV coordinates
                spriteItem.PreviewConfig = new PreviewConfig
                {
                    TextureType = PreviewTextureType.Tree,
                    TextureStyle = -1, // Default forest tree, will be overridden dynamically
                    SourceRect = new System.Drawing.Rectangle(frameX, frameY, 16, 16),
                    Offset = new Geometry.Vector2Short(0, 0)
                };
            }
        }
        // Palm trees (tile 323) - similar to regular trees but uses sand-based biomes
        // Palm tops: U >= 88 && U <= 132 (use Tree_Tops_15)
        // Palm trunks: everything else (use Tiles_323)
        else if (tile.Id == 323)
        {
            int frameX = frame.UV.X;
            int frameY = frame.UV.Y;

            if (frameX >= 88 && frameX <= 132)
            {
                // Palm tree top - use Tree_Tops_15 texture
                // source.X = frame variant based on U, source.Y = treeType * 82
                int frameVariant = (frameX - 88) / 22; // 0, 1, or 2
                spriteItem.PreviewConfig = new PreviewConfig
                {
                    TextureType = PreviewTextureType.PalmTreeTop,
                    TextureStyle = 0, // Will be determined dynamically for source.Y
                    SourceRect = new System.Drawing.Rectangle(frameVariant * 82, 0, 80, 80),
                    Offset = new Geometry.Vector2Short(-32, -64) // Bottom anchor
                };
            }
            else
            {
                // Palm tree trunk - use Tiles_323 texture
                // source.Y is replaced by treeType * 22 (not added)
                // Frame size is 20x20 (textureGrid), srcRect.X is preserved for horizontal position
                spriteItem.PreviewConfig = new PreviewConfig
                {
                    TextureType = PreviewTextureType.PalmTree,
                    TextureStyle = 0, // Will be determined dynamically
                    SourceRect = new System.Drawing.Rectangle(frameX, 0, 20, 20), // Y=0 will be replaced by palmType * 22
                    Offset = new Geometry.Vector2Short(-2, -2) // Adjust for 20x20 frame vs 16x16 tile
                };
            }
        }
        // Gem Trees (583-589), Vanity Trees (596, 616), Ash Tree (634)
        // Same foliage detection as regular trees but with fixed tree style indices
        else if (tile.Id >= 583 && tile.Id <= 589)
        {
            // Gem trees: style = tileId - 583 + 22 (indices 22-28)
            int treeStyle = tile.Id - 583 + 22;
            ConfigureTreePreview(spriteItem, frame.UV.X, frame.UV.Y, treeStyle);
        }
        else if (tile.Id == 596 || tile.Id == 616)
        {
            // Vanity trees: 596 Sakura = 29, 616 Willow = 30
            int treeStyle = tile.Id == 596 ? 29 : 30;
            ConfigureTreePreview(spriteItem, frame.UV.X, frame.UV.Y, treeStyle);
        }
        else if (tile.Id == 634)
        {
            // Ash tree: style = 31
            ConfigureTreePreview(spriteItem, frame.UV.X, frame.UV.Y, 31);
        }
    }

    private static void ConfigureTreePreview(SpriteItem spriteItem, int frameX, int frameY, int treeStyle)
    {
        // Tree foliage: frameY >= 198 AND frameX >= 22
        if (frameY >= 198 && frameX >= 22)
        {
            // Calculate variant index from frameY (0, 1, or 2)
            int variant = (frameY - 198) / 22;

            if (frameX == 22)
            {
                // Tree top - use Tree_Tops texture
                // Dimensions vary by tree style:
                // - Gem trees (22-28), Ash tree (31): 116x96
                // - Vanity trees (29-30): 118x96
                // - Default (normal trees): 80x80
                int topWidth, topHeight;
                if (treeStyle >= 22 && treeStyle <= 28 || treeStyle == 31)
                {
                    topWidth = 116;
                    topHeight = 96;
                }
                else if (treeStyle == 29 || treeStyle == 30)
                {
                    topWidth = 118;
                    topHeight = 96;
                }
                else
                {
                    topWidth = 80;
                    topHeight = 80;
                }

                spriteItem.PreviewConfig = new PreviewConfig
                {
                    TextureType = PreviewTextureType.TreeTops,
                    TextureStyle = treeStyle,
                    SourceRect = new System.Drawing.Rectangle(variant * (topWidth + 2), 0, topWidth, topHeight),
                    Offset = new Geometry.Vector2Short((short)(-topWidth / 2), (short)(-topHeight + 16))
                };
            }
            else if (frameX == 44)
            {
                // Left branch - use Tree_Branches texture
                spriteItem.PreviewConfig = new PreviewConfig
                {
                    TextureType = PreviewTextureType.TreeBranch,
                    TextureStyle = treeStyle,
                    SourceRect = new System.Drawing.Rectangle(0, variant * 42, 40, 40),
                    Offset = new Geometry.Vector2Short(-24, -12)
                };
            }
            else if (frameX == 66)
            {
                // Right branch - use Tree_Branches texture
                spriteItem.PreviewConfig = new PreviewConfig
                {
                    TextureType = PreviewTextureType.TreeBranch,
                    TextureStyle = treeStyle,
                    SourceRect = new System.Drawing.Rectangle(42, variant * 42, 40, 40),
                    Offset = new Geometry.Vector2Short(0, -12)
                };
            }
        }
        else
        {
            // Tree trunk tiles - use the tile's own texture
            spriteItem.PreviewConfig = new PreviewConfig
            {
                TextureType = PreviewTextureType.Tile,
                SourceRect = new System.Drawing.Rectangle(frameX, frameY, 20, 20),
                Offset = new Geometry.Vector2Short(-2, -2)
            };
        }
    }

    public void InitSpriteViews()
    {
        int spriteCount;
        lock (WorldConfiguration.Sprites2Lock)
        {
            spriteCount = WorldConfiguration.Sprites2.Count;
        }
        ErrorLogging.LogDebug($"InitSpriteViews: {spriteCount} sprites loaded");

        // Re-filter both sprite lists when the current content version changes.
        ContentVersionFilter.Changed -= RefreshSpriteViewsForContentVersion;
        ContentVersionFilter.Changed += RefreshSpriteViewsForContentVersion;

        _spriteSheetView = (ListCollectionView)CollectionViewSource.GetDefaultView(WorldConfiguration.Sprites2);
        _spriteSheetView.Filter = o =>
        {
            var sprite = (SpriteSheet)o;

            // Hide sprite sheets for tiles newer than the chosen content version.
            if (!ContentVersionFilter.IsTileAllowed(sprite.Tile)) return false;

            // Tab filter: vanilla vs mod sprites
            bool isMod = sprite.Tile >= WorldConfiguration.TileCount;
            if (_showVanillaSprites && isMod) return false;
            if (_showModSprites && !isMod) return false;

            if (string.IsNullOrWhiteSpace(_spriteFilter)) return true;
            var filter = _spriteFilter.Trim();

            // Exact tile ID match (if filter is purely numeric)
            if (ushort.TryParse(filter, out ushort tileId))
            {
                if (sprite.Tile == tileId) return true;
            }

            // Split by delimiters for multi-term search (added space delimiter)
            string[] filterTerms = filter.Split(new char[] { '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string term in filterTerms)
            {
                // Tile ID prefix match (for searching "5" to find 50, 51, etc.)
                if (sprite.Tile.ToString().StartsWith(term)) return true;

                // Case-insensitive name and raw name match
                if (sprite.LocalizedName?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (sprite.Name?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;

                // Match against any child style name or raw name
                foreach (var style in sprite.Styles)
                {
                    // A hidden (too-new) style must not pull its sheet into search results.
                    if (!ContentVersionFilter.IsSpriteStyleAllowed(style.Tile, style.UV)) continue;

                    if (style.LocalizedName?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (style.Name?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            return false;
        };

        List<SpriteItemPreview> styles;
        lock (WorldConfiguration.Sprites2Lock)
        {
            styles = WorldConfiguration.Sprites2.SelectMany(s => s.Styles).Select(s => (SpriteItemPreview)s).ToList();
        }
        _spriteStylesView = (ListCollectionView)CollectionViewSource.GetDefaultView(new ObservableCollection<SpriteItemPreview>(styles));
        _spriteStylesView.SortDescriptions.Add(new SortDescription("Name", ListSortDirection.Ascending));
        _spriteStylesView.Filter = (o) =>
        {
            var sprite = (SpriteItemPreview)o;

            // Hide styles newer than the chosen content version.
            if (!ContentVersionFilter.IsSpriteStyleAllowed(sprite.Tile, sprite.UV)) return false;

            // If no tile filter AND no text filter, hide everything
            if (_spriteTileFilter <= 0 && string.IsNullOrWhiteSpace(_spriteFilter)) return false;

            // Must pass tile filter if one is set
            if (_spriteTileFilter > 0 && sprite.Tile != _spriteTileFilter) return false;

            // If tile filter matches and no text filter, show all styles for this tile
            if (_spriteTileFilter > 0 && sprite.Tile == _spriteTileFilter)
            {
                if (string.IsNullOrWhiteSpace(_spriteFilter)) return true;

                // If text filter exists, check if PARENT sprite sheet name matches
                // This fixes the "tree styles hidden" bug - show all styles when parent matches search
                var parentSheet = WorldConfiguration.Sprites2.FirstOrDefault(s => s.Tile == sprite.Tile);
                if (parentSheet != null)
                {
                    string[] filterTerms = _spriteFilter.Split(new char[] { '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string term in filterTerms)
                    {
                        // If parent name or raw name matches, show all its styles
                        if (parentSheet.LocalizedName?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                        if (parentSheet.Name?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                        // Also check if tile ID matches
                        if (parentSheet.Tile.ToString() == term.Trim())
                            return true;
                    }
                }

                // Otherwise, filter by style's own name and raw name
                return MatchesSpriteFilter(sprite.LocalizedName, _spriteFilter, sprite.Name);
            }

            // No tile filter - only show if text filter matches style name, raw name or tile ID
            return MatchesSpriteFilter(sprite.LocalizedName, _spriteFilter, sprite.Name) ||
                   sprite.Tile.ToString() == _spriteFilter.Trim();
        };

        // Notify UI that the views have been recreated
        this.RaisePropertyChanged(nameof(SpriteSheetView));
        this.RaisePropertyChanged(nameof(SpriteStylesView));
    }

    private void RefreshSpriteViewsForContentVersion()
    {
        _spriteSheetView?.Refresh();
        _spriteStylesView?.Refresh();
    }

    /// <summary>
    /// Helper method to check if a name matches the sprite filter terms.
    /// </summary>
    private bool MatchesSpriteFilter(string? name, string filter, string? identityName)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return false;

        string[] terms = filter.Split(new char[] { '/', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string term in terms)
        {
            if (name?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (identityName?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    public WriteableBitmap MinimapImage
    {
        get { return _minimapImage; }
        set { this.RaiseAndSetIfChanged(ref _minimapImage, value); }
    }

    public ListCollectionView SpriteSheetView => _spriteSheetView;

    public ListCollectionView SpriteStylesView => _spriteStylesView;

    public string SpriteFilter
    {
        get { return _spriteFilter; }
        set
        {
            this.RaiseAndSetIfChanged(ref _spriteFilter, value);
            SpriteSheetView.Refresh();
            SpriteStylesView.Refresh();
        }
    }

    public bool ShowModSprites
    {
        get { return _showModSprites; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showModSprites, value);
            if (value && _showVanillaSprites)
            {
                _showVanillaSprites = false;
                this.RaisePropertyChanged(nameof(ShowVanillaSprites));
            }
            SpriteSheetView?.Refresh();
            SpriteStylesView?.Refresh();
        }
    }

    public bool ShowVanillaSprites
    {
        get { return _showVanillaSprites; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showVanillaSprites, value);
            if (value && _showModSprites)
            {
                _showModSprites = false;
                this.RaisePropertyChanged(nameof(ShowModSprites));
            }
            SpriteSheetView?.Refresh();
            SpriteStylesView?.Refresh();
        }
    }

    public bool HasTwldData
    {
        get { return _hasTwldData; }
        set { this.RaiseAndSetIfChanged(ref _hasTwldData, value); }
    }

    public ushort SpriteTileFilter
    {
        get { return _spriteTileFilter; }
        set
        {
            this.RaiseAndSetIfChanged(ref _spriteTileFilter, value);
            SpriteStylesView.Refresh();
        }
    }

    private int _spriteThumbnailSize = UserSettingsService.Current.SpriteThumbnailSize;
    public int SpriteThumbnailSize
    {
        get { return _spriteThumbnailSize; }
        set
        {
            var clamped = Math.Clamp(value, 16, 128);
            if (this.RaiseAndSetIfChanged(ref _spriteThumbnailSize, clamped) != clamped)
            {
                UserSettingsService.Current.SpriteThumbnailSize = clamped;
            }
        }
    }

    private int _pickerHoldThresholdMs = UserSettingsService.Current.PickerHoldThresholdMs;
    public int PickerHoldThresholdMs
    {
        get { return _pickerHoldThresholdMs; }
        set
        {
            var clamped = Math.Clamp(value, 100, 500);
            if (this.RaiseAndSetIfChanged(ref _pickerHoldThresholdMs, clamped) != clamped)
            {
                UserSettingsService.Current.PickerHoldThresholdMs = clamped;
            }
        }
    }

    public SpriteItemPreview SelectedSpriteItem
    {
        get { return _selectedSpriteItem; }
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedSpriteItem, value);
            if (value != null)
            {
                // Sync biome index to the new sprite item
                value.SelectedBiomeIndex = SelectedBiomeVariantIndex;

                // Select parent sheet when picking a style
                if (_selectedSpriteSheet == null || _selectedSpriteSheet.Tile != value.Tile)
                {
                    _selectedSpriteSheet = WorldConfiguration.Sprites2.FirstOrDefault(s => s.Tile == value.Tile);

                    this.RaisePropertyChanged(nameof(SelectedSpriteSheet));

                    if (ActiveTool is not SpriteTool2)
                    {
                        SetActiveTool(Tools.FirstOrDefault(t => t is SpriteTool2));
                    }

                    UpdateBiomeVariants();
                }
            }
            PreviewChange();
        }
    }

    public SpriteSheet SelectedSpriteSheet
    {
        get { return _selectedSpriteSheet; }
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedSpriteSheet, value);

            if (value == null) { SpriteTileFilter = 0; }
            else { SpriteTileFilter = value.Tile; }

            if (value?.Styles != null && value.Styles.Count > 0)
            {
                SelectedSpriteItem = value.Styles.First() as SpriteItemPreview;
            }

            if (ActiveTool is not SpriteTool2)
            {
                SetActiveTool(Tools.FirstOrDefault(t => t is SpriteTool2));
            }

            PreviewChange();
            UpdateBiomeVariants();
        }
    }

    /// <summary>
    /// Whether the currently selected tile has biome variants available.
    /// </summary>
    public bool HasBiomeVariants
    {
        get
        {
            if (_selectedSpriteSheet == null) return false;
            var tileProperty = WorldConfiguration.TileProperties.FirstOrDefault(t => t.Id == _selectedSpriteSheet.Tile);
            return tileProperty?.BiomeVariants?.Count > 0;
        }
    }

    /// <summary>
    /// List of biome variant names for the dropdown (includes "Auto" at index 0).
    /// </summary>
    public List<string> BiomeVariantNames
    {
        get
        {
            var names = new List<string>();
            if (_selectedSpriteSheet == null) return names;

            var tileProperty = WorldConfiguration.TileProperties.FirstOrDefault(t => t.Id == _selectedSpriteSheet.Tile);
            if (tileProperty?.BiomeVariants != null)
            {
                foreach (var variant in tileProperty.BiomeVariants)
                {
                    names.Add(WorldConfiguration.GetLocalizedSpriteStyle(variant.Name));
                }
            }
            return names;
        }
    }

    /// <summary>
    /// Selected biome variant index. When IsBiomeAutoMode is true, this follows CurrentAutoBiomeIndex.
    /// </summary>
    public int SelectedBiomeVariantIndex
    {
        get => _selectedBiomeVariantIndex ?? _currentAutoBiomeIndex;
        set
        {
            if (_selectedBiomeVariantIndex != value)
            {
                _selectedBiomeVariantIndex = value;
                this.RaisePropertyChanged();
                UpdateSpriteItemBiomeIndex(value);
            }
        }
    }

    /// <summary>
    /// Whether biome selection follows cursor position automatically.
    /// </summary>
    public bool IsBiomeAutoMode
    {
        get => _selectedBiomeVariantIndex == null;
        set
        {
            if (value)
            {
                _selectedBiomeVariantIndex = null;
                this.RaisePropertyChanged(nameof(SelectedBiomeVariantIndex));
            }
            else
            {
                _selectedBiomeVariantIndex = _currentAutoBiomeIndex;
            }
            this.RaisePropertyChanged();
        }
    }

    /// <summary>
    /// Updates the auto-detected biome index based on cursor position.
    /// Called from mouse move handler.
    /// </summary>
    public void UpdateAutoBiomeIndex(int biomeIndex)
    {
        if (_currentAutoBiomeIndex != biomeIndex)
        {
            _currentAutoBiomeIndex = biomeIndex;
            if (IsBiomeAutoMode)
            {
                this.RaisePropertyChanged(nameof(SelectedBiomeVariantIndex));
                UpdateSpriteItemBiomeIndex(biomeIndex);
            }
        }
    }

    private void UpdateBiomeVariants()
    {
        this.RaisePropertyChanged(nameof(HasBiomeVariants));
        this.RaisePropertyChanged(nameof(BiomeVariantNames));
        this.RaisePropertyChanged(nameof(SelectedBiomeVariantIndex));
    }

    private void UpdateSpriteItemBiomeIndex(int biomeIndex)
    {
        // Update ALL sprite items in the current sheet, not just the selected one
        if (_selectedSpriteSheet?.Styles != null)
        {
            foreach (var style in _selectedSpriteSheet.Styles)
            {
                if (style is SpriteItemPreview preview)
                {
                    preview.SelectedBiomeIndex = biomeIndex;
                }
            }
            // Refresh the collection view to update the UI
            SpriteStylesView?.Refresh();
        }
    }

    [ReactiveCommand]
    private Task LaunchWiki() => LaunchUrlAsync("http://github.com/BinaryConstruct/Terraria-Map-Editor/wiki");

    /* SBLogic - catch exception if browser can't be launched */
    public static async Task LaunchUrlAsync(string url)
    {
        DialogResponse result = DialogResponse.None;
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            };
            Process.Start(psi);
        }
        catch
        {
            result = await App.DialogService.ShowMessageAsync(
                Properties.Language.dialog_link_error_message,
                Properties.Language.dialog_link_error_title,
                DialogButton.YesNo,
                DialogImage.Exclamation);
        }

        // Just in case
        try
        {
            if (result == DialogResponse.Yes)
            {
                System.Windows.Clipboard.SetText(url);
            }
        }
        catch { }
    }


    public static string TempPath
    {
        get { return AppDataPaths.DataDir; }
    }

    public static string AutoSavePath
    {
        get { return Path.Combine(TempPath, "autosave"); }
    }

    public static string BackupPath
    {
        get { return Path.Combine(TempPath, "backups"); }
    }

    public int SelectedTabIndex
    {
        get { return _selectedTabIndex; }
        set { this.RaiseAndSetIfChanged(ref _selectedTabIndex, value); }
    }

    public int SelectedSpecialTile
    {
        get { return _selectedSpecialTile; }
        set { this.RaiseAndSetIfChanged(ref _selectedSpecialTile, value); }
    }

    public Vector2Int32 SelectedXmas
    {
        get { return _selectedXmas; }
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedXmas, value);
            SelectedTabIndex = (int)SidebarTab.SpecialTiles;
            SelectedSpecialTile = 11;
        }
    }

    public int SelectedXmasStar
    {
        get { return _selectedXmasStar; }
        set { this.RaiseAndSetIfChanged(ref _selectedXmasStar, value); }
    }

    public int SelectedXmasGarland
    {
        get { return _selectedXmasGarland; }
        set { this.RaiseAndSetIfChanged(ref _selectedXmasGarland, value); }
    }

    public int SelectedXmasBulb
    {
        get { return _selectedXmasBulb; }
        set { this.RaiseAndSetIfChanged(ref _selectedXmasBulb, value); }
    }

    public int SelectedXmasLight
    {
        get { return _selectedXmasLight; }
        set { this.RaiseAndSetIfChanged(ref _selectedXmasLight, value); }
    }

    public Sign SelectedSign
    {
        get { return _selectedSign; }
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedSign, value);
            if (value != null)
            {
                SelectedTabIndex = (int)SidebarTab.SpecialTiles;
                SelectedSpecialTile = 12;
            }
        }
    }

    public Chest SelectedChest
    {
        get { return _selectedChest; }
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedChest, value);
            if (value != null)
            {
                SelectedTabIndex = (int)SidebarTab.SpecialTiles;
                SelectedSpecialTile = 13;
            }
        }
    }

    public TileEntity SelectedTileEntity
    {
        get { return _selectedTileEntity; }
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedTileEntity, value);
            if (value != null)
            {
                SelectedTabIndex = (int)SidebarTab.SpecialTiles;
                SelectedSpecialTile = (int)value.EntityType;
            }
        }
    }

    public ObservableCollection<IPlugin> Plugins
    {
        get { return _plugins; }
    }

    public string MorphBiomeTarget
    {
        get { return _morphBiomeTarget; }
        set { this.RaiseAndSetIfChanged(ref _morphBiomeTarget, value); }
    }

    public bool IsAutoSaveEnabled
    {
        get { return _isAutoSaveEnabled; }
        set
        {
            this.RaiseAndSetIfChanged(ref _isAutoSaveEnabled, value);
            UserSettingsService.Current.Autosave = _isAutoSaveEnabled;
        }
    }

    public bool HasUnsavedChanges
    {
        get
        {
            // Check if undo index has changed since last autosave (tile edits)
            if (_undoManager != null && _undoManager.CurrentEditIndex != _lastSavedUndoIndex)
                return true;

            // Check if World properties have changed since last autosave
            return _hasUnsavedPropertyChanges;
        }
    }

    public bool HasUnsavedUserChanges
    {
        get
        {
            // Check if undo index has changed since last manual save (tile edits)
            if (_undoManager != null && _undoManager.CurrentEditIndex != _lastUserSavedUndoIndex)
                return true;

            // Check if World properties have changed since last manual save
            return _hasUnsavedUserPropertyChanges;
        }
    }

    public CacheCleanupResult ClearTEditCache()
    {
        using var operation = BeginWorldOperation("ClearTEditCache");
        if (operation == null) return new CacheCleanupResult();
        bool hadUnsavedChanges = HasUnsavedChanges;
        bool hadUnsavedUserChanges = HasUnsavedUserChanges;
        CacheCleanupResult result = FileMaintenance.ClearBackupAndAutosaveCaches();

        if (_undoManager != null)
        {
            result += _undoManager.ClearHistory();
            result += FileMaintenance.ClearStaleUndoCaches(_undoManager.CacheDirectory);

            _lastSavedUndoIndex = _undoManager.CurrentEditIndex;
            _lastUserSavedUndoIndex = _undoManager.CurrentEditIndex;
            _hasUnsavedPropertyChanges = hadUnsavedChanges;
            _hasUnsavedUserPropertyChanges = hadUnsavedUserChanges;
            this.RaisePropertyChanged(nameof(HasUnsavedChanges));
            this.RaisePropertyChanged(nameof(HasUnsavedUserChanges));
            UpdateTitle();
        }
        else
        {
            result += FileMaintenance.ClearStaleUndoCaches();
        }

        return result;
    }

    public Task SaveBeforeCloseAsync() => SaveWorldAsync();

    public bool ShowGrid
    {
        get { return _showGrid; }
        set { this.RaiseAndSetIfChanged(ref _showGrid, value); }
    }

    public bool ShowTextures
    {
        get { return _showTextures; }
        set => SetTextureVisibility(value, persist: true);
    }

    internal void SetTextureVisibility(bool visible, bool persist)
    {
        this.RaiseAndSetIfChanged(ref _showTextures, visible);
        if (persist) UserSettingsService.Current.ShowTextures = visible;
    }

    public ObservableCollection<PointItem> Points
    {
        get { return _points; }
    }

    public ObservableCollection<NpcListItem> AllNpcs
    {
        get { return _allNpcs; }
    }

    private ICollectionView _allNpcsView;
    public ICollectionView AllNpcsView
    {
        get
        {
            if (_allNpcsView == null)
            {
                _allNpcsView = CollectionViewSource.GetDefaultView(_allNpcs);
                _allNpcsView.SortDescriptions.Add(new SortDescription(nameof(NpcListItem.IsOnMap), ListSortDirection.Descending));
                _allNpcsView.SortDescriptions.Add(new SortDescription(nameof(NpcListItem.LocalizedName), ListSortDirection.Ascending));
                _allNpcsView.Filter = FilterNpc;
            }
            return _allNpcsView;
        }
    }

    public string NpcSearchText
    {
        get => _npcSearchText;
        set
        {
            this.RaiseAndSetIfChanged(ref _npcSearchText, value);
            AllNpcsView.Refresh();
        }
    }

    private bool FilterNpc(object obj)
    {
        if (obj is not NpcListItem item) return false;
        if (string.IsNullOrWhiteSpace(NpcSearchText)) return true;
        return item.LocalizedName.Contains(NpcSearchText, StringComparison.OrdinalIgnoreCase)
            || item.Name.Contains(NpcSearchText, StringComparison.OrdinalIgnoreCase)
            || (item.WorldNpc?.DisplayName?.Contains(NpcSearchText, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    public string SelectedPoint
    {
        get { return _selectedPoint; }
        set { this.RaiseAndSetIfChanged(ref _selectedPoint, value); }
    }

    private void RefreshPoints()
    {
        Points.Clear();
        Points.Add(new PointItem(SpawnPointId, Properties.Language.tool_point_spawn));
        Points.Add(new PointItem(DungeonPointId, Properties.Language.tool_point_dungeon));

        if (CurrentWorld?.TeamBasedSpawnsSeed == true)
        {
            for (int i = 0; i < World.TeamNames.Length; i++)
            {
                Points.Add(new PointItem(GetTeamPointId(i), GetTeamPointName(i)));
            }
        }

        if (CurrentWorld != null)
        {
            foreach (NPC npc in CurrentWorld.NPCs)
            {
                var label = WorldConfiguration.NpcById.TryGetValue(npc.SpriteId, out var npcData) ? npcData.LocalizedName : npc.Name;
                Points.Add(new PointItem(npc.Name, label));
            }
        }

        RefreshAllNpcs();
    }

    /// <summary>Invariant point identity for the world spawn point.</summary>
    public const string SpawnPointId = "Spawn";

    /// <summary>Invariant point identity for the dungeon point.</summary>
    public const string DungeonPointId = "Dungeon";

    /// <summary>Gets the invariant identity of a team spawn point (e.g. "Team Red"); used for matching, never displayed.</summary>
    public static string GetTeamPointId(int teamIndex) => $"Team {World.TeamNames[teamIndex]}";

    /// <summary>Gets the localized display name of a team spawn point (e.g. "Team Red" / "红队").</summary>
    public static string GetTeamPointName(int teamIndex)
    {
        string color = World.TeamNames[teamIndex] switch
        {
            "White" => Properties.Language.player_stats_team_white,
            "Red" => Properties.Language.player_stats_team_red,
            "Green" => Properties.Language.player_stats_team_green,
            "Blue" => Properties.Language.player_stats_team_blue,
            "Yellow" => Properties.Language.player_stats_team_yellow,
            "Pink" => Properties.Language.player_stats_team_pink,
            _ => World.TeamNames[teamIndex]
        };
        return string.Format(Properties.Language.tool_point_team_format, color);
    }

    private void RefreshAllNpcs()
    {
        // Remove any previous duplicate instance entries
        for (int i = _allNpcs.Count - 1; i >= 0; i--)
        {
            if (_allNpcs[i].IsDuplicateInstance)
                _allNpcs.RemoveAt(i);
        }

        if (_allNpcs.Count == 0)
        {
            foreach (var kvp in WorldConfiguration.NpcNames
                .OrderBy(x => WorldConfiguration.NpcById.TryGetValue(x.Key, out var n) ? n.LocalizedName : x.Value))
            {
                WorldConfiguration.NpcById.TryGetValue(kvp.Key, out var npcData);
                _allNpcs.Add(new NpcListItem(
                    kvp.Key, kvp.Value, npcData?.LocalizedName ?? kvp.Value,
                    npcData?.Variants,
                    npcData?.CanShimmer ?? false));
            }
        }

        // Map first NPC of each type to the catalog entry, and add extra entries for duplicates
        foreach (var item in _allNpcs.Where(i => !i.IsDuplicateInstance).ToList())
        {
            item.World = CurrentWorld;
            item.BeginEdit = () => BeginWorldOperation("NPC properties");
            var worldNpcs = CurrentWorld?.NPCs.Where(n => n.SpriteId == item.SpriteId).ToList();
            item.WorldNpc = worldNpcs?.FirstOrDefault();

            // Add extra entries for duplicate NPCs of the same type
            if (worldNpcs?.Count > 1)
            {
                WorldConfiguration.NpcById.TryGetValue(item.SpriteId, out var npcData);
                int insertIndex = _allNpcs.IndexOf(item);
                for (int i = 1; i < worldNpcs.Count; i++)
                {
                    var dupItem = new NpcListItem(
                        item.SpriteId, item.Name, item.LocalizedName,
                        npcData?.Variants,
                        npcData?.CanShimmer ?? false,
                        instanceIndex: i);
                    dupItem.World = CurrentWorld;
                    dupItem.BeginEdit = () => BeginWorldOperation("NPC properties");
                    dupItem.WorldNpc = worldNpcs[i];
                    _allNpcs.Insert(insertIndex + i, dupItem);
                }
            }
        }

        AllNpcsView.Refresh();
    }


    public Item SelectedChestItem
    {
        get { return _selectedChestItem; }
        set { this.RaiseAndSetIfChanged(ref _selectedChestItem, value); }
    }

    public UndoManager UndoManager
    {
        get { return _undoManager; }
    }

    public ClipboardManager Clipboard
    {
        get { return _clipboard; }
        set { this.RaiseAndSetIfChanged(ref _clipboard, value); }
    }

    public Selection Selection
    {
        get { return _selection; }
    }

    public MouseTile MouseOverTile
    {
        get { return _mouseOverTile; }
    }

    public string CurrentFile
    {
        get { return _currentFile; }
        set { this.RaiseAndSetIfChanged(ref _currentFile, value); }
    }

    private ContentVersionPreference _contentPreference = new();
    public ContentVersionChoice[] ContentVersionOptions { get; } = ContentVersionFilter.GetOptions();

    public bool LockToWorldVersion
    {
        get => _contentPreference.IsLocked(CurrentWorld, UserSettingsService.Current);
        set
        {
            if (CurrentWorld == null || value == LockToWorldVersion) return;
            SetContentVersion(value, SpecificContentVersion);
        }
    }

    public bool CanSelectContentVersion => CurrentWorld != null && !LockToWorldVersion;

    public string SpecificContentVersion
    {
        get => ContentVersionFilter.SpecificVersion(_contentPreference.SpecificVersion);
        set
        {
            if (!CanSelectContentVersion || value == null || value == SpecificContentVersion) return;
            SetContentVersion(false, value);
        }
    }

    private void SetContentVersion(bool locked, string version)
    {
        var defaults = new ContentVersionPreference();
        var specific = ContentVersionFilter.SpecificVersion(version);
        _contentPreference = specific == ContentVersionFilter.Latest
            ? (locked == defaults.IsLocked(CurrentWorld, UserSettingsService.Current) ? defaults : new(locked))
            : new(locked, specific);
        RefreshContentVersion();
        SaveContentVersion();
    }

    public string ContentVersionLabel => LockToWorldVersion
        ? WorldConfiguration.SaveConfiguration.GetGameVersionForSaveVersion(CurrentWorld.Version) ?? CurrentWorld.Version.ToString()
        : ContentVersionOptions.First(o => o.Key == SpecificContentVersion).Label;

    internal void RefreshContentVersion()
    {
        ContentVersionFilter.Apply(CurrentWorld, _contentPreference, UserSettingsService.Current);
        this.RaisePropertyChanged(nameof(LockToWorldVersion));
        this.RaisePropertyChanged(nameof(CanSelectContentVersion));
        this.RaisePropertyChanged(nameof(SpecificContentVersion));
        this.RaisePropertyChanged(nameof(ContentVersionLabel));
    }

    private void SaveContentVersion() =>
        WorldViewStateManager.SaveContentVersion(CurrentFile,
            _contentPreference == new ContentVersionPreference() ? null : _contentPreference);

    private ClipboardManager _clipboardManager;
    public World CurrentWorld
    {
        get { return _currentWorld; }
        set
        {
            if (ReferenceEquals(_currentWorld, value)) return;
            using var operation = BeginWorldOperation("Replace world", allowNoWorld: true);
            if (operation == null) throw new InvalidOperationException(Properties.Language.scripting_busy);
            if (WorldOperations.TrySetWorld(value, allowOwnedChange: true) != TEdit.Scripting.Execution.OperationRejection.None)
                throw new InvalidOperationException(Properties.Language.scripting_busy);
            _worldChangeTracker?.Dispose();
            _worldChangeTracker = null;
            // Unsubscribe from old world
            if (_currentWorld != null)
            {
                _currentWorld.PropertyChanged -= OnWorldPropertyChanged;

                // Clear special tile selections that reference the old world's data
                SelectedChest = null;
                SelectedChestItem = null;
                SelectedSign = null;
                SelectedTileEntity = null;

                // Dispose old undo manager to release World reference and clear undo/redo buffers
                _undoManager?.Dispose();
                _undoManager = null;
            }

            this.RaiseAndSetIfChanged(ref _currentWorld, value);

            _contentPreference = WorldViewStateManager.GetState(CurrentFile)?.ContentVersion ?? new();
            RefreshContentVersion();

            FilterOverlayMap = null;
            MinimapImage = null;

            if (value != null)
            {

                WorldEditor?.Dispose();

                _renderBlender = new RenderBlender(CurrentWorld, TilePicker);
                var rb = _renderBlender;

                NotifyTileChanged updateTiles = (x, y, width, height) =>
                {
                    UpdateRenderPixel(x, y);
                    //UpdateRenderRegion(new RectangleInt32(x, y, width, height));
                    rb.UpdateTile(x, y, width, height);
                };

                _undoManager = new UndoManager(CurrentWorld, updateTiles, InvalidateMinimap,
                    () => WorldOperations.OwnedMutationElapsed);

                // Reset both autosave and user save tracking
                _lastSavedUndoIndex = 0;
                _hasUnsavedPropertyChanges = false;
                _lastUserSavedUndoIndex = 0;
                _hasUnsavedUserPropertyChanges = false;

                // Preserve clipboard between world loads.
                if (_clipboardManager == null)
                {
                    Clipboard = new ClipboardManager(Selection, UndoManager, rb.UpdateTile);
                }
                else
                {
                    Clipboard = new ClipboardManager(Selection, UndoManager, rb.UpdateTile);

                    // Add all previously loaded buffers to the new clipboard.
                    foreach (var buffer in _clipboardManager.LoadedBuffers)
                    {
                        Clipboard.LoadedBuffers.Add(buffer);
                    }

                    // Preserve the current active buffer if it's not null.
                    if (_clipboardManager.Buffer != null)
                    {
                        Clipboard.Buffer = _clipboardManager.Buffer;
                    }
                }
                _clipboardManager = Clipboard;

                WorldEditor = new WorldEditor(TilePicker, MaskSettings, CurrentWorld, Selection, UndoManager, updateTiles);

                // Subscribe to new world property changes
                _currentWorld.PropertyChanged += OnWorldPropertyChanged;
            }
            else
            {
                WorldEditor?.Dispose();
                WorldEditor = null;
            }

            this.RaisePropertyChanged(nameof(UndoManager));
        }
    }

    public ProgressChangedEventArgs Progress
    {
        get { return _progress; }
        set { this.RaiseAndSetIfChanged(ref _progress, value); }
    }

    public ProgressChangedEventArgs TaskProgress
    {
        get { return _taskProgress; }
        set { this.RaiseAndSetIfChanged(ref _taskProgress, value); }
    }

    public bool IsTaskRunning
    {
        get { return _isTaskRunning; }
        set { this.RaiseAndSetIfChanged(ref _isTaskRunning, value); }
    }

    public string WindowTitle
    {
        get { return _windowTitle; }
        set { this.RaiseAndSetIfChanged(ref _windowTitle, value); }
    }

    public BrushSettings Brush
    {
        get { return _brush; }
    }

    public MorphToolOptions MorphToolOptions => _MorphToolOptions;

    public TilePicker TilePicker { get; } = new TilePicker();
    public TileMaskSettings MaskSettings { get; } = new TileMaskSettings();

    internal void SavePaintToolPreferences()
    {
        var pencil = Tools.OfType<PencilTool>().FirstOrDefault();
        var brush = Tools.OfType<BrushTool>().FirstOrDefault();
        if (pencil == null || brush == null) return;

        UserSettingsService.Current.PaintTools = new PaintToolPreferences
        {
            Brush = BrushPreferences.Capture(Brush),
            Paint = PaintModePreferences.Capture(TilePicker, MaskSettings),
            PencilRouting = new(pencil.IsCadWireMode, pencil.CadRoutingMode, pencil.CadVerticalFirstOverride),
            BrushRouting = new(brush.IsCadWireMode, brush.CadRoutingMode, brush.CadVerticalFirstOverride)
        };
    }

    public ObservableCollection<ITool> Tools
    {
        get { return _tools; }
    }

    public ITool ActiveTool
    {
        get { return _activeTool; }
        set { this.RaiseAndSetIfChanged(ref _activeTool, value); ClearWireTrace(); }
    }

    #region Wire Mode UI Properties

    public bool IsWireModeOff
    {
        get
        {
            if (ActiveTool is PencilTool pt) return !pt.IsCadWireMode;
            if (ActiveTool is BrushToolBase bt) return !bt.IsCadWireMode;
            return true;
        }
    }

    public bool IsWireMode90
    {
        get
        {
            if (ActiveTool is PencilTool pt) return pt.IsCadWireMode && pt.CadRoutingMode == WireRoutingMode.Elbow90;
            if (ActiveTool is BrushToolBase bt) return bt.IsCadWireMode && bt.CadRoutingMode == WireRoutingMode.Elbow90;
            return false;
        }
    }

    public bool IsWireMode45
    {
        get
        {
            if (ActiveTool is PencilTool pt) return pt.IsCadWireMode && pt.CadRoutingMode == WireRoutingMode.Miter45;
            if (ActiveTool is BrushToolBase bt) return bt.IsCadWireMode && bt.CadRoutingMode == WireRoutingMode.Miter45;
            return false;
        }
    }

    public bool IsWireDirectionAuto
    {
        get
        {
            if (ActiveTool is PencilTool pt) return pt.CadVerticalFirstOverride == null;
            if (ActiveTool is BrushToolBase bt) return bt.CadVerticalFirstOverride == null;
            return true;
        }
    }

    public bool IsWireDirectionH
    {
        get
        {
            if (ActiveTool is PencilTool pt) return pt.CadVerticalFirstOverride == false;
            if (ActiveTool is BrushToolBase bt) return bt.CadVerticalFirstOverride == false;
            return false;
        }
    }

    public bool IsWireDirectionV
    {
        get
        {
            if (ActiveTool is PencilTool pt) return pt.CadVerticalFirstOverride == true;
            if (ActiveTool is BrushToolBase bt) return bt.CadVerticalFirstOverride == true;
            return false;
        }
    }

    public string WireModeTooltip
    {
        get
        {
            var bindings = App.Input.Registry.GetBindings("editor.wire.modecycle");
            return bindings.Count > 0 ? $"Wire Mode ({bindings[0]})" : "Wire Mode";
        }
    }

    public string WireDirectionTooltip
    {
        get
        {
            var bindings = App.Input.Registry.GetBindings("editor.wire.togglehv");
            return bindings.Count > 0 ? $"Wire Direction ({bindings[0]})" : "Wire Direction";
        }
    }

    public void SetWireModeOff()
    {
        if (ActiveTool is PencilTool pt) pt.ExitCadWireMode();
        else if (ActiveTool is BrushToolBase bt) bt.ExitCadWireMode();
        NotifyWireModeChanged();
    }

    public void SetWireMode90()
    {
        bool? vf = null;
        if (ActiveTool is PencilTool pt) { vf = pt.CadVerticalFirstOverride; pt.SetWireState(true, WireRoutingMode.Elbow90, vf); }
        else if (ActiveTool is BrushToolBase bt) { vf = bt.CadVerticalFirstOverride; bt.SetWireState(true, WireRoutingMode.Elbow90, vf); }
        NotifyWireModeChanged();
    }

    public void SetWireMode45()
    {
        bool? vf = null;
        if (ActiveTool is PencilTool pt) { vf = pt.CadVerticalFirstOverride; pt.SetWireState(true, WireRoutingMode.Miter45, vf); }
        else if (ActiveTool is BrushToolBase bt) { vf = bt.CadVerticalFirstOverride; bt.SetWireState(true, WireRoutingMode.Miter45, vf); }
        NotifyWireModeChanged();
    }

    public void SetWireDirectionAuto()
    {
        if (ActiveTool is PencilTool pt) pt.SetWireState(pt.IsCadWireMode, pt.CadRoutingMode, null);
        else if (ActiveTool is BrushToolBase bt) bt.SetWireState(bt.IsCadWireMode, bt.CadRoutingMode, null);
        NotifyWireModeChanged();
    }

    public void SetWireDirectionH()
    {
        if (ActiveTool is PencilTool pt) pt.SetWireState(pt.IsCadWireMode, pt.CadRoutingMode, false);
        else if (ActiveTool is BrushToolBase bt) bt.SetWireState(bt.IsCadWireMode, bt.CadRoutingMode, false);
        NotifyWireModeChanged();
    }

    public void SetWireDirectionV()
    {
        if (ActiveTool is PencilTool pt) pt.SetWireState(pt.IsCadWireMode, pt.CadRoutingMode, true);
        else if (ActiveTool is BrushToolBase bt) bt.SetWireState(bt.IsCadWireMode, bt.CadRoutingMode, true);
        NotifyWireModeChanged();
    }

    public bool WireChainMode
    {
        get => UserSettingsService.Current.WireChainMode;
        set
        {
            if (UserSettingsService.Current.WireChainMode == value) return;
            UserSettingsService.Current.WireChainMode = value;
            this.RaisePropertyChanged();
        }
    }

    public void NotifyWireModeChanged()
    {
        this.RaisePropertyChanged(nameof(IsWireModeOff));
        this.RaisePropertyChanged(nameof(IsWireMode90));
        this.RaisePropertyChanged(nameof(IsWireMode45));
        this.RaisePropertyChanged(nameof(IsWireDirectionAuto));
        this.RaisePropertyChanged(nameof(IsWireDirectionH));
        this.RaisePropertyChanged(nameof(IsWireDirectionV));
        UpdateWireDrawingModeText();
    }

    private void UpdateWireDrawingModeText()
    {
        WireRoutingMode? routingMode = null;
        bool? verticalFirstOverride = null;
        string toolLabel = null;

        if (ActiveTool is PencilTool pt && pt.IsCadWireMode)
        {
            routingMode = pt.CadRoutingMode;
            verticalFirstOverride = pt.CadVerticalFirstOverride;
            toolLabel = "";
        }
        else if (ActiveTool is BrushToolBase bt && bt.IsCadWireMode)
        {
            routingMode = bt.CadRoutingMode;
            verticalFirstOverride = bt.CadVerticalFirstOverride;
            toolLabel = Properties.Language.drawing_mode_bus + " ";
        }

        if (routingMode != null)
        {
            var mode = routingMode switch
            {
                WireRoutingMode.Elbow90 => Properties.Language.drawing_mode_wire90,
                WireRoutingMode.Miter45 => Properties.Language.drawing_mode_wire45,
                _ => Properties.Language.drawing_mode_wire
            };
            var dir = verticalFirstOverride switch
            {
                false => " \u2192",  // → horizontal-first
                true => " \u2193",   // ↓ vertical-first
                null => " \u2194"    // ↔ auto-detect
            };
            DrawingModeText = toolLabel + mode + dir;
        }
        else
        {
            DrawingModeText = "";
        }
    }

    #endregion

    public PixelMapManager PixelMap
    {
        get { return _pixelMap; }
        set { this.RaiseAndSetIfChanged(ref _pixelMap, value); }
    }

    public FilterOverlayBuffer FilterOverlayMap
    {
        get { return _filterOverlayMap; }
        set { this.RaiseAndSetIfChanged(ref _filterOverlayMap, value); }
    }

    public bool ShowRedWires
    {
        get { return _showRedWires; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showRedWires, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowBlueWires
    {
        get { return _showBlueWires; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showBlueWires, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowGreenWires
    {
        get { return _showGreenWires; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showGreenWires, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowYellowWires
    {
        get { return _showYellowWires; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showYellowWires, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowAllWires
    {
        get { return _showAllWires; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showAllWires, value);
            ToggleWireStates(_showAllWires);
            UpdateRenderWorld();
        }
    }

    public void ToggleWireStates(bool state)
    {
        ShowRedWires = state;
        ShowBlueWires = state;
        ShowGreenWires = state;
        ShowYellowWires = state;
    }

    public bool ShowWireTransparency
    {
        get { return _showWireTransparency; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showWireTransparency, value);
            UpdateRenderWorld();
        }
    }

    public HashSet<Vector2Int32> WireTraceHighlight
    {
        get => _wireTraceHighlight;
        set { this.RaiseAndSetIfChanged(ref _wireTraceHighlight, value); }
    }

    public int WireTraceColor
    {
        get => _wireTraceColor;
        set { this.RaiseAndSetIfChanged(ref _wireTraceColor, value); }
    }

    public void ClearWireTrace()
    {
        WireTraceHighlight = null;
        WireTraceColor = 0;
    }

    public bool ShowActuators
    {
        get { return _showActuators; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showActuators, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowPoints
    {
        get { return _showPoints; }
        set { this.RaiseAndSetIfChanged(ref _showPoints, value); }
    }

    public bool ShowWorldBorder
    {
        get => _showWorldBorder;
        set => SetWorldBorderVisibility(value, persist: true);
    }

    internal void SetWorldBorderVisibility(bool visible, bool persist)
    {
        this.RaiseAndSetIfChanged(ref _showWorldBorder, visible, nameof(ShowWorldBorder));
        if (persist) UserSettingsService.Current.ShowWorldBorder = visible;
    }

    public bool WorldBorderOverlay
    {
        get { return _worldBorderOverlay; }
        set { this.RaiseAndSetIfChanged(ref _worldBorderOverlay, value); }
    }

    public bool ShowNbtOverlay
    {
        get { return _showNbtOverlay; }
        set { this.RaiseAndSetIfChanged(ref _showNbtOverlay, value); }
    }

    public bool ShowBuffRadii
    {
        get { return UserSettingsService.Current.ShowBuffRadii; }
        set
        {
            UserSettingsService.Current.ShowBuffRadii = value;
            this.RaisePropertyChanged(nameof(ShowBuffRadii));
        }
    }

    public bool ShowGlowMasks
    {
        get { return UserSettingsService.Current.ShowGlowMasks; }
        set
        {
            UserSettingsService.Current.ShowGlowMasks = value;
            this.RaisePropertyChanged(nameof(ShowGlowMasks));
            UpdateRenderWorld();
        }
    }

    public float LightGlowIntensity
    {
        get { return UserSettingsService.Current.LightGlowIntensity; }
        set
        {
            UserSettingsService.Current.LightGlowIntensity = value;
            this.RaisePropertyChanged(nameof(LightGlowIntensity));
            UpdateRenderWorld();
        }
    }

    public bool MinimapBackground
    {
        get { return UserSettingsService.Current.MinimapBackground; }
        set
        {
            UserSettingsService.Current.MinimapBackground = value;
            this.RaisePropertyChanged(nameof(MinimapBackground));
            if (CurrentWorld != null)
            {
                MinimapImage = RenderMiniMap.Render(CurrentWorld, showBackground: value);
            }
        }
    }

    public bool ShowLiquid
    {
        get { return _showLiquid; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showLiquid, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowCoatings
    {
        get { return _showCoatings; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showCoatings, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowTiles
    {
        get { return _showTiles; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showTiles, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowWalls
    {
        get { return _showWalls; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showWalls, value);
            UpdateRenderWorld();
        }
    }

    public bool ShowBackgrounds
    {
        get { return _showBackgrounds; }
        set
        {
            this.RaiseAndSetIfChanged(ref _showBackgrounds, value);
            UpdateRenderWorld();
        }
    }

    public async Task StartupUpdateCheckAsync()
    {
        var mode = UserSettingsService.Current.UpdateMode;
        if (mode == UpdateMode.Disabled) return;

        try
        {
            var updateService = new Services.UpdateService(UserSettingsService.Current.UpdateChannel);
            if (!updateService.IsInstalled) return;

            switch (mode)
            {
                case UpdateMode.NotifyOnly:
                {
                    bool available = await updateService.CheckOnlyAsync();
                    if (available)
                    {
                        IsUpdateAvailable = true;
                        App.SnackbarService.ShowInfo(
                            Properties.Language.update_available_notify,
                            Properties.Language.update_title);
                    }
                    break;
                }

                case UpdateMode.AutoDownload:
                {
                    bool downloaded = await updateService.CheckAndDownloadAsync();
                    if (downloaded)
                    {
                        IsUpdateAvailable = true;
                        App.SnackbarService.ShowSuccess(
                            Properties.Language.update_downloaded_toast,
                            Properties.Language.update_title);
                    }
                    break;
                }

                case UpdateMode.AutoInstall:
                {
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
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogWarn($"[Update] Startup check failed: {ex.Message}");
            ErrorLogging.LogException(ex);
        }
    }

    [ReactiveCommand]
    private void ViewLog() => ErrorLogging.ViewLog();

    public PixelMapColorMode ColorMode
    {
        get => UserSettingsService.Current.ColorMode;
        set
        {
            UserSettingsService.Current.ColorMode = value;
            this.RaisePropertyChanged(nameof(ColorMode));
            _ = App.DialogService.ShowAlertAsync(
                Properties.Language.messagebox_restartrequired,
                Properties.Language.messagebox_restartrequired);
        }
    }

    public UpdateMode UpdateMode
    {
        get => _updateMode;
        set
        {
            this.RaiseAndSetIfChanged(ref _updateMode, value);
            UserSettingsService.Current.UpdateMode = value;
        }
    }

    public bool IsUpdateAvailable
    {
        get => _isUpdateAvailable;
        set => this.RaiseAndSetIfChanged(ref _isUpdateAvailable, value);
    }

    private UpdateChannel _updateChannel = UserSettingsService.Current.UpdateChannel;
    public UpdateChannel UpdateChannel
    {
        get => _updateChannel;
        set
        {
            this.RaiseAndSetIfChanged(ref _updateChannel, value);
            UserSettingsService.Current.UpdateChannel = value;
        }
    }

    public WindowLaunchMode WindowLaunchMode
    {
        get => _windowLaunchMode;
        set
        {
            this.RaiseAndSetIfChanged(ref _windowLaunchMode, value);
            UserSettingsService.Current.WindowLaunchMode = value;
        }
    }

    public float _textureVisibilityZoomLevel = UserSettingsService.Current.TextureVisibilityZoomLevel;
    public float TextureVisibilityZoomLevel
    {
        get => _textureVisibilityZoomLevel;
        set
        {
            value = (float)Math.Floor(MathHelper.Clamp(value, 3, 64));
            if (_textureVisibilityZoomLevel == value) return;
            this.RaiseAndSetIfChanged(ref _textureVisibilityZoomLevel, value);
            UserSettingsService.Current.TextureVisibilityZoomLevel = value;
        }
    }

    public float _backgroundScaleZoom = UserSettingsService.Current.BackgroundScaleZoom;
    public float BackgroundScaleZoom
    {
        get => _backgroundScaleZoom;
        set
        {
            value = (float)Math.Floor(MathHelper.Clamp(value, 7, 12));
            if (this.RaiseAndSetIfChanged(ref _backgroundScaleZoom, value) != value)
            {
                UserSettingsService.Current.BackgroundScaleZoom = value;
            }
        }
    }

    private bool _showNews = UserSettingsService.Current.ShowNews;

    public bool ShowNews
    {
        get { return _showNews; }
        set
        {
            if (this.RaiseAndSetIfChanged(ref _showNews, value) != value)
            {
                UserSettingsService.Current.ShowNews = value;
            }
        }
    }


    private bool _enableTelemetry = UserSettingsService.Current.Telemetry == 1;

    public bool EnableTelemetry
    {
        get { return _enableTelemetry; }
        set
        {
            this.RaiseAndSetIfChanged(ref _enableTelemetry, value);
            int preference = value ? 1 : 0;
            if (UserSettingsService.Current.Telemetry == preference) return;
            UserSettingsService.Current.Telemetry = preference;
            ErrorLogging.InitializeTelemetry();
        }
    }

    private bool _minimapDirty;
    private bool _minimapRefreshRunning;
    private DispatcherTimer _minimapTimer;

    private void InvalidateMinimap()
    {
        UpdateTitle();
        _minimapDirty = true;

        if (Application.Current?.Dispatcher is not { } dispatcher) return;
        _minimapTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background,
            MinimapTimerTick, dispatcher);
        _minimapTimer.Start();
    }

    private async void MinimapTimerTick(object sender, EventArgs e)
    {
        if (!_minimapDirty || _minimapRefreshRunning) return;

        var world = CurrentWorld;
        var bitmap = MinimapImage;
        if (world == null || bitmap == null)
        {
            _minimapDirty = false;
            _minimapTimer.Stop();
            return;
        }

        _minimapRefreshRunning = true;
        try
        {
            Func<int[]> render;
            using (var operation = BeginWorldRead(TEdit.Scripting.Execution.WorldOperationCoordinator.MinimapSnapshot))
            {
                if (operation == null) return;
                render = RenderMiniMap.CaptureMinimap(world, bitmap, UserSettingsService.Current.MinimapBackground);
                _minimapDirty = false;
            }

            var pixels = await Task.Run(render);
            if (ReferenceEquals(world, CurrentWorld) && ReferenceEquals(bitmap, MinimapImage) &&
                !RenderMiniMap.TryApplyMinimap(bitmap, pixels))
                _minimapDirty = true;
        }
        catch (Exception ex)
        {
            _minimapDirty = false;
            ErrorLogging.LogException(ex);
        }
        finally
        {
            _minimapRefreshRunning = false;
            if (!_minimapDirty) _minimapTimer.Stop();
        }
    }

    private void SaveTimerTick(object sender, ElapsedEventArgs e)
    {
        Application.Current?.Dispatcher.BeginInvoke((Action)(() =>
        {
            if (WorldOperations.IsBusy || !IsAutoSaveEnabled || !HasUnsavedChanges) return;
            string baseName = GetWorldBaseName();
            ObserveWorldTask(SaveWorldThreadedAsync(Path.Combine(AutoSavePath, baseName + ".autosave"), GetSaveVersion_MaxConfig(), isAutosave: true));
        }));
    }

    private string GetWorldBaseName()
    {
        if (!string.IsNullOrWhiteSpace(CurrentFile))
        {
            string normalized = Utility.FileMaintenance.NormalizeWorldFilePath(CurrentFile);
            return Path.GetFileNameWithoutExtension(normalized);
        }
        return "newworld";
    }

    private void OnWorldPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        // Ignore metadata properties that are updated during save operations
        if (e.PropertyName == nameof(World.LastSave) ||
            e.PropertyName == nameof(World.FileRevision))
            return;

        // Mark as having unsaved changes for both autosave and user save tracking
        _hasUnsavedPropertyChanges = true;
        _hasUnsavedUserPropertyChanges = true;
        this.RaisePropertyChanged(nameof(HasUnsavedChanges));
        this.RaisePropertyChanged(nameof(HasUnsavedUserChanges));
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        string fileName = Path.GetFileName(_currentFile);
        string dirtyIndicator = HasUnsavedUserChanges ? "*" : "";
        WindowTitle = $"TEdit v{App.Version.WithoutMetadata()} {fileName}{dirtyIndicator}";
    }


    [ReactiveCommand]
    private void AnalyzeWorldSave()
    {
        if (CurrentWorld == null) return;
        var sfd = new SaveFileDialog();
        sfd.DefaultExt = "Text File|*.txt";
        sfd.Filter = "Text Files|*.txt";
        sfd.FileName = CurrentWorld.Title + " Analysis.txt";
        sfd.Title = Properties.Language.dialog_save_world_analysis;
        sfd.OverwritePrompt = true;
        if (sfd.ShowDialog() == true)
        {
            Editor.WorldAnalysis.AnalyzeWorld(CurrentWorld, sfd.FileName);

        }
    }

    [ReactiveCommand]
    private void AnalyzeWorld()
    {
        using var operation = BeginWorldOperation("AnalyzeWorld", mutation: false);
        if (operation == null) return;
        WorldAnalysis = Editor.WorldAnalysis.AnalyzeWorld(CurrentWorld);
    }

    private string _worldAnalysis;


    public string WorldAnalysis
    {
        get { return _worldAnalysis; }
        set { this.RaiseAndSetIfChanged(ref _worldAnalysis, value); }
    }

    /* SBLogic - Relay command to execute KillTally */

    [ReactiveCommand]
    private void LoadTally()
    {
        TallyCount = KillTally.LoadTally(CurrentWorld);
    }

    [ReactiveCommand]
    private void EditBestiary()
    {
        SelectedTabIndex = (int)SidebarTab.Bestiary;
    }

    private string _tallyCount;
    private TileEntity _selectedTileEntity;

    public string TallyCount
    {
        get { return _tallyCount; }
        set { this.RaiseAndSetIfChanged(ref _tallyCount, value); }
    }

    public event EventHandler PreviewChanged;

    public void PreviewChange()
    {
        OnPreviewChanged(this, new EventArgs());
    }

    protected virtual void OnPreviewChanged(object sender, EventArgs e)
    {
        if (PreviewChanged != null) PreviewChanged(sender, e);
    }

    internal void SetActiveTool(ITool tool)
    {
        if (WorldOperations.IsBusy && _manualOperation == null && !WorldOperations.IsOwner) return;
        CompleteManualStroke();
        if (ActiveTool != tool)
        {
            if (tool.Name == "Paste" && !CanPaste())
                return;

            // Sync wire mode state between pencil and brush tools
            SyncWireModeState(ActiveTool, tool);

            if (ActiveTool != null)
                ActiveTool.IsActive = false;

            ActiveTool = tool;
            tool.IsActive = true;

            if (tool.Name.StartsWith("Sprite"))
            {
                SelectedTabIndex = (int)SidebarTab.Sprites;
            }

            PreviewChange();
        }
    }

    /// <summary>Sync wire mode state when switching between pencil and brush tools.</summary>
    private static void SyncWireModeState(ITool from, ITool to)
    {
        if (from == null || to == null) return;

        bool srcEnabled = false;
        WireRoutingMode srcMode = WireRoutingMode.Elbow90;
        bool? srcVF = null;

        if (from is PencilTool pt)
        {
            srcEnabled = pt.IsCadWireMode;
            srcMode = pt.CadRoutingMode;
            srcVF = pt.CadVerticalFirstOverride;
        }
        else if (from is BrushToolBase bt)
        {
            srcEnabled = bt.IsCadWireMode;
            srcMode = bt.CadRoutingMode;
            srcVF = bt.CadVerticalFirstOverride;
        }
        else return;

        if (to is PencilTool ptTo)
            ptTo.SetWireState(srcEnabled, srcMode, srcVF);
        else if (to is BrushToolBase btTo)
            btTo.SetWireState(srcEnabled, srcMode, srcVF);
    }

    private void OnProgressChanged(object sender, ProgressChangedEventArgs e)
    {
        var state = ProgressLocalization.Translate(e.UserState);
        var progress = ReferenceEquals(state, e.UserState)
            ? e
            : new ProgressChangedEventArgs(e.ProgressPercentage, state);
        DispatcherHelper.CheckBeginInvokeOnUI(() => Progress = progress);
    }

    public void MouseDownTile(TileMouseState e)
    {
        if (CurrentWorld == null) return;
        if (e.Location.X < 0 || e.Location.Y < 0 || e.Location.X >= CurrentWorld.TilesWide || e.Location.Y >= CurrentWorld.TilesHigh) return;
        if (_manualOperation == null && WorldOperations.TryAcquire(true, null, out _manualOperation, name: "Manual stroke") != TEdit.Scripting.Execution.OperationRejection.None) return;
        using var ownership = _manualOperation!.Enter();

        if (MouseOverTile.MouseState == null || e.Location != MouseOverTile.MouseState.Location)
            MouseOverTile.Tile = CurrentWorld.Tiles[e.Location.X, e.Location.Y];

        MouseOverTile.MouseState = e;
        try { ActiveTool?.MouseDown(e); }
        catch
        {
            CompleteManualStroke();
            throw;
        }

        CommandManager.InvalidateRequerySuggested();
    }

    public void MouseUpTile(TileMouseState e)
    {
        if (CurrentWorld == null) return;
        if (_manualOperation == null) return;
        using var ownership = _manualOperation.Enter();

        if (e.Location.X < 0 || e.Location.Y < 0 || e.Location.X >= CurrentWorld.TilesWide || e.Location.Y >= CurrentWorld.TilesHigh)
        {
            CompleteManualStroke();
            return;
        }
        if (MouseOverTile.MouseState == null || e.Location != MouseOverTile.MouseState.Location)
            MouseOverTile.Tile = CurrentWorld.Tiles[e.Location.X, e.Location.Y];

        MouseOverTile.MouseState = e;
        try { ActiveTool?.MouseUp(e); }
        finally
        {
            if (e.LeftButton == MouseButtonState.Released && e.RightButton == MouseButtonState.Released)
            {
                _manualOperation.Dispose();
                _manualOperation = null;
            }
        }
        CommandManager.InvalidateRequerySuggested();
    }

    public void MouseMoveTile(TileMouseState e)
    {
        if (CurrentWorld?.Tiles == null) return;
        using var ownership = _manualOperation?.Enter();
        using var operation = BeginWorldOperation("Mouse move", mutation: _manualOperation != null);
        if (operation == null) return;

        if (e.Location.X >= 0 && e.Location.Y >= 0 && e.Location.X < CurrentWorld.TilesWide && e.Location.Y < CurrentWorld.TilesHigh)
        {
            if (MouseOverTile.MouseState is null || e.Location != MouseOverTile.MouseState.Location)
            {
                MouseOverTile.Tile = CurrentWorld.Tiles[e.Location.X, e.Location.Y];
                MouseOverTile.UpdateDepth(
                    e.Location.X, e.Location.Y,
                    CurrentWorld.TilesWide, CurrentWorld.TilesHigh,
                    CurrentWorld.GroundLevel, CurrentWorld.RockLevel);
            }

            MouseOverTile.MouseState = e;

            // A press rejected while busy must not turn into a write on a later
            // move after the operation completes. A fresh accepted down starts
            // the stroke and its undo/revision lifetime.
            if (_manualOperation == null && (e.LeftButton == MouseButtonState.Pressed ||
                e.RightButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed)) return;
            try { ActiveTool?.MouseMove(e); }
            catch
            {
                CompleteManualStroke();
                throw;
            }
        }
    }

    private void OpenWorld()
    {
        var explorerWindow = new WorldExplorerWindow(this);
        explorerWindow.Owner = Application.Current.MainWindow;
        explorerWindow.ShowDialog();
    }

    [ReactiveCommand]
    private async Task NewWorld()
    {
        using var operation = BeginWorldOperation("New world", allowNoWorld: true);
        if (operation == null) return;
        // Define the bool for prompting ore generation plugin
        bool generateOres = false;

        // Open the dialog for creating a new world and check if user clicked 'OK'
        var nwDialog = new NewWorldView();
        nwDialog.Owner = Application.Current.MainWindow;
        if ((bool)nwDialog.ShowDialog())
        {
            // Reset and start the load timer for performance tracking
            _loadTimer.Reset();
            _loadTimer.Start();
            _saveTimer.Stop(); // Stop the save timer as we are generating a new world

            // Start a new task for world generation
            await Task.Factory.StartNew(() =>
            {
                // Retrieve the new world settings from the dialog
                World w = nwDialog.NewWorld;

                // Report progress at the beginning of world generation
                OnProgressChanged(w, new ProgressChangedEventArgs(100, Properties.Language.progress_generating_world));

                // Generate a new seed if not provided
                w.Seed = w.Seed;
                if (string.IsNullOrEmpty(w.Seed))
                {
                    w.Seed = (new Random()).Next(0, int.MaxValue).ToString(); // Generate a random seed
                }

                // Initialize random number generator with the seed's hash code
                Random rand = new(w.Seed.GetHashCode());
                PerlinNoise perlinNoise = new(rand.Next()); // Initialize Perlin noise with a random value

                // Set world properties
                w.SpawnX = (int)(w.TilesWide / 2); // Center spawn position horizontally
                w.SpawnY = (int)Math.Max(0, w.GroundLevel - 10); // Set spawn position vertically with a slight offset
                w.GroundLevel = (int)w.GroundLevel; // Ensure ground level is an integer
                w.RockLevel = (int)w.RockLevel; // Ensure rock level is an integer
                w.BottomWorld = w.TilesHigh * 16; // Calculate the bottom of the world
                w.RightWorld = w.TilesWide * 16; // Calculate the right edge of the world
                w.Tiles = new Tile[w.TilesWide, w.TilesHigh]; // Initialize the world tile array

                // Extract custom settings for world generation
                int hillSize = (int)w.HillSize;
                bool generateGrass = w.GenerateGrass;
                bool generateWalls = w.GenerateWalls;
                bool generateCaves = w.GenerateCaves;
                int cavePreset = w.CavePresetIndex;
                bool surfaceCaves = w.SurfaceCaves;
                double caveNoise = w.CaveNoise;
                double caveMultiplier = w.CaveMultiplier;
                double caveDensity = w.CaveDensity;
                bool generateUnderworld = w.GenerateUnderworld;
                bool generateAsh = w.GenerateAsh;
                bool generateLava = w.GenerateLava;
                double underworldRoofNoise = w.UnderworldRoofNoise;
                double underworldFloorNoise = w.UnderworldFloorNoise;
                double underworldLavaNoise = w.UnderworldLavaNoise;
                generateOres = w.GenerateOres;

                // Generate hills in the world
                GenerateHills(w, perlinNoise, generateUnderworld, generateWalls);

                // Cleanup generation: Add grass to the top layers and remove exposed surface walls
                // if (generateGrass || generateWalls)
                CleanupGeneration(w, generateGrass, generateWalls);

                // Generate caves in the world
                if (generateCaves)
                    GenerateCaves(w, rand, caveNoise, caveMultiplier, caveDensity, surfaceCaves, generateUnderworld, generateGrass, generateWalls);

                // Generate underworld features if specified
                if (generateUnderworld && generateAsh)
                    GenerateUnderworld(w, rand, generateLava, underworldRoofNoise, underworldFloorNoise, underworldLavaNoise);

                return w; // Return the generated world
            })
            .ContinueWith(t =>
            {
                CurrentFile = null;
                CurrentWorld = t.Result;
                HasTwldData = false;
                NbtExplorer.Clear();
            }, TaskFactoryHelper.UiTaskScheduler) // Set the current world after generation
            .ContinueWith(t => RenderEntireWorld()) // Render the entire world after setting it
            .ContinueWith(t =>
            {
                // Update UI elements after world generation and rendering
                PixelMap = t.Result; // Set the pixel map for the world
                UpdateTitle(); // Update the window title with the current world name
                RefreshPoints();
                MinimapImage = RenderMiniMap.Render(CurrentWorld, showBackground: UserSettingsService.Current.MinimapBackground); // Render and set the minimap image
                _loadTimer.Stop(); // Stop the load timer
                OnProgressChanged(this, new ProgressChangedEventArgs(0, string.Format(Properties.Language.progress_world_loaded_in_seconds, _loadTimer.Elapsed.TotalSeconds))); // Report completion
                _saveTimer.Start(); // Restart the save timer
            }, TaskFactoryHelper.UiTaskScheduler)
            .ContinueWith(async t =>
            {
                // Launch the ore generation plugin after completion
                if (generateOres)
                {
                    // OnProgressChanged(this, new ProgressChangedEventArgs(0, "Launched OreGen Plugin")); // Report launch completion

                    var orePlugin = new SimpleOreGeneratorPlugin(this);
                    await orePlugin.ExecuteAsync();
                }
            }, TaskFactoryHelper.UiTaskScheduler).Unwrap(); // Ensure UI updates are performed on the UI thread
        }
    }

    #region Hill Generation

    private void GenerateHills(World w, PerlinNoise perlinNoise, bool generateUnderworld, bool generateWalls)
    {
        // Hill generation
        for (int y = 0; y < w.TilesHigh; y++) // Iterate through all y levels
        {
            OnProgressChanged(w, new ProgressChangedEventArgs(Calc.ProgressPercentage(y, w.TilesHigh), Properties.Language.progress_generating_hills));

            for (int x = 0; x < w.TilesWide; x++)
            {
                double hillHeight = w.GroundLevel - perlinNoise.Noise(x * 0.01, 0) * w.HillSize;

                // Flip y-axis calculation
                int flippedY = w.TilesHigh - 1 - y;

                if (flippedY >= hillHeight)
                {
                    if (generateUnderworld && flippedY >= w.TilesHigh - 200)
                    {
                        // Set the tile to inactive (air) in the underworld area
                        w.Tiles[x, flippedY] = new Tile
                        {
                            IsActive = false
                        };
                    }
                    else
                    {
                        // Determine tile type based on depth
                        Tile.TileType tileType = (flippedY < w.RockLevel) ? Tile.TileType.DirtBlock : Tile.TileType.StoneBlock;
                        w.Tiles[x, flippedY] = new Tile
                        {
                            IsActive = true,
                            Type = (ushort)tileType // Encapsulated tile types
                        };

                        // Check to skip walls
                        if (generateWalls)
                        {
                            // Add walls based on depth, skipping the topmost layer of dirt
                            if (flippedY < w.RockLevel && flippedY != (int)hillHeight)
                            {
                                w.Tiles[x, flippedY].Wall = (ushort)Tile.WallType.DirtWall;
                            }
                            else if (flippedY >= w.RockLevel)
                            {
                                w.Tiles[x, flippedY].Wall = (ushort)Tile.WallType.StoneWall;
                            }
                        }
                    }
                }
                else
                {
                    w.Tiles[x, flippedY] = new Tile { IsActive = false }; // Air
                }
            }
        }
    }
    #endregion

    #region Cleanup Generation

    private void CleanupGeneration(World w, bool generateGrass, bool generateWalls)
    {
        // Variable to store the lowest topmost layer across all columns
        int minHillY = -1;

        // Iterate through each column to find the lowest topmost layer
        for (int x = 0; x < w.TilesWide; x++)
        {
            int topmostLayer = -1; // Reset for each column

            // Determine the topmost active layer for each column
            for (int y = 0; y < w.TilesHigh; y++)
            {
                if (w.Tiles[x, y].IsActive)
                {
                    topmostLayer = y;
                    break; // Stop at the first active tile found from the top
                }
            }

            // Continue only if a valid topmost layer is found
            if (topmostLayer >= 0 && topmostLayer < w.TilesHigh)
            {
                // Update the minimum hill Y value if the topmost layer is above the current minHillY and below the rock level
                if (topmostLayer > minHillY && topmostLayer < w.RockLevel)
                {
                    minHillY = topmostLayer;
                }

                // Place grass on the topmost dirt layer and continue down
                if (generateGrass)
                {
                    for (int y = topmostLayer; y < w.TilesHigh; y++)
                    {
                        // Place grass function
                        if (w.Tiles[x, y].Type == (ushort)Tile.TileType.DirtBlock) // Ensure not to place grass on stone
                        {
                            w.Tiles[x, y] = new Tile
                            {
                                IsActive = true,
                                Type = (ushort)Tile.TileType.GrassBlock
                            };

                            // Check surrounding tiles for air
                            bool leftIsAir = (x - 1 >= 0) && !w.Tiles[x - 1, y].IsActive;
                            bool rightIsAir = (x + 1 < w.TilesWide) && !w.Tiles[x + 1, y].IsActive;

                            // Continue placing grass only if either side has air
                            if (!leftIsAir && !rightIsAir)
                            {
                                break; // Stop if both sides are not air
                            }
                        }
                    }
                }

                // Remove top exposed walls function
                if (generateWalls)
                {
                    for (int y = topmostLayer; y < w.TilesHigh; y++)
                    {
                        w.Tiles[x, y].Wall = (ushort)Tile.WallType.Sky; // Remove wall by setting it to a default state

                        // Check surrounding tiles for air
                        bool leftIsAir = (x - 1 >= 0) && !w.Tiles[x - 1, y].IsActive;
                        bool rightIsAir = (x + 1 < w.TilesWide) && !w.Tiles[x + 1, y].IsActive;

                        // Further remove walls on adjacent tiles
                        if (x - 1 >= 0)
                            w.Tiles[x - 1, y].Wall = (ushort)Tile.WallType.Sky;
                        if (x + 1 < w.TilesWide)
                            w.Tiles[x + 1, y].Wall = (ushort)Tile.WallType.Sky;

                        // Continue removing walls only if either side has air
                        if (!leftIsAir && !rightIsAir)
                        {
                            break; // Stop if both sides are not air
                        }
                    }
                }
            }
        }

        // Set the ground level of the world to the lowest topmost layer found
        w.GroundLevel = minHillY;
    }
    #endregion

    #region Cave Generation

    private void GenerateCaves(World w, Random rand, double caveNoise, double caveMultiplier, double caveDensity, bool surfaceCaves, bool skipUnderworld, bool generateGrass, bool generateWalls)
    {
        OnProgressChanged(w, new ProgressChangedEventArgs(Calc.ProgressPercentage(0, w.TilesHigh), Properties.Language.progress_generating_caves));

        int width = w.TilesWide;
        int height = w.TilesHigh;

        // Generate initial cave map based on Perlin noise
        double[,] caveMap = new double[width, height];
        double noiseScale = caveNoise; // Keep noise scale independent of density
        double noiseThreshold = caveMultiplier * caveDensity; // Adjust threshold based on caveDensity

        // Initialize PerlinNoise object
        PerlinNoise perlinNoise = new(rand.Next()); // Use a random seed

        for (int y = 0; y < height; y++)
        {
            OnProgressChanged(w, new ProgressChangedEventArgs(Calc.ProgressPercentage(y, w.TilesHigh), Properties.Language.progress_generating_cave_noise));

            for (int x = 0; x < width; x++)
            {
                double nx = x * noiseScale;
                double ny = y * noiseScale;
                caveMap[x, y] = perlinNoise.Noise(nx, ny); // Use Perlin noise
            }
        }

        // Cellular automata for cave refinement
        for (int iteration = 0; iteration < 5; iteration++) // Number of iterations
        {
            double[,] newCaveMap = new double[width, height];

            for (int y = 1; y < height - 1; y++)
            {
                OnProgressChanged(w, new ProgressChangedEventArgs(Calc.ProgressPercentage(y, w.TilesHigh), Properties.Language.progress_refining_caves));

                for (int x = 1; x < width - 1; x++)
                {
                    int activeNeighbors = CountActiveNeighbors(caveMap, x, y);
                    if (caveMap[x, y] > noiseThreshold)
                    {
                        newCaveMap[x, y] = 1.0; // Cave
                    }
                    else
                    {
                        newCaveMap[x, y] = activeNeighbors >= 4 ? 1.0 : 0.0; // Cave or wall
                    }
                }
            }

            caveMap = newCaveMap;
        }

        // Determine the topmost layer of dirt
        double topDirtLayer = w.GroundLevel + perlinNoise.Noise(0, 0) * w.HillSize;

        // Apply cave map to world with adjustable cave size
        for (int y = 0; y < height; y++)
        {
            OnProgressChanged(w, new ProgressChangedEventArgs(Calc.ProgressPercentage(y, w.TilesHigh), Properties.Language.progress_placing_caves));

            if (!surfaceCaves && y < w.RockLevel) continue; // Skip tiles above ground level
            if (skipUnderworld && y > height - 200) continue; // Skip tiles in underworld

            for (int x = 0; x < width; x++)
            {
                if (caveMap[x, y] > 0.5)
                {
                    for (int dy = (int)-caveMultiplier; dy <= (int)caveMultiplier; dy++)
                    {
                        for (int dx = (int)-caveMultiplier; dx <= (int)caveMultiplier; dx++)
                        {
                            int nx = x + dx;
                            int ny = y + dy;
                            if (nx >= 0 && nx < width && ny >= 0 && ny < height)
                            {
                                w.Tiles[nx, ny].IsActive = false; // Hollow out the tile

                                // Add grass.
                                if (generateGrass && w.Tiles[nx, ny].Type != (ulong)Tile.TileType.GrassBlock)
                                {
                                    w.Tiles[nx, ny].Type = (ushort)Tile.TileType.DirtBlock;
                                }

                                // Check to skip walls
                                if (generateWalls && w.Tiles[nx, ny].IsActive)
                                {
                                    // Skip walls on the very top layer of dirt
                                    if (y < w.RockLevel && y != topDirtLayer)
                                    {
                                        w.Tiles[nx, ny].Wall = (ushort)Tile.WallType.DirtWall;
                                    }
                                    // Rock level
                                    else if (y >= w.RockLevel)
                                    {
                                        w.Tiles[nx, ny].Wall = (ushort)Tile.WallType.StoneWall;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private int CountActiveNeighbors(double[,] caveMap, int x, int y)
    {
        int count = 0;

        for (int dy = -1; dy <= 1; dy++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                if (x + dx >= 0 && x + dx < caveMap.GetLength(0) && y + dy >= 0 && y + dy < caveMap.GetLength(1))
                {
                    if (caveMap[x + dx, y + dy] > 0.5)
                    {
                        count++;
                    }
                }
            }
        }

        return count;
    }
    #endregion

    #region Underworld Generation

    private void GenerateUnderworld(World w, Random rand, bool generateLava, double underworldRoofNoise, double underworldFloorNoise, double underworldLavaNoise)
    {
        int width = w.TilesWide;
        int height = w.TilesHigh;
        int underworldHeight = 200; // Define the height of the underworld
        int underworldStart = height - underworldHeight; // Starting y-coordinate for the underworld

        double groundNoiseScale = underworldFloorNoise; // Scale for ground Perlin noise
        double roofNoiseScale = underworldRoofNoise; // Scale for roof Perlin noise
        double lavaNoiseScale = underworldLavaNoise; // Scale for lava patches

        // Manually set the base levels for the ground and roof
        int roofBaseLevel = underworldStart + 20;   // 20 tiles up from the bottom
        int groundBaseLevel = height - 80; // 80 tiles up from the bottom

        PerlinNoise groundNoise = new(rand.Next());
        PerlinNoise roofNoise = new(rand.Next());
        PerlinNoise lavaNoise = new(rand.Next());

        // Iterate through the bottom 200 tiles to generate the underworld
        for (int y = underworldStart; y < height; y++)
        {
            OnProgressChanged(w, new ProgressChangedEventArgs(Calc.ProgressPercentage(y, height), Properties.Language.progress_generating_underworld));

            for (int x = 0; x < width; x++)
            {
                // Calculate ground height with a rugged, mostly flat surface
                double groundHeight = groundBaseLevel - groundNoise.Noise(x * groundNoiseScale, 0) * 10; // Adjust '10' for ruggedness

                // Calculate roof height with a more spiked appearance
                double roofHeight = roofBaseLevel - roofNoise.Noise(x * roofNoiseScale, 0) * 15; // Adjust '15' for spike sharpness

                // Determine tile type based on position and Perlin noise
                if (y >= groundHeight && y < height)
                {
                    // Ground layer
                    w.Tiles[x, y] = new Tile
                    {
                        IsActive = true,
                        Type = (ushort)Tile.TileType.AshBlock // Use StoneBlock for underworld ground
                    };

                    // Add lava in patches based on Perlin noise
                    double lavaValue = lavaNoise.Noise(x * lavaNoiseScale, y * lavaNoiseScale);
                    if (generateLava && y >= groundBaseLevel + 2 && lavaValue > 0.1) // Adjust threshold for lava patch size
                    {
                        w.Tiles[x, y].LiquidType = LiquidType.Lava; // Lava type
                        w.Tiles[x, y].LiquidAmount = 255; // Full lava amount
                    }
                }
                else if (y < groundHeight && y >= roofHeight)
                {
                    // Air layer between ground and roof
                    w.Tiles[x, y] = new Tile { IsActive = false };
                }
                else if (y < roofHeight)
                {
                    // Roof layer
                    w.Tiles[x, y] = new Tile
                    {
                        IsActive = true,
                        Type = (ushort)Tile.TileType.AshBlock // Use StoneBlock for underworld roof
                    };
                }
            }
        }
    }
    #endregion

    #region Worldgen Perlin Noise

    // This class implements Perlin noise for procedural generation of terrain or textures.
    public class PerlinNoise
    {
        private readonly int[] _permutation;

        // Default permutation table used in the generation of noise.
        private static readonly int[] _defaultPermutation = {
                151,160,137,91,90,15,
                131,13,201,95,96,53,194,233,7,225,140,36,103,30,69,142,
                8,99,37,240,21,10,23,190, 6,148,247,120,234,75,0,26,197,62,94,252,
                219,203,117,35,11,32,57,177,33,88,237,149,56,87,174,20,125,136,171,
                168, 68,175,74,165,71,134,139,48,27,166,77,146,158,231,83,111,229,122,
                60,211,133,230,220,105,92,41,55,46,245,40,244,102,143,54, 65,25,63,161,
                1,216,80,73,209,76,132,187,208, 89,18,169,200,196,135,130,116,188,159,
                86,164,100,109,198,173,186, 3,64,52,217,226,250,124,123,5,202,38,147,
                118,126,255,82,85,212,207,206,59,227,47,16,58,17,182,189,28,42,223,183,
                170,213,119,248,152, 2,44,154,163, 70,221,153,101,155,167, 43,172,9,
                129,22,39,253, 19,98,108,110,79,113,224,232,178,185, 112,104,218,246,
                97,228,251,34,242,193,238,210,144,12,191,179,162,241, 81,51,145,235,
                249,14,239,107,49,192,214, 31,181,199,106,157,184, 84,204,176,115,121,
                50,45,127, 4,150,254,138,236,205,93,222,114,67,29,24,72,243,141,128,
                195,78,66,215,61,156,180
            };

        // Constructor initializes the permutation table with a seed.
        public PerlinNoise(int seed)
        {
            _permutation = new int[512];
            Random rand = new(seed);

            // Copy default permutation to the start of the permutation array.
            for (int i = 0; i < 256; i++)
                _permutation[i] = _defaultPermutation[i];

            // Shuffle the permutation table with the given seed.
            for (int i = 0; i < 256; i++)
            {
                int j = rand.Next(256);
                int swap = _permutation[i];
                _permutation[i] = _permutation[j];
                _permutation[j] = swap;
            }

            // Duplicate the permutation array to handle wrap-around at edges.
            for (int i = 0; i < 256; i++)
                _permutation[256 + i] = _permutation[i];
        }

        // Computes the Perlin noise value for the given coordinates (x, y).
        public double Noise(double x, double y)
        {
            // Determine grid cell coordinates.
            int X = (int)Math.Floor(x) & 255;
            int Y = (int)Math.Floor(y) & 255;

            // Relative coordinates within the grid cell.
            x -= Math.Floor(x);
            y -= Math.Floor(y);

            // Fade functions to smooth the coordinate values.
            double u = Fade(x);
            double v = Fade(y);

            // Hash coordinates to determine which gradient vectors to use.
            int A = (_permutation[X] + Y) & 255;
            int B = (_permutation[X + 1] + Y) & 255;

            // Perform bilinear interpolation between gradient vectors.
            return Lerp(v, Lerp(u, Grad(_permutation[A], x, y),
                                   Grad(_permutation[B], x - 1, y)),
                           Lerp(u, Grad(_permutation[A + 1], x, y - 1),
                                   Grad(_permutation[B + 1], x - 1, y - 1)));
        }

        // Fade function to smooth the coordinate values.
        private static double Fade(double t)
        {
            return t * t * t * (t * (t * 6 - 15) + 10);
        }

        // Linear interpolation function.
        private static double Lerp(double t, double a, double b)
        {
            return a + t * (b - a);
        }

        // Gradient function that calculates the dot product between a gradient vector and the coordinate.
        private static double Grad(int hash, double x, double y)
        {
            int h = hash & 15;
            double u = h < 8 ? x : y;
            double v = h < 4 ? y : h == 12 || h == 14 ? x : 0;
            return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
        }
    }
    #endregion

    private async Task SaveWorldAsync()
    {
        using var operation = BeginWorldOperation("SaveWorldAsync");
        if (operation == null) return;
        if (CurrentWorld == null) return;

        if (string.IsNullOrWhiteSpace(CurrentFile))
            await SaveWorldAsAsync();
        else
            await SaveWorldFileAsync();
    }

    private async Task SaveWorldAsVersionAsync()
    {
        using var operation = BeginWorldOperation("SaveWorldAsVersionAsync");
        if (operation == null) return;
        if (CurrentWorld == null) return;

        var w = new SaveAsVersionGUI();
        w.Owner = Application.Current.MainWindow;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var sfd = new SaveFileDialog();
        sfd.Filter = "Terraria World File|*.wld";
        sfd.Title = Properties.Language.dialog_save_world_as;
        sfd.InitialDirectory = DependencyChecker.PathToWorlds;
        sfd.FileName = Path.GetFileName(CurrentFile) ?? string.Join("-", CurrentWorld.Title.Split(Path.GetInvalidFileNameChars()));

        bool pickVersion = (bool)w.ShowDialog();
        uint version = w.WorldVersion;
        bool preserveAll = w.PreserveAll;

        if (pickVersion && (bool)sfd.ShowDialog())
        {
            CurrentFile = sfd.FileName;
            await SaveWorldFileAsync(GetSaveVersion_MaxConfig(version), preserveAll);
        }
    }

    private async Task SaveWorldAsAsync()
    {
        using var operation = BeginWorldOperation("SaveWorldAsAsync");
        if (operation == null) return;
        if (CurrentWorld == null) return;

        // Build "Save As" targets from gameVersionToSaveVersion keys.
        // Sort descending so newest versions appear first.
        var versionKeys = WorldConfiguration.SaveConfiguration?.GameVersionToSaveVersion?.Keys
            ?.Select(v => v.Trim())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .OrderByDescending(v => v, DottedVersionComparer.Instance)
            .ToList()
            ?? [];

        var sfd = new SaveFileDialog
        {
            // FilterIndex:
            // 1 = "Terraria World File"
            // 2 = Windows Phone v1.2.4.3
            // 3 = first game version entry
            // 4 = second game version entry
            // ...
            Filter =
                "Terraria World File|*.wld|" +
                "Windows Phone v1.2.4.3 world|*.world|" +
                string.Join("|", versionKeys.Select(v => $"Terraria v{v}|*.wld")),

            Title = Properties.Language.dialog_save_world_as,
            InitialDirectory = DependencyChecker.PathToWorlds,
            FileName = Path.GetFileName(CurrentFile) ?? string.Join("-", CurrentWorld.Title.Split(Path.GetInvalidFileNameChars()))
        };

        if ((bool)sfd.ShowDialog())
        {
            CurrentFile = sfd.FileName;

            if (sfd.FilterIndex == 2)
            {
                await SaveWorldFileAsync(saveAsWinPhone: true);
                return;
            }

            // If they picked a specific Terraria version filter, use that gameVersion -> saveVersion mapping.
            if (sfd.FilterIndex > 2)
            {
                try
                {
                    int idx = sfd.FilterIndex - 3; // map FilterIndex to versionKeys index

                    if (idx >= 0 && idx < versionKeys.Count)
                    {
                        string selectedGameVersion = versionKeys[idx];

                        if (WorldConfiguration.SaveConfiguration.GameVersionToSaveVersion.TryGetValue(selectedGameVersion, out uint versionOverride))
                        {
                            await SaveWorldFileAsync(versionOverride);
                            return;
                        }
                    }
                }
                catch (Exception)
                {
                    // fall through to default
                }
            }

            // Maintain the existing world version.
            // This is also the fallback for parsing failures.
            await SaveWorldFileAsync(GetSaveVersion_MaxConfig());
        }
    }

    private async Task SaveWorldFileAsync(
        uint version = 0,
        bool preserveAll = true,
        bool saveAsWinPhone = false)
    {
        using var operation = BeginWorldOperation("SaveWorldFileAsync");
        if (operation == null) return;
        if (CurrentWorld == null)
            return;

        // If loaded from backup and canonical .wld doesn't exist, prompt Save As
        if (_loadedFromBackup && !File.Exists(CurrentFile))
        {
            _loadedFromBackup = false;
            _originalBackupPath = null;
            await SaveWorldAsAsync();
            return;
        }

        if (File.Exists(CurrentFile) && CurrentWorld.LastSave < File.GetLastWriteTimeUtc(CurrentFile))
        {
            var overwriteResult = await App.DialogService.ShowMessageAsync(
                string.Format(Properties.Language.dialog_world_modified_prompt, _currentWorld.Title),
                Properties.Language.dialog_world_modified_title,
                DialogButton.OKCancel,
                DialogImage.Warning);

            if (overwriteResult == DialogResponse.Cancel)
                return;
        }

        // Create a TEdit backup of the current file before overwriting
        try
        {
            if (File.Exists(CurrentFile))
            {
                int maxBackups = UserSettingsService.Current.MaxBackups;

                // Rotate existing .TEdit backups (N → N+1, then delete oldest beyond max)
                for (int i = maxBackups; i >= 1; i--)
                {
                    string src = i == 1
                        ? CurrentFile + ".TEdit"
                        : CurrentFile + $".TEdit.{i}";
                    string dst = CurrentFile + $".TEdit.{i + 1}";

                    if (File.Exists(src))
                    {
                        if (i >= maxBackups)
                            File.Delete(src);
                        else
                            File.Move(src, dst, true);
                    }
                }

                // Copy current world to .TEdit (newest backup)
                File.Copy(CurrentFile, CurrentFile + ".TEdit", true);
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }

        _loadedFromBackup = false;
        _originalBackupPath = null;
        await SaveWorldThreadedAsync(
            CurrentFile,
            GetSaveVersion_MaxConfig(version),
            preserveAll,
            saveAsWinPhone);
    }

    private async Task SaveWorldThreadedAsync(
        string filename,
        uint version = 0,
        bool preserveAll = true,
        bool saveAsWinPhone = false,
        bool isAutosave = false)
    {
        using var operation = BeginWorldOperation("SaveWorldThreadedAsync");
        if (operation == null) return;
        bool saveCompleted = false;
        try
        {
            if (isAutosave)
                Directory.CreateDirectory(AutoSavePath);

            OnProgressChanged(CurrentWorld, new ProgressChangedEventArgs(0, Properties.Language.progress_saving_world));
            Progress<ProgressChangedEventArgs> progress = new(e =>
            {
                // The app reports its own localized completion message after the save finishes,
                // so drop only the core library's completion messages, not every 100% step.
                if (e.UserState is not (ProgressKeys.WorldSaveComplete or ProgressKeys.SaveComplete))
                {
                    DispatcherHelper.CheckBeginInvokeOnUI(() => OnProgressChanged(CurrentWorld, e));
                }
            });
            if (saveAsWinPhone)
                await World.SaveWinPhoneAsync(CurrentWorld, filename, progress);
            else
                await World.SaveAsync(CurrentWorld, filename, versionOverride: (int)version, preserveAll: preserveAll, progress: progress);
            saveCompleted = true;
            OnProgressChanged(CurrentWorld, new ProgressChangedEventArgs(100, Properties.Language.progress_world_save_complete));
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
            await App.DialogService.ShowExceptionAsync(
                string.Format(Properties.Language.dialog_world_save_failed, ex.Message));
        }

        if (saveCompleted && _undoManager != null)
        {
            if (isAutosave)
            {
                // World.SaveAsync handles .tmp → final copy internally, no rename needed here.
                // Only reset autosave tracking, keep user save tracking
                _lastSavedUndoIndex = _undoManager.CurrentEditIndex;
                _hasUnsavedPropertyChanges = false;
                this.RaisePropertyChanged(nameof(HasUnsavedChanges));
            }
            else
            {
                // First save and Save As give the open world a new preference key.
                SaveContentVersion();
                // Manual save: reset both autosave and user save tracking
                _lastSavedUndoIndex = _undoManager.CurrentEditIndex;
                _hasUnsavedPropertyChanges = false;
                _lastUserSavedUndoIndex = _undoManager.CurrentEditIndex;
                _hasUnsavedUserPropertyChanges = false;
                this.RaisePropertyChanged(nameof(HasUnsavedChanges));
                this.RaisePropertyChanged(nameof(HasUnsavedUserChanges));
                UpdateTitle();
            }
        }

        CommandManager.InvalidateRequerySuggested();
    }

    private uint GetSaveVersion_MaxConfig(uint requested = 0)
    {
        // Return the requested version, or preserve the world's current version.
        // Version numbers are never clamped — config lookup finds the best match.
        return requested > 0 ? requested : CurrentWorld?.Version ?? 0;
    }

    public async Task ReloadWorldAsync()
    {
        using var operation = BeginWorldOperation("Reload world");
        if (operation == null) return;
        // perform validations.
        if (CurrentWorld == null)
        {
            await App.DialogService.ShowExceptionAsync(Properties.Language.dialog_reload_no_world);
            return;
        }

        // Prompt for world loading.
        var confirm = await App.DialogService.ShowConfirmationAsync(Properties.Language.dialog_reload_world_title, Properties.Language.dialog_reload_world_prompt);
        if (!confirm)
            return; // if no, abort.

        // Load world.
        await LoadWorldAsync(CurrentFile);
    }

    public void LoadWorld(string filename) => ObserveWorldTask(LoadWorldAsync(filename));

    public Task LoadWorldAsync(string filename) => LoadWorldCoreAsync(filename, unattended: false);

    internal enum WorldLoadResult { Loaded, Busy, ConfirmationRequired, Failed }

    internal async Task<WorldLoadResult> LoadWorldCoreAsync(string filename, bool unattended)
    {
        using var operation = BeginWorldOperation("Load world", allowNoWorld: true);
        if (operation == null) return WorldLoadResult.Busy;
        _loadTimer.Reset();
        _loadTimer.Start();
        _saveTimer.Stop();

        // Detect if opening a backup file and normalize CurrentFile to canonical .wld path
        bool isBackup = Utility.FileMaintenance.IsBackupFile(filename);
        string canonicalPath = Utility.FileMaintenance.NormalizeWorldFilePath(filename);

        GC.WaitForFullGCComplete();
        var failure = WorldLoadResult.Failed;

        return await Task.Run(async () =>
        {
            // perform validations
            var validation = World.ValidateWorldFile(filename);
            if (unattended)
            {
                if (validation.IsPreeminent || (validation.IsValid && !validation.IsLegacy && validation.IsTModLoader))
                {
                    failure = WorldLoadResult.ConfirmationRequired;
                    return null;
                }
                if (validation.IsCorrupt || !validation.IsValid) return null;
            }

            if (validation.IsPreeminent)
            {
                string message = string.Format(
                    Properties.Language.dialog_newer_version_prompt,
                    validation.Version,
                    WorldConfiguration.CompatibleVersion);

                var confirm = await Application.Current.Dispatcher.InvokeAsync(async () =>
                    await App.DialogService.ShowWorldLoadConfirmationAsync(Properties.Language.dialog_newer_version_title, message)).Task.Unwrap();
                if (!confirm)
                    return null;

                // Apply only after user accepts.
                WorldConfiguration.ApplyForWorldVersion(validation.Version, out _);
            }
            else if (validation.IsCorrupt)
            {
                // The world file contains all-zeros (corrupt).
                string msg = Properties.Language.dialog_world_corrupt_empty;

                await Application.Current.Dispatcher.InvokeAsync(async () =>
                    await App.DialogService.ShowExceptionAsync(msg)).Task.Unwrap();
                return null;
            }
            else if (!validation.IsValid)
            {
                string msg = string.Format(
                    Properties.Language.dialog_world_read_error,
                    TEdit.App.Version.WithoutMetadata(),
                    WorldConfiguration.CompatibleVersion,
                    validation.Version,
                    validation.Message);

                await Application.Current.Dispatcher.InvokeAsync(async () =>
                    await App.DialogService.ShowExceptionAsync(msg)).Task.Unwrap();
                return null;
            }

            if (!unattended && validation.IsLegacy && validation.IsTModLoader)
            {
                string message = string.Format(
                    Properties.Language.dialog_legacy_tmodloader_prompt,
                    validation.Version);

                var confirm = await Application.Current.Dispatcher.InvokeAsync(async () =>
                    await App.DialogService.ShowWorldLoadConfirmationAsync(Properties.Language.dialog_legacy_tmodloader_title, message)).Task.Unwrap();
                if (!confirm)
                    return null;
            }
            else if (!unattended && validation.IsLegacy)
            {
                string message = string.Format(
                    Properties.Language.dialog_legacy_world_prompt,
                    validation.Version);

                var confirm = await Application.Current.Dispatcher.InvokeAsync(async () =>
                    await App.DialogService.ShowWorldLoadConfirmationAsync(Properties.Language.dialog_legacy_world_title, message)).Task.Unwrap();
                if (!confirm)
                    return null;
            }
            else if (!validation.IsLegacy && validation.IsTModLoader)
            {
                string message = Properties.Language.dialog_mod_world_prompt;

                var confirm = await Application.Current.Dispatcher.InvokeAsync(async () =>
                    await App.DialogService.ShowWorldLoadConfirmationAsync(Properties.Language.dialog_mod_world_title, message)).Task.Unwrap();
                if (!confirm)
                    return null;
            }

            // Create a timestamped backup in AppData (only for canonical .wld files, not when opening a backup)
            try
            {
                if (!isBackup && File.Exists(filename))
                {
                    string worldBaseName = Path.GetFileNameWithoutExtension(canonicalPath);
                    string timestamp = DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                    string backupDest = Path.Combine(BackupPath, $"{worldBaseName}.{timestamp}.wld");

                    if (!File.Exists(backupDest))
                    {
                        File.Copy(filename, backupDest, false);
                    }

                    int maxBackups = UserSettingsService.Current.MaxBackups;
                    FileMaintenance.CleanupOldWorldBackups(worldBaseName, BackupPath, maxBackups);
                }
            }
            catch (Exception ex)
            {
                ErrorLogging.LogException(ex);
            }

            var (world, error) = World.LoadWorld(filename);
            if (error != null)
            {
                ErrorLogging.LogException(error);
                if (unattended)
                {
                    failure = WorldLoadResult.ConfirmationRequired;
                    return null;
                }

                string msg = string.Format(
                    Properties.Language.dialog_invalid_world_prompt,
                    TEdit.App.Version.WithoutMetadata(),
                    WorldConfiguration.CompatibleVersion,
                    validation.Version,
                    error.Message);

                var confirm = await Application.Current.Dispatcher.InvokeAsync(async () =>
                    await App.DialogService.ShowWorldLoadConfirmationAsync(Properties.Language.dialog_invalid_world_title, msg)).Task.Unwrap();
                if (!confirm)
                    return null;
            }

            return world;
        })
        .ContinueWith(t =>
        {
            var loadedWorld = t.GetAwaiter().GetResult();
            if (loadedWorld == null) return false;

            _loadedFromBackup = isBackup;
            _originalBackupPath = isBackup ? filename : null;
            CurrentFile = canonicalPath;
            CurrentWorld = loadedWorld;
            // Register mod tile/wall properties on UI thread (ObservableCollections are UI-bound)
            if (CurrentWorld?.TwldData != null)
            {
                TwldFile.RegisterModProperties(CurrentWorld.TwldData);
                RegisterModSprites(CurrentWorld.TwldData);
                LoadModTextures(CurrentWorld.TwldData);
                HasTwldData = true;
                NbtExplorer.LoadFromTwldData(CurrentWorld.TwldData);
            }
            else
            {
                HasTwldData = false;
                NbtExplorer.Clear();
            }

            // Log any out-of-range tile/wall/paint IDs so missing data is visible in the log
            // (fast: only checks twld maps and unique paint IDs, not full tile scan)
            if (CurrentWorld != null)
                LogMissingPropertyIds(CurrentWorld);
            return true;
        }, TaskFactoryHelper.UiTaskScheduler)
        .ContinueWith(t => t.GetAwaiter().GetResult() ? RenderEntireWorld() : null)
        .ContinueWith(t =>
        {
            try
            {
                if (t.GetAwaiter().GetResult() is { } pixelMap)
                {
                    PixelMap = pixelMap;
                    UpdateTitle();
                    RefreshPoints();
                    MinimapImage = RenderMiniMap.Render(CurrentWorld, showBackground: UserSettingsService.Current.MinimapBackground);
                    _loadTimer.Stop();

                    // Reset both autosave and user save tracking after world load
                    _lastSavedUndoIndex = _undoManager?.CurrentEditIndex ?? 0;
                    _hasUnsavedPropertyChanges = false;
                    _lastUserSavedUndoIndex = _undoManager?.CurrentEditIndex ?? 0;
                    _hasUnsavedUserPropertyChanges = false;
                    this.RaisePropertyChanged(nameof(HasUnsavedChanges));
                    this.RaisePropertyChanged(nameof(HasUnsavedUserChanges));
                    UpdateTitle();

                    OnProgressChanged(this, new ProgressChangedEventArgs(0,
                        string.Format(Properties.Language.progress_world_loaded_in_seconds, _loadTimer.Elapsed.TotalSeconds)));
                    if (unattended)
                        WorldExplorerWindow.CloseFor(this);
                    return WorldLoadResult.Loaded;
                }
            }
            catch (Exception ex)
            {
                ErrorLogging.LogException(ex);
            }
            finally
            {
                _loadTimer.Stop();
                if (CurrentWorld != null)
                    _saveTimer.Start();
            }
            return failure;
        }, TaskFactoryHelper.UiTaskScheduler);
    }

    /// <summary>
    /// Compares twld mod data against loaded configuration and logs any IDs
    /// that are out of range (missing tile/wall/paint properties).
    /// </summary>
    private static void LogMissingPropertyIds(World world)
    {
        var data = world.TwldData;
        int tileCount = WorldConfiguration.TileProperties.Count;
        int wallCount = WorldConfiguration.WallProperties.Count;
        int paintCount = WorldConfiguration.PaintProperties.Count;

        // Check mod tile entries have registered properties
        if (data != null)
        {
            for (int i = 0; i < data.TileMap.Count; i++)
            {
                var entry = data.TileMap[i];
                if (data.MapIndexToVirtualTileId.TryGetValue(i, out ushort vid))
                {
                    if (vid >= tileCount)
                        ErrorLogging.LogWarn($"Missing tile property: {entry.FullName} (virtualId={vid}, max={tileCount - 1})");
                }
                else
                {
                    ErrorLogging.LogWarn($"Missing tile mapping: {entry.FullName} (index={i}, saveType={entry.SaveType})");
                }
            }

            for (int i = 0; i < data.WallMap.Count; i++)
            {
                var entry = data.WallMap[i];
                if (data.MapIndexToVirtualWallId.TryGetValue(i, out ushort vid))
                {
                    if (vid >= wallCount)
                        ErrorLogging.LogWarn($"Missing wall property: {entry.FullName} (virtualId={vid}, max={wallCount - 1})");
                }
                else
                {
                    ErrorLogging.LogWarn($"Missing wall mapping: {entry.FullName} (index={i}, saveType={entry.SaveType})");
                }
            }

            // Check paint IDs used by mod tiles/walls
            var missingPaints = new HashSet<byte>();
            foreach (var (_, modTile) in data.ModTileGrid)
            {
                if (modTile.Color > 0 && modTile.Color >= paintCount)
                    missingPaints.Add(modTile.Color);
            }
            foreach (var (_, modWall) in data.ModWallGrid)
            {
                if (modWall.WallColor > 0 && modWall.WallColor >= paintCount)
                    missingPaints.Add(modWall.WallColor);
            }

            foreach (var id in missingPaints)
                ErrorLogging.LogWarn($"Missing paint property: ID={id} (max configured={paintCount - 1})");
        }
    }
}
