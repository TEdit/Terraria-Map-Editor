/*
House generator adapted from HouseGenPlugin.cs
Copyright (c) 2021 ReconditeDeity
This source is subject to the Microsoft Public License.
See http://www.microsoft.com/opensource/licenses.mspx#Ms-PL.
All other rights reserved.

THIS CODE AND INFORMATION IS PROVIDED "AS IS" WITHOUT WARRANTY OF ANY KIND,
EITHER EXPRESSED OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND/OR FITNESS FOR A PARTICULAR PURPOSE.
*/
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TEdit.Editor.Clipboard;
using TEdit.Terraria;
using System.Text.Json.Serialization;
using TEdit.Editor.Interaction;

namespace TEdit.Editor.Edits;

public sealed record HousePart(string Name, int X, int Y, int Width, int Height);

public sealed class HouseLayout
{
    public int Count { get; init; }
    public List<HousePart> Rooms { get; init; } = [];
    public List<HousePart> Roofs { get; init; } = [];
}

public sealed record HouseTemplate(string Name, ClipboardBuffer Source, HouseLayout Layout)
{
    public override string ToString() => Name;

    public static HouseTemplate Load(string path)
    {
        var layout = JsonSerializer.Deserialize(File.ReadAllText(Path.ChangeExtension(path, ".json")),
            HouseLayoutJsonContext.Default.HouseLayout);
        if (layout?.Rooms == null || layout.Roofs == null) throw new InvalidDataException();
        return new(Path.GetFileNameWithoutExtension(path), ClipboardBuffer.Load(path) ?? throw new InvalidDataException(), layout);
    }

    public ClipboardBuffer Generate(Random random) => GenerateVariants(random).Render();

    public HouseVariants GenerateVariants(Random random, bool syncRoofs = true)
    {
        if (Layout.Count < 1 || Source.Size.Y % Layout.Count != 0 || Layout.Count > Source.Size.Y)
            throw new InvalidDataException(string.Format(EditorText.Get("plugin_housegen_json_count_error"), Name));
        int height = Source.Size.Y / Layout.Count;
        foreach (var part in Layout.Rooms.Concat(Layout.Roofs))
            if (part == null || part.X < 0 || part.Y < 0 || part.Width < 1 || part.Height < 1 ||
                part.X > Source.Size.X - part.Width || part.Y > height - part.Height)
                throw new InvalidDataException(string.Format(EditorText.Get("plugin_housegen_json_entry_error"), Name, part?.Name));
        return new HouseVariants(this, random, syncRoofs);
    }
}

public sealed class HouseVariants
{
    private readonly HouseTemplate _template;
    private readonly int[] _variants;
    public IReadOnlyList<HousePart> Parts { get; }
    public int FirstRoof => _template.Layout.Rooms.Count;
    public int VariantCount => _template.Layout.Count;
    public bool SyncRoofs { get; private set; }

    internal HouseVariants(HouseTemplate template, Random random, bool syncRoofs)
    {
        _template = template;
        Parts = [.. template.Layout.Rooms, .. template.Layout.Roofs];
        _variants = new int[Parts.Count];
        SyncRoofs = syncRoofs;
        for (int i = 0; i < Parts.Count; i++)
            _variants[i] = syncRoofs && i > FirstRoof ? _variants[FirstRoof] : random.Next(VariantCount);
    }

    public int this[int index]
    {
        get => _variants[index];
        set
        {
            if ((uint)value >= VariantCount) throw new ArgumentOutOfRangeException(nameof(value));
            _variants[index] = value;
            if (SyncRoofs && index >= FirstRoof) Array.Fill(_variants, value, FirstRoof, Parts.Count - FirstRoof);
        }
    }

    public void Synchronize(bool enabled)
    {
        SyncRoofs = enabled;
        if (enabled && FirstRoof < Parts.Count) this[FirstRoof] = _variants[FirstRoof];
    }

    // Draw rooms first and roofs last, including where zones overlap. Each
    // adjustment produces a fresh buffer independent of previous clipboard entries.
    public ClipboardBuffer Render()
    {
        var source = _template.Source;
        int height = source.Size.Y / VariantCount;
        var result = new ClipboardBuffer(new(source.Size.X, height)) { Name = _template.Name };
        for (int i = 0; i < Parts.Count; i++)
        {
            var part = Parts[i];
            for (int x = part.X; x < part.X + part.Width; x++)
                for (int y = part.Y; y < part.Y + part.Height; y++)
                    result.Tiles[x, y] = source.Tiles[x, y + height * _variants[i]];
        }
        return result;
    }
}

public enum StatueAlignment { Left, Center, Right }

public static class StatueGenerator
{
    public static ClipboardBuffer Generate(string text, int lineSpacing, int letterSpacing, int lineLength, StatueAlignment alignment)
    {
        var sheet = SpriteCatalog.CreateSheet(WorldConfiguration.TileProperties[337]);
        var size = WorldConfiguration.TileProperties[337].FrameSize.First();
        // The raw, unlocalized style name is "Text Statue: X Statue".
        var glyphs = sheet.Styles.Where(s => s.Name.Length > 13).GroupBy(s => s.Name[13])
            .ToDictionary(g => g.Key, g => g.Last().GetTiles());
        var lines = Wrap(text.ToUpperInvariant(), Math.Clamp(lineLength, 1, 400)).ToList();
        int longest = Math.Max(1, lines.Max(line => line.Length));
        int pitch = size.X + Math.Clamp(letterSpacing, 0, 50);
        int row = size.Y + Math.Clamp(lineSpacing, 0, 50);
        int width = checked(pitch * (longest - 1) + size.X);
        int height = checked(row * (lines.Count - 1) + size.Y);
        if ((long)width * height > Array.MaxLength / System.Runtime.CompilerServices.Unsafe.SizeOf<Tile>())
            throw new OverflowException();
        var result = new ClipboardBuffer(new(width, height)) { Name = EditorText.Get("plugin_textstatue_title") };
        for (int index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            int space = pitch * (longest - line.Length);
            int left = alignment switch { StatueAlignment.Center => (space + 1) / 2, StatueAlignment.Right => space, _ => 0 };
            foreach (char c in line)
            {
                if (glyphs.TryGetValue(c, out var glyph))
                    for (int x = 0; x < glyph.GetLength(0); x++)
                        for (int y = 0; y < glyph.GetLength(1); y++)
                        {
                            ref var tile = ref result.Tiles[left + x, index * row + y];
                            tile.IsActive = true;
                            tile.Type = 337;
                            tile.SetFrame(glyph[x, y].X, glyph[x, y].Y);
                        }
                left += pitch;
            }
        }
        return result;
    }

    private static IEnumerable<string> Wrap(string text, int length)
    {
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            int start = 0;
            while (line.Length - start > length)
            {
                int split = line.LastIndexOf(' ', start + length, length);
                if (split < 0) split = start + length;
                yield return line[start..split];
                start = line[split] == ' ' ? split + 1 : split;
            }
            yield return line[start..];
        }
    }
}

/// <summary>House layouts are written by hand, so reading them is lenient.</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(HouseLayout))]
internal sealed partial class HouseLayoutJsonContext : JsonSerializerContext;
