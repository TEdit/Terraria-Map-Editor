using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using TEdit.Terraria;
using TEdit.Render;
using TEdit5.ViewModels;
using TEdit5.Services;
using TEdit5.Controls.WorldRenderEngine;

namespace TEdit.View;

// The same partial class is hosted by WPF's WorldRenderXna and this DesktopGL adapter.
// DesktopGL uses physical framebuffer pixels. One world unit is one Terraria tile.
internal sealed partial class WorldRenderXna : IDisposable
{
    private sealed record Display(World CurrentWorld, LayerSettings Layers)
    {
        public bool ShowWalls => Layers.ShowWalls;
        public bool ShowTiles => Layers.ShowTiles;
        public bool ShowBackgrounds => Layers.ShowBackgrounds;
        public bool ShowCoatings => Layers.ShowCoatings;
        public bool ShowActuators => Layers.ShowActuators;
        public bool ShowLiquid => Layers.ShowLiquid;
        public bool ShowRedWires => Layers.ShowRedWires;
        public bool ShowBlueWires => Layers.ShowBlueWires;
        public bool ShowGreenWires => Layers.ShowGreenWires;
        public bool ShowYellowWires => Layers.ShowYellowWires;
        public bool ShowWireTransparency => Layers.ShowWireTransparency;
        public float BackgroundScaleZoom => Layers.BackgroundScaleZoom;
        public bool WorldBorderOverlay => Layers.WorldBorderOverlay;
        public BuffTileCache BuffTileCache { get; } = new();
        public float LightGlowIntensity => Layers.LightGlowIntensity;
    }

    private readonly Display _wvm;
    private readonly WorldTextures _textureDictionary;
    private readonly SpriteBatch _spriteBatch;
    private readonly Effect _invert;
    private readonly BlendState _glow = new()
    {
        ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One,
        AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One
    };
    private static readonly Color Translucent = new(255, 255, 255, 92);
    private float _zoom;
    private bool _buffsLoaded;
    private Vector2 _scrollPosition;
    private int LayerViewportWidth => _spriteBatch.GraphicsDevice.Viewport.Width;
    private int LayerViewportHeight => _spriteBatch.GraphicsDevice.Viewport.Height;
    private bool _exporting;
    private bool AreTexturesVisible() => _exporting || (_wvm.Layers.ShowTextures && _zoom > _wvm.Layers.TextureVisibilityZoomLevel);
    private bool _tileErrorReported;
    private void LogTileError(Exception ex)
    {
        if (_tileErrorReported) return;
        _tileErrorReported = true;
        DesktopDiagnostics.Warn("renderer.tile.failed", ex);
    }

    public WorldRenderXna(World world, WorldTextures textures, SpriteBatch batch, LayerSettings? layers = null)
    {
        _wvm = new Display(world, layers ?? new LayerSettings { TextureVisibilityZoomLevel = 0 });
        _textureDictionary = textures;
        _spriteBatch = batch;
        _invert = LoadEffect(batch.GraphicsDevice, "InvertEffect.mgfxo");
    }

    internal static Effect LoadEffect(GraphicsDevice device, string name)
    {
        using var stream = typeof(WorldRenderXna).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing DesktopGL effect {name}.");
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return new Effect(device, bytes);
    }

    private void Begin(Effect? effect = null) =>
        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone, effect);

    private Rectangle GetViewingArea()
    {
        var world = _wvm.CurrentWorld;
        int left = Math.Max(0, (int)MathF.Floor(-_scrollPosition.X));
        int top = Math.Max(0, (int)MathF.Floor(-_scrollPosition.Y));
        int right = Math.Min(world.TilesWide, (int)MathF.Ceiling(LayerViewportWidth / _zoom - _scrollPosition.X));
        int bottom = Math.Min(world.TilesHigh, (int)MathF.Ceiling(LayerViewportHeight / _zoom - _scrollPosition.Y));
        return new Rectangle(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public void DrawExport(int left, int top, int scale)
    {
        _exporting = true;
        try { Draw(left, top, scale); }
        finally { _exporting = false; }
    }

    public void SetSelectedChest(Chest? chest) =>
        _selectedChestPosition = chest == null ? new(-1, -1) : new(chest.X, chest.Y);

    public void Draw(float left, float top, float zoom)
    {
        _scrollPosition = new Vector2(-left, -top);
        _zoom = zoom;
        // Preserve submission order without flushing every sprite or relying on depth.
        // BackToFront sorts the final pass on the CPU.
        Begin();
        DrawBackgroundGradient();
        if (_exporting) DrawExportTileBackgrounds();
        else DrawTileBackgrounds();
        if (_wvm.ShowWalls)
        {
            DrawTileWalls();
            _spriteBatch.End();
            Begin(_invert);
            DrawTileWalls(true);
        }
        _spriteBatch.End();
        if (_wvm.ShowTiles)
        {
            Begin();
            DrawTileTextures();
            _spriteBatch.End();
            Begin(_invert);
            DrawTileTextures(true);
            _spriteBatch.End();
        }

        if (_wvm.ShowTiles && _wvm.Layers.ShowGlowMasks)
        {
            _spriteBatch.Begin(SpriteSortMode.Deferred, _glow, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            DrawTileGlowMasks();
            _spriteBatch.End();
        }

        _spriteBatch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend, SamplerState.PointClamp,
            DepthStencilState.None, RasterizerState.CullNone);
        if (_wvm.ShowRedWires || _wvm.ShowBlueWires || _wvm.ShowGreenWires || _wvm.ShowYellowWires)
            DrawTileWires();
        if (_wvm.ShowLiquid) DrawTileLiquid();
        if (_wvm.ShowTiles) DrawTileEntities();
        _spriteBatch.End();
    }

    // WPF's export path excludes parallax. Screen-space layers cannot span output chunks.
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

    public void Invalidate(Rectangle region)
    {
        _surfaceBiomeCache.Clear();
        if (!_buffsLoaded) return;
        var world = _wvm.CurrentWorld;
        for (int y = Math.Max(region.Top, 0); y < Math.Min(region.Bottom, world.TilesHigh); y++)
        for (int x = Math.Max(region.Left, 0); x < Math.Min(region.Right, world.TilesWide); x++)
            _wvm.BuffTileCache.UpdateTile(x, y, world.Tiles[x, y]);
    }

    public void DrawOverlays(float left, float top, float zoom, bool capture = false)
    {
        _scrollPosition = new Vector2(-left, -top);
        _zoom = zoom;
        if (!capture && _wvm.Layers.ShowBuffRadii)
        {
            if (!_buffsLoaded) _wvm.BuffTileCache.RebuildFromWorld(_wvm.CurrentWorld);
            _buffsLoaded = true;
            DrawBuffRadii();
        }
        if (_wvm.Layers.ShowWorldBorder) DrawWorldBorder();
        if (_wvm.Layers.ShowNbtOverlay) DrawNbtOverlay();
    }

    public void Dispose()
    {
        _invert.Dispose();
        _glow.Dispose();
    }
}
