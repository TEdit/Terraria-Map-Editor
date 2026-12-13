using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using TEdit5.Services;
using TEdit.Editor;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.TModLoader;

namespace TEdit5.Controls.WorldRenderEngine;

// Graphics-thread ownership. The editor decodes only requested sheets. --full
// populates the same cache before timing, including assets outside the viewport.
internal sealed class WorldTextures : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly ContentManager _reader = new(new GameServiceContainer());
    private string? _images;
    private int _generation = -1;
    private TwldData? _modData;
    private readonly Dictionary<(bool Wall, int Id), Texture2D> _modSheets = new();
    private readonly Dictionary<string, Texture2D> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string, int), Texture2D> _byId = new();
    private readonly Dictionary<string, string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private long _bytes;
    public Texture2D WhitePixelTexture { get; }
    public Texture2D DefaultTexture { get; }
    public Texture2D GlowHaloTexture { get; }
    public Rectangle ZeroSixteenRectangle => new(0, 0, 16, 16);
    public Texture2D Actuator => GetMisc("Actuator");
    public Texture2D Spawn { get; }
    public Texture2D Dungeon { get; }
    public Texture2D Grid { get; }
    private Texture2D? _brush;
    private Point _brushOffset;
    private bool _brushDirty = true;
    private PastePreview? _paste;
    public PastePreview Paste => _paste ??= new();
    public void ClearPaste()
    {
        _paste?.Dispose();
        _paste = null;
    }

    public void InvalidateBrush() => _brushDirty = true;

    public (Texture2D? Mask, Point Offset) BrushMask(BrushSettings settings)
    {
        if (!_brushDirty) return (_brush, _brushOffset);
        _brushDirty = false;
        _brush?.Dispose();
        _brush = null;
        var points = new List<Vector2Int32>();
        settings.StampOffsets(default, points);
        if (points.Count == 0) return (null, default);
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        foreach (var p in points)
        {
            left = Math.Min(left, p.X);
            top = Math.Min(top, p.Y);
            right = Math.Max(right, p.X);
            bottom = Math.Max(bottom, p.Y);
        }
        int width = right - left + 1, height = bottom - top + 1;
        var mask = new Color[width * height];
        foreach (var p in points) mask[(p.Y - top) * width + p.X - left] = Color.White;
        foreach (var p in settings.CachedInteriorOffsets)
            if (p.X >= left && p.X <= right && p.Y >= top && p.Y <= bottom)
                mask[(p.Y - top) * width + p.X - left] = Color.Transparent;
        _brush = new Texture2D(_device, width, height);
        _brush.SetData(mask);
        _brushOffset = new Point(left, top);
        return (_brush, _brushOffset);
    }

    public WorldTextures(GraphicsDevice device)
    {
        _device = device;
        Spawn = LoadOverlay("spawn_marker");
        Dungeon = LoadOverlay("dungeon_marker");
        Grid = LoadOverlay("grid");

        DefaultTexture = new Texture2D(device, 1, 1);
        DefaultTexture.SetData(new[] { Color.Transparent });
        WhitePixelTexture = new Texture2D(device, 1, 1);
        WhitePixelTexture.SetData(new[] { Color.White });
        GlowHaloTexture = new Texture2D(device, 64, 64);
        var pixels = new Color[64 * 64];
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            float dx = (x - 31.5f) / 31.5f, dy = (y - 31.5f) / 31.5f;
            float a = Math.Max(0f, 1f - dx * dx - dy * dy);
            pixels[y * 64 + x] = new Color(a, a, a, a);
        }
        GlowHaloTexture.SetData(pixels);
    }

    private Texture2D LoadOverlay(string name)
    {
        using var stream = typeof(WorldTextures).Assembly.GetManifestResourceStream($"TEdit.Images.Overlays.{name}.png")
            ?? throw new InvalidDataException(name);
        return Texture2D.FromStream(_device, stream);
    }

    public Texture2D Npc(int id, int variant, bool party, bool shimmer)
    {
        if (SpritePreviews.TownNpcStyle(id, variant) is { } path)
        {
            if (party || shimmer)
            {
                var special = GetMisc($"TownNPCs/{(shimmer ? "Shimmered/" : "")}{path}{(party ? "_Party" : "")}");
                if (special != DefaultTexture) return special;
            }
            var town = GetMisc($"TownNPCs/{path}");
            if (town != DefaultTexture) return town;
        }
        return ById("NPC_", id);
    }

    public void Open(string images)
    {
        _images = images;
        // Steam ships inconsistently cased names such as TIles_650.xnb.
        if (!OperatingSystem.IsWindows())
            foreach (var file in Directory.EnumerateFiles(images, "*", SearchOption.AllDirectories))
                if (file.EndsWith(".xnb", StringComparison.OrdinalIgnoreCase)) _paths[Key(file)] = file;
    }

    private string Key(string path) => Path.GetRelativePath(_images!, path)[..^4].Replace(Path.DirectorySeparatorChar, '/');

    public void Preload()
    {
        var timer = Stopwatch.StartNew();
        int loaded = 0, skipped = 0;
        using var process = Process.GetCurrentProcess();
        long before = process.WorkingSet64;
        foreach (var file in Directory.EnumerateFiles(_images!, "*.xnb", SearchOption.AllDirectories))
        {
            if (GetMisc(Key(file)) == DefaultTexture) skipped++;
            else loaded++;
        }
        if (GetTile(0) == DefaultTexture || GetWall(1) == DefaultTexture)
            throw new InvalidDataException("Missing tile or wall textures.");
        process.Refresh();
        Console.WriteLine($"Preloaded {loaded} images, {skipped} skipped, {timer.Elapsed.TotalSeconds:F2} s. " +
            $"Base RGBA {_bytes / 1048576d:F1} MiB, process working set change {(process.WorkingSet64 - before) / 1048576d:F1} MiB.");
    }

    // Called only with the viewport context current. Both dictionaries may hold
    // negative lookups from a previous source generation.
    public void Refresh(TwldData? data)
    {
        if (_generation != AppTextures.Generation)
        {
            ClearSheets();
            _generation = AppTextures.Generation;
        }
        else if (_modData != data) ClearModSheets();
        _modData = data;
    }

    public Texture2D GetMisc(string key)
    {
        if (_sheets.TryGetValue(key, out var texture)) return texture;
        if (_images == null)
        {
            using var sheet = AppTextures.Open(key);
            return _sheets[key] = sheet == null ? DefaultTexture :
                Upload(sheet.Width, sheet.Height, sheet.Pixels, sheet.ByteCount);
        }

        // --full benchmarks use only the requested installation, bypassing any fallback.
        string path = _paths.TryGetValue(key, out var actual) ? actual : Path.Combine(_images, key + ".xnb");
        if (!File.Exists(path)) return _sheets[key] = DefaultTexture;
        using var original = TextureReader.Decode(_reader, path);
        return _sheets[key] = original == null ? DefaultTexture :
            Upload(original.Width, original.Height, original.Pixels, original.ByteCount);
    }

    private Texture2D Upload(int width, int height, byte[] pixels, int size)
    {
        var texture = new Texture2D(_device, width, height);
        try { texture.SetData(pixels, 0, size); }
        catch { texture.Dispose(); throw; }
        _bytes += size;
        return texture;
    }

    private Texture2D ById(string prefix, int id)
    {
        if (_byId.TryGetValue((prefix, id), out var value)) return value;
        return _byId[(prefix, id)] = GetMisc(prefix + id);
    }

    // Virtual IDs belong to this world's .twld mapping. A same-numbered XNB is unrelated.
    public Texture2D GetTile(int id) => (uint)id < WorldConfiguration.TileCount ? ById("Tiles_", id) : GetMod(false, id);
    public Texture2D GetUnderworld(int id) => ById("Backgrounds/Underworld ", id);
    public Texture2D GetBackground(int id) => ById("Background_", id);
    public Texture2D GetWall(int id) => (uint)id < WorldConfiguration.WallCount ? ById("Wall_", id) : GetMod(true, id);
    public Texture2D GetTreeTops(int id) => ById("Tree_Tops_", id);
    public Texture2D GetTreeBranches(int id) => ById("Tree_Branches_", id);
    public Texture2D GetShroomTop(int id) => GetMisc("Shroom_Tops");
    public Texture2D GetGlowMask(int id) => ById("Glow_", id);
    public Texture2D GetLiquid(int id) => ById("Liquid_", id);
    public Texture2D GetArmorHead(int id) => ById("Armor_Head_", id);
    public Texture2D GetArmorBody(int id) => ById("Armor/Armor_", id);
    public Texture2D GetArmorFemale(int id) => ById("Armor/Armor_Female_", id);
    public Texture2D GetArmorLegs(int id) => ById("Armor_Legs_", id);
    public Texture2D GetAccWings(int id) => ById("Wings_", id);
    public Texture2D GetAccBack(int id) => ById("Acc_Back_", id);
    public Texture2D GetAccBalloon(int id) => ById("Acc_Balloon_", id);
    public Texture2D GetAccShoes(int id) => ById("Acc_Shoes_", id);
    public Texture2D GetAccWaist(int id) => ById("Acc_Waist_", id);
    public Texture2D GetAccNeck(int id) => ById("Acc_Neck_", id);
    public Texture2D GetAccFace(int id) => ById("Acc_Face_", id);
    public Texture2D GetAccShield(int id) => ById("Acc_Shield_", id);
    public Texture2D GetAccHandsOn(int id) => ById("Acc_HandsOn_", id);
    public Texture2D GetAccHandsOff(int id) => ById("Acc_HandsOff_", id);
    public Texture2D GetAccFront(int id) => ById("Acc_Front_", id);
    public Texture2D GetMoon(int id) => ById("Moon_", id);
    public Texture2D GetExtra(int id) => ById("Extra_", id);
    public Texture2D GetGore(int id) => ById("Gore_", id);
    public Texture2D GetTree(int id) => id < 0 ? GetTile(5) : ById("Tiles_5_", id);
    public Texture2D GetItem(int id) => ById("Item_", id);
    public Texture2D GetPlayerHair(int id) => ById("Player_Hair_", id + 1);
    public Texture2D GetPlayerBody(int variant, int part)
    {
        var result = GetMisc($"Player_{variant}_{part}");
        if (result != DefaultTexture || variant == 0) return result;
        return GetPlayerBody(variant switch { 5 or 6 or 7 or 9 => 4, 11 => 10, _ => 0 }, part);
    }

    private readonly Dictionary<(int Tile, int U, int V), Texture2D> _layered = new();

    public Texture2D GetLayeredPreview(int tile, int u, int v)
    {
        var key = (tile, u, v);
        if (_layered.TryGetValue(key, out var texture)) return texture;
        var rgba = SpritePreviews.LayeredPixels(tile, u, v);
        return _layered[key] = rgba == null ? DefaultTexture : Upload(48, 64, rgba, rgba.Length);
    }

    private Texture2D GetMod(bool wall, int id)
    {
        if (_modData == null || (uint)id > ushort.MaxValue) return DefaultTexture;
        if (_modSheets.TryGetValue((wall, id), out var texture)) return texture;
        using var sheet = AppTextures.OpenMod(_modData, wall, (ushort)id);
        return _modSheets[(wall, id)] = sheet == null ? DefaultTexture :
            Upload(sheet.Width, sheet.Height, sheet.Pixels, sheet.ByteCount);
    }

    private void ClearModSheets()
    {
        foreach (var texture in _modSheets.Values)
            if (texture != DefaultTexture) texture.Dispose();
        _modSheets.Clear();
    }

    private void ClearSheets()
    {
        ClearModSheets();
        foreach (var texture in _sheets.Values)
            if (texture != DefaultTexture) texture.Dispose();
        _sheets.Clear();
        foreach (var texture in _layered.Values)
            if (texture != DefaultTexture) texture.Dispose();
        _layered.Clear();
        _byId.Clear();
        _bytes = 0;
    }

    public void Dispose()
    {
        ClearPaste();
        ClearSheets();
        _reader.Dispose();
        DefaultTexture.Dispose();
        Spawn.Dispose();
        Dungeon.Dispose();
        Grid.Dispose();
        _brush?.Dispose();
        WhitePixelTexture.Dispose();
        GlowHaloTexture.Dispose();
    }
}
