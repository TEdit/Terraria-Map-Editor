using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TEdit.UI.Xaml.XnaContentHost;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Terraria;
using TEdit.Terraria.DataModel;
using TEdit.Terraria.Objects;
using TEdit.Editor;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Tools;
using TEdit.ViewModel;
using System.Windows.Media.Imaging;
using WpfPixelFormats = System.Windows.Media.PixelFormats;
using Point = System.Windows.Point;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using TEdit.Framework.Events;
using TEdit.Framework.Threading;
using System.Windows.Threading;
using System.IO;
using TEdit.Configuration;
using TEdit.Render;
using TEdit.Terraria.Render;
using TEdit.Geometry;
using TEdit.Common;
using TEdit.UI;

namespace TEdit.View;

/// <summary>
/// Interaction logic for WorldRenderXna.xaml
/// </summary>
public partial class WorldRenderXna : UserControl
{

    private static Color Translucent = new Color(255, 255, 255, 92);

    public bool AreTexturesVisible() => _zoom > _wvm.TextureVisibilityZoomLevel;

    private int LayerViewportWidth => (int)xnaViewport.ActualWidth;
    private int LayerViewportHeight => (int)xnaViewport.ActualHeight;
    private static void LogTileError(Exception ex) => ErrorLogging.LogDebug($"Render tile error: {ex.Message}");

    private Color _backgroundColor = Color.FromNonPremultiplied(32, 32, 32, 255);

    private readonly GameTimer _gameTimer;
    private System.Timers.Timer _viewStateSaveTimer;
    private readonly WorldViewModel _wvm;
    private bool _isMiddleMouseDown;
    private bool _keyboardPan;
    private Vector2 _middleClickPoint;
    private Vector2 _mousePosition;
    private Vector2 _dpiScale;
    private Vector2 _scrollPosition = new Vector2(0, 0);
    private SimpleProvider _serviceProvider;
    private SpriteBatch _spriteBatch;
    private Textures _textureDictionary;
    public Textures TextureDictionary => _textureDictionary;
    public static string GraphicsFailureTitle => Properties.Language.ResourceManager.GetString("graphics_failure_title");
    public static string GraphicsFailureMessage => Properties.Language.ResourceManager.GetString("graphics_failure_message");
    private Texture2D[] _tileMap;
    private Texture2D _preview;
    private Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>();
    private Texture2D _selectionTexture;
    private Texture2D _pasteBorderH;   // horizontal dashed line (Nx1)
    private Texture2D _pasteBorderV;   // vertical dashed line   (1xN)
    private Texture2D _pasteHandleTexture;
    private ClipboardTiledPreview _pasteTiledPreview;
    private ClipboardBuffer _pasteTiledBuffer; // tracks which buffer the tiles were generated from
    private RenderTarget2D _buffRadiiTarget;
    private RenderTarget2D _worldRT;
    private Texture2D[] _filterMaskTileMap;
    private int _lastFilterRevision = -1;
    private static readonly BlendState MaxBlend = new BlendState
    {
        ColorBlendFunction = BlendFunction.Max,
        ColorSourceBlend = Blend.One,
        ColorDestinationBlend = Blend.One,
        AlphaBlendFunction = BlendFunction.Max,
        AlphaSourceBlend = Blend.One,
        AlphaDestinationBlend = Blend.One,
    };
    private static readonly BlendState AdditiveGlowBlend = new BlendState
    {
        ColorSourceBlend = Blend.One,
        ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.Zero,
        AlphaDestinationBlend = Blend.One,
    };
    private float _zoom = 1;
    private Size? _exportViewSize;
    private bool _isExporting;
    private float _exportOverallPercent;
    private float _exportLayerPercent;
    private string _exportOverallText = "";
    private string _exportLayerText = "";
    private Texture2D? _exportWhitePixel;
    private CancellationTokenSource? _exportCts;
    private Rectangle _exportCancelButtonRect;
    private float _minNpcScale = 0.75f;

    private Dictionary<int, WriteableBitmap> _spritePreviews = new Dictionary<int, WriteableBitmap>();


    // Deferred texture loading
    private bool _texturesFullyLoaded = false;
    private CancellationTokenSource _textureLoadCancellation;
    private Task _backgroundTextureLoader;
    private GraphicsDeviceEventArgs _graphicsEventArgs;
    private DispatcherTimer _previewProcessingTimer;

    public WorldRenderXna()
    {
        _wvm = ViewModelLocator.WorldViewModel;

        InitializeComponent();
        _gameTimer = new GameTimer();
        _wvm.PreviewChanged += PreviewChanged;
        _wvm.PropertyChanged += _wvm_PropertyChanged;
        _wvm.RequestZoomEvent += _wvm_RequestZoom;
        _wvm.RequestPanEvent += _wvm_RequestPan;
        _wvm.RequestScrollEvent += _wvm_RequestScroll;

        // Save camera position periodically (every 30 seconds)
        _viewStateSaveTimer = new System.Timers.Timer(30000);
        _viewStateSaveTimer.Elapsed += (s, e) => SaveViewState();
        _viewStateSaveTimer.AutoReset = true;
        _viewStateSaveTimer.Start();

        // Cancel background texture loading and preview timer when control is unloaded
        Unloaded += (s, e) =>
        {
            if (xnaViewport.GraphicsService is { } service)
                service.DeviceResetting -= ReleaseViewportTargets;
            _textureLoadCancellation?.Cancel();
            _previewProcessingTimer?.Stop();
            _viewStateSaveTimer?.Stop();
            SaveViewState();
            WorldViewStateManager.Flush();

            // Release all texture memory on control teardown (app closing)
            _textureDictionary?.Dispose();
            ItemPreviewCache.Clear();
            NpcPreviewCache.Clear();
        };
    }

    private void _wvm_RequestPan(object sender, EventArgs<bool> e) => SetPanMode(e.Value1);


    void _wvm_RequestScroll(object sender, ScrollEventArgs e)
    {
        int zoomSpeed = e.Amount;

        float x = _scrollPosition.X;
        float y = _scrollPosition.Y;
        float inc = 1 / _zoom * zoomSpeed;
        switch (e.Direction)
        {
            case ScrollDirection.Up:
                y += inc;
                break;
            case ScrollDirection.Down:
                y -= inc;
                break;
            case ScrollDirection.Left:
                x += inc;
                break;
            case ScrollDirection.Right:
                x -= inc;
                break;
        }

        _scrollPosition = new Vector2(x, y);
        ClampScroll();
    }

    void _wvm_RequestZoom(object sender, TEdit.Framework.Events.EventArgs<bool> e)
    {
        int direction = e.Value1 ? 1 : -1;

        // Keyboard zoom while hovering the map anchors on the cursor, like the scroll wheel.
        // Otherwise (e.g. the toolbar buttons) zoom around the center of the view.
        if (xnaViewport.IsMouseInWindow)
            Zoom(direction, _mousePosition.X, _mousePosition.Y);
        else
            Zoom(direction);
    }



    private void _wvm_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "CurrentWorld")
        {
            Zoom(0);
        }
        else if (e.PropertyName == "SelectedChest")
        {
            // Cache selected chest position for rendering as "open"
            if (_wvm.SelectedChest != null)
                _selectedChestPosition = new Vector2Int32(_wvm.SelectedChest.X, _wvm.SelectedChest.Y);
            else
                _selectedChestPosition = new Vector2Int32(-1, -1);
        }
    }

    private void PreviewChanged(object sender, EventArgs e)
    {
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (xnaViewport.GraphicsService?.GraphicsDevice is not { } device || _wvm.ActiveTool == null)
            return;
        xnaViewport.RunGraphicsWork(() =>
        {
            var preview = _wvm.ActiveTool.PreviewTool();
            if (preview != null)
                _preview = preview.ToTexture2D(device);
        });
    }

    private static Vector2 PointToVector2(Point point)
    {
        return new Vector2((float)point.X, (float)point.Y);
    }

    private void InitializeGraphicsComponents(GraphicsDeviceEventArgs e)
    {
        // Load services, textures and initialize spritebatch
        _serviceProvider = new SimpleProvider(xnaViewport.GraphicsService);
        _spriteBatch = new SpriteBatch(e.GraphicsDevice);

        _textureDictionary = new Textures(_serviceProvider, e.GraphicsDevice);
        _wvm.Textures = _textureDictionary;

        System.Windows.Media.Matrix m = PresentationSource.FromVisual(Application.Current.MainWindow).CompositionTarget.TransformToDevice;
        _dpiScale = new Vector2((float)m.M11, (float)m.M22);
    }

    private void SaveViewState()
    {
        if (_wvm.CurrentFile != null)
        {
            WorldViewStateManager.SaveState(_wvm.CurrentFile, _scrollPosition.X, _scrollPosition.Y, _zoom);
            WorldViewStateManager.Flush();
        }
    }

    public void CenterOnTile(int x, int y)
    {
        _scrollPosition = new Vector2(
            -x + (float)(xnaViewport.ActualWidth / _zoom / 2),
            -y + (float)(xnaViewport.ActualHeight / _zoom / 2));
        ClampScroll();
    }

    #region Load Content

    private void xnaViewport_LoadContent(object sender, GraphicsDeviceEventArgs e)
    {
        // Abort rendering if in design mode or if gameTimer is already running
        if (DesignerProperties.GetIsInDesignMode(this)) { return; }
        if (_gameTimer.IsRunning) { return; }

        InitializeGraphicsComponents(e);
        xnaViewport.GraphicsService.DeviceResetting += ReleaseViewportTargets;
        _graphicsEventArgs = e;

        // Apply minimap colors before texture loading (minimap mode overrides tile/wall colors)
        if (UserSettingsService.Current.ColorMode == PixelMapColorMode.Minimap)
        {
            if (MapColorLoader.LoadMapColors())
                MapColorLoader.ApplyMinimapColors();
        }

        if (_textureDictionary.Valid)
        {
            // Load NPCs immediately (fast, needed for UI)
            LoadImmediateTextures(e);

            // Start deferred loading of tiles and walls
            StartDeferredTextureLoading(e);

#if DEBUG
            // Wire up texture export action for debug plugin
            _wvm.ExportTexturesAction = ExportAllTextures;
#endif
        }

        _selectionTexture = new Texture2D(e.GraphicsDevice, 1, 1);
        LoadResourceTextures(e);

        _selectionTexture.SetData(new[] { Color.FromNonPremultiplied(0, 128, 255, 128) }, 0, 1);

        // Paste layer textures
        _pasteBorderH = CreateDashedTextureH(e.GraphicsDevice, 8, Color.White, Color.Black);
        _pasteBorderV = CreateDashedTextureV(e.GraphicsDevice, 8, Color.White, Color.Black);
        _pasteHandleTexture = new Texture2D(e.GraphicsDevice, 1, 1);
        _pasteHandleTexture.SetData(new[] { Color.White });

        // Start the Game Timer
        _gameTimer.Start();
    }

    /// <summary>
    /// Load textures that must be available immediately (NPCs for UI).
    /// </summary>
    private void LoadImmediateTextures(GraphicsDeviceEventArgs e)
    {
        // Only load Town NPC textures at startup — they're needed for the NPC placement UI.
        // Regular NPC textures will lazy-load via GetNPC() when the renderer draws them.
        foreach (var npc in WorldConfiguration.BestiaryData.NpcData)
        {
            if (npc.Value.Id < 0) continue;
            if (!npc.Value.IsTownNpc) continue;
            _textureDictionary.GetNPC(npc.Value.Id);
        }

        // Generate NPC preview bitmaps for UI (town NPCs only)
        GenerateNpcPreviews();

        // Item previews are generated during deferred loading (after tiles/walls)
        // to avoid blocking startup with ~5800 XNB file reads.
    }

    /// <summary>
    /// Generate preview bitmaps for town NPCs at startup (fast path).
    /// Remaining NPCs are deferred-loaded in ProcessDeferredLoadingAsync.
    /// </summary>
    private void GenerateNpcPreviews()
    {
        const int PreviewSize = 24;

        foreach (var kvp in WorldConfiguration.NpcById)
        {
            var npcData = kvp.Value;
            var npcId = npcData.Id;

            // Only generate previews for town NPCs at startup
            if (!WorldConfiguration.BestiaryData.NpcById.TryGetValue(npcId, out var bestiaryData)
                || !bestiaryData.IsTownNpc)
                continue;

            GenerateNpcPreviewForId(npcId, npcData, PreviewSize);
        }

        // Generate variant previews for town NPCs
        GenerateNpcVariantPreviews();

        // Don't mark populated yet — deferred loading will add remaining NPCs
    }

    /// <summary>
    /// Extract first frame from an NPC texture and create a scaled 24x24 preview.
    /// </summary>
    private void GenerateNpcPreviewForId(int npcId, NpcData npcData, int previewSize)
    {
        var texture = _textureDictionary.GetNPC(npcId);
        if (texture == null || texture == _textureDictionary.DefaultTexture)
            return;

        // Use sourceRect from JSON data, or fall back to first frame estimate
        var sourceRect = npcData.SourceRect;
        int width = sourceRect.Width > 0 ? sourceRect.Width : texture.Width;
        int height = sourceRect.Height > 0 ? sourceRect.Height : Math.Min(texture.Width * 2, texture.Height);
        int x = sourceRect.X;
        int y = sourceRect.Y;

        // Clamp to texture bounds
        if (x + width > texture.Width) width = texture.Width - x;
        if (y + height > texture.Height) height = texture.Height - y;
        if (width <= 0 || height <= 0) return;

        var xnaRect = new Rectangle(x, y, width, height);
        var pixelData = new int[width * height];

        try
        {
            texture.GetData(0, xnaRect, pixelData, 0, pixelData.Length);
        }
        catch
        {
            return;
        }

        var widthCopy = width;
        var heightCopy = height;
        var pixelDataCopy = pixelData;
        var npcIdCopy = npcId;

        DispatcherHelper.CheckBeginInvokeOnUI(() =>
        {
            var preview = CreateScaledItemPreview(pixelDataCopy, widthCopy, heightCopy, previewSize);
            NpcPreviewCache.SetPreview(npcIdCopy, preview);
        });
    }

    /// <summary>
    /// Generate preview bitmaps for each variant of town NPCs that have variants.
    /// </summary>
    private void GenerateNpcVariantPreviews()
    {
        foreach (var kvp in WorldConfiguration.NpcById)
        {
            var npcData = kvp.Value;
            if (npcData.Variants == null || npcData.Variants.Count <= 1)
                continue;

            // Get the bestiary name for texture loading
            if (!WorldConfiguration.BestiaryData.NpcById.TryGetValue(npcData.Id, out var bestiaryData))
                continue;
            if (!bestiaryData.IsTownNpc)
                continue;

            string bestiaryName = bestiaryData.BestiaryId;

            for (int variantIndex = 0; variantIndex < npcData.Variants.Count; variantIndex++)
            {
                var tex = _textureDictionary.GetTownNPC(bestiaryName, npcData.Id, variant: variantIndex);
                if (tex == null || tex == _textureDictionary.DefaultTexture)
                    continue;

                // Use SourceRect from NpcData, or fallback to estimated first frame
                int x = npcData.SourceRect.X;
                int y = npcData.SourceRect.Y;
                int w = npcData.SourceRect.Width > 0 ? npcData.SourceRect.Width : tex.Width;
                int h = npcData.SourceRect.Height > 0 ? npcData.SourceRect.Height : Math.Min(55, tex.Height);

                // Clamp to texture bounds
                if (x + w > tex.Width) w = tex.Width - x;
                if (y + h > tex.Height) h = tex.Height - y;
                if (w <= 0 || h <= 0) continue;

                var xnaRect = new Rectangle(x, y, w, h);
                var pixelData = new int[w * h];

                try
                {
                    tex.GetData(0, xnaRect, pixelData, 0, pixelData.Length);
                }
                catch
                {
                    continue;
                }

                var wCopy = w;
                var hCopy = h;
                var pixelsCopy = pixelData;
                var npcIdCopy = npcData.Id;
                var viCopy = variantIndex;

                DispatcherHelper.CheckBeginInvokeOnUI(() =>
                {
                    var preview = CreateWriteableBitmapFromPixelData(pixelsCopy, wCopy, hCopy);
                    NpcPreviewCache.SetVariantPreview(npcIdCopy, viCopy, preview);
                });
            }
        }
    }

    /// <summary>
    /// Generate preview bitmaps for all items, scaled to fit within 24x24.
    /// </summary>
    private void GenerateItemPreviews()
    {
        const int PreviewSize = 24;

        foreach (var item in WorldConfiguration.ItemProperties)
        {
            if (item.Id <= 0) continue;

            var textureId = item.TextureId ?? item.Id;
            var texture = _textureDictionary.GetItem(textureId);
            if (texture == null || texture == _textureDictionary.DefaultTexture)
                continue;

            int width = texture.Width;
            int height = texture.Height;
            if (width <= 0 || height <= 0) continue;

            var pixelData = new int[width * height];
            try
            {
                texture.GetData(pixelData);
            }
            catch
            {
                continue;
            }

            var widthCopy = width;
            var heightCopy = height;
            var pixelDataCopy = pixelData;
            var itemIdCopy = item.Id;

            DispatcherHelper.CheckBeginInvokeOnUI(() =>
            {
                var preview = CreateScaledItemPreview(pixelDataCopy, widthCopy, heightCopy, PreviewSize);
                ItemPreviewCache.SetPreview(itemIdCopy, preview);
            });
        }

        DispatcherHelper.CheckBeginInvokeOnUI(() =>
        {
            ItemPreviewCache.MarkPopulated();
        });
    }

    /// <summary>
    /// Creates a WriteableBitmap scaled to fit within maxSize x maxSize using nearest-neighbor.
    /// Small items are not upscaled; they are centered within the output.
    /// </summary>
    private static WriteableBitmap CreateScaledItemPreview(int[] pixelData, int srcWidth, int srcHeight, int maxSize)
    {
        // Calculate scale factor (only downscale, never upscale)
        double scale = 1.0;
        if (srcWidth > maxSize || srcHeight > maxSize)
        {
            scale = Math.Min((double)maxSize / srcWidth, (double)maxSize / srcHeight);
        }

        int dstWidth = Math.Max(1, (int)(srcWidth * scale));
        int dstHeight = Math.Max(1, (int)(srcHeight * scale));

        // Center within maxSize x maxSize
        int offsetX = (maxSize - dstWidth) / 2;
        int offsetY = (maxSize - dstHeight) / 2;

        var output = new int[maxSize * maxSize];

        for (int dy = 0; dy < dstHeight; dy++)
        {
            int srcY = (int)(dy / scale);
            if (srcY >= srcHeight) srcY = srcHeight - 1;

            for (int dx = 0; dx < dstWidth; dx++)
            {
                int srcX = (int)(dx / scale);
                if (srcX >= srcWidth) srcX = srcWidth - 1;

                int abgr = pixelData[srcY * srcWidth + srcX];
                int a = (abgr >> 24) & 0xFF;
                int b = (abgr >> 16) & 0xFF;
                int g = (abgr >> 8) & 0xFF;
                int r = abgr & 0xFF;

                output[(offsetY + dy) * maxSize + (offsetX + dx)] = (a << 24) | (r << 16) | (g << 8) | b;
            }
        }

        var bmp = new WriteableBitmap(maxSize, maxSize, 96, 96, WpfPixelFormats.Bgra32, null);
        bmp.Lock();
        unsafe
        {
            var pixels = (int*)bmp.BackBuffer;
            for (int i = 0; i < output.Length; i++)
            {
                pixels[i] = output[i];
            }
        }
        bmp.AddDirtyRect(new Int32Rect(0, 0, maxSize, maxSize));
        bmp.Unlock();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>
    /// Start async loading of tile and wall textures.
    /// </summary>
    private void StartDeferredTextureLoading(GraphicsDeviceEventArgs e)
    {
        _textureLoadCancellation = new CancellationTokenSource();

        // Initialize loading state
        int tileCount = WorldConfiguration.TileProperties.Count;
        int wallCount = WorldConfiguration.WallProperties.Count;
        int framedCount = WorldConfiguration.TileProperties.Count(t => t.IsFramed);
        ErrorLogging.LogDebug($"StartDeferredTextureLoading: {tileCount} tiles ({framedCount} framed), {wallCount} walls");
        _textureDictionary.LoadingState.Initialize(tileCount, wallCount);

        // Queue walls for loading
        foreach (var wall in WorldConfiguration.WallProperties)
        {
            if (wall.Id == 0) continue;
            _textureDictionary.LoadingState.QueueLoad(TextureType.Wall, wall.Id, priority: 1);
        }

        // Queue tiles for loading
        foreach (var tile in WorldConfiguration.TileProperties)
        {
            if (tile.Id < 0) continue;
            _textureDictionary.LoadingState.QueueLoad(TextureType.Tile, tile.Id, priority: 1);
        }

        // Start background task to feed the graphics thread queue
        _backgroundTextureLoader = Task.Run(() =>
            ProcessDeferredLoadingAsync(e, _textureLoadCancellation.Token));

        // Start UI thread timer to process preview bitmaps
        StartPreviewProcessing();
    }

    /// <summary>
    /// Start a DispatcherTimer on the UI thread to process WriteableBitmap previews.
    /// This is separate from the render frame to avoid blocking rendering.
    /// </summary>
    private void StartPreviewProcessing()
    {
        _previewProcessingTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(16) // ~60 fps pace
        };
        _previewProcessingTimer.Tick += (s, e) => xnaViewport.RunGraphicsWork(() =>
        {
            if (_textureDictionary?.Valid == true)
            {
                // Process more textures per frame for faster loading
                var processed = _textureDictionary.ProcessTextureQueue(maxOperationsPerFrame: 10);

                // Update progress based on actual loaded count (not queued count)
                var loadedCount = _textureDictionary.LoadingState.LoadedCount;
                var totalTextures = _textureDictionary.LoadingState.TotalTextures;
                var progress = (int)_textureDictionary.LoadingState.ProgressPercent;

                if (totalTextures > 0 && loadedCount < totalTextures)
                {
                    _wvm.Progress = new ProgressChangedEventArgs(progress,
                        string.Format(Properties.Language.status_loading_textures, loadedCount, totalTextures));
                }

                if (processed == 0 && _texturesFullyLoaded)
                {
                    _previewProcessingTimer.Stop();
                    ErrorLogging.LogDebug("Preview processing complete - timer stopped");
                    _wvm.Progress = new ProgressChangedEventArgs(100, Properties.Language.status_textures_loaded);
                }
            }
        });
        _previewProcessingTimer.Start();
        ErrorLogging.LogDebug("Preview processing timer started");
    }

    /// <summary>
    /// Background task that queues texture loads for the graphics thread.
    /// </summary>
    private async Task ProcessDeferredLoadingAsync(GraphicsDeviceEventArgs e, CancellationToken cancellationToken)
    {
        var b2 = new Rectangle(18, 18, 16, 16);
        var b2Wall = new Rectangle(44, 44, 16, 16);

        while (!cancellationToken.IsCancellationRequested &&
               _textureDictionary.LoadingState.HasPendingLoads())
        {
            // Get batch of textures to queue
            var batch = _textureDictionary.LoadingState.GetNextBatch(15);

            if (batch.Count == 0)
            {
                await Task.Delay(16, cancellationToken); // Wait one frame
                continue;
            }

            // Queue texture loading on graphics thread
            foreach (var request in batch)
            {
                var req = request; // Capture for closure
                _textureDictionary.QueueTextureCreation(() =>
                {
                    try
                    {
                        Texture2D texture = null;

                        switch (req.Type)
                        {
                            case TextureType.Tile:
                                {
                                    string path = $"Images\\Tiles_{req.Id}";
                                    texture = _textureDictionary.LoadTextureImmediate(path);

                                    if (texture != null && texture != _textureDictionary.DefaultTexture)
                                    {
                                        _textureDictionary.Tiles[req.Id] = texture;

                                        // Handle color extraction for non-framed tiles
                                        var tile = WorldConfiguration.TileProperties.FirstOrDefault(t => t.Id == req.Id);

                                        if (tile != null && !tile.IsFramed && UserSettingsService.Current.ColorMode == PixelMapColorMode.Realistic)
                                        {
                                            var tileColor = GetTextureTileColor(texture, b2);
                                            if (tileColor.A > 0)
                                            {
                                                tile.Color = tileColor;
                                            }
                                        }

                                        // Build SpriteSheet for framed tiles
                                        if (tile != null && tile.IsFramed)
                                        {
                                            UpdateSpritePreviewsForTile(tile, texture, e);
                                        }
                                    }
                                }
                                break;

                            case TextureType.Wall:
                                {
                                    string path = $"Images\\Wall_{req.Id}";
                                    texture = _textureDictionary.LoadTextureImmediate(path);
                                    if (texture != null && texture != _textureDictionary.DefaultTexture)
                                    {
                                        _textureDictionary.Walls[req.Id] = texture;

                                        // Handle color extraction
                                        if (UserSettingsService.Current.ColorMode == PixelMapColorMode.Realistic)
                                        {
                                            var wallColor = GetTextureTileColor(texture, b2Wall);
                                            if (wallColor.A > 0)
                                            {
                                                var wall = WorldConfiguration.WallProperties.FirstOrDefault(w => w.Id == req.Id);
                                                if (wall != null)
                                                {
                                                    wall.Color = wallColor;
                                                }
                                            }
                                        }
                                    }
                                }
                                break;
                        }

                        _textureDictionary.LoadingState.MarkLoaded(req.Type, req.Id,
                            texture != null && texture != _textureDictionary.DefaultTexture);
                    }
                    catch (Exception ex)
                    {
                        ErrorLogging.LogException(ex);
                        _textureDictionary.LoadingState.MarkLoaded(req.Type, req.Id, false);
                    }
                });
            }

            // Progress is now updated in StartPreviewProcessing where textures are actually loaded
            // This background task only queues texture loads; actual loading happens on the timer

            // No delay needed - UI thread timer throttles processing at its own pace
        }

        // Cache texture wrap thresholds now that tile textures are loaded
        try
        {
            _textureDictionary.CacheTextureWrapThresholds();
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }

        // Initialize sprite views and style previews once all textures are queued
        if (cancellationToken.IsCancellationRequested)
            return;

        DispatcherHelper.CheckBeginInvokeOnUI(() => xnaViewport.RunGraphicsWork(() =>
        {
            if (cancellationToken.IsCancellationRequested)
                return;
            _wvm.InitSpriteViews();
            GenerateStylePreviews();
            ViewModelLocator.PlayerEditorViewModel.BakeSkinVariantPreviews();
            ViewModelLocator.PlayerEditorViewModel.BakeHairStylePreviews();
        }));

        // Generate item previews in batches on the graphics thread
        // (deferred to avoid blocking startup with ~5800 XNB file reads)
        var items = WorldConfiguration.ItemProperties.Where(i => i.Id > 0).ToList();
        _textureDictionary.LoadingState.AddToTotal(items.Count);
        ErrorLogging.LogDebug($"Starting deferred item preview generation: {items.Count} items");
        const int ItemBatchSize = 100;

        for (int i = 0; i < items.Count && !cancellationToken.IsCancellationRequested; i += ItemBatchSize)
        {
            var batch = items.Skip(i).Take(ItemBatchSize).ToList();
            var tcs = new TaskCompletionSource<bool>();

            _textureDictionary.QueueTextureCreation(() =>
            {
                try
                {
                    const int PreviewSize = 24;
                    foreach (var item in batch)
                    {
                        var textureId = item.TextureId ?? item.Id;
                        var texture = _textureDictionary.GetItem(textureId);
                        bool success = texture != null && texture != _textureDictionary.DefaultTexture;

                        if (success)
                        {
                            int width = texture.Width;
                            int height = texture.Height;
                            if (width > 0 && height > 0)
                            {
                                var pixelData = new int[width * height];
                                try { texture.GetData(pixelData); }
                                catch
                                {
                                    _textureDictionary.LoadingState.MarkLoaded(TextureType.Item, item.Id, false);
                                    continue;
                                }

                                var w = width;
                                var h = height;
                                var px = pixelData;
                                var id = item.Id;

                                DispatcherHelper.CheckBeginInvokeOnUI(() =>
                                {
                                    var preview = CreateScaledItemPreview(px, w, h, PreviewSize);
                                    ItemPreviewCache.SetPreview(id, preview);
                                });
                            }
                        }

                        _textureDictionary.LoadingState.MarkLoaded(TextureType.Item, item.Id, success);
                    }
                }
                finally
                {
                    tcs.TrySetResult(true);
                }
            });

            // Wait for this batch to be processed before queuing more
            await tcs.Task;
        }

        DispatcherHelper.CheckBeginInvokeOnUI(() =>
        {
            ItemPreviewCache.MarkPopulated();
        });

        // Generate NPC previews for all bestiary NPCs not already cached (non-town NPCs)
        var bestiaryNpcIds = WorldConfiguration.BestiaryData.NpcById.Keys
            .Where(id => NpcPreviewCache.GetPreview(id) == null)
            .ToList();
        ErrorLogging.LogDebug($"Starting deferred NPC preview generation: {bestiaryNpcIds.Count} NPCs");
        const int NpcBatchSize = 50;
        const int NpcPreviewSize = 24;

        for (int i = 0; i < bestiaryNpcIds.Count && !cancellationToken.IsCancellationRequested; i += NpcBatchSize)
        {
            var batch = bestiaryNpcIds.Skip(i).Take(NpcBatchSize).ToList();
            var tcs = new TaskCompletionSource<bool>();

            _textureDictionary.QueueTextureCreation(() =>
            {
                try
                {
                    foreach (var npcId in batch)
                    {
                        if (WorldConfiguration.NpcById.TryGetValue(npcId, out var npcData))
                        {
                            GenerateNpcPreviewForId(npcId, npcData, NpcPreviewSize);
                        }
                    }
                }
                finally
                {
                    tcs.TrySetResult(true);
                }
            });

            await tcs.Task;
        }

        DispatcherHelper.CheckBeginInvokeOnUI(() =>
        {
            NpcPreviewCache.MarkPopulated();
        });

        ErrorLogging.LogDebug("Deferred NPC preview generation complete");

        // Unload all preview-only textures (items, NPCs, armor, player, accessories).
        // Previews are cached as WriteableBitmaps; originals no longer needed.
        // The renderer will lazy-reload any it needs via the main ContentManager.
        _textureDictionary.QueueTextureCreation(() =>
        {
            _textureDictionary.UnloadPreviewTextures();
        });

        ErrorLogging.LogDebug("Deferred item preview generation complete");
        _texturesFullyLoaded = true;
    }

    /// <summary>
    /// Update preview images for an existing SpriteSheet (built from config).
    /// Sprites are created from TileProperty.Frames config data in BuildSpritesFromConfig().
    /// This method only extracts preview images from the loaded texture.
    /// </summary>
    private static int _previewsSetCount = 0;
    private void UpdateSpritePreviewsForTile(TileProperty tile, Texture2D tileTexture, GraphicsDeviceEventArgs e)
    {
        try
        {
            Texture2D tileTex = tileTexture;
            Texture2D extraTex = null;

            // Find the existing sprite sheet for this tile (created from config)
            SpriteSheet sprite;
            lock (WorldConfiguration.Sprites2Lock)
            {
                sprite = WorldConfiguration.Sprites2.FirstOrDefault(s => s.Tile == tile.Id);
            }

            if (sprite == null) return;

            // Update texture size now that we have the actual texture
            sprite.SizeTexture = new Vector2Short((short)tileTex.Width, (short)tileTex.Height);

            // Update preview images for each existing style (created from config)
            foreach (var style in sprite.Styles.OfType<SpriteItemPreview>())
            {
                // Skip if already has a preview (the bitmap, not the config)
                if (style.Preview != null) continue;

                // Get the texture to use for preview (may be different from tile texture)
                var previewConfig = style.PreviewConfig;
                Texture2D sourceTexture = tileTex;
                if (previewConfig?.TextureType != null && previewConfig.TextureType != PreviewTextureType.Tile)
                {
                    sourceTexture = _textureDictionary.GetPreviewTexture(previewConfig, tile.Id);
                    if (sourceTexture == null || sourceTexture == _textureDictionary.DefaultTexture)
                    {
                        sourceTexture = tileTex; // Fallback to tile texture
                    }
                }

                Texture2D previewTexture;
                bool hasColorData = false;

                // Check for custom source rectangle in preview config
                if (previewConfig?.SourceRect != null)
                {
                    var customRect = previewConfig.SourceRect.Value;
                    var xnaRect = new Rectangle(customRect.X, customRect.Y, customRect.Width, customRect.Height);

                    // Bounds check (clamp to texture dimensions)
                    if (xnaRect.X < 0) { xnaRect.Width += xnaRect.X; xnaRect.X = 0; }
                    if (xnaRect.Y < 0) { xnaRect.Height += xnaRect.Y; xnaRect.Y = 0; }
                    if (xnaRect.Right > sourceTexture.Width)
                        xnaRect.Width = sourceTexture.Width - xnaRect.X;
                    if (xnaRect.Bottom > sourceTexture.Height)
                        xnaRect.Height = sourceTexture.Height - xnaRect.Y;

                    if (xnaRect.Width <= 0 || xnaRect.Height <= 0)
                        continue;

                    previewTexture = new Texture2D(e.GraphicsDevice, xnaRect.Width, xnaRect.Height);
                    var colorData = new Color[xnaRect.Width * xnaRect.Height];
                    try
                    {
                        sourceTexture.GetData(0, xnaRect, colorData, 0, colorData.Length);
                    }
                    catch (ArgumentException)
                    {
                        previewTexture.Dispose();
                        continue;
                    }
                    previewTexture.SetData(colorData);

                    // Check if we have any visible pixels
                    for (int i = 0; i < colorData.Length; i++)
                    {
                        if (colorData[i].PackedValue > 0)
                        {
                            hasColorData = true;
                            break;
                        }
                    }
                }
                else
                {
                    // Standard UV-based preview extraction
                    var uv = TileProperty.GetRenderUV((ushort)tile.Id, style.UV.X, style.UV.Y);
                    var sizeTiles = style.SizeTiles;

                    // Validate sizes before creating texture
                    if (sizeTiles.X <= 0 || sizeTiles.Y <= 0 ||
                        sprite.SizePixelsRender.X <= 0 || sprite.SizePixelsRender.Y <= 0)
                    {
                        continue;
                    }

                    // Create preview texture for this sprite
                    previewTexture = new Texture2D(e.GraphicsDevice,
                        sizeTiles.X * sprite.SizePixelsRender.X,
                        sizeTiles.Y * sprite.SizePixelsRender.Y);

                    // Extract pixels from source texture for each tile in the sprite
                    for (int x = 0; x < sizeTiles.X; x++)
                    {
                        for (int y = 0; y < sizeTiles.Y; y++)
                        {
                            int sourceX = uv.X + (x * sprite.SizePixelsInterval.X);
                            int sourceY = uv.Y + (y * sprite.SizePixelsInterval.Y);
                            int destX = x * sprite.SizePixelsRender.X;
                            int destY = y * sprite.SizePixelsRender.Y;
                            int renderX = sprite.SizePixelsRender.X;
                            int renderY = sprite.SizePixelsRender.Y;

                            // Handle tall gates (tiles 388, 389) special case
                            if (sprite.Tile == 388 || sprite.Tile == 389)
                            {
                                var offY = uv.Y == 100 ? 94 : 0;
                                switch (y)
                                {
                                    case 0: sourceY = offY; renderY = 18; break;
                                    case 1: sourceY = offY + 20; destY = 18; renderY = 16; break;
                                    case 2: sourceY = offY + 20 + 18; destY = 18 + 16; renderY = 16; break;
                                    case 3: sourceY = offY + 20 + 18 + 18; destY = 18 + 16 + 16; renderY = 16; break;
                                    case 4: sourceY = offY + 20 + 18 + 18 + 18; destY = 18 + 16 + 16 + 16; renderY = 18; break;
                                }
                            }
                            // Handle Chimney (tiles 406) special case
                            else if (sprite.Tile == 406)
                            {
                                switch (uv.Y / 54)
                                {
                                    // On A
                                    case 0: break;
                                    // On B
                                    case 1: sourceY = sourceY % 54 + 56; break;
                                    // Off
                                    case 2: sourceY = sourceY % 54 + 56 * 6; break;
                                }
                            }
                            // Handle Aether Monolith (tiles 658) special case
                            else if (sprite.Tile == 658)
                            {
                                switch (uv.Y / 54)
                                {
                                    // On A
                                    case 0: break;
                                    // On B
                                    case 1: sourceY = sourceY % 54 + 54 * 10; break;
                                    // Off
                                    case 2: sourceY = sourceY % 54 + 54 * 20; break;
                                }
                            }
                            // Handle Radio Thing (tile 733) special case
                            // On state: world UV Y < 54, texture X shifts by +54
                            // Off state: world UV Y >= 54, both axes wrap by 54
                            else if (sprite.Tile == 733)
                            {
                                if (uv.Y < 54)
                                    sourceX = sourceX % 54 + 54;
                                else
                                    sourceX = sourceX % 54;
                                sourceY = sourceY % 54;
                            }
                            // Handle Relic Base (tiles 617) special case
                            else if (sprite.Tile == 617)
                            {
                                if (y == 3)
                                {
                                    tileTex = tileTexture;
                                    sourceX %= 54;
                                }
                                else
                                {
                                    extraTex ??= _textureDictionary.LoadTextureImmediate($"Images\\Extra_198");
                                    tileTex = extraTex;
                                    sourceX = x * 16;
                                    sourceY = y * 16 + uv.X / 54 * 50;
                                }
                            }
                            // Handle Pylons (tiles 597) special case
                            else if (sprite.Tile == 597)
                            {
                                var pylonType = uv.X / 54;

                                extraTex ??= _textureDictionary.LoadTextureImmediate($"Images\\Extra_181");

                                if (extraTex != null)
                                {
                                    var extraTargetRect = new Rectangle(9, 0, 30, 46);
                                    var extraIntersectRect = Rectangle.Intersect(new Rectangle(x * 16, y * 16, 16, 16), extraTargetRect);
                                    var tileLocalRect = new Rectangle(extraIntersectRect.X - x * 16, extraIntersectRect.Y - y * 16, extraIntersectRect.Width, extraIntersectRect.Height);

                                    if (extraIntersectRect.Width > 0 && extraIntersectRect.Height > 0)
                                    {
                                        var extraOffset = new Vector2Int32(extraIntersectRect.X - extraTargetRect.X, extraIntersectRect.Y - extraTargetRect.Y);
                                        var extraSourceRect = new Rectangle(extraOffset.X + (pylonType + 3) * 30, extraOffset.Y, extraIntersectRect.Width, extraIntersectRect.Height);

                                        var tileSourceRect = new Rectangle(sourceX + tileLocalRect.X, sourceY + tileLocalRect.Y, tileLocalRect.Width, tileLocalRect.Height);

                                        // Guard against rectangles outside texture bounds
                                        if (extraSourceRect.X < 0 || extraSourceRect.Y < 0 ||
                                            extraSourceRect.Right > extraTex.Width || extraSourceRect.Bottom > extraTex.Height ||
                                            extraSourceRect.Width <= 0 || extraSourceRect.Height <= 0)
                                            continue;
                                        if (tileSourceRect.X < 0 || tileSourceRect.Y < 0 ||
                                            tileSourceRect.Right > tileTex.Width || tileSourceRect.Bottom > tileTex.Height ||
                                            tileSourceRect.Width <= 0 || tileSourceRect.Height <= 0)
                                            continue;

                                        var extraPixels = new Color[extraIntersectRect.Width * extraIntersectRect.Height];
                                        extraTex.GetData(0, extraSourceRect, extraPixels, 0, extraPixels.Length);

                                        var tilePixels = new Color[tileSourceRect.Width * tileSourceRect.Height];
                                        tileTex.GetData(0, tileSourceRect, tilePixels, 0, tilePixels.Length);

                                        bool changed = false;
                                        for (int i = 0; i < tilePixels.Length; i++)
                                        {
                                            if (tilePixels[i].A == 0 && extraPixels[i].A > 0)
                                            {
                                                tilePixels[i] = extraPixels[i];
                                                changed = true;
                                            }
                                        }

                                        if (changed) tileTex.SetData(0, tileSourceRect, tilePixels, 0, tilePixels.Length);
                                    }
                                }
                            }
                            // Handle Magic Droppers (tiles 373, 374, 375, 461, 709) special case
                            else if (sprite.Tile == 373 || sprite.Tile == 374 || sprite.Tile == 375 || sprite.Tile == 461 || sprite.Tile == 709)
                            {
                                var goreType = sprite.Tile switch { 373 => 706, 374 => 716, 375 => 717, 461 => 943, 709 => 1383, _ => 0 };
                                extraTex ??= _textureDictionary.LoadTextureImmediate($"Images\\Gore_{goreType}");
                                tileTex = extraTex;
                                sourceY = 80;
                            }

                            var source = new Rectangle(sourceX, sourceY, renderX, renderY);

                            // Out of bounds checks (clamp to texture dimensions)
                            if (source.X < 0) { source.Width += source.X; source.X = 0; }
                            if (source.Y < 0) { source.Height += source.Y; source.Y = 0; }
                            if (source.Bottom > tileTex.Height)
                                source.Height -= (source.Bottom - tileTex.Height);
                            if (source.Right > tileTex.Width)
                                source.Width -= (source.Right - tileTex.Width);
                            if (source.Height <= 0 || source.Width <= 0)
                                continue;

                            var colorData = new Color[source.Height * source.Width];
                            var dest = new Rectangle(destX, destY, source.Width, source.Height);

                            tileTex.GetData(0, source, colorData, 0, colorData.Length);
                            previewTexture.SetData(0, dest, colorData, 0, colorData.Length);

                            if (!hasColorData)
                            {
                                for (int i = 0; i < colorData.Length; i++)
                                {
                                    if (colorData[i].PackedValue > 0)
                                    {
                                        hasColorData = true;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }

                if (!hasColorData) continue;

                // Update style color from texture if realistic colors enabled
                if (UserSettingsService.Current.ColorMode == PixelMapColorMode.Realistic)
                {
                    style.StyleColor = GetTextureTileColor(previewTexture, previewTexture.Bounds);
                }

                // Extract pixel data on graphics thread
                var width = previewTexture.Width;
                var height = previewTexture.Height;
                var pixelData = new int[width * height];
                previewTexture.GetData(pixelData);
                var textureSizeCopy = sprite.SizeTexture;

                // Create WriteableBitmap on UI thread (required for WPF)
                DispatcherHelper.CheckBeginInvokeOnUI(() =>
                {
                    style.Preview = CreateWriteableBitmapFromPixelData(pixelData, width, height);
                    style.SizeTexture = textureSizeCopy;
                    _previewsSetCount++;
                });

                // Generate biome variant previews if tile has BiomeVariants
                if (tile.BiomeVariants?.Count > 0)
                {
                    GenerateBiomeVariantPreviews(style, tile, sourceTexture, sprite, e);
                }
            }
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }
    }

    /// <summary>
    /// Generates preview bitmaps for each biome variant of a tile.
    /// Handles special cases like tree tops/branches (different textures per biome)
    /// and palm tops (custom SourceRect sizes).
    /// </summary>
    private void GenerateBiomeVariantPreviews(SpriteItemPreview style, TileProperty tile, Texture2D sourceTexture, SpriteSheet sprite, GraphicsDeviceEventArgs e)
    {
        var variants = tile.BiomeVariants;
        var biomePixelDataList = new List<(int[] pixelData, int width, int height)>();
        var previewConfig = style.PreviewConfig;

        for (int variantIndex = 0; variantIndex < variants.Count; variantIndex++)
        {
            var variant = variants[variantIndex];
            var uvOffset = variant.UvOffset;
            Texture2D variantTexture = sourceTexture;
            Rectangle sourceRect;
            int previewWidth, previewHeight;

            // Handle special PreviewConfig cases
            if (previewConfig != null)
            {
                switch (previewConfig.TextureType)
                {
                    case PreviewTextureType.TreeTops:
                        // Tree tops use different texture files per biome style
                        // If TextureStyle is set (gem/vanity/ash trees), use it directly
                        // Otherwise map biome variant index to tree style (regular trees)
                        int treeStyle = previewConfig.TextureStyle > 0
                            ? previewConfig.TextureStyle
                            : GetTreeStyleForBiomeVariant(variantIndex);
                        variantTexture = (Texture2D)_textureDictionary.GetTreeTops(treeStyle);
                        sourceRect = previewConfig.SourceRect.HasValue
                            ? new Rectangle(previewConfig.SourceRect.Value.X, previewConfig.SourceRect.Value.Y,
                                           previewConfig.SourceRect.Value.Width, previewConfig.SourceRect.Value.Height)
                            : new Rectangle(0, 0, 80, 80);
                        previewWidth = sourceRect.Width;
                        previewHeight = sourceRect.Height;
                        break;

                    case PreviewTextureType.TreeBranch:
                        // Tree branches use different texture files per biome style
                        // If TextureStyle is set (gem/vanity/ash trees), use it directly
                        int branchStyle = previewConfig.TextureStyle > 0
                            ? previewConfig.TextureStyle
                            : GetTreeStyleForBiomeVariant(variantIndex);
                        variantTexture = (Texture2D)_textureDictionary.GetTreeBranches(branchStyle);
                        sourceRect = previewConfig.SourceRect.HasValue
                            ? new Rectangle(previewConfig.SourceRect.Value.X, previewConfig.SourceRect.Value.Y,
                                           previewConfig.SourceRect.Value.Width, previewConfig.SourceRect.Value.Height)
                            : new Rectangle(0, 0, 40, 40);
                        previewWidth = sourceRect.Width;
                        previewHeight = sourceRect.Height;
                        break;

                    case PreviewTextureType.PalmTreeTop:
                        // Palm tree tops: Beach (variants 0-3) use Tree_Tops_15 (80x80, 82px Y spacing)
                        //                 Oasis (variants 4-7) use Tree_Tops_21 (114x98, 98px Y spacing - no gap)
                        bool isOasis = variantIndex >= 4;
                        int palmTopStyle = isOasis ? 21 : 15;
                        variantTexture = (Texture2D)_textureDictionary.GetTreeTops(palmTopStyle);
                        var palmTopRect = previewConfig.SourceRect ?? new System.Drawing.Rectangle(0, 0, 80, 80);
                        // Extract frame variant (0, 1, or 2 for Top A, B, C) from beach X position
                        int palmFrameVariant = palmTopRect.X / 82;
                        int palmTopSourceX, palmTopSourceY, palmTopWidth, palmTopHeight;
                        if (isOasis)
                        {
                            // Oasis: 116px X spacing, 98px Y spacing (no 2px gap), 114x98 size
                            // 4 biome rows: Normal(0), Crimson(1), Hallowed(2), Corrupt(3)
                            palmTopSourceX = palmFrameVariant * 116;
                            palmTopSourceY = (variantIndex - 4) * 98;
                            palmTopWidth = 114;
                            palmTopHeight = 98;
                        }
                        else
                        {
                            // Beach: 82px X spacing, 82px Y spacing, 80x80 size
                            // 4 biome rows: Normal(0), Crimson(1), Hallowed(2), Corrupt(3)
                            palmTopSourceX = palmFrameVariant * 82;
                            palmTopSourceY = variantIndex * 82;
                            palmTopWidth = 80;
                            palmTopHeight = 80;
                        }
                        sourceRect = new Rectangle(palmTopSourceX, palmTopSourceY, palmTopWidth, palmTopHeight);
                        previewWidth = palmTopWidth;
                        previewHeight = palmTopHeight;
                        break;

                    case PreviewTextureType.PalmTree:
                        // Palm tree trunks use Tiles_323 with Y offset for biome
                        variantTexture = sourceTexture;
                        var palmRect = previewConfig.SourceRect ?? new System.Drawing.Rectangle(style.UV.X, 0, 20, 20);
                        sourceRect = new Rectangle(palmRect.X, uvOffset.Y, palmRect.Width, palmRect.Height);
                        previewWidth = sourceRect.Width;
                        previewHeight = sourceRect.Height;
                        break;

                    default:
                        // Standard tile with UV offset
                        sourceRect = GetStandardSourceRect(style, sprite, uvOffset);
                        previewWidth = style.SizeTiles.X * sprite.SizePixelsRender.X;
                        previewHeight = style.SizeTiles.Y * sprite.SizePixelsRender.Y;
                        break;
                }
            }
            else
            {
                // No PreviewConfig - use standard UV offset approach
                sourceRect = GetStandardSourceRect(style, sprite, uvOffset);
                previewWidth = style.SizeTiles.X * sprite.SizePixelsRender.X;
                previewHeight = style.SizeTiles.Y * sprite.SizePixelsRender.Y;
            }

            // Create preview texture
            var previewTexture = new Texture2D(e.GraphicsDevice, previewWidth, previewHeight);
            bool hasColorData = false;

            // For simple single-rect cases (tree tops, palm tops, etc.)
            if (previewConfig != null && previewConfig.TextureType != PreviewTextureType.Tile)
            {
                // Bounds check
                if (sourceRect.Right <= variantTexture.Width && sourceRect.Bottom <= variantTexture.Height &&
                    sourceRect.Width > 0 && sourceRect.Height > 0)
                {
                    var colorData = new Color[sourceRect.Width * sourceRect.Height];
                    variantTexture.GetData(0, sourceRect, colorData, 0, colorData.Length);
                    previewTexture.SetData(colorData);
                    hasColorData = colorData.Any(c => c.PackedValue > 0);
                }
            }
            else
            {
                // Multi-tile extraction with UV offset
                hasColorData = ExtractMultiTilePreview(style, sprite, variantTexture, previewTexture, uvOffset);
            }

            if (hasColorData)
            {
                var pixelData = new int[previewWidth * previewHeight];
                previewTexture.GetData(pixelData);
                biomePixelDataList.Add((pixelData, previewWidth, previewHeight));
            }
            else
            {
                biomePixelDataList.Add((null, 0, 0));
            }
        }

        // Create WriteableBitmaps on UI thread
        DispatcherHelper.CheckBeginInvokeOnUI(() =>
        {
            var biomePreviews = new WriteableBitmap[biomePixelDataList.Count];
            for (int i = 0; i < biomePixelDataList.Count; i++)
            {
                var (pixelData, width, height) = biomePixelDataList[i];
                if (pixelData != null)
                {
                    biomePreviews[i] = CreateWriteableBitmapFromPixelData(pixelData, width, height);
                }
            }
            style.BiomePreviews = biomePreviews;
        });
    }

    /// <summary>
    /// Maps biome variant index to tree style for Tree_Tops/Tree_Branches textures.
    /// Uses world properties (TreeStyle0-3, BgJungle, BgSnow) when available.
    /// </summary>
    private int GetTreeStyleForBiomeVariant(int biomeVariantIndex)
    {
        var world = _wvm?.CurrentWorld;
        return biomeVariantIndex switch
        {
            0 => world != null ? GetForestTreeStyle(world, 0) : 0,   // Forest
            1 => 1,                                                    // Corruption (fixed)
            2 => world?.BgJungle == 1 ? 11 : 2,                       // Jungle (BgJungle-dependent)
            3 => 3,                                                    // Hallow (fixed)
            4 => world != null ? GetSnowTreeTopIndex(world.BgSnow) : 4, // Snow (BgSnow-dependent)
            5 => 5,                                                    // Crimson (fixed)
            6 => 13,                                                   // Underground Jungle (fixed)
            7 => 14,                                                   // Mushroom (fixed)
            _ => 0
        };
    }

    /// <summary>
    /// Map forest TreeStyle value (0-5) to Tree_Tops texture index.
    /// </summary>
    private static int GetForestTreeStyle(World world, int zone)
    {
        int style = zone switch
        {
            0 => world.TreeStyle0,
            1 => world.TreeStyle1,
            2 => world.TreeStyle2,
            _ => world.TreeStyle3
        };
        if (style == 0) return 0;
        return style == 5 ? 10 : 5 + style;
    }

    /// <summary>
    /// Map BgSnow value to the primary snow tree top index for previews.
    /// </summary>
    private static int GetSnowTreeTopIndex(int bgSnow) => bgSnow switch
    {
        0 => 12,
        2 or 3 or 4 => 16,
        32 or 42 => 16,
        _ => 4
    };

    /// <summary>
    /// Gets standard source rectangle for multi-tile sprites with UV offset.
    /// </summary>
    private static Rectangle GetStandardSourceRect(SpriteItemPreview style, SpriteSheet sprite, Vector2Short uvOffset)
    {
        var uv = TileProperty.GetRenderUV(style.Tile, style.UV.X, style.UV.Y);
        return new Rectangle(
            uv.X + uvOffset.X,
            uv.Y + uvOffset.Y,
            style.SizeTiles.X * sprite.SizePixelsRender.X,
            style.SizeTiles.Y * sprite.SizePixelsRender.Y);
    }

    /// <summary>
    /// Extracts multi-tile preview with UV offset applied.
    /// </summary>
    private bool ExtractMultiTilePreview(SpriteItemPreview style, SpriteSheet sprite, Texture2D sourceTexture, Texture2D previewTexture, Vector2Short uvOffset)
    {
        var uv = TileProperty.GetRenderUV(style.Tile, style.UV.X, style.UV.Y);
        var sizeTiles = style.SizeTiles;
        bool hasColorData = false;

        for (int x = 0; x < sizeTiles.X; x++)
        {
            for (int y = 0; y < sizeTiles.Y; y++)
            {
                int sourceX = uv.X + (x * sprite.SizePixelsInterval.X) + uvOffset.X;
                int sourceY = uv.Y + (y * sprite.SizePixelsInterval.Y) + uvOffset.Y;
                int destX = x * sprite.SizePixelsRender.X;
                int destY = y * sprite.SizePixelsRender.Y;
                int renderX = sprite.SizePixelsRender.X;
                int renderY = sprite.SizePixelsRender.Y;

                var source = new Rectangle(sourceX, sourceY, renderX, renderY);

                // Out of bounds checks (clamp to texture dimensions)
                if (source.X < 0) { source.Width += source.X; source.X = 0; }
                if (source.Y < 0) { source.Height += source.Y; source.Y = 0; }
                if (source.Bottom > sourceTexture.Height)
                    source.Height -= (source.Bottom - sourceTexture.Height);
                if (source.Right > sourceTexture.Width)
                    source.Width -= (source.Right - sourceTexture.Width);
                if (source.Height <= 0 || source.Width <= 0)
                    continue;

                var colorData = new Color[source.Height * source.Width];
                var dest = new Rectangle(destX, destY, source.Width, source.Height);

                sourceTexture.GetData(0, source, colorData, 0, colorData.Length);
                previewTexture.SetData(0, dest, colorData, 0, colorData.Length);

                if (!hasColorData && colorData.Any(c => c.PackedValue > 0))
                {
                    hasColorData = true;
                }
            }
        }

        return hasColorData;
    }

    /// <summary>
    /// Creates a WriteableBitmap from raw pixel data. Must be called on the UI thread.
    /// </summary>
    private static WriteableBitmap CreateWriteableBitmapFromPixelData(int[] pixelData, int width, int height)
    {
        var bmp = new WriteableBitmap(width, height, 96, 96, WpfPixelFormats.Bgra32, null);
        bmp.Lock();
        unsafe
        {
            var pixels = (int*)bmp.BackBuffer;
            for (int i = 0; i < pixelData.Length; i++)
            {
                // XNA stores as ABGR (packed: 0xAABBGGRR), WPF Bgra32 expects 0xAARRGGBB
                // Need to swap R and B channels
                int abgr = pixelData[i];
                int a = (abgr >> 24) & 0xFF;
                int b = (abgr >> 16) & 0xFF;  // XNA's B is at bits 16-23
                int g = (abgr >> 8) & 0xFF;
                int r = abgr & 0xFF;           // XNA's R is at bits 0-7
                pixels[i] = (a << 24) | (r << 16) | (g << 8) | b;
            }
        }
        bmp.AddDirtyRect(new Int32Rect(0, 0, width, height));
        bmp.Unlock();
        bmp.Freeze();
        return bmp;
    }

    public static TEditColor GetTextureTileColor(Texture2D texture, Rectangle source, bool useAverage = true)
    {
        Dictionary<Color, int> colorHistogram = new Dictionary<Color, int>();

        var color = new Color[source.Height * source.Width];

        if (texture.Name != null) // Catch any possible texture errors.
            texture.GetData(0, source, color, 0, color.Length);

        for (int i = 0; i < color.Length; i++)
        {
            if (color[i].PackedValue > 0)
            {
                if (colorHistogram.TryGetValue(color[i], out int count))
                {
                    colorHistogram[color[i]] = count + 1;
                }
                else
                {
                    colorHistogram[color[i]] = 1;
                }
            }
        }

        if (colorHistogram.Count == 0) return TEditColor.Transparent;

        if (useAverage)
        {
            var r = colorHistogram.Sum(kvp => kvp.Key.R) / colorHistogram.Count;
            var g = colorHistogram.Sum(kvp => kvp.Key.G) / colorHistogram.Count;
            var b = colorHistogram.Sum(kvp => kvp.Key.B) / colorHistogram.Count;
            return new TEditColor((byte)r, (byte)g, (byte)b, (byte)255);
        }
        else
        {

            var colorModes = colorHistogram.Where(kvp => kvp.Value == colorHistogram.Max(kvp => kvp.Value)).Select(kvp => kvp.Key).ToList();
            var r2 = colorModes.Sum(c => c.R) / colorModes.Count;
            var g2 = colorModes.Sum(c => c.G) / colorModes.Count;
            var b2 = colorModes.Sum(c => c.B) / colorModes.Count;
            var colorMode = new Color(r2, g2, b2);

            return new TEditColor(
                colorMode.R,
                colorMode.G,
                colorMode.B,
                (byte)255);
        }




    }

    private void LoadResourceTextures(GraphicsDeviceEventArgs e)
    {
        _textures.Add("Spawn", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.spawn_marker.png", e.GraphicsDevice));
        _textures.Add("Dungeon", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.dungeon_marker.png", e.GraphicsDevice));
        //_textures.Add("Old Man", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_old_man.png", e.GraphicsDevice));
        //_textures.Add("Arms Dealer", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_arms_dealer.png", e.GraphicsDevice));
        //_textures.Add("Clothier", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_clothier.png", e.GraphicsDevice));
        //_textures.Add("Demolitionist", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_demolitionist.png", e.GraphicsDevice));
        //_textures.Add("Dryad", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_dryad.png", e.GraphicsDevice));
        //_textures.Add("Guide", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_guide.png", e.GraphicsDevice));
        //_textures.Add("Merchant", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_merchant.png", e.GraphicsDevice));
        //_textures.Add("Nurse", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_nurse.png", e.GraphicsDevice));
        //_textures.Add("Goblin Tinkerer", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_goblin.png", e.GraphicsDevice));
        //_textures.Add("Wizard", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_wizard.png", e.GraphicsDevice));
        //_textures.Add("Mechanic", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_mechanic.png", e.GraphicsDevice));
        //_textures.Add("Santa Claus", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_santa_claus.png", e.GraphicsDevice));
        //_textures.Add("Truffle", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_truffle.png", e.GraphicsDevice));
        //_textures.Add("Steampunker", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_steampunker.png", e.GraphicsDevice));
        //_textures.Add("Dye Trader", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_dyetrader.png", e.GraphicsDevice));
        //_textures.Add("Party Girl", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_partygirl.png", e.GraphicsDevice));
        //_textures.Add("Cyborg", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_cyborg.png", e.GraphicsDevice));
        //_textures.Add("Painter", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_painter.png", e.GraphicsDevice));
        //_textures.Add("Witch Doctor", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_witch_doctor.png", e.GraphicsDevice));
        //_textures.Add("Pirate", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_pirate.png", e.GraphicsDevice));
        //_textures.Add("Stylist", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_stylist.png", e.GraphicsDevice));
        //_textures.Add("Angler", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_angler.png", e.GraphicsDevice));
        //_textures.Add("Tax Collector", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_tax_collector.png", e.GraphicsDevice));
        //_textures.Add("Tavernkeep", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.npc_tavernkeep.png", e.GraphicsDevice));
        _textures.Add("Grid", WriteableBitmapEx.ResourceToTexture2D("TEdit.Images.Overlays.grid.png", e.GraphicsDevice));
    }

    private static void TextureToPng(Texture2D texture, string name)
    {
#if DEBUG
        if (!File.Exists(name))
        {
            texture.Texture2DToWriteableBitmap().SavePng(name);
        }
#endif
    }

#if DEBUG
    /// <summary>
    /// Exports all textures to PNG files. Loads textures on demand if not already loaded.
    /// Only available in DEBUG builds.
    /// </summary>
    public void ExportAllTextures()
    {
        if (!_textureDictionary.Valid)
        {
            _ = App.DialogService.ShowWarningAsync("Export Textures",
                "Textures not available. Please ensure Terraria content path is configured.");
            return;
        }

        int exportCount = 0;

        // NPCs
        for (int npcId = 0; npcId <= WorldConfiguration.MaxNpcID; npcId++)
        {
            var tex = _textureDictionary.GetNPC(npcId);
            if (tex != null && tex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(tex, $"textures/NPC_{npcId}.png");
                exportCount++;
            }
        }

        // Walls
        foreach (var wall in WorldConfiguration.WallProperties)
        {
            if (wall.Id == 0) continue;
            var wallTex = _textureDictionary.GetWall(wall.Id);
            if (wallTex != null && wallTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(wallTex, $"textures/Wall_{wall.Id}.png");
                exportCount++;
            }
        }

        // Tiles
        foreach (var tile in WorldConfiguration.TileProperties)
        {
            if (tile.Id < 0) continue;
            var tileTex = _textureDictionary.GetTile(tile.Id);
            if (tileTex != null && tileTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(tileTex, $"textures/Tile_{tile.Id}.png");
                exportCount++;
            }
        }

        // Trees (0-30)
        for (int i = 0; i <= 30; i++)
        {
            var treeTopTex = (Texture2D)_textureDictionary.GetTreeTops(i);
            if (treeTopTex != null && treeTopTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(treeTopTex, $"textures/Tree_Tops_{i}.png");
                exportCount++;
            }

            var treeBranchTex = (Texture2D)_textureDictionary.GetTreeBranches(i);
            if (treeBranchTex != null && treeBranchTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(treeBranchTex, $"textures/Tree_Branches_{i}.png");
                exportCount++;
            }
        }

        // Backgrounds (0-350, Terraria 1.4.5.x uses up to ~343)
        for (int i = 0; i <= 350; i++)
        {
            var bgTex = _textureDictionary.GetBackground(i);
            if (bgTex != null && bgTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(bgTex, $"textures/Background_{i}.png");
                exportCount++;
            }
        }

        // Underworld (0-10)
        for (int i = 0; i <= 10; i++)
        {
            var uwTex = _textureDictionary.GetUnderworld(i);
            if (uwTex != null && uwTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(uwTex, $"textures/Underworld_{i}.png");
                exportCount++;
            }
        }

        // Liquids (0-14)
        for (int i = 0; i <= 14; i++)
        {
            var liquidTex = (Texture2D)_textureDictionary.GetLiquid(i);
            if (liquidTex != null && liquidTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(liquidTex, $"textures/Liquid_{i}.png");
                exportCount++;
            }
        }

        var outputPath = Path.GetFullPath("textures");
        _ = App.DialogService.ShowAlertAsync("Export Textures",
            $"Exported {exportCount} textures to:\n{outputPath}");
    }
#endif

    /// <summary>
    /// OBSOLETE: Replaced by LoadImmediateTextures + StartDeferredTextureLoading for async loading.
    /// Kept for reference only.
    /// </summary>
    [Obsolete("Use LoadImmediateTextures + StartDeferredTextureLoading instead")]
    private void LoadTerrariaTextures_Legacy(GraphicsDeviceEventArgs e)
    {
        // If the texture dictionary is valid (Found terraria and loaded content) load texture data

        foreach (var id in WorldConfiguration.NpcIds)
        {
            _textureDictionary.GetNPC(id.Value);
        }

        foreach (var tile in WorldConfiguration.TileProperties.Where(t => t.IsFramed))
        {
            var tileTexture = _textureDictionary.GetTile(tile.Id);
        }
        var a1 = new Rectangle(36, 72, 32, 32);
        var b2 = new Rectangle(18, 18, 16, 16);
        var b2Wall = new Rectangle(44, 44, 16, 16);

        //for (int i = 0; i <= 14; i++)
        //{
        //    var liquidTex = (Texture2D)_textureDictionary.GetLiquid(i);
        //    TextureToPng(liquidTex, $"textures/Liquid_{i}.png");

        //    var liquidColor = GetTextureTileColor(liquidTex, liquidTex.Bounds);

        //}

        for (int npcId = 0; npcId < WorldConfiguration.MaxNpcID; npcId++)
        {
            var tex = (Texture2D)_textureDictionary.GetNPC(npcId);
            TextureToPng(tex, $"textures/NPC_{npcId}.png");
        }



        foreach (var wall in WorldConfiguration.WallProperties)
        {
            if (wall.Id == 0) continue;
            var wallTex = _textureDictionary.GetWall(wall.Id);

            TextureToPng(wallTex, $"textures/Wall_{wall.Id}.png");

            var wallColor = GetTextureTileColor(wallTex, b2Wall);
            if (wallColor.A > 0 && UserSettingsService.Current.ColorMode == PixelMapColorMode.Realistic)
            {
                wall.Color = wallColor;
            }
        }

        // Export tree tops and branches for debugging
        for (int i = 0; i <= 30; i++)
        {
            var treeTopTex = (Texture2D)_textureDictionary.GetTreeTops(i);
            if (treeTopTex != null && treeTopTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(treeTopTex, $"textures/Tree_Tops_{i}.png");
            }

            var treeBranchTex = (Texture2D)_textureDictionary.GetTreeBranches(i);
            if (treeBranchTex != null && treeBranchTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(treeBranchTex, $"textures/Tree_Branches_{i}.png");
            }
        }

        // Export background textures for debugging (surface, cave, and biome backgrounds)
        // backstyle array uses indices up to 185, but there may be more
        for (int i = 0; i <= 200; i++)
        {
            var bgTex = _textureDictionary.GetBackground(i);
            if (bgTex != null && bgTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(bgTex, $"textures/Background_{i}.png");
            }
        }

        // Export underworld/hell background textures
        for (int i = 0; i <= 10; i++)
        {
            var uwTex = _textureDictionary.GetUnderworld(i);
            if (uwTex != null && uwTex != _textureDictionary.DefaultTexture)
            {
                TextureToPng(uwTex, $"textures/Underworld_{i}.png");
            }
        }

        // load sprites
        foreach (var tile in WorldConfiguration.TileProperties)
        {
            if (tile.Id < 0) continue;
            var tileTex = _textureDictionary.GetTile(tile.Id);
            TextureToPng(tileTex, $"textures/Tile_{tile.Id}.png");

            if (!tile.IsFramed)
            {
                var tileColor = GetTextureTileColor(tileTex, b2);
                if (tileColor.A > 0 && UserSettingsService.Current.ColorMode == PixelMapColorMode.Realistic)
                {
                    tile.Color = tileColor;
                }
                continue;
            }

            try
            {
                var sprite = new SpriteSheet();

                sprite.Tile = (ushort)tile.Id;
                // this is only for debugging, no need to load in release versions
                sprite.Name = tile.Name;
                sprite.LocalizedName = tile.Name;
                sprite.SizeTiles = tile.FrameSize;
                sprite.SizeTexture = new Vector2Short((short)tileTex.Width, (short)tileTex.Height);
                sprite.SizePixelsRender = tile.TextureGrid;
                sprite.SizePixelsInterval = tile.TextureGrid;
                var interval = tile.FrameGap;
                if (interval.X == 0) interval.X = 2;
                if (interval.Y == 0) interval.Y = 2;

                sprite.IsAnimated = tile.IsAnimated && tile.IsFramed;

                if (tile.Id == 172) { sprite.SizePixelsInterval += new Vector2Short(3, 3); }
                else if (tile.Id == 216) { sprite.SizePixelsInterval += new Vector2Short(2, 4); }
                else if (tile.Id != 171) { sprite.SizePixelsInterval += interval; }

                lock (WorldConfiguration.Sprites2Lock)
                {
                    WorldConfiguration.Sprites2.Add(sprite);
                }

                int numX = (sprite.SizeTexture.X + 2) / sprite.SizePixelsInterval.X;
                int numY = (sprite.SizeTexture.Y + 2) / sprite.SizePixelsInterval.Y;


                if (sprite.IsAnimated)
                {
                    numY = 1;
                }

                Vector2Short rowSize = tile.FrameSize[0];

                for (int subY = 0; subY < numY; subY += rowSize.Y)
                {
                    int posY = (subY / rowSize.Y);

                    if (tile.FrameSize.Length > 1 && tile.FrameSize.Length > posY)
                    {
                        rowSize = tile.FrameSize[posY];
                    }

                    var texture = new Texture2D(e.GraphicsDevice, rowSize.X * sprite.SizePixelsRender.X, rowSize.Y * sprite.SizePixelsRender.Y);

                    for (int subX = 0; subX < numX; subX += rowSize.X)
                    {
                        int posX = (subX / rowSize.X);

                        int subId = posX + (posY * (numX / rowSize.X));

                        int originX = subX * sprite.SizePixelsInterval.X;
                        int originY = subY * sprite.SizePixelsInterval.Y;

                        bool hasColorData = false;
                        // render subtile (grab each "tile" and make composite texture"
                        for (int x = 0; x < rowSize.X; x++)
                        {
                            for (int y = 0; y < rowSize.Y; y++)
                            {
                                if (sprite.Tile == 388 || sprite.Tile == 389)
                                {
                                    if (originY > 0)
                                        originY = 94;
                                }
                                int tileY = (y * sprite.SizePixelsInterval.Y);
                                int destY = y * sprite.SizePixelsRender.Y;
                                int renderY = sprite.SizePixelsRender.Y;

                                // fix tall gates
                                if (sprite.Tile == 388 || sprite.Tile == 389)
                                {

                                    switch (y)
                                    {
                                        case 0:
                                            tileY = 0;
                                            destY = 0;
                                            renderY = 18;
                                            break;
                                        case 1:
                                            tileY = 20;
                                            destY = 18;
                                            renderY = 16;
                                            break;
                                        case 2:
                                            tileY = 20 + 18;
                                            destY = 18 + 16;
                                            renderY = 16;
                                            break;
                                        case 3:
                                            tileY = 20 + 18 + 18;
                                            destY = 18 + 16 + 16;
                                            renderY = 16;
                                            break;
                                        case 4:
                                            tileY = 20 + 18 + 18 + 18;
                                            destY = 18 + 16 + 16 + 16;
                                            renderY = 18;
                                            break;
                                    }

                                }

                                int sourceY = tileY + originY;

                                // end tall gates

                                var source = new Rectangle(
                                    (x * sprite.SizePixelsInterval.X) + originX,
                                    sourceY,
                                    sprite.SizePixelsRender.X,
                                    renderY);

                                // out of bounds checks
                                if (source.Bottom > tileTex.Height)
                                    source.Height -= (source.Bottom - tileTex.Height);
                                if (source.Right > tileTex.Width)
                                    source.Width -= (source.Right - tileTex.Width);
                                if (source.Height <= 0 || source.Width <= 0)
                                    continue;

                                var color = new Color[source.Height * source.Width];
                                var dest = new Rectangle(
                                    x * sprite.SizePixelsRender.X,
                                    destY,
                                    source.Width,
                                    source.Height);

                                tileTex.GetData(0, source, color, 0, color.Length);
                                texture.SetData(0, dest, color, 0, color.Length);

                                if (!hasColorData)
                                {
                                    for (int i = 0; i < color.Length; i++)
                                    {
                                        if (color[i].PackedValue > 0)
                                        {
                                            hasColorData = true;
                                            break;
                                        }
                                    }
                                }
                            }
                        }


                        if (hasColorData)
                        {
                            var styleColor = tile.Color;

                            if (UserSettingsService.Current.ColorMode == PixelMapColorMode.Realistic)
                            {
                                styleColor = GetTextureTileColor(texture, texture.Bounds);

                                if (subId == 0)
                                {
                                    tile.Color = styleColor;
                                }
                            }

                            var uv = sprite.SizePixelsInterval * new Vector2Short((short)subX, (short)subY);
                            var frameName = tile.Frames.FirstOrDefault(f => f.UV == uv);

                            sprite.Styles.Add(new SpriteItemPreview
                            {
                                Tile = sprite.Tile,
                                StyleColor = styleColor,
                                SizeTiles = frameName?.Size ?? rowSize,
                                SizePixelsInterval = sprite.SizePixelsInterval,
                                Anchor = frameName?.Anchor ?? FrameAnchor.None,
                                SizeTexture = sprite.SizeTexture,
                                Name = frameName?.ToString() ?? $"{tile.Name}_{subId}",
                                LocalizedName = frameName?.ToString() ?? $"{tile.Name}_{subId}",
                                Preview = texture.Texture2DToWriteableBitmap(),
                                Style = subId,
                                UV = uv
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLogging.LogException(ex);
                ErrorLogging.LogWarn(e.GraphicsDevice.GraphicsDeviceStatus.ToString());
            }

        }
        _wvm.InitSpriteViews();

    }

    /// <summary>
    /// Generate scaled texture previews for world properties comboboxes.
    /// Called after textures are loaded. Uses BackgroundStyleConfiguration JSON data.
    /// </summary>
    private void GenerateStylePreviews()
    {
        if (!_textureDictionary.Valid) return;

        try
        {
            var bgConfig = WorldConfiguration.BackgroundStyles;

            // Tree Style previews - crop frame 0 from Tree_Tops sprite sheets
            _wvm.TreeStylePreviews.Clear();
            if (bgConfig?.TreeStyles != null)
            {
                foreach (var bg in bgConfig.TreeStyles)
                {
                    int texIndex = bg.GetPreviewTextureIndex();
                    if (texIndex < 0) continue;

                    var preview = CreateTreeTopFramePreview(texIndex, 128);
                    if (preview != null)
                    {
                        _wvm.TreeStylePreviews.Add(new StylePreviewItem
                        {
                            Value = bg.Id,
                            DisplayName = TEdit.Helper.BackgroundNameLocalizer.Get(bg),
                            Preview = preview
                        });
                    }
                }
            }

            // All other background types use GetBackground
            if (bgConfig != null)
            {
                PopulateBackgroundPreviews(_wvm.ForestBgPreviews, bgConfig.ForestBackgrounds);
                PopulateBiomeBackgroundPreviews(_wvm.SnowBgPreviews, bgConfig.SnowBackgrounds, id => GetSnowTreeTopIndex(id));
                PopulateBiomeBackgroundPreviews(_wvm.JungleBgPreviews, bgConfig.JungleBackgrounds, id => id == 1 ? 11 : 2);
                PopulateBiomeBackgroundPreviews(_wvm.CorruptionBgPreviews, bgConfig.CorruptionBackgrounds, _ => 1);
                PopulateBiomeBackgroundPreviews(_wvm.CrimsonBgPreviews, bgConfig.CrimsonBackgrounds, _ => 5);
                PopulateBiomeBackgroundPreviews(_wvm.HallowBgPreviews, bgConfig.HallowBackgrounds, _ => 3);
                PopulateBackgroundPreviews(_wvm.DesertBgPreviews, bgConfig.DesertBackgrounds);
                PopulateBackgroundPreviews(_wvm.OceanBgPreviews, bgConfig.OceanBackgrounds);
                PopulateBiomeBackgroundPreviews(_wvm.MushroomBgPreviews, bgConfig.MushroomBackgrounds, _ => 14);
                PopulateBackgroundPreviews(_wvm.CaveStylePreviews, bgConfig.CaveBackgrounds);
                PopulateBackgroundPreviews(_wvm.IceBackStylePreviews, bgConfig.IceBackgrounds);
                PopulateBackgroundPreviews(_wvm.JungleBackStylePreviews, bgConfig.JungleUndergroundBackgrounds);
                PopulateBackgroundPreviews(_wvm.HellBackStylePreviews, bgConfig.HellBackgrounds);

                // Underworld uses GetUnderworld texture method
                PopulateUnderworldPreviews(bgConfig.UnderworldBackgrounds);
            }

            ErrorLogging.LogDebug($"GenerateStylePreviews complete: {_wvm.TreeStylePreviews.Count} tree styles, {_wvm.ForestBgPreviews.Count} forest BG");
        }
        catch (Exception ex)
        {
            ErrorLogging.LogException(ex);
        }
    }

    /// <summary>
    /// Populate a preview collection from BackgroundStyle data using GetBackground textures.
    /// Composites all layers (Textures + SecondaryTextures) into a single preview.
    /// </summary>
    private void PopulateBackgroundPreviews(
        System.Collections.ObjectModel.ObservableCollection<StylePreviewItem> collection,
        IEnumerable<BackgroundStyle> backgrounds)
    {
        collection.Clear();
        if (backgrounds == null) return;

        foreach (var bg in backgrounds)
        {
            var preview = CreateCompositeBackgroundPreview(bg, 128);
            if (preview != null)
            {
                collection.Add(new StylePreviewItem
                {
                    Value = bg.Id,
                    DisplayName = TEdit.Helper.BackgroundNameLocalizer.Get(bg),
                    Preview = preview
                });
            }
        }
    }

    /// <summary>
    /// Populate underworld previews using GetUnderworld texture method.
    /// </summary>
    private void PopulateUnderworldPreviews(IEnumerable<BackgroundStyle> backgrounds)
    {
        _wvm.UnderworldBgPreviews.Clear();
        if (backgrounds == null) return;

        foreach (var bg in backgrounds)
        {
            // Underworld uses the first texture index directly with GetUnderworld
            int texIndex = bg.Textures?.Length > 0 ? bg.Textures[0] : -1;
            if (texIndex < 0) continue;

            var tex = _textureDictionary.GetUnderworld(texIndex);
            if (tex != null && tex != _textureDictionary.DefaultTexture)
            {
                _wvm.UnderworldBgPreviews.Add(new StylePreviewItem
                {
                    Value = bg.Id,
                    DisplayName = TEdit.Helper.BackgroundNameLocalizer.Get(bg),
                    Preview = CreateScaledPreview(texIndex, tex, 128)
                });
            }
        }
    }

    /// <summary>
    /// Populate biome background previews with tree top previews alongside the background.
    /// </summary>
    private void PopulateBiomeBackgroundPreviews(
        System.Collections.ObjectModel.ObservableCollection<StylePreviewItem> collection,
        IEnumerable<BackgroundStyle> backgrounds,
        Func<int, int> bgIdToTreeTopIndex)
    {
        collection.Clear();
        if (backgrounds == null) return;

        foreach (var bg in backgrounds)
        {
            var preview = CreateCompositeBackgroundPreview(bg, 128);
            if (preview != null)
            {
                int treeTopIdx = bgIdToTreeTopIndex(bg.Id);
                collection.Add(new StylePreviewItem
                {
                    Value = bg.Id,
                    DisplayName = TEdit.Helper.BackgroundNameLocalizer.Get(bg),
                    Preview = preview,
                    TreeTopPreview = treeTopIdx >= 0 ? CreateTreeTopFramePreview(treeTopIdx) : null
                });
            }
        }
    }

    /// <summary>
    /// Crop frame 0 from a Tree_Tops sprite sheet and scale to preview size.
    /// Tree_Tops textures are sprite sheets with 3 frame variants side-by-side.
    /// </summary>
    private WriteableBitmap CreateTreeTopFramePreview(int treeTopIndex, int maxDim = 64)
    {
        var tex = (Texture2D)_textureDictionary.GetTreeTops(treeTopIndex);
        if (tex == null || tex == _textureDictionary.DefaultTexture) return null;

        // Frame 0 dimensions depend on tree style
        int fw = 80, fh = 80;
        switch (treeTopIndex)
        {
            case 2: case 11: case 13: fw = 114; fh = 96; break;
            case 3: fh = 140; break;
            case 22: case 23: case 24: case 25: case 26: case 27: case 28:
            case 31: fw = 116; fh = 96; break;
            case 29: case 30: fw = 118; fh = 96; break;
        }

        var bitmap = tex.Texture2DToWriteableBitmap();
        int cropW = Math.Min(fw, bitmap.PixelWidth);
        int cropH = Math.Min(fh, bitmap.PixelHeight);

        // Crop frame 0 using CroppedBitmap, then copy into a new WriteableBitmap
        var cropped = new CroppedBitmap(bitmap, new Int32Rect(0, 0, cropW, cropH));
        var croppedWb = new WriteableBitmap(cropped);

        double scale = Math.Min((double)maxDim / cropW, (double)maxDim / cropH);
        if (scale >= 1.0) return croppedWb;

        int newWidth = Math.Max(1, (int)(cropW * scale));
        int newHeight = Math.Max(1, (int)(cropH * scale));
        return croppedWb.Resize(newWidth, newHeight, WriteableBitmapExtensions.Interpolation.NearestNeighbor);
    }

    /// <summary>
    /// Creates a composite preview by layering all background textures (far → near)
    /// with alpha blending, matching the parallax render order.
    /// </summary>
    private WriteableBitmap CreateCompositeBackgroundPreview(BackgroundStyle style, int maxDimension)
    {
        // Collect layers in draw order (back to front), same as DrawSurfaceBackground
        var layerIndices = new List<int>();
        if (style.Textures is { Length: > 0 } && style.Textures[0] >= 0)
            layerIndices.Add(style.Textures[0]);
        if (style.SecondaryTextures is { Length: > 0 } && style.SecondaryTextures[0] >= 0)
            layerIndices.Add(style.SecondaryTextures[0]);
        if (style.SecondaryTextures is { Length: > 1 } && style.SecondaryTextures[1] >= 0)
            layerIndices.Add(style.SecondaryTextures[1]);
        if (style.Textures is { Length: > 1 } && style.Textures[1] >= 0)
            layerIndices.Add(style.Textures[1]);
        if (style.Textures is { Length: > 2 } && style.Textures[2] >= 0)
            layerIndices.Add(style.Textures[2]);

        if (layerIndices.Count == 0) return null;

        // Single layer: fast path
        if (layerIndices.Count == 1)
        {
            var tex = _textureDictionary.GetBackground(layerIndices[0]);
            if (tex == null || tex == _textureDictionary.DefaultTexture) return null;
            return CreateScaledPreview(layerIndices[0], tex, maxDimension);
        }

        // Use first layer to determine composite dimensions
        var baseTex = _textureDictionary.GetBackground(layerIndices[0]);
        if (baseTex == null || baseTex == _textureDictionary.DefaultTexture) return null;

        var baseRect = GetBackgroundSourceRect(layerIndices[0], baseTex);
        int compW = baseRect.Width;
        int compH = baseRect.Height;
        if (compW <= 0 || compH <= 0) return null;

        // Create BGRA32 composite buffer
        var composite = new byte[compW * compH * 4];

        foreach (int texIdx in layerIndices)
        {
            var tex = _textureDictionary.GetBackground(texIdx);
            if (tex == null || tex == _textureDictionary.DefaultTexture) continue;

            var srcRect = GetBackgroundSourceRect(texIdx, tex);
            var bitmap = tex.Texture2DToWriteableBitmap();

            // Scale layer to composite width, preserve aspect ratio, bottom-anchor
            int layerDrawH = (int)((float)srcRect.Height / srcRect.Width * compW);
            int yOffset = compH - layerDrawH; // bottom-anchored

            // Read source pixels (only the first frame region)
            int srcPixelW = Math.Min(srcRect.Width, bitmap.PixelWidth - srcRect.X);
            int srcPixelH = Math.Min(srcRect.Height, bitmap.PixelHeight - srcRect.Y);
            if (srcPixelW <= 0 || srcPixelH <= 0) continue;
            var srcPixels = new byte[srcPixelW * srcPixelH * 4];
            bitmap.CopyPixels(new Int32Rect(srcRect.X, srcRect.Y, srcPixelW, srcPixelH), srcPixels, srcPixelW * 4, 0);

            // Blit with alpha compositing (source over destination)
            for (int dy = Math.Max(0, yOffset); dy < compH; dy++)
            {
                // Map destination Y to source Y
                float srcYf = (float)(dy - yOffset) / layerDrawH * srcPixelH;
                int srcY = Math.Min((int)srcYf, srcPixelH - 1);

                for (int dx = 0; dx < compW; dx++)
                {
                    float srcXf = (float)dx / compW * srcPixelW;
                    int srcX = Math.Min((int)srcXf, srcPixelW - 1);

                    int si = (srcY * srcPixelW + srcX) * 4;
                    int di = (dy * compW + dx) * 4;

                    byte sB = srcPixels[si];
                    byte sG = srcPixels[si + 1];
                    byte sR = srcPixels[si + 2];
                    byte sA = srcPixels[si + 3];

                    if (sA == 0) continue;
                    if (sA == 255)
                    {
                        composite[di] = sB;
                        composite[di + 1] = sG;
                        composite[di + 2] = sR;
                        composite[di + 3] = 255;
                        continue;
                    }

                    // Standard alpha compositing: src over dst
                    byte dB = composite[di];
                    byte dG = composite[di + 1];
                    byte dR = composite[di + 2];
                    byte dA = composite[di + 3];

                    int outA = sA + dA * (255 - sA) / 255;
                    if (outA > 0)
                    {
                        composite[di] = (byte)((sB * sA + dB * dA * (255 - sA) / 255) / outA);
                        composite[di + 1] = (byte)((sG * sA + dG * dA * (255 - sA) / 255) / outA);
                        composite[di + 2] = (byte)((sR * sA + dR * dA * (255 - sA) / 255) / outA);
                        composite[di + 3] = (byte)outA;
                    }
                }
            }
        }

        // Create WriteableBitmap from composite
        var result = new WriteableBitmap(compW, compH, 96, 96, WpfPixelFormats.Bgra32, null);
        result.WritePixels(new Int32Rect(0, 0, compW, compH), composite, compW * 4, 0);

        // Scale to preview size
        double scale = Math.Min((double)maxDimension / compW, (double)maxDimension / compH);
        if (scale >= 1.0) return result;

        int newW = Math.Max(1, (int)(compW * scale));
        int newH = Math.Max(1, (int)(compH * scale));
        return result.Resize(newW, newH, WriteableBitmapExtensions.Interpolation.NearestNeighbor);
    }

    /// <summary>
    /// Create a scaled preview bitmap from an XNA background texture.
    /// Uses sprite sheet metadata to crop to the first frame if applicable.
    /// Preserves aspect ratio, scaling to fit within maxDimension.
    /// </summary>
    private WriteableBitmap CreateScaledPreview(int texIndex, Texture2D texture, int maxDimension)
    {
        if (texture == null || texture == _textureDictionary.DefaultTexture)
            return null;

        var srcRect = GetBackgroundSourceRect(texIndex, texture);
        var bitmap = texture.Texture2DToWriteableBitmap();

        // Crop to first frame if texture is a sprite sheet or if srcRect is smaller
        if (srcRect.Width < bitmap.PixelWidth || srcRect.Height < bitmap.PixelHeight)
        {
            int cropW = Math.Min(srcRect.Width, bitmap.PixelWidth - srcRect.X);
            int cropH = Math.Min(srcRect.Height, bitmap.PixelHeight - srcRect.Y);
            if (cropW <= 0 || cropH <= 0) return null;
            bitmap = new WriteableBitmap(new CroppedBitmap(bitmap, new Int32Rect(srcRect.X, srcRect.Y, cropW, cropH)));
        }

        int previewW = bitmap.PixelWidth;
        int previewH = bitmap.PixelHeight;

        // Calculate scale to fit within maxDimension while preserving aspect ratio
        double scale = Math.Min(
            (double)maxDimension / previewW,
            (double)maxDimension / previewH);

        if (scale >= 1.0) return bitmap; // No scaling needed if already smaller

        int newWidth = Math.Max(1, (int)(previewW * scale));
        int newHeight = Math.Max(1, (int)(previewH * scale));

        return bitmap.Resize(newWidth, newHeight, WriteableBitmapExtensions.Interpolation.NearestNeighbor);
    }


    #endregion

    #region Update

    private void xnaViewport_RenderXna(object sender, GraphicsDeviceEventArgs e)
    {
        if (DesignerProperties.GetIsInDesignMode(new DependencyObject())) { return; }
        // Progress drawing does not read the world and must remain available while
        // the export owns its read lease.
        if (_isExporting)
        {
            e.GraphicsDevice.Clear(_backgroundColor);
            DrawExportProgressOverlay(e.GraphicsDevice);
            return;
        }
        if (_wvm?.CurrentWorld == null)
        {
            e.GraphicsDevice.Clear(_backgroundColor);
            return;
        }
        using var operation = _wvm?.BeginWorldRead("Viewport render");
        if (operation == null) return;

        // Clear the graphics device and texture buffer
        e.GraphicsDevice.Clear(_backgroundColor);

        // Abort rendering if in design mode or if gameTimer is not running
        if (!_gameTimer.IsRunning || _wvm.CurrentWorld == null)
            return;

        Update(e);
        Render(e);
    }

    private void Update(GraphicsDeviceEventArgs e)
    {
        // Update
        _gameTimer.Update();

        ScrollWorld();

        // Process any pending texture creations (e.g., mod textures queued after deferred loading finished)
        _textureDictionary?.ProcessTextureQueue(maxOperationsPerFrame: 5);
    }

    private void ScrollBar_Scroll(object sender, System.Windows.Controls.Primitives.ScrollEventArgs e)
    {
        _scrollPosition = new Vector2(-(float)ScrollBarH.Value, -(float)ScrollBarV.Value);
        ClampScroll();
    }

    private void ScrollWorld()
    {
        if (_isMiddleMouseDown || _keyboardPan)
        {
            Vector2 stretchDistance = (_mousePosition - _middleClickPoint);
            Vector2 clampedScroll = _scrollPosition + stretchDistance / _zoom;
            _scrollPosition = clampedScroll;
            _middleClickPoint = _mousePosition;
            ClampScroll();
        }
    }

    private void ClampScroll()
    {
        if (_wvm.CurrentWorld == null || xnaViewport == null)
        {
            _scrollPosition = new Vector2(0, 0);
            ScrollBarH.Value = -_scrollPosition.X;
            ScrollBarV.Value = -_scrollPosition.Y;
            return;
        }

        float viewW = (float)(xnaViewport.ActualWidth / _zoom);
        float viewH = (float)(xnaViewport.ActualHeight / _zoom);

        // Allow overscroll up to the point where the world is still partially visible.
        // At least 1 tile of the world must remain within the viewport on each edge.
        float xMin = -_wvm.CurrentWorld.TilesWide + 1;
        float xMax = viewW - 1;
        float yMin = -_wvm.CurrentWorld.TilesHigh + 1;
        float yMax = viewH - 1;

        _scrollPosition.X = MathHelper.Clamp(_scrollPosition.X, xMin, xMax);
        _scrollPosition.Y = MathHelper.Clamp(_scrollPosition.Y, yMin, yMax);

        ScrollBarH.Value = -_scrollPosition.X;
        ScrollBarV.Value = -_scrollPosition.Y;
    }

    #endregion

    #region Render


    private World? _lastRenderedWorld = null;
    private void Render(GraphicsDeviceEventArgs e)
    {
        using var operation = _wvm?.BeginWorldRead("Viewport render");
        if (operation == null) return;
        // NOTE: Texture queue processing is now handled by DispatcherTimer (StartPreviewProcessing)
        // to avoid blocking render frames. The timer runs on UI thread with Background priority.

        // Clear all filters and restore camera when the world changes.
        if (_wvm.CurrentWorld != _lastRenderedWorld)
        {
            FilterManager.ClearAll();
            _surfaceBiomeCache.Clear();

            if (_wvm.CurrentWorld != null)
            {
                // Restore saved camera position, or center on spawn for new worlds
                var savedState = _wvm.CurrentFile != null
                    ? WorldViewStateManager.GetState(_wvm.CurrentFile)
                    : null;

                if (savedState is { Zoom: > 0 })
                {
                    _zoom = savedState.Zoom;
                    _scrollPosition = new Vector2(savedState.ScrollX, savedState.ScrollY);
                    ClampScroll();
                }
                else
                {
                    CenterOnTile(_wvm.CurrentWorld.SpawnX, _wvm.CurrentWorld.SpawnY);
                }
            }

            _lastRenderedWorld = _wvm.CurrentWorld;
        }

        // Clear the graphics device and texture buffer
        //e.GraphicsDevice.Clear(TileColor.Black);
        e.GraphicsDevice.Textures[0] = null;

        // Compute clear color based on filter background mode
        bool anyFilterActive = FilterManager.AnyFilterActive || FilterManager.FindOverlayActive;
        Color clearColor = _backgroundColor;
        if (anyFilterActive)
        {
            switch (FilterManager.CurrentBackgroundMode)
            {
                case FilterManager.BackgroundMode.Transparent:
                    clearColor = Color.Transparent;
                    break;
                case FilterManager.BackgroundMode.Custom:
                    clearColor = FilterManager.BackgroundModeCustomColor;
                    break;
            }
        }

        // Buff radii pass 1: render to offscreen target with Max blending so overlapping
        // zones merge instead of accumulating. Must happen before any other drawing
        // because switching render targets discards the active target's contents.
        if (_wvm.ShowBuffRadii)
        {
            var gd = e.GraphicsDevice;
            var vp = gd.Viewport;

            if (_buffRadiiTarget == null || _buffRadiiTarget.Width != vp.Width || _buffRadiiTarget.Height != vp.Height)
            {
                _buffRadiiTarget?.Dispose();
                _buffRadiiTarget = new RenderTarget2D(gd, vp.Width, vp.Height, false,
                    SurfaceFormat.Color, DepthFormat.None);
            }

            var previousTargets = gd.GetRenderTargets();
            var previousTarget = previousTargets.Length > 0 ? previousTargets[0].RenderTarget as RenderTarget2D : null;

            gd.SetRenderTarget(_buffRadiiTarget);
            gd.Clear(Color.Transparent);
            _spriteBatch.Begin(SpriteSortMode.Deferred, MaxBlend, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone);
            DrawBuffRadii();
            _spriteBatch.End();

            gd.SetRenderTarget(previousTarget);

            // Re-clear the backbuffer — switching render targets discards its contents
            gd.Clear(clearColor);
        }

        // Check if filter overlay needs full rebuild
        bool filterDarkenActive = (FilterManager.AnyFilterActive && FilterManager.CurrentFilterMode == FilterManager.FilterMode.Darken) || FilterManager.FindOverlayActive;
        int currentFilterRevision = FilterManager.Revision;
        if (currentFilterRevision != _lastFilterRevision)
        {
            _lastFilterRevision = currentFilterRevision;
            _wvm.RebuildFilterOverlay();
        }

        GenPixelTiles(e);
        GenFilterOverlayTiles(e);

        // When darken filter is active, render world to an offscreen target
        // so the DarkenEffect shader can read world pixels for desaturation
        if (filterDarkenActive)
        {
            var gd = e.GraphicsDevice;
            var vp = gd.Viewport;
            if (_worldRT == null || _worldRT.Width != vp.Width || _worldRT.Height != vp.Height)
            {
                _worldRT?.Dispose();
                _worldRT = new RenderTarget2D(gd, vp.Width, vp.Height, false, SurfaceFormat.Color, DepthFormat.None);
            }
            gd.SetRenderTarget(_worldRT);
            gd.Clear(clearColor);
        }

        // Start SpriteBatch (Immediate mode — draw order is final order)
        _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone);

        // Flush deferred UV cache resets before drawing textures
        _wvm.FlushPendingUVCacheReset();

        // Draw layers based on whether textures are visible
        if (_wvm.ShowTextures && _textureDictionary.Valid && AreTexturesVisible())
        {
            // Gradient background always shows when textures are visible (panning depth zones)
            DrawBackgroundGradient();

            // Tile-level backgrounds (includes surface background)
            DrawTileBackgrounds();
        }
        else
        {
            // When textures not visible: draw pixel tiles only (no background)
            DrawPixelTiles();
        }

        _spriteBatch.End();

        // Draw sprite overlays
        if (_wvm.ShowTextures && _textureDictionary.Valid && AreTexturesVisible())
        {
            if (_wvm.ShowWalls)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone);
                DrawTileWalls();
                _spriteBatch.End();

                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone, _textureDictionary?.InvertEffect);
                DrawTileWalls(true);
                _spriteBatch.End();
            }

            if (_wvm.ShowTiles)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone);
                DrawTileTextures();
                _spriteBatch.End();

                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone, _textureDictionary?.InvertEffect);
                DrawTileTextures(true);
                _spriteBatch.End();

                if (_wvm.ShowGlowMasks)
                {
                    _spriteBatch.Begin(SpriteSortMode.Deferred, AdditiveGlowBlend, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone);
                    DrawTileGlowMasks();
                    _spriteBatch.End();
                }
            }

            if ((_wvm.ShowTiles) ||
                (_wvm.ShowBlueWires || _wvm.ShowRedWires || _wvm.ShowGreenWires || _wvm.ShowYellowWires) ||
                (_wvm.ShowLiquid))
            {

                _spriteBatch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone);

                if (_wvm.ShowBlueWires || _wvm.ShowRedWires || _wvm.ShowGreenWires || _wvm.ShowYellowWires)
                {
                    DrawTileWires();
                }

                if (_wvm.ShowLiquid)
                {
                    DrawTileLiquid();
                }
                // Draw Tile Entities

                if (_wvm.ShowTiles)
                {
                    DrawTileEntities();
                }

                _spriteBatch.End();
            }
        }

        // Buff radii pass 2: composite the pre-rendered merge onto the world
        if (_wvm.ShowBuffRadii && _buffRadiiTarget != null)
        {
            var vp = e.GraphicsDevice.Viewport;
            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone);
            _spriteBatch.Draw(_buffRadiiTarget, new Rectangle(0, 0, vp.Width, vp.Height), null,
                Color.White, 0f, Vector2.Zero, SpriteEffects.None, 0f);
            _spriteBatch.End();
        }

        // Filter overlay: darken + desaturate non-selected tiles via shader
        if (filterDarkenActive && _worldRT != null)
        {
            var gd = e.GraphicsDevice;
            var vp = gd.Viewport;

            // Switch back to backbuffer (RT switch discards backbuffer contents)
            gd.SetRenderTarget(null);
            gd.Clear(clearColor);

            // Blit world RT to backbuffer (covers AllClear regions that need no darkening)
            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone);
            _spriteBatch.Draw(_worldRT, Vector2.Zero, Color.White);
            _spriteBatch.End();

            // Draw overlay mask chunks with DarkenEffect (overwrites darkened regions)
            var darkenEffect = _textureDictionary?.DarkenEffect;
            if (darkenEffect != null)
            {
                // SpriteBatch doesn't auto-set MatrixTransform on custom effects — compute the
                // same orthographic projection it uses internally for pixel-to-clip-space mapping
                Matrix projection;
                Matrix.CreateOrthographicOffCenter(0, vp.Width, vp.Height, 0, 0, -1, out projection);
                darkenEffect.Parameters["MatrixTransform"].SetValue(projection);

                darkenEffect.Parameters["WorldTexture"].SetValue(_worldRT);
                darkenEffect.Parameters["ViewportSize"].SetValue(new Vector2(vp.Width, vp.Height));
                darkenEffect.Parameters["DarkenAmount"].SetValue(FilterManager.DarkenAmount);
                darkenEffect.Parameters["DesaturateAmount"].SetValue(FilterManager.DesaturateAmount);

                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.Default, RasterizerState.CullNone, darkenEffect);
                DrawFilterOverlayTiles();
                _spriteBatch.End();
            }
        }
        else if (_worldRT != null)
        {
            // Filter deactivated — free the render target
            _worldRT.Dispose();
            _worldRT = null;
        }

        _spriteBatch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone);

        DrawWireTraceHighlight();

        if (_wvm.ShowGrid)
            DrawGrid();

        if (_wvm.ShowWorldBorder)
            DrawWorldBorder();

        if (_wvm.ShowPoints)
        {
            DrawPoints();
        }

        if (_wvm.ShowNbtOverlay)
        {
            DrawNbtOverlay();
        }

        // Find crosshair always draws when active (independent of ShowPoints)
        DrawFindCrosshair();

        if (_wvm.Selection.IsActive)
            DrawSelection();

        if (_wvm.ActiveTool.IsFloatingPaste)
            DrawPasteLayer();

        DrawToolPreview();

        // End SpriteBatch
        _spriteBatch.End();
    }


    private void GenPixelTiles(GraphicsDeviceEventArgs e)
    {
        if (_wvm != null)
        {
            if (_wvm.PixelMap != null)
            {
                if (_tileMap == null || _tileMap.Length != _wvm.PixelMap.ColorBuffers.Length)
                {
                    _tileMap = new Texture2D[_wvm.PixelMap.ColorBuffers.Length];
                }

                for (int i = 0; i < _tileMap.Length; i++)
                {
                    if (!Check2DFrustrum(i))
                        continue;

                    // Make a new texture for nulls
                    bool init = _tileMap[i] == null;
                    if (init || _tileMap[i].Width != _wvm.PixelMap.TileWidth || _tileMap[i].Height != _wvm.PixelMap.TileHeight)
                        _tileMap[i] = new Texture2D(e.GraphicsDevice, _wvm.PixelMap.TileWidth, _wvm.PixelMap.TileHeight);

                    if (_wvm.PixelMap.BufferUpdated[i] || init)
                    {
                        _tileMap[i].SetData(_wvm.PixelMap.ColorBuffers[i]);
                        _wvm.PixelMap.BufferUpdated[i] = false;
                    }
                }
            }
        }
    }

    // grid.png: 16 px per tile. Each tile carries a dashed line in its last pixel column/row; every
    // fourth tile's line is solid. Columns/rows used as line strips when the spacing is customised.
    private const int GridTexturePixelsPerTile = 16;
    private const int GridTextureMinorLine = 15;
    private const int GridTextureAccentLine = 63;
    private const int GridTextureStripTiles = 3; // 48 px of the minor line: whole dash periods, no crossings

    private void DrawGrid()
    {
        if (!AreTexturesVisible() || _wvm.CurrentWorld == null) return;

        Rectangle view = GetViewingArea();
        // Tiles [left, right) x [top, bottom): the viewing area, plus the preceding tile (its last-pixel line lands
        // on the view's first screen pixel) and a partly visible last tile, inside the world.
        int left = Math.Max(0, view.Left - 1), top = Math.Max(0, view.Top - 1);
        int right = Math.Min(view.Right + 1, _wvm.CurrentWorld.TilesWide);
        int bottom = Math.Min(view.Bottom + 1, _wvm.CurrentWorld.TilesHigh);
        if (right <= left || bottom <= top) return;

        var settings = UserSettingsService.Current;
        int spacingX = WorldGrid.ClampSpacing(settings.GridSpacingX);
        int spacingY = WorldGrid.ClampSpacing(settings.GridSpacingY);
        int offsetX = WorldGrid.ClampOffset(settings.GridOffsetX);
        int offsetY = WorldGrid.ClampOffset(settings.GridOffsetY);
        var gridTex = _textures["Grid"];

        if (spacingX == 1 && spacingY == 1)
            DrawGridTexture(gridTex, left, top, right, bottom, offsetX, offsetY);
        else
            DrawGridLines(gridTex, left, top, right, bottom, spacingX, spacingY, offsetX, offsetY);
    }

    private int GridScreenX(int tileX) => 1 + (int)((_scrollPosition.X + tileX) * _zoom);
    private int GridScreenY(int tileY) => 1 + (int)((_scrollPosition.Y + tileY) * _zoom);

    /// <summary>One-tile grid: tile the texture, with repeats starting on the offset so solid lines stay on accent lines.</summary>
    private void DrawGridTexture(Texture2D gridTex, int left, int top, int right, int bottom, int offsetX, int offsetY)
    {
        const int repeat = WorldGrid.TextureTiles;
        for (int tx = WorldGrid.TextureRepeatStart(left, offsetX); tx < right; tx += repeat)
        {
            int x0 = Math.Max(tx, left), x1 = Math.Min(tx + repeat, right);
            for (int ty = WorldGrid.TextureRepeatStart(top, offsetY); ty < bottom; ty += repeat)
            {
                int y0 = Math.Max(ty, top), y1 = Math.Min(ty + repeat, bottom);
                var src = new Rectangle((x0 - tx) * GridTexturePixelsPerTile, (y0 - ty) * GridTexturePixelsPerTile,
                    (x1 - x0) * GridTexturePixelsPerTile, (y1 - y0) * GridTexturePixelsPerTile);
                var dest = new Rectangle(GridScreenX(x0), GridScreenY(y0),
                    GridScreenX(x1) - GridScreenX(x0), GridScreenY(y1) - GridScreenY(y0));
                _spriteBatch.Draw(gridTex, dest, src, Color.White, 0, Vector2.Zero, SpriteEffects.None, LayerGrid);
            }
        }
    }

    /// <summary>
    /// Custom spacing: draw each visible line from the texture's dashed (minor) or solid (accent) strip, at the
    /// same thickness and dash pattern the texture gives one-tile lines. Lines sit on world tile boundaries.
    /// </summary>
    private void DrawGridLines(Texture2D gridTex, int left, int top, int right, int bottom,
        int spacingX, int spacingY, int offsetX, int offsetY)
    {
        int thickness = Math.Max(1, (int)(_zoom / GridTexturePixelsPerTile));
        const int strip = GridTextureStripTiles;

        // A line on boundary b is drawn in the last pixels of tile b - 1, so visible lines are (left, right].
        for (int x = WorldGrid.FirstLineAtOrAfter(left + 1, spacingX, offsetX); x <= right; x += spacingX)
        {
            int column = WorldGrid.IsAccent(x, spacingX, offsetX) ? GridTextureAccentLine : GridTextureMinorLine;
            int screenX = GridScreenX(x) - thickness;
            for (int y = top; y < bottom; y += strip)
            {
                int y1 = Math.Min(y + strip, bottom);
                var src = new Rectangle(column, 0, 1, (y1 - y) * GridTexturePixelsPerTile);
                var dest = new Rectangle(screenX, GridScreenY(y), thickness, GridScreenY(y1) - GridScreenY(y));
                _spriteBatch.Draw(gridTex, dest, src, Color.White, 0, Vector2.Zero, SpriteEffects.None, LayerGrid);
            }
        }

        for (int y = WorldGrid.FirstLineAtOrAfter(top + 1, spacingY, offsetY); y <= bottom; y += spacingY)
        {
            int row = WorldGrid.IsAccent(y, spacingY, offsetY) ? GridTextureAccentLine : GridTextureMinorLine;
            int screenY = GridScreenY(y) - thickness;
            for (int x = left; x < right; x += strip)
            {
                int x1 = Math.Min(x + strip, right);
                var src = new Rectangle(0, row, (x1 - x) * GridTexturePixelsPerTile, 1);
                var dest = new Rectangle(GridScreenX(x), screenY, GridScreenX(x1) - GridScreenX(x), thickness);
                _spriteBatch.Draw(gridTex, dest, src, Color.White, 0, Vector2.Zero, SpriteEffects.None, LayerGrid);
            }
        }
    }


    private void DrawWireTraceHighlight()
    {
        var highlight = _wvm.WireTraceHighlight;
        if (highlight == null || highlight.Count == 0) return;

        var whiteTex = _textureDictionary.WhitePixelTexture;
        if (whiteTex == null) return;

        Rectangle visibleBounds = GetViewingArea();
        var highlightColor = _wvm.WireTraceColor switch
        {
            1 => new Color(255, 80, 80, 100),   // Red tint
            2 => new Color(80, 80, 255, 100),    // Blue tint
            3 => new Color(80, 255, 80, 100),    // Green tint
            4 => new Color(255, 255, 80, 100),   // Yellow tint
            _ => new Color(255, 255, 255, 80)
        };

        foreach (var tile in highlight)
        {
            if (tile.X < visibleBounds.Left - 1 || tile.X > visibleBounds.Right + 1
                || tile.Y < visibleBounds.Top - 1 || tile.Y > visibleBounds.Bottom + 1)
                continue;

            _spriteBatch.Draw(whiteTex, TileOrigin(tile.X, tile.Y), null, highlightColor,
                0f, Vector2.Zero, _zoom, SpriteEffects.None, LayerWireTraceHighlight);
        }
    }

    private Rectangle GetViewingArea()
    {
        if (_wvm.CurrentWorld == null)
            return new Rectangle();

        double viewW = _exportViewSize?.Width ?? xnaViewport.ActualWidth;
        double viewH = _exportViewSize?.Height ?? xnaViewport.ActualHeight;

        var r = new Rectangle(
            (int)Math.Floor(-_scrollPosition.X),
            (int)Math.Floor(-_scrollPosition.Y),
            (int)Math.Ceiling(viewW / _zoom),
            (int)Math.Ceiling(viewH / _zoom));

        // Clamp to world bounds — negative offsets and overflow are trimmed
        if (r.X < 0) { r.Width += r.X; r.X = 0; }
        if (r.Y < 0) { r.Height += r.Y; r.Y = 0; }
        if (r.Right > _wvm.CurrentWorld.TilesWide)
            r.Width = r.Width - (r.Right - _wvm.CurrentWorld.TilesWide);
        if (r.Bottom > _wvm.CurrentWorld.TilesHigh)
            r.Height = r.Height - (r.Bottom - _wvm.CurrentWorld.TilesHigh);

        return r;
    }

    private void DrawPixelTiles()
    {
        //for (int i = 0; i < tileMap.Length; i++)
        //    tileMap[i].SetData<UInt32>(colors, i * tileWidth * tileHeight, tileWidth * tileHeight);
        if (_tileMap == null)
            return;

        for (int i = 0; i < _tileMap.Length; i++)
        {
            if (!Check2DFrustrum(i))
                continue;

            _spriteBatch.Draw(
                _tileMap[i],
                TileOrigin(
                (i % _wvm.PixelMap.TilesX) * _wvm.PixelMap.TileWidth,
                (i / _wvm.PixelMap.TilesX) * _wvm.PixelMap.TileHeight),
                null,
                Color.White,
                0,
                Vector2.Zero,
                _zoom,
                SpriteEffects.None,
                LayerTilePixels);
        }
    }

    private void DrawPoints()
    {
        Boolean useTextures = _wvm.ShowTextures && _textureDictionary.Valid;

        foreach (var npc in _wvm.CurrentWorld.NPCs)
        {
            if (useTextures)
                DrawNpcTexture(npc);
            else
                DrawNpcOverlay(npc);
        }

        _spriteBatch.Draw(
            _textures["Spawn"],
            GetOverlayLocation(_wvm.CurrentWorld.SpawnX, _wvm.CurrentWorld.SpawnY),
            _textures["Spawn"].Bounds,
            Color.FromNonPremultiplied(255, 255, 255, 128),
            0f,
            Vector2.Zero,
            Vector2.One,
            SpriteEffects.None,
            LayerLocations);

        _spriteBatch.Draw(
            _textures["Dungeon"],
            GetOverlayLocation(_wvm.CurrentWorld.DungeonX, _wvm.CurrentWorld.DungeonY),
            _textures["Dungeon"].Bounds,
            Color.FromNonPremultiplied(255, 255, 255, 128),
            0f,
            Vector2.Zero,
            Vector2.One,
            SpriteEffects.None,
            LayerLocations);

        // Team spawn points
        if (_wvm.CurrentWorld.TeamBasedSpawnsSeed)
        {
            Color[] teamColors =
            [
                Color.FromNonPremultiplied(236, 240, 241, 128), // White
                Color.FromNonPremultiplied(231, 76,  60,  128), // Red
                Color.FromNonPremultiplied(46,  204, 113, 128), // Green
                Color.FromNonPremultiplied(52,  152, 219, 128), // Blue
                Color.FromNonPremultiplied(241, 196, 15,  128), // Yellow
                Color.FromNonPremultiplied(233, 30,  158, 128), // Pink
            ];

            for (int i = 0; i < _wvm.CurrentWorld.TeamSpawns.Count && i < World.TeamCount; i++)
            {
                var ts = _wvm.CurrentWorld.TeamSpawns[i];
                if (ts.X == 0 && ts.Y == 0) continue;
                if (ts.X == _wvm.CurrentWorld.SpawnX && ts.Y == _wvm.CurrentWorld.SpawnY) continue;

                var tint = i < teamColors.Length ? teamColors[i] : Color.FromNonPremultiplied(200, 200, 200, 128);
                _spriteBatch.Draw(
                    _textures["Spawn"],
                    GetOverlayLocation(ts.X, ts.Y),
                    _textures["Spawn"].Bounds,
                    tint,
                    0f,
                    Vector2.Zero,
                    Vector2.One,
                    SpriteEffects.None,
                    LayerLocations);
            }
        }

    }


    private void DrawFindCrosshair()
    {
        var findViewModel = ViewModelLocator.GetFindSidebarViewModel();
        if (findViewModel == null || !findViewModel.ShowCrosshair)
            return;

        var whiteTex = _textureDictionary.WhitePixelTexture;
        if (whiteTex == null) return;

        // Get crosshair position in tile coordinates
        int tileX = findViewModel.CrosshairTileX;
        int tileY = findViewModel.CrosshairTileY;

        // Convert tile center to screen coordinates
        float screenCenterX = (_scrollPosition.X + tileX + 0.5f) * _zoom;
        float screenCenterY = (_scrollPosition.Y + tileY + 0.5f) * _zoom;

        // Fixed size crosshair that doesn't scale with zoom (minimum 24px, max 48px)
        const int minCrosshairSize = 24;
        const int maxCrosshairSize = 48;
        int crosshairSize = Math.Clamp((int)(_zoom * 3), minCrosshairSize, maxCrosshairSize);
        int outlineThickness = 3; // Fixed thickness

        // Center the crosshair on the tile
        int screenX = (int)(screenCenterX - crosshairSize / 2);
        int screenY = (int)(screenCenterY - crosshairSize / 2);

        var crosshairColor = Color.Red;

        // Top edge
        _spriteBatch.Draw(whiteTex, new Rectangle(screenX, screenY, crosshairSize, outlineThickness),
            null, crosshairColor, 0f, default, SpriteEffects.None, LayerFindCrosshair);
        // Bottom edge
        _spriteBatch.Draw(whiteTex, new Rectangle(screenX, screenY + crosshairSize - outlineThickness, crosshairSize, outlineThickness),
            null, crosshairColor, 0f, default, SpriteEffects.None, LayerFindCrosshair);
        // Left edge
        _spriteBatch.Draw(whiteTex, new Rectangle(screenX, screenY, outlineThickness, crosshairSize),
            null, crosshairColor, 0f, default, SpriteEffects.None, LayerFindCrosshair);
        // Right edge
        _spriteBatch.Draw(whiteTex, new Rectangle(screenX + crosshairSize - outlineThickness, screenY, outlineThickness, crosshairSize),
            null, crosshairColor, 0f, default, SpriteEffects.None, LayerFindCrosshair);
    }

    /// <summary>
    /// Uploads dirty filter mask chunks to GPU as Alpha8 textures (1 byte/pixel).
    /// Skips AllClear/AllDarkened chunks (no texture needed for those).
    /// </summary>
    private void GenFilterOverlayTiles(GraphicsDeviceEventArgs e)
    {
        if (_wvm?.FilterOverlayMap == null || _wvm.PixelMap == null) return;
        var overlay = _wvm.FilterOverlayMap;

        if (_filterMaskTileMap == null || _filterMaskTileMap.Length != overlay.MaskBuffers.Length)
        {
            _filterMaskTileMap = new Texture2D[overlay.MaskBuffers.Length];
        }

        for (int i = 0; i < _filterMaskTileMap.Length; i++)
        {
            if (!Check2DFrustrum(i))
                continue;

            // Skip texture upload for uniform chunks — they use optimized drawing
            if (overlay.ChunkStates != null &&
                (overlay.ChunkStates[i] == ChunkStatus.AllClear || overlay.ChunkStates[i] == ChunkStatus.AllDarkened))
                continue;

            bool init = _filterMaskTileMap[i] == null;
            if (init || _filterMaskTileMap[i].Width != overlay.TileWidth || _filterMaskTileMap[i].Height != overlay.TileHeight)
                _filterMaskTileMap[i] = new Texture2D(e.GraphicsDevice, overlay.TileWidth, overlay.TileHeight, false, SurfaceFormat.Alpha8);

            if (overlay.BufferUpdated[i] || init)
            {
                _filterMaskTileMap[i].SetData(overlay.MaskBuffers[i]);
                overlay.BufferUpdated[i] = false;
            }
        }
    }

    /// <summary>
    /// Draws the filter overlay mask chunks for the DarkenEffect shader.
    /// AllClear = skip, AllDarkened = WhitePixelTexture stretched (mask=1.0), Mixed = Alpha8 chunk texture.
    /// The shader reads world pixels from the world RT and applies darken+desaturation.
    /// </summary>
    private void DrawFilterOverlayTiles()
    {
        if (_wvm?.FilterOverlayMap == null || _wvm.PixelMap == null) return;
        var overlay = _wvm.FilterOverlayMap;

        var whiteTex = _textureDictionary?.WhitePixelTexture;

        for (int i = 0; i < overlay.TilesX * overlay.TilesY; i++)
        {
            if (!Check2DFrustrum(i))
                continue;

            var status = overlay.ChunkStates?[i] ?? ChunkStatus.Mixed;

            if (status == ChunkStatus.AllClear)
                continue;

            int tileX = (i % overlay.TilesX) * overlay.TileWidth;
            int tileY = (i / overlay.TilesX) * overlay.TileHeight;

            if (status == ChunkStatus.AllDarkened)
            {
                // White pixel texture with alpha=1.0 → shader applies full darken+desat
                if (whiteTex != null)
                {
                    _spriteBatch.Draw(
                        whiteTex,
                        TileOrigin(tileX, tileY),
                        null,
                        Color.White,
                        0,
                        Vector2.Zero,
                        new Vector2(overlay.TileWidth * _zoom, overlay.TileHeight * _zoom),
                        SpriteEffects.None,
                        0f);
                }
            }
            else
            {
                // Mixed: draw Alpha8 mask texture — shader reads per-pixel alpha
                if (_filterMaskTileMap != null && i < _filterMaskTileMap.Length && _filterMaskTileMap[i] != null)
                {
                    _spriteBatch.Draw(
                        _filterMaskTileMap[i],
                        TileOrigin(tileX, tileY),
                        null,
                        Color.White,
                        0,
                        Vector2.Zero,
                        _zoom,
                        SpriteEffects.None,
                        0f);
                }
            }
        }
    }


    private void DrawNpcTexture(NPC npc)
    {
        int npcId = npc.SpriteId;

        if (!WorldConfiguration.BestiaryData.NpcById.ContainsKey(npcId))
        {
            DrawNpcOverlay(npc);
            return;
        }

        var bestiaryData = WorldConfiguration.BestiaryData.NpcById[npcId];
        string npcName = bestiaryData.BestiaryId;
        bool isPartying = _wvm.CurrentWorld.PartyingNPCs.Contains(npcId);
        bool isShimmered = npcId < _wvm.CurrentWorld.ShimmeredTownNPCs.Count
            && _wvm.CurrentWorld.ShimmeredTownNPCs[npcId] != 0;

        Texture2D npcTexture = bestiaryData.IsTownNpc ?
                _textureDictionary.GetTownNPC(npcName, npcId, variant: npc.TownNpcVariationIndex, partying: isPartying, shimmered: isShimmered) :
                null;

        if (npcTexture != null)
        {
            // Get source rect from NPC data, or default to full texture width and estimated height
            Rectangle sourceRect;
            if (WorldConfiguration.NpcById.TryGetValue(npcId, out var npcData) && npcData.SourceRect.Width > 0)
            {
                sourceRect = new Rectangle(
                    npcData.SourceRect.X,
                    npcData.SourceRect.Y,
                    Math.Min(npcData.SourceRect.Width, npcTexture.Width - npcData.SourceRect.X),
                    Math.Min(npcData.SourceRect.Height, npcTexture.Height - npcData.SourceRect.Y));
            }
            else
            {
                // Fallback: use full texture width, estimate first frame height (55 for humanoids)
                int estimatedHeight = Math.Min(55, npcTexture.Height);
                sourceRect = new Rectangle(0, 0, npcTexture.Width, estimatedHeight);
            }

            // Normal scaling like tiles, but clamp minimum to 0.5
            float scale = Math.Max(0.5f, _zoom / 16f);

            // Get tile offset from NPC data (default 0)
            int tileOffsetY = 0;
            if (WorldConfiguration.NpcById.TryGetValue(npcId, out var npcDataForOffset))
                tileOffsetY = npcDataForOffset.TileOffsetY;

            // Position: bottom of sprite aligns with bottom of home tile
            float scaledHeight = sourceRect.Height * scale;
            Vector2 position = new Vector2(
                (_scrollPosition.X + npc.Home.X) * _zoom,
                (_scrollPosition.Y + npc.Home.Y + tileOffsetY) * _zoom - scaledHeight);

            _spriteBatch.Draw(npcTexture, position, sourceRect, Color.White, 0.0f, Vector2.Zero, scale, SpriteEffects.None, LayerLocations);
        }
        else
        {
            DrawNpcOverlay(npc);
        }
    }

    private void DrawNpcOverlay(NPC npc)
    {
        int npcId = npc.SpriteId;
        var tex = _textureDictionary.GetNPC(npcId);
        if (tex != null)
        {
            // Get source rect from NPC data, or default to full texture
            Rectangle sourceRect;
            bool hasNpcData = WorldConfiguration.NpcById.TryGetValue(npcId, out var npcData) && npcData.SourceRect.Width > 0;

            if (hasNpcData)
            {
                sourceRect = new Rectangle(
                    npcData.SourceRect.X,
                    npcData.SourceRect.Y,
                    Math.Min(npcData.SourceRect.Width, tex.Width - npcData.SourceRect.X),
                    Math.Min(npcData.SourceRect.Height, tex.Height - npcData.SourceRect.Y));
            }
            else
            {
                // Fallback: use full texture (legacy behavior for NPCs without SourceRect)
                sourceRect = tex.Bounds;
            }

            // Use full opacity for NPCs we have data for, transparency for unknown NPCs
            var color = hasNpcData ? Color.White : Color.FromNonPremultiplied(255, 255, 255, 128);

            // Normal scaling like tiles, but clamp minimum to 0.5
            float scale = Math.Max(0.5f, _zoom / 16f);

            // Get tile offset from NPC data (default 0)
            int tileOffsetY = hasNpcData ? npcData.TileOffsetY : 0;

            // Position: bottom of sprite aligns with bottom of home tile
            float scaledHeight = sourceRect.Height * scale;
            Vector2 position = new Vector2(
                (_scrollPosition.X + npc.Home.X) * _zoom,
                (_scrollPosition.Y + npc.Home.Y + tileOffsetY) * _zoom - scaledHeight);

            _spriteBatch.Draw(
                tex,
                position,
                sourceRect,
                color,
                0f,
                Vector2.Zero,
                scale,
                SpriteEffects.None,
                LayerLocations);
        }
    }

    private Vector2 GetOverlayLocation(int x, int y)
    {
        return new Vector2(
            (_scrollPosition.X + x) * _zoom - 10,
            (_scrollPosition.Y + y) * _zoom - 34);
    }

    private Vector2 GetNpcLocation(int x, int y, int width, int height)
    {
        // Position NPC sprite with bottom at tile location
        // +16 to move down by 1 tile (NPCs were appearing 1 tile too high)
        return new Vector2(
            (_scrollPosition.X + x) * _zoom - 6,
            (_scrollPosition.Y + y) * _zoom - height + 4 + 16);
    }

    private Color GetActiveWireAnchorColor()
    {
        var picker = _wvm.TilePicker;
        if (picker.RedWireActive)
            return new Color(255, 128, 128, 160);
        if (picker.BlueWireActive)
            return new Color(128, 128, 255, 160);
        if (picker.GreenWireActive)
            return new Color(128, 255, 128, 160);
        if (picker.YellowWireActive)
            return new Color(255, 255, 128, 160);
        return new Color(255, 255, 255, 128);
    }

    private Color GetActiveWirePreviewColor()
    {
        var picker = _wvm.TilePicker;
        if (picker.RedWireActive)
            return new Color(255, 0, 0, 96);
        if (picker.BlueWireActive)
            return new Color(0, 0, 255, 96);
        if (picker.GreenWireActive)
            return new Color(0, 255, 0, 96);
        if (picker.YellowWireActive)
            return new Color(255, 255, 0, 96);
        return new Color(255, 255, 255, 64);
    }

    private void DrawToolPreview()
    {
        // CAD routing preview (wire, track, platform, etc.)
        if (_wvm.ActiveTool.HasCadPreview)
        {
            var whiteTex = _textureDictionary.WhitePixelTexture;
            if (whiteTex != null)
            {
                // Wire mode uses wire-colored preview; all other modes use standard blue
                var previewColor = _wvm.TilePicker.PaintMode == PaintMode.Wire
                    ? GetActiveWirePreviewColor()
                    : Color.FromNonPremultiplied(0, 90, 255, 127);

                var path = _wvm.ActiveTool.CadPreviewPath;
                for (int i = 0; i < path.Count; i++)
                {
                    var tile = path[i];
                    var pos = new Vector2(
                        (_scrollPosition.X + tile.X) * _zoom,
                        (_scrollPosition.Y + tile.Y) * _zoom);
                    _spriteBatch.Draw(whiteTex, pos, null, previewColor,
                        0, Vector2.Zero, _zoom, SpriteEffects.None, LayerTools);
                }

                // Draw tunnel clearing preview (darker blue) for Track mode
                var tunnelPath = _wvm.ActiveTool.CadPreviewTunnelPath;
                if (tunnelPath.Count > 0)
                {
                    var tunnelColor = Color.FromNonPremultiplied(0, 50, 180, 100);
                    for (int i = 0; i < tunnelPath.Count; i++)
                    {
                        var tile = tunnelPath[i];
                        var pos = new Vector2(
                            (_scrollPosition.X + tile.X) * _zoom,
                            (_scrollPosition.Y + tile.Y) * _zoom);
                        _spriteBatch.Draw(whiteTex, pos, null, tunnelColor,
                            0, Vector2.Zero, _zoom, SpriteEffects.None, LayerTools);
                    }
                }

                // Draw anchor marker: lightened wire color with transparency
                if (path.Count > 0)
                {
                    var anchor = path[0];
                    var anchorPos = new Vector2(
                        (_scrollPosition.X + anchor.X) * _zoom,
                        (_scrollPosition.Y + anchor.Y) * _zoom);
                    var anchorColor = _wvm.TilePicker.PaintMode == PaintMode.Wire
                        ? GetActiveWireAnchorColor()
                        : Color.FromNonPremultiplied(128, 170, 255, 160);
                    _spriteBatch.Draw(whiteTex, anchorPos, null, anchorColor,
                        0, Vector2.Zero, _zoom, SpriteEffects.None, LayerTools);
                }
            }
            return;
        }

        // Shift+line preview: stamp brush preview texture along the line
        if (_wvm.ActiveTool.HasLinePreviewAnchor
            && (BaseTool.GetModifiers() & System.Windows.Input.ModifierKeys.Shift) != 0)
        {
            var anchor = _wvm.ActiveTool.LinePreviewAnchor;
            var cursor = _wvm.MouseOverTile.MouseState.Location;

            bool isBrush = _wvm.ActiveTool.ToolType == ToolType.Brush;

            if (isBrush && _preview != null)
            {
                // Stamp the brush preview texture at subsampled intervals along the line.
                // Adjacent stamps overlap by ~50%, giving full visual coverage with minimal draw calls.
                int brushW = _wvm.Brush.Width;
                int brushH = _wvm.Brush.Height;
                int step = Math.Max(1, Math.Min(brushW, brushH) / 2);
                int offX = _wvm.Brush.OffsetX;
                int offY = _wvm.Brush.OffsetY;
                var tint = Color.FromNonPremultiplied(0, 90, 255, 80);

                int idx = 0;
                Vector2Int32 last = anchor;
                foreach (var center in Shape.DrawLineTool(anchor, cursor))
                {
                    if (idx++ % step == 0)
                    {
                        last = center;
                        var pos = new Vector2(
                            1 + (_scrollPosition.X + center.X - offX) * _zoom,
                            1 + (_scrollPosition.Y + center.Y - offY) * _zoom);
                        _spriteBatch.Draw(_preview, pos, null, tint,
                            0, Vector2.Zero, _zoom, SpriteEffects.None, LayerTools);
                    }
                }

                // Always stamp at the final cursor position to avoid a gap at the end
                if (last.X != cursor.X || last.Y != cursor.Y)
                {
                    var lastPos = new Vector2(
                        1 + (_scrollPosition.X + cursor.X - offX) * _zoom,
                        1 + (_scrollPosition.Y + cursor.Y - offY) * _zoom);
                    _spriteBatch.Draw(_preview, lastPos, null, tint,
                        0, Vector2.Zero, _zoom, SpriteEffects.None, LayerTools);
                }
            }
            else
            {
                // Non-brush tools: simple Bresenham line
                var whiteTex = _textureDictionary.WhitePixelTexture;
                if (whiteTex != null)
                {
                    var previewColor = Color.FromNonPremultiplied(0, 90, 255, 127);
                    foreach (var tile in Shape.DrawLineTool(anchor, cursor))
                    {
                        var pos = new Vector2(
                            (_scrollPosition.X + tile.X) * _zoom,
                            (_scrollPosition.Y + tile.Y) * _zoom);
                        _spriteBatch.Draw(whiteTex, pos, null, previewColor,
                            0, Vector2.Zero, _zoom, SpriteEffects.None, LayerTools);
                    }
                }
            }
            // Fall through to also render cursor preview at tip
        }

        if (_preview == null)
            return;

        // Skip cursor-follow preview when paste tool is in floating state (DrawPasteLayer handles it)
        if (_wvm.ActiveTool.IsFloatingPaste)
            return;

        Vector2 position;

        if (_wvm.ActiveTool.Name == "Paste")
        {
            position = new Vector2((_scrollPosition.X + _wvm.MouseOverTile.MouseState.Location.X) * _zoom,
                                   (_scrollPosition.Y + _wvm.MouseOverTile.MouseState.Location.Y) * _zoom);
        }
        else if (_wvm.ActiveTool.ToolType == ToolType.Brush)
        {
            int offX = _wvm.ActiveTool.PreviewOffsetX >= 0 ? _wvm.ActiveTool.PreviewOffsetX : _wvm.Brush.OffsetX;
            int offY = _wvm.ActiveTool.PreviewOffsetY >= 0 ? _wvm.ActiveTool.PreviewOffsetY : _wvm.Brush.OffsetY;
            position = new Vector2(1 + (_scrollPosition.X + _wvm.MouseOverTile.MouseState.Location.X - offX) * _zoom,
                                   1 + (_scrollPosition.Y + _wvm.MouseOverTile.MouseState.Location.Y - offY) * _zoom);
        }
        else
        {
            position = new Vector2(1 + (_scrollPosition.X + _wvm.MouseOverTile.MouseState.Location.X) * _zoom,
                                   1 + (_scrollPosition.Y + _wvm.MouseOverTile.MouseState.Location.Y) * _zoom);
        }

        if (_wvm.ActiveTool.Name == "Sprite2" &&
            _wvm.SelectedSpriteItem != null &&
            _wvm.SelectedSpriteSheet != null)
        {
            // Handle tiles with custom rendering BEFORE anchor adjustments
            // These tiles need direct offset application to match in-world rendering
            var previewConfigEarly = _wvm.SelectedSpriteItem?.PreviewConfig;

            // Sleeping Digtoise (751) - position-based animation, direct offset
            if (_wvm.SelectedSpriteSheet.Tile == 751 && previewConfigEarly?.SourceRect != null)
            {
                int cursorX = _wvm.MouseOverTile.MouseState.Location.X;
                int cursorY = _wvm.MouseOverTile.MouseState.Location.Y;
                int digtFrame = (cursorX + cursorY * 2) % 7;

                var tex = _textureDictionary.GetTile(751);
                if (tex != null)
                {
                    // Apply direct offset matching in-world renderer (-12, -7)
                    var drawPos = position;
                    drawPos.X += previewConfigEarly.Offset.X * _zoom / 16f;
                    drawPos.Y += previewConfigEarly.Offset.Y * _zoom / 16f;

                    var srcRect = new Rectangle(0, digtFrame * 46, 56, 46);
                    _spriteBatch.Draw(
                        tex,
                        drawPos,
                        srcRect,
                        Color.White,
                        0,
                        Vector2.Zero,
                        _zoom / 16f,
                        SpriteEffects.None,
                        LayerTools);
                }
                return;
            }

            // Chillet Egg (752) - direct offset, no anchor adjustments
            if (_wvm.SelectedSpriteSheet.Tile == 752 && previewConfigEarly?.SourceRect != null)
            {
                var tex = _textureDictionary.GetTile(752);
                if (tex != null)
                {
                    // Apply direct offset matching in-world renderer (-2, +2)
                    var drawPos = position;
                    drawPos.X += previewConfigEarly.Offset.X * _zoom / 16f;
                    drawPos.Y += previewConfigEarly.Offset.Y * _zoom / 16f;

                    var srcRect = new Rectangle(
                        previewConfigEarly.SourceRect.Value.X,
                        previewConfigEarly.SourceRect.Value.Y,
                        previewConfigEarly.SourceRect.Value.Width,
                        previewConfigEarly.SourceRect.Value.Height);
                    _spriteBatch.Draw(
                        tex,
                        drawPos,
                        srcRect,
                        Color.White,
                        0,
                        Vector2.Zero,
                        _zoom / 16f,
                        SpriteEffects.None,
                        LayerTools);
                }
                return;
            }

            var texsize = _wvm.SelectedSpriteSheet.SizePixelsRender;
            if (texsize.X != 16 || texsize.Y != 16)
            {
                switch (_wvm.SelectedSpriteItem?.Anchor)
                {
                    case FrameAnchor.None:
                        position.X += ((16 - texsize.X) / 2F) * _zoom / 16;
                        position.Y += ((16 - texsize.Y) / 2F) * _zoom / 16;
                        break;
                    case FrameAnchor.Left:
                        //position.X += (16 - texsize.X) / 2;
                        position.Y += ((16 - texsize.Y) / 2F) * _zoom / 16;
                        break;
                    case FrameAnchor.Right:
                        position.X += (16 - texsize.X) * _zoom / 16;
                        position.Y += ((16 - texsize.Y) / 2F) * _zoom / 16;
                        break;
                    case FrameAnchor.Top:
                        position.X += ((16 - texsize.X) / 2F) * _zoom / 16;
                        //position.Y += (16 - texsize.Y);
                        break;
                    case FrameAnchor.Bottom:
                        position.X += ((16 - texsize.X) / 2F) * _zoom / 16;
                        position.Y += (16 - texsize.Y) * _zoom / 16;
                        break;
                }
            }

            // Apply render offsets for special tiles (vines, position offset tiles)
            ApplyTileRenderOffset(ref position, (int)_wvm.SelectedSpriteSheet.Tile, _wvm.SelectedSpriteItem.UV.X, _wvm.SelectedSpriteItem.UV.Y, _zoom);

            // For tree sprites, dynamically determine tree style based on cursor position biome
            var previewConfig = _wvm.SelectedSpriteItem?.PreviewConfig;

            if (previewConfig != null &&
                (previewConfig.TextureType == PreviewTextureType.TreeTops || previewConfig.TextureType == PreviewTextureType.TreeBranch) &&
                _wvm.CurrentWorld != null)
            {
                // If TextureStyle is set (gem/vanity/ash trees), use it directly
                // Otherwise determine dynamically from cursor position biome (regular trees)
                int dynamicStyle = previewConfig.TextureStyle > 0
                    ? previewConfig.TextureStyle
                    : _wvm.CurrentWorld.GetTreeStyleAtPosition(_wvm.MouseOverTile.MouseState.Location.X, _wvm.MouseOverTile.MouseState.Location.Y);

                // Get texture with dynamic style
                var tex = previewConfig.TextureType == PreviewTextureType.TreeTops
                    ? (Texture2D)_textureDictionary.GetTreeTops(dynamicStyle)
                    : (Texture2D)_textureDictionary.GetTreeBranches(dynamicStyle);

                if (tex != null && previewConfig.SourceRect.HasValue)
                {
                    var srcRect = previewConfig.SourceRect.Value;

                    // Calculate dimensions based on tree style (different styles have different sizes)
                    int sourceWidth = srcRect.Width;
                    int sourceHeight = srcRect.Height;

                    if (previewConfig.TextureType == PreviewTextureType.TreeTops)
                    {
                        // Tree top dimensions vary by style
                        switch (dynamicStyle)
                        {
                            case 2:  // Jungle
                            case 11: // Jungle variant
                            case 13: // Underground Jungle
                                sourceWidth = 114;
                                sourceHeight = 96;
                                break;
                            case 3: // Snow (style 3 only, other snow styles use default)
                                sourceWidth = 80;
                                sourceHeight = 140;
                                break;
                            // Gem trees (styles 22-28), Ash tree (style 31): 116x96
                            case 22:
                            case 23:
                            case 24:
                            case 25:
                            case 26:
                            case 27:
                            case 28:
                            case 31:
                                sourceWidth = 116;
                                sourceHeight = 96;
                                break;
                            // Vanity trees (styles 29-30): 118x96
                            case 29:
                            case 30:
                                sourceWidth = 118;
                                sourceHeight = 96;
                                break;
                            default:
                                sourceWidth = 80;
                                sourceHeight = 80;
                                break;
                        }
                    }
                    // Branches stay at 40x40 for all styles

                    // Calculate offset dynamically based on actual dimensions (Bottom anchor for tops, Left/Right for branches)
                    float offsetX, offsetY;
                    if (previewConfig.TextureType == PreviewTextureType.TreeTops)
                    {
                        // Bottom anchor: center X, anchor Y at bottom
                        offsetX = (16 - sourceWidth) / 2f;
                        offsetY = 16 - sourceHeight;
                    }
                    else
                    {
                        // Branches use Left or Right anchor based on source X position
                        bool isLeftBranch = srcRect.X == 0;
                        if (isLeftBranch)
                        {
                            // Right anchor: anchor X at right of tile, center Y
                            offsetX = 16 - sourceWidth;
                            offsetY = (16 - sourceHeight) / 2f;
                        }
                        else
                        {
                            // Left anchor: anchor X at left of tile, center Y
                            offsetX = 0;
                            offsetY = (16 - sourceHeight) / 2f;
                        }
                    }

                    position.X += offsetX * _zoom / 16f;
                    position.Y += offsetY * _zoom / 16f;

                    // Adjust source rect for dynamic style dimensions
                    var xnaSourceRect = new Rectangle(srcRect.X, srcRect.Y, sourceWidth, sourceHeight);

                    _spriteBatch.Draw(
                        tex,
                        position,
                        xnaSourceRect,
                        Color.White * 0.8f,
                        0,
                        Vector2.Zero,
                        _zoom / 16f,
                        SpriteEffects.None,
                        LayerTools);
                }
                return; // Skip default preview rendering for tree top/branch sprites
            }

            // For tree trunk sprites, dynamically determine tree type based on cursor position biome
            if (previewConfig != null &&
                previewConfig.TextureType == PreviewTextureType.Tree &&
                _wvm.CurrentWorld != null)
            {
                var mousePos = _wvm.MouseOverTile.MouseState.Location;
                int dynamicTreeType = _wvm.CurrentWorld.GetTreeTypeAtPosition(mousePos.X, mousePos.Y);

                // Get tree trunk texture with dynamic type
                var tex = _textureDictionary.GetTree(dynamicTreeType);

                if (tex != null && previewConfig.SourceRect.HasValue)
                {
                    var srcRect = previewConfig.SourceRect.Value;
                    var xnaSourceRect = new Rectangle(srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height);

                    _spriteBatch.Draw(
                        tex,
                        position,
                        xnaSourceRect,
                        Color.White * 0.8f,
                        0,
                        Vector2.Zero,
                        _zoom / 16f,
                        SpriteEffects.None,
                        LayerTools);
                }
                return; // Skip default preview rendering for tree trunk sprites
            }

            // For palm tree top sprites, dynamically determine palm type based on cursor position
            if (previewConfig != null &&
                previewConfig.TextureType == PreviewTextureType.PalmTreeTop &&
                _wvm.CurrentWorld != null)
            {
                var mousePos = _wvm.MouseOverTile.MouseState.Location;
                int palmType = _wvm.CurrentWorld.GetPalmTreeTypeAtPosition(mousePos.X, mousePos.Y);

                // Get Tree_Tops_15 texture
                var tex = (Texture2D)_textureDictionary.GetTreeTops(15);

                if (tex != null && previewConfig.SourceRect.HasValue)
                {
                    var srcRect = previewConfig.SourceRect.Value;

                    // source.Y = palmType * 82 (different palm variants stacked vertically)
                    int sourceY = palmType * 82;

                    // Calculate offset: Bottom anchor for palm tops (80x80)
                    float offsetX = (16 - 80) / 2f;
                    float offsetY = 16 - 80;
                    position.X += offsetX * _zoom / 16f;
                    position.Y += offsetY * _zoom / 16f;

                    var xnaSourceRect = new Rectangle(srcRect.X, sourceY, 80, 80);

                    _spriteBatch.Draw(
                        tex,
                        position,
                        xnaSourceRect,
                        Color.White * 0.8f,
                        0,
                        Vector2.Zero,
                        _zoom / 16f,
                        SpriteEffects.None,
                        LayerTools);
                }
                return; // Skip default preview rendering for palm tree top sprites
            }

            // For palm tree trunk sprites, dynamically determine palm type based on cursor position
            if (previewConfig != null &&
                previewConfig.TextureType == PreviewTextureType.PalmTree &&
                _wvm.CurrentWorld != null)
            {
                var mousePos = _wvm.MouseOverTile.MouseState.Location;
                int palmType = _wvm.CurrentWorld.GetPalmTreeTypeAtPosition(mousePos.X, mousePos.Y);

                // Get Tiles_323 texture
                var tex = _textureDictionary.GetTile(323);

                if (tex != null && previewConfig.SourceRect.HasValue)
                {
                    var srcRect = previewConfig.SourceRect.Value;

                    // Apply preview offset (palm tree frames are 20x20, need to center on 16x16 tile)
                    var drawPosition = position;
                    if (previewConfig.Offset.X != 0 || previewConfig.Offset.Y != 0)
                    {
                        drawPosition.X += previewConfig.Offset.X * _zoom / 16f;
                        drawPosition.Y += previewConfig.Offset.Y * _zoom / 16f;
                    }

                    // Set source.Y to palmType * 22 (replacement, not addition, matching world renderer)
                    int sourceY = palmType * 22;
                    var xnaSourceRect = new Rectangle(srcRect.X, sourceY, srcRect.Width, srcRect.Height);

                    _spriteBatch.Draw(
                        tex,
                        drawPosition,
                        xnaSourceRect,
                        Color.White * 0.8f,
                        0,
                        Vector2.Zero,
                        _zoom / 16f,
                        SpriteEffects.None,
                        LayerTools);
                }
                return; // Skip default preview rendering for palm tree trunk sprites
            }

            // Apply custom preview offset for non-tree sprites
            if (previewConfig != null && (previewConfig.Offset.X != 0 || previewConfig.Offset.Y != 0))
            {
                position.X += previewConfig.Offset.X * _zoom / 16f;
                position.Y += previewConfig.Offset.Y * _zoom / 16f;
            }
        }

        if (_wvm.ActiveTool.PreviewIsTexture)
        {
            _spriteBatch.Draw(
                _preview,
                position,
                null,
                Color.White,
                0,
                Vector2.Zero,
                (_zoom / 16) * (float)_wvm.ActiveTool.PreviewScale,
                SpriteEffects.None,
                LayerTools);
        }
        else
        {
            _spriteBatch.Draw(
                _preview,
                position,
                null,
                Color.White,
                0,
                Vector2.Zero,
                _zoom * (float)_wvm.ActiveTool.PreviewScale,
                SpriteEffects.None,
                LayerTools);
        }
    }

    private static Texture2D CreateDashedTextureH(GraphicsDevice device, int dashLength, Color color1, Color color2)
    {
        int w = dashLength * 2;
        var pixels = new Color[w];
        for (int i = 0; i < w; i++)
            pixels[i] = i < dashLength ? color1 : color2;
        var tex = new Texture2D(device, w, 1);
        tex.SetData(pixels);
        return tex;
    }

    private static Texture2D CreateDashedTextureV(GraphicsDevice device, int dashLength, Color color1, Color color2)
    {
        int h = dashLength * 2;
        var pixels = new Color[h];
        for (int i = 0; i < h; i++)
            pixels[i] = i < dashLength ? color1 : color2;
        var tex = new Texture2D(device, 1, h);
        tex.SetData(pixels);
        return tex;
    }

    private void DrawPasteLayer()
    {
        var tool = _wvm.ActiveTool;
        if (!tool.IsFloatingPaste)
        {
            DisposePasteTiles();
            return;
        }

        var anchor = tool.FloatingPasteAnchor;
        var size = tool.FloatingPasteSize;
        if (size.X <= 0 || size.Y <= 0) return;

        // Use tiled textures when paste is settled (not actively dragging/resizing)
        var buffer = tool.FloatingPasteBuffer;
        if (!tool.IsPasteInteracting && buffer != null)
        {
            // Generate tiled textures if needed (new buffer or first time)
            if (_pasteTiledPreview == null || _pasteTiledBuffer != buffer)
            {
                DisposePasteTiles();
                _pasteTiledPreview = ClipboardTiledPreview.Create(buffer, xnaViewport.GraphicsService.GraphicsDevice);
                _pasteTiledBuffer = buffer;
            }

            // Draw all tiles
            for (int tx = 0; tx < _pasteTiledPreview.TilesX; tx++)
            {
                for (int ty = 0; ty < _pasteTiledPreview.TilesY; ty++)
                {
                    var tile = _pasteTiledPreview.GetTile(tx, ty);
                    var tilePos = new Vector2(
                        (_scrollPosition.X + anchor.X + tx * ClipboardTiledPreview.MaxTileSize) * _zoom,
                        (_scrollPosition.Y + anchor.Y + ty * ClipboardTiledPreview.MaxTileSize) * _zoom);

                    _spriteBatch.Draw(tile, tilePos, null, Color.White, 0,
                        Vector2.Zero, _zoom, SpriteEffects.None, LayerPastePreview);
                }
            }
        }
        else if (_preview != null)
        {
            // Fallback to scaled single-texture preview during drag/resize
            var pos = new Vector2(
                (_scrollPosition.X + anchor.X) * _zoom,
                (_scrollPosition.Y + anchor.Y) * _zoom);

            _spriteBatch.Draw(
                _preview,
                pos,
                null,
                Color.White,
                0,
                Vector2.Zero,
                _zoom * (float)tool.PreviewScale,
                SpriteEffects.None,
                LayerPastePreview);
        }

        // Border and handle geometry
        float left = (_scrollPosition.X + anchor.X) * _zoom;
        float top = (_scrollPosition.Y + anchor.Y) * _zoom;
        float right = (_scrollPosition.X + anchor.X + size.X) * _zoom;
        float bottom = (_scrollPosition.Y + anchor.Y + size.Y) * _zoom;
        float width = right - left;
        float height = bottom - top;
        float midX = (left + right) * 0.5f;
        float midY = (top + bottom) * 0.5f;
        float borderThickness = Math.Max(1f, _zoom * 0.25f);

        var borderColor = Color.White;

        // Dashed border edges
        // Horizontal: stretch _pasteBorderH (Nx1) along width, scale height by borderThickness
        _spriteBatch.Draw(_pasteBorderH, new Vector2(left, top), null, borderColor, 0,
            Vector2.Zero, new Vector2(width / _pasteBorderH.Width, borderThickness),
            SpriteEffects.None, LayerPasteBorder);
        _spriteBatch.Draw(_pasteBorderH, new Vector2(left, bottom - borderThickness), null, borderColor, 0,
            Vector2.Zero, new Vector2(width / _pasteBorderH.Width, borderThickness),
            SpriteEffects.None, LayerPasteBorder);
        // Vertical: stretch _pasteBorderV (1xN) along height, scale width by borderThickness
        _spriteBatch.Draw(_pasteBorderV, new Vector2(left, top), null, borderColor, 0,
            Vector2.Zero, new Vector2(borderThickness, height / _pasteBorderV.Height),
            SpriteEffects.None, LayerPasteBorder);
        _spriteBatch.Draw(_pasteBorderV, new Vector2(right - borderThickness, top), null, borderColor, 0,
            Vector2.Zero, new Vector2(borderThickness, height / _pasteBorderV.Height),
            SpriteEffects.None, LayerPasteBorder);

        // Handles centered on edge pixels
        float handleSize = Math.Max(4f, _zoom * 0.5f);
        float halfHandle = handleSize * 0.5f;
        var handleColor = Color.FromNonPremultiplied(255, 255, 255, 200);
        var handleOutline = Color.FromNonPremultiplied(0, 0, 0, 200);

        // Edge midpoint handles
        DrawHandle(midX - halfHandle, top - halfHandle, handleSize, handleColor, handleOutline);       // Top center
        DrawHandle(midX - halfHandle, bottom - halfHandle, handleSize, handleColor, handleOutline);    // Bottom center
        DrawHandle(left - halfHandle, midY - halfHandle, handleSize, handleColor, handleOutline);      // Left center
        DrawHandle(right - halfHandle, midY - halfHandle, handleSize, handleColor, handleOutline);     // Right center

        // Corner handles
        DrawHandle(left - halfHandle, top - halfHandle, handleSize, handleColor, handleOutline);       // Top-left
        DrawHandle(right - halfHandle, top - halfHandle, handleSize, handleColor, handleOutline);      // Top-right
        DrawHandle(left - halfHandle, bottom - halfHandle, handleSize, handleColor, handleOutline);    // Bottom-left
        DrawHandle(right - halfHandle, bottom - halfHandle, handleSize, handleColor, handleOutline);   // Bottom-right

    }

    private void DisposePasteTiles()
    {
        _pasteTiledPreview?.Dispose();
        _pasteTiledPreview = null;
        _pasteTiledBuffer = null;
    }

    private void DrawHandle(float x, float y, float size, Color fillColor, Color outlineColor)
    {
        // Outline
        _spriteBatch.Draw(_pasteHandleTexture,
            new Vector2(x - 1f, y - 1f), null, outlineColor, 0, Vector2.Zero,
            new Vector2(size + 2f, size + 2f), SpriteEffects.None, LayerPasteBorder - .01f);
        // Fill
        _spriteBatch.Draw(_pasteHandleTexture,
            new Vector2(x, y), null, fillColor, 0, Vector2.Zero,
            new Vector2(size, size), SpriteEffects.None, LayerPasteBorder - .02f);
    }


    private void DrawSelection()
    {
        Rectangle destinationRectangle = new Rectangle(
            (int)((_scrollPosition.X + _wvm.Selection.SelectionArea.Left) * _zoom),
            (int)((_scrollPosition.Y + _wvm.Selection.SelectionArea.Top) * _zoom),
            (int)((_wvm.Selection.SelectionArea.Width) * _zoom),
            (int)((_wvm.Selection.SelectionArea.Height) * _zoom));

        _spriteBatch.Draw(
            _selectionTexture,
            destinationRectangle, null,
             Color.White, 0, Vector2.Zero, SpriteEffects.None,
             LayerSelection);
    }

    private Vector2 TileOrigin(int tileX, int tileY)
    {
        return new Vector2(
            (_scrollPosition.X + tileX) * _zoom,
            (_scrollPosition.Y + tileY) * _zoom);
    }

    private bool Check2DFrustrum(int tileIndex)
    {
        int x = tileIndex % _wvm.PixelMap.TilesX;
        // X off min side
        var xmin = (int)(-_scrollPosition.X / _wvm.PixelMap.TileWidth);
        if (x < xmin)
            return false;

        // x off max side
        if (x > 1 + xmin + (int)((xnaViewport.GraphicsService.GraphicsDevice.Viewport.Width / _zoom) / _wvm.PixelMap.TileWidth))
            return false;


        int y = tileIndex / _wvm.PixelMap.TilesX;

        var ymin = (int)(-_scrollPosition.Y / _wvm.PixelMap.TileHeight);
        if (y < ymin)
            return false;

        if (y > 1 + ymin + (int)((xnaViewport.GraphicsService.GraphicsDevice.Viewport.Height / _zoom) / _wvm.PixelMap.TileHeight))
            return false;

        return true;
    }

    private void xnaViewport_GraphicsFailed(object sender, EventArgs e)
    {
        _textureLoadCancellation?.Cancel();
        _previewProcessingTimer?.Stop();
        _exportCts?.Cancel();
        _wvm.CompleteManualStroke();
#if DEBUG
        _wvm.ExportTexturesAction = null;
#endif
    }

    private void ReleaseViewportTargets(object sender, EventArgs e)
    {
        _buffRadiiTarget?.Dispose();
        _buffRadiiTarget = null;
        _worldRT?.Dispose();
        _worldRT = null;
        if (_filterMaskTileMap != null)
        {
            foreach (var texture in _filterMaskTileMap)
                texture?.Dispose();
            _filterMaskTileMap = null;
        }
    }

    #endregion

    #region Mouse

    private TileMouseState GetTileMouseState(HwndMouseEventArgs e)
    {
        return TileMouseState.FromHwndMouseEventArgs(e,
                                                     new Vector2Int32(
                                                         (int)MathHelper.Clamp((float)(e.Position.X / _dpiScale.X / _zoom - _scrollPosition.X), 0, _wvm.CurrentWorld.TilesWide - 1),
                                                         (int)MathHelper.Clamp((float)(e.Position.Y / _dpiScale.Y / _zoom - _scrollPosition.Y), 0, _wvm.CurrentWorld.TilesHigh - 1)));
    }

    private void xnaViewport_HwndMouseMove(object sender, HwndMouseEventArgs e)
    {
        if (!_wvm.IsWorldInteractionEnabled) return;

        _mousePosition = PointToVector2(e.Position);
        if (_wvm.CurrentWorld != null)
            _wvm.MouseMoveTile(GetTileMouseState(e));
        UpdateCursor();
    }

    private void xnaViewport_HwndLButtonDown(object sender, HwndMouseEventArgs e)
    {
        if (_isExporting)
        {
            // Check if cancel button was clicked
            int mx = (int)e.Position.X;
            int my = (int)e.Position.Y;
            if (_exportCancelButtonRect.Contains(mx, my))
            {
                _exportCts?.Cancel();
            }
            return;
        }

        if (_wvm.IsWorldInteractionEnabled && _wvm.CurrentWorld != null)
            _wvm.MouseDownTile(GetTileMouseState(e));
    }

    private void xnaViewport_HwndLButtonUp(object sender, HwndMouseEventArgs e)
    {
        if (_wvm.IsWorldInteractionEnabled && _wvm.CurrentWorld != null)
            _wvm.MouseUpTile(GetTileMouseState(e));
    }

    private void xnaViewport_HwndRButtonDown(object sender, HwndMouseEventArgs e)
    {
        if (_wvm.IsWorldInteractionEnabled && _wvm.CurrentWorld != null)
            _wvm.MouseDownTile(GetTileMouseState(e));
    }

    private void xnaViewport_HwndRButtonUp(object sender, HwndMouseEventArgs e)
    {
        if (_wvm.IsWorldInteractionEnabled && _wvm.CurrentWorld != null)
            _wvm.MouseUpTile(GetTileMouseState(e));
    }

    private void xnaViewport_HwndMouseWheel(object sender, HwndMouseEventArgs e)
    {
        if (!_wvm.IsWorldInteractionEnabled) return;

        // Check for actions bound to mouse wheel
        // Use BaseTool.GetModifiers() which P/Invokes Win32 GetKeyState directly,
        // bypassing WPF's InputManager that misses keys when XNA HwndHost has focus.
        var modifiers = Editor.Tools.BaseTool.GetModifiers();
        var actions = App.Input.HandleMouseWheel(e.WheelDelta, modifiers, TEdit.Input.InputScope.Application);

        // Handle zoom if bound
        if (actions.Contains("nav.zoom.in") || actions.Contains("nav.zoom.out"))
        {
            bool useAlternateZoomFunctionality = modifiers.HasFlag(ModifierKeys.Shift);
            Zoom(e.WheelDelta, e.Position.X, e.Position.Y, useAlternateZoomFunctionality);
            return;
        }

        // Fallback to default behavior if no binding matched
        Zoom(e.WheelDelta, e.Position.X, e.Position.Y, modifiers.HasFlag(ModifierKeys.Shift));
    }

    public void Zoom(int direction, double x = -1, double y = -1, bool useAlternateZoomFunctionality = false)
    {
        float oldZoom = _zoom;
        float tempZoom = _zoom;
        if (direction > 0)
            tempZoom = _zoom * 2F;
        if (direction < 0)
            tempZoom = _zoom / 2F;
        _zoom = MathHelper.Clamp(tempZoom, 0.125F, 64F);

        // Mouse positions from the HwndHost are physical pixels; the view is laid out in DIPs.
        float dpiX = _dpiScale.X > 0 ? _dpiScale.X : 1f;
        float dpiY = _dpiScale.Y > 0 ? _dpiScale.Y : 1f;
        float viewW = (float)xnaViewport.ActualWidth;
        float viewH = (float)xnaViewport.ActualHeight;

        // Anchor point in DIPs: the cursor for wheel zoom, otherwise the viewport center.
        bool hasCursor = x >= 0 && y >= 0;
        float anchorX = hasCursor ? (float)x / dpiX : viewW / 2f;
        float anchorY = hasCursor ? (float)y / dpiY : viewH / 2f;

        // World coordinate (fractional tiles) currently under the anchor, using the pre-zoom scale.
        // Computed fresh from the position rather than MouseOverTile, which is clamped to the
        // world and can be stale (it isn't updated outside the world or while an operation is busy).
        float worldX = anchorX / oldZoom - _scrollPosition.X;
        float worldY = anchorY / oldZoom - _scrollPosition.Y;

        if (useAlternateZoomFunctionality && hasCursor)
        {
            // Shift+wheel: bring the point under the cursor to the center of the view.
            _scrollPosition = new Vector2(viewW / _zoom / 2f - worldX, viewH / _zoom / 2f - worldY);
        }
        else
        {
            // Keep the same world point under the anchor after the zoom change.
            _scrollPosition = new Vector2(anchorX / _zoom - worldX, anchorY / _zoom - worldY);
        }
        ClampScroll();

        if (_wvm.CurrentWorld != null)
        {
            var r = GetViewingArea();
            float viewTilesW = viewW / _zoom;
            float viewTilesH = viewH / _zoom;
            ScrollBarH.ViewportSize = MathHelper.Clamp(r.Width, 1, float.MaxValue);
            ScrollBarV.ViewportSize = MathHelper.Clamp(r.Height, 1, float.MaxValue);
            ScrollBarH.Minimum = -(viewTilesW - 1);
            ScrollBarV.Minimum = -(viewTilesH - 1);
            ScrollBarH.Maximum = _wvm.CurrentWorld.TilesWide - 1;
            ScrollBarV.Maximum = _wvm.CurrentWorld.TilesHigh - 1;
        }
    }

    public void ZoomFocus(int x, int y) => SetMapView(x, y, 8);

    internal void SetMapView(int x, int y, float zoom)
    {
        _zoom = zoom;
        CenterOnTile(x, y);

        if (_wvm.CurrentWorld != null)
        {
            var r = GetViewingArea();
            float viewW = (float)(xnaViewport.ActualWidth / _zoom);
            float viewH = (float)(xnaViewport.ActualHeight / _zoom);
            ScrollBarH.ViewportSize = r.Width;
            ScrollBarV.ViewportSize = r.Height;
            ScrollBarH.Minimum = -(viewW - 1);
            ScrollBarV.Minimum = -(viewH - 1);
            ScrollBarH.Maximum = _wvm.CurrentWorld.TilesWide - 1;
            ScrollBarV.Maximum = _wvm.CurrentWorld.TilesHigh - 1;
        }
    }

    internal object GetMapView()
    {
        var bounds = GetViewingArea();
        return new
        {
            zoom = _zoom,
            centerX = xnaViewport.ActualWidth / _zoom / 2 - _scrollPosition.X,
            centerY = xnaViewport.ActualHeight / _zoom / 2 - _scrollPosition.Y,
            bounds = new { bounds.X, bounds.Y, bounds.Width, bounds.Height }
        };
    }



    private void xnaViewport_HwndMButtonDown(object sender, HwndMouseEventArgs e)
    {
        if (!_wvm.IsWorldInteractionEnabled) return;

        _middleClickPoint = PointToVector2(e.Position);
        _isMiddleMouseDown = true;
        UpdateCursor();
    }

    private void xnaViewport_HwndMButtonUp(object sender, HwndMouseEventArgs e)
    {
        _isMiddleMouseDown = false;
        if (_wvm.IsWorldInteractionEnabled) UpdateCursor();
    }


    private void UpdateCursor()
    {
        if (_isMiddleMouseDown || _keyboardPan)
        {
            xnaViewport.SetCursor(Cursors.SizeAll);
            return;
        }

        if (_wvm?.ActiveTool != null && _wvm.CurrentWorld != null)
        {
            var tilePos = _wvm.MouseOverTile.MouseState.Location;
            var hint = _wvm.ActiveTool.GetCursorHint(tilePos);
            var cursor = hint switch
            {
                TEdit.Editor.Tools.CursorHint.Move => Cursors.SizeAll,
                TEdit.Editor.Tools.CursorHint.SizeNS => Cursors.SizeNS,
                TEdit.Editor.Tools.CursorHint.SizeWE => Cursors.SizeWE,
                TEdit.Editor.Tools.CursorHint.SizeNWSE => Cursors.SizeNWSE,
                TEdit.Editor.Tools.CursorHint.SizeNESW => Cursors.SizeNESW,
                _ => Cursors.Arrow,
            };
            xnaViewport.SetCursor(cursor);
            return;
        }

        xnaViewport.SetCursor(Cursors.Arrow);
    }

    public void SetPanMode(bool value)
    {
        _middleClickPoint = _mousePosition;
        _keyboardPan = value;
        UpdateCursor();
    }

    private void xnaViewport_HwndMouseEnter(object sender, HwndMouseEventArgs e)
    {

    }

    private void xnaViewport_HwndMouseLeave(object sender, HwndMouseEventArgs e)
    {

    }

    #endregion

    #region Export

    private void DrawExportProgressOverlay(GraphicsDevice gd)
    {
        if (_exportWhitePixel == null || _exportWhitePixel.IsDisposed)
        {
            _exportWhitePixel = new Texture2D(gd, 1, 1);
            _exportWhitePixel.SetData(new[] { Color.White });
        }

        int viewW = (int)xnaViewport.ActualWidth;
        int viewH = (int)xnaViewport.ActualHeight;
        if (viewW <= 0 || viewH <= 0) return;

        const int barHeight = 24;
        const int barGap = 16;
        const int buttonSize = 40;
        const int buttonGap = 20;

        // Total height: 2 bars + gap + button gap + button
        int totalHeight = barHeight + barGap + barHeight + buttonGap + buttonSize;
        int startY = (viewH - totalHeight) / 2;

        int barWidth = Math.Max(200, Math.Min(400, viewW - 80));
        int barX = (viewW - barWidth) / 2;

        _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend);

        // Overall export progress
        int topY = startY;
        DrawProgressBar(barX, topY, barWidth, barHeight,
            _exportOverallPercent, new Color(60, 140, 220), new Color(30, 30, 30, 200));

        // Current layer progress
        int bottomY = topY + barHeight + barGap;
        DrawProgressBar(barX, bottomY, barWidth, barHeight,
            _exportLayerPercent, new Color(80, 180, 100), new Color(30, 30, 30, 200));

        // Cancel button: red square with X
        int btnX = (viewW - buttonSize) / 2;
        int btnY = bottomY + barHeight + buttonGap;
        _exportCancelButtonRect = new Rectangle(btnX, btnY, buttonSize, buttonSize);

        // Button background
        _spriteBatch.Draw(_exportWhitePixel!, _exportCancelButtonRect, new Color(180, 40, 40));
        // Button border
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(btnX, btnY, buttonSize, 1), new Color(220, 60, 60));
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(btnX, btnY + buttonSize - 1, buttonSize, 1), new Color(120, 20, 20));
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(btnX, btnY, 1, buttonSize), new Color(220, 60, 60));
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(btnX + buttonSize - 1, btnY, 1, buttonSize), new Color(120, 20, 20));

        // Draw X using two diagonal lines (thick, 3px)
        DrawXMark(btnX + 10, btnY + 10, buttonSize - 20, Color.White);

        _spriteBatch.End();
    }

    private void DrawXMark(int x, int y, int size, Color color)
    {
        // Draw two diagonal lines for an X shape using small rectangles
        for (int i = 0; i < size; i++)
        {
            float t = (float)i / (size - 1);
            int px1 = x + (int)(t * (size - 1));
            int py1 = y + (int)(t * (size - 1));
            int px2 = x + size - 1 - (int)(t * (size - 1));
            int py2 = y + (int)(t * (size - 1));

            // 3px thick strokes
            _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(px1, py1, 3, 3), color);
            _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(px2, py2, 3, 3), color);
        }
    }

    private void DrawProgressBar(int x, int y, int width, int height,
        float percent, Color fillColor, Color bgColor)
    {
        // Background
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(x, y, width, height), bgColor);

        // Border
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(x, y, width, 1), new Color(80, 80, 80));
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(x, y + height - 1, width, 1), new Color(80, 80, 80));
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(x, y, 1, height), new Color(80, 80, 80));
        _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(x + width - 1, y, 1, height), new Color(80, 80, 80));

        // Fill
        int fillWidth = (int)((width - 4) * Math.Clamp(percent, 0f, 1f));
        if (fillWidth > 0)
            _spriteBatch.Draw(_exportWhitePixel!, new Rectangle(x + 2, y + 2, fillWidth, height - 4), fillColor);
    }

    /// <summary>
    /// Exports the current selection to a PNG file.
    /// Scale 1 = pixel map (1px/tile, CPU-only).
    /// Scale 4/8/16 = textured render (using XNA draw methods in strips).
    /// </summary>
    public async Task ExportSelectionToFileAsync(string filename, int scale, IProgress<ProgressChangedEventArgs>? progress = null)
    {
        using var operation = _wvm.BeginWorldOperation("Export selection", mutation: false);
        if (operation == null) return;
        if (_wvm.CurrentWorld == null) return;

        var area = _wvm.Selection.SelectionArea;
        if (area.Width <= 0 || area.Height <= 0) return;

        if (scale == 1)
        {
            await Export.PngExporter.ExportPixelMapAsync(filename, area,
                _wvm.CurrentWorld, _backgroundColor,
                _wvm.ShowWalls, _wvm.ShowTiles, _wvm.ShowLiquid,
                _wvm.ShowRedWires, _wvm.ShowBlueWires, _wvm.ShowGreenWires, _wvm.ShowYellowWires,
                progress);
        }
        else
        {
            var savedScroll = _scrollPosition;
            var savedZoom = _zoom;
            _isExporting = true;
            try
            {
                await Export.PngExporter.ExportTexturedAsync(filename, area, scale, _backgroundColor,
                    RenderExportChunk, progress);
            }
            finally
            {
                _scrollPosition = savedScroll;
                _zoom = savedZoom;
                _exportViewSize = null;
                _isExporting = false;
            }
        }
    }

    /// <summary>
    /// Renders a world-space chunk to RGBA pixels for export.
    /// Used as a callback by PngExporter and LeafletTileExporter.
    /// </summary>
    private Color[] RenderExportChunk(int worldX, int worldY, int pixelW, int pixelH, int scale)
    {
        var gd = xnaViewport.GraphicsService.GraphicsDevice;
        _scrollPosition = new Vector2(-worldX, -worldY);
        _zoom = scale;
        _exportViewSize = new Size(pixelW, pixelH);

        using var rt = new RenderTarget2D(gd, pixelW, pixelH, false, SurfaceFormat.Color, DepthFormat.None);
        gd.SetRenderTarget(rt);
        gd.Clear(_backgroundColor);
        RenderExportLayers();
        gd.SetRenderTarget(null);

        var data = new Color[pixelW * pixelH];
        rt.GetData(data);
        return data;
    }

    /// <summary>
    /// Renders world layers for export — same draw order as Render() but without
    /// filter overlays, selection rectangles, or other UI elements.
    /// Always uses texture mode when textures are loaded (regardless of zoom threshold).
    /// Parallax backgrounds (surface/underworld) are skipped because they are screen-space
    /// effects that can't tile correctly across chunked world-space rendering.
    /// </summary>
    private void RenderExportLayers(bool? useTextures = null)
    {
        bool texturesAvailable = useTextures ?? (_textureDictionary != null && _textureDictionary.Valid);

        // Background and base tiles
        _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.Default, RasterizerState.CullNone);

        if (texturesAvailable)
        {
            // Draw gradient zones (world-space, tiles correctly across chunks)
            DrawBackgroundGradient();

            // Draw underground tile backgrounds (world-space tiling, works correctly)
            // Note: DrawTileBackgrounds() also calls DrawSurfaceBackground() and
            // DrawUnderworldBackground() which use screen-space parallax. Skip those
            // during export by drawing only the tile-level backgrounds directly.
            DrawExportTileBackgrounds();
        }
        else
        {
            DrawPixelTiles();
        }
        _spriteBatch.End();

        if (!texturesAvailable) return;

        // Walls
        if (_wvm.ShowWalls)
        {
            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.Default, RasterizerState.CullNone);
            DrawTileWalls();
            _spriteBatch.End();

            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.Default, RasterizerState.CullNone, _textureDictionary?.InvertEffect);
            DrawTileWalls(true);
            _spriteBatch.End();
        }

        // Tiles
        if (_wvm.ShowTiles)
        {
            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.Default, RasterizerState.CullNone);
            DrawTileTextures();
            _spriteBatch.End();

            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.Default, RasterizerState.CullNone, _textureDictionary?.InvertEffect);
            DrawTileTextures(true);
            _spriteBatch.End();

            if (_wvm.ShowGlowMasks)
            {
                _spriteBatch.Begin(SpriteSortMode.Deferred, AdditiveGlowBlend, SamplerState.PointClamp,
                    DepthStencilState.Default, RasterizerState.CullNone);
                DrawTileGlowMasks();
                _spriteBatch.End();
            }
        }

        // Wires, liquids, entities
        if (_wvm.ShowTiles || _wvm.ShowBlueWires || _wvm.ShowRedWires ||
            _wvm.ShowGreenWires || _wvm.ShowYellowWires || _wvm.ShowLiquid)
        {
            _spriteBatch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.Default, RasterizerState.CullNone);

            if (_wvm.ShowBlueWires || _wvm.ShowRedWires || _wvm.ShowGreenWires || _wvm.ShowYellowWires)
                DrawTileWires();

            if (_wvm.ShowLiquid)
                DrawTileLiquid();

            if (_wvm.ShowTiles)
                DrawTileEntities();

            _spriteBatch.End();
        }
    }

    internal byte[]? CaptureMapRegion(RectangleInt32 region, int scale)
    {
        byte[]? image = null;
        return xnaViewport.RunGraphicsWork(() => image = CaptureMapRegionCore(region, scale)) ? image : null;
    }

    private byte[]? CaptureMapRegionCore(RectangleInt32 region, int scale)
    {
        var device = xnaViewport.GraphicsService?.GraphicsDevice;
        if (_spriteBatch == null || device == null || device.GraphicsDeviceStatus != GraphicsDeviceStatus.Normal ||
            _textureDictionary == null || _wvm.PixelMap == null)
            return null;

        int width = region.Width * scale;
        int height = region.Height * scale;
        var savedTargets = device.GetRenderTargets();
        var savedViewport = device.Viewport;
        var savedScroll = _scrollPosition;
        var savedZoom = _zoom;
        var savedViewSize = _exportViewSize;
        var savedBatch = _spriteBatch;

        using var target = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None);
        using var captureBatch = new SpriteBatch(device);
        try
        {
            _scrollPosition = new Vector2(-region.X, -region.Y);
            _zoom = scale;
            _exportViewSize = new Size(width, height);
            _spriteBatch = captureBatch;
            device.SetRenderTarget(target);
            device.Clear(_backgroundColor);

            bool useTextures = _wvm.ShowTextures && _textureDictionary.Valid && AreTexturesVisible();
            if (!useTextures)
                GenPixelTiles(new GraphicsDeviceEventArgs(device));
            RenderExportLayers(useTextures);

            _spriteBatch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            if (_wvm.ShowGrid) DrawGrid();
            if (_wvm.ShowWorldBorder) DrawWorldBorder();
            if (_wvm.ShowPoints) DrawPoints();
            if (_wvm.ShowNbtOverlay) DrawNbtOverlay();
            _spriteBatch.End();
        }
        finally
        {
            _spriteBatch = savedBatch;
            _scrollPosition = savedScroll;
            _zoom = savedZoom;
            _exportViewSize = savedViewSize;
            device.SetRenderTargets(savedTargets);
            device.Viewport = savedViewport;
        }

        using var png = new MemoryStream();
        target.SaveAsPng(png, width, height);
        return png.ToArray();
    }

    /// <summary>
    /// Draws underground tile backgrounds for export — same as DrawTileBackgrounds() but
    /// without the parallax surface/underworld layers that don't tile across chunks.
    /// </summary>
    private void DrawExportTileBackgrounds()
    {
        if (!_wvm.ShowBackgrounds) return;

        Rectangle visibleBounds = GetViewingArea();

        for (int y = visibleBounds.Top - 1; y < visibleBounds.Bottom + 2; y++)
        {
            for (int x = visibleBounds.Left - 1; x < visibleBounds.Right + 2; x++)
            {
                if (x < 0 || y < 0 ||
                    x >= _wvm.CurrentWorld.TilesWide ||
                    y >= _wvm.CurrentWorld.TilesHigh)
                    continue;

                if (y < _wvm.CurrentWorld.GroundLevel) continue;

                if (y >= 80)
                {
                    int hellback = _wvm.CurrentWorld.HellBackStyle;
                    int backX = 0;
                    if (x <= _wvm.CurrentWorld.CaveBackX0)
                        backX = _wvm.CurrentWorld.CaveBackStyle0;
                    else if (x > _wvm.CurrentWorld.CaveBackX0 && x <= _wvm.CurrentWorld.CaveBackX1)
                        backX = _wvm.CurrentWorld.CaveBackStyle1;
                    else if (x > _wvm.CurrentWorld.CaveBackX1 && x <= _wvm.CurrentWorld.CaveBackX2)
                        backX = _wvm.CurrentWorld.CaveBackStyle2;
                    else if (x > _wvm.CurrentWorld.CaveBackX2)
                        backX = _wvm.CurrentWorld.CaveBackStyle3;
                    backX = Math.Clamp(backX, 0, 7);
                    var source = new Rectangle(0, 0, 16, 16);
                    var backTex = _textureDictionary.GetBackground(0);

                    if (y == _wvm.CurrentWorld.GroundLevel)
                    {
                        backTex = _textureDictionary.GetBackground(backstyle[backX, 0]);
                        source.X += (x % 8) * 16;
                    }
                    else if (y > _wvm.CurrentWorld.GroundLevel && y < _wvm.CurrentWorld.RockLevel)
                    {
                        backTex = _textureDictionary.GetBackground(backstyle[backX, 1]);
                        source.X += (x % 8) * 16;
                        source.Y += ((y - 1 - (int)_wvm.CurrentWorld.GroundLevel) % 6) * 16;
                    }
                    else if (y == _wvm.CurrentWorld.RockLevel)
                    {
                        backTex = _textureDictionary.GetBackground(backstyle[backX, 2]);
                        source.X += (x % 8) * 16;
                    }
                    else if (y > _wvm.CurrentWorld.RockLevel && y < (_wvm.CurrentWorld.TilesHigh - 327))
                    {
                        backTex = _textureDictionary.GetBackground(backstyle[backX, 3]);
                        source.X += (x % 8) * 16;
                        source.Y += ((y - 1 - (int)_wvm.CurrentWorld.RockLevel) % 6) * 16;
                    }
                    else if (y == (_wvm.CurrentWorld.TilesHigh - 327))
                    {
                        backTex = _textureDictionary.GetBackground(backstyle[backX, 4] + hellback);
                        source.X += (x % 8) * 16;
                    }
                    else if (y > (_wvm.CurrentWorld.TilesHigh - 327) && y < (_wvm.CurrentWorld.TilesHigh - 200))
                    {
                        backTex = _textureDictionary.GetBackground(backstyle[backX, 5] + hellback);
                        source.X += (x % 8) * 16;
                        source.Y += ((y - 1 - (int)_wvm.CurrentWorld.TilesHigh + 327) % 18) * 16;
                    }
                    else if (y == (_wvm.CurrentWorld.TilesHigh - 200))
                    {
                        backTex = _textureDictionary.GetBackground(backstyle[backX, 6] + hellback);
                        source.X += (x % 8) * 16;
                    }
                    else
                    {
                        continue;
                    }

                    var dest = new Rectangle(1 + (int)((_scrollPosition.X + x) * _zoom), 1 + (int)((_scrollPosition.Y + y) * _zoom), (int)_zoom, (int)_zoom);
                    _spriteBatch.Draw(backTex, dest, source, Color.White, 0f, default, SpriteEffects.None, LayerTileBackgroundTextures);
                }
            }
        }
    }

    /// <summary>
    /// Exports map tiles to a folder for Leaflet viewing.
    /// Delegates to <see cref="Export.LeafletTileExporter"/>.
    /// </summary>
    public async Task<bool> ExportTilesToFolderAsync(string outputDir, RectangleInt32 area, IProgress<ProgressChangedEventArgs>? progress = null)
    {
        if (xnaViewport.HasGraphicsFailure)
        {
            progress?.Report(new ProgressChangedEventArgs(0, GraphicsFailureMessage));
            return false;
        }

        using var operation = _wvm.BeginWorldOperation("Export map tiles", mutation: false);
        if (operation == null || _wvm.CurrentWorld == null || area.Width <= 0 || area.Height <= 0)
            return false;

        var worldName = _wvm.CurrentWorld?.Title ?? "Terraria World";
        var pixelMap = new Export.LeafletTileExporter.PixelMapState(
            _wvm.CurrentWorld!, _backgroundColor,
            _wvm.ShowWalls, _wvm.ShowTiles, _wvm.ShowLiquid,
            _wvm.ShowRedWires, _wvm.ShowBlueWires, _wvm.ShowGreenWires, _wvm.ShowYellowWires);

        _isExporting = true;
        _exportOverallPercent = 0;
        _exportLayerPercent = 0;
        _exportCts = CancellationTokenSource.CreateLinkedTokenSource(_wvm.WorldOperations.ActiveCancellation);

        // Wrap progress to update on-map overlay
        var overlayProgress = new Progress<ProgressChangedEventArgs>(e =>
        {
            _exportOverallPercent = e.ProgressPercentage / 100f;
            _exportOverallText = e.UserState as string ?? "";
            progress?.Report(e);
        });

        try
        {
            await Export.LeafletTileExporter.ExportAsync(
                outputDir, area, worldName,
                pixelMap, ExportTexturedTilesToFolder, overlayProgress,
                layerProgress: p => _exportLayerPercent = p,
                cancellationToken: _exportCts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            progress?.Report(new ProgressChangedEventArgs(0,
                xnaViewport.HasGraphicsFailure ? GraphicsFailureMessage : Properties.Language.export_tiles_cancelled));
            return false;
        }
        catch (Exception ex) when (GraphicsDeviceControl.FindDeviceLoss(ex) is int code)
        {
            xnaViewport.StopForDeviceLoss(code, ex);
            progress?.Report(new ProgressChangedEventArgs(0, GraphicsFailureMessage));
            return false;
        }
        finally
        {
            _isExporting = false;
            _exportCts.Dispose();
            _exportCts = null;
        }
    }

    /// <summary>
    /// Renders textured tiles for a single zoom level. Called by LeafletTileExporter
    /// on the UI thread (requires XNA graphics device access).
    /// </summary>
    private async Task<int> ExportTexturedTilesToFolder(
        string outputDir, RectangleInt32 area, int tileSize,
        int leafletZoom, int scale,
        IProgress<ProgressChangedEventArgs>? progress,
        int tilesCompleted, int totalTiles)
    {
        var gd = xnaViewport.GraphicsService.GraphicsDevice;

        int outW = area.Width * scale;
        int outH = area.Height * scale;
        int tilesX = (outW + tileSize - 1) / tileSize;
        int tilesY = (outH + tileSize - 1) / tileSize;
        int layerTotalTiles = tilesX * tilesY;
        int layerTilesCompleted = 0;

        string zoomDir = Path.Combine(outputDir, "tiles", leafletZoom.ToString());
        Directory.CreateDirectory(zoomDir);

        var savedScroll = _scrollPosition;
        var savedZoom = _zoom;

        var pixelData = new Color[tileSize * tileSize];
        int rowStride = 1 + tileSize * 4;
        var rawImageData = new byte[tileSize * rowStride];

        // Reuse a single RenderTarget2D across all tiles to avoid GPU resource exhaustion
        var rt = new RenderTarget2D(gd, tileSize, tileSize, false, SurfaceFormat.Color, DepthFormat.None);

        try
        {
            for (int ty = 0; ty < tilesY; ty++)
            {
                for (int tx = 0; tx < tilesX; tx++)
                {
                    _exportCts?.Token.ThrowIfCancellationRequested();

                    int pixelX0 = tx * tileSize;
                    int pixelY0 = ty * tileSize;

                    float worldTileX = (float)pixelX0 / scale;
                    float worldTileY = (float)pixelY0 / scale;

                    _scrollPosition = new Vector2(-(area.Left + worldTileX), -(area.Top + worldTileY));
                    _zoom = scale;
                    _exportViewSize = new Size(tileSize, tileSize);

                    gd.SetRenderTarget(rt);
                    gd.Clear(Color.Transparent);

                    RenderExportLayers();

                    gd.SetRenderTarget(null);
                    rt.GetData(pixelData);

                    int tilePxW = Math.Min(tileSize, outW - pixelX0);
                    int tilePxH = Math.Min(tileSize, outH - pixelY0);

                    // Build raw PNG image data (filter byte + RGBA per row)
                    Array.Clear(rawImageData, 0, rawImageData.Length);
                    for (int row = 0; row < tileSize; row++)
                    {
                        if (row < tilePxH)
                        {
                            int rawOffset = row * rowStride + 1; // skip filter byte
                            int srcOffset = row * tileSize;
                            int limit = Math.Min(tilePxW, tileSize);
                            for (int col = 0; col < limit; col++)
                            {
                                var c = pixelData[srcOffset + col];
                                int d = rawOffset + col * 4;
                                rawImageData[d] = c.R;
                                rawImageData[d + 1] = c.G;
                                rawImageData[d + 2] = c.B;
                                rawImageData[d + 3] = c.A;
                            }
                        }
                    }

                    Png.PngWriter.WriteFilteredRgba(Path.Combine(zoomDir, $"{tx}_{ty}.png"), tileSize, tileSize, rawImageData);

                    tilesCompleted++;
                    layerTilesCompleted++;
                    _exportLayerPercent = layerTotalTiles > 0 ? (float)layerTilesCompleted / layerTotalTiles : 0;

                    if (tilesCompleted % 5 == 0)
                    {
                        progress?.Report(new ProgressChangedEventArgs(
                            tilesCompleted * 99 / totalTiles,
                            string.Format(
                                Properties.Language.export_tiles_progress ?? "Exporting tiles: zoom {0}, tile {1}/{2}...",
                                leafletZoom, tilesCompleted, totalTiles)));

                        // Yield to the UI thread so progress updates can render
                        await Task.Delay(1);
                    }
                }
            }
        }
        finally
        {
            gd.SetRenderTarget(null);
            rt.Dispose();
            _scrollPosition = savedScroll;
            _zoom = savedZoom;
            _exportViewSize = null;
        }

        return tilesCompleted;
    }

    #endregion



}
