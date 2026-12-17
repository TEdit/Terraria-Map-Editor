using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using Shouldly;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria.IO;

namespace TEdit.Terraria.Tests;

/// <summary>
/// Hashes the bytes that each file format writes for fixed input. WorldSaveFingerprints.txt holds the
/// values from before <see cref="Tile"/> packed its flags, so a layout change that alters a file fails.
/// </summary>
internal static class WorldSaveFingerprint
{
    private static readonly int[] SchematicVersions = [60, 94, 194, 248, 279, 319];

    /// <summary>The world as it was loaded, and after edits to every tile member.</summary>
    public static IEnumerable<(string Name, string Hash)> ForWorld(string path, string folder)
    {
        string name = Path.GetFileName(path);
        foreach (bool edited in new[] { false, true })
        {
            var world = Load(path);
            if (edited) Edit(world, 60000, 12345);
            yield return (edited ? name + " edited" : name, Save(world, folder, 0));
        }
    }

    /// <summary>A small world with every combination of flags, written by every version in <paramref name="versions"/>.</summary>
    public static IEnumerable<(string Name, string Hash)> ForVersions(IEnumerable<int> versions, string folder)
    {
        var full = Synthetic(smallTiles: false);
        var small = Synthetic(smallTiles: true);
        foreach (int version in versions)
            yield return ($"version {version}", Save(FitsOldBuffer(version) ? small : full, folder, version));
    }

    public static IEnumerable<(string Name, string Hash)> ForSchematicsAndUndo(string folder)
    {
        foreach (int version in SchematicVersions)
        {
            var world = Synthetic(FitsOldBuffer(version));
            var buffer = ClipboardBuffer.GetSelectionBuffer(world, new RectangleInt32(30, 30, 200, 150));
            string file = Path.Combine(folder, "schematic.TEditSch");
            buffer.Save(file, (uint)version);
            yield return ($"schematic {version}", Hash(File.ReadAllBytes(file)));
            buffer.FlipX().Rotate().Save(file, (uint)version);
            yield return ($"schematic {version} turned", Hash(File.ReadAllBytes(file)));
        }

        var source = Synthetic(smallTiles: false);
        string undo = Path.Combine(folder, "undo");
        using (var buffer = new UndoBuffer(undo, source))
        {
            // More than one flush, with equal tiles in separate places.
            for (int x = 0; x < 200; x++)
                for (int y = 0; y < 200; y++)
                    buffer.Add(new Vector2Int32(x, y), source.Tiles[x % 90, y]);
            buffer.Remove(199, 199);
            buffer.Close();
        }
        yield return ("undo", Hash(File.ReadAllBytes(undo)));
    }

    // SerializeTileData reserves 13 bytes for a tile before version 223, which a tile using everything exceeds.
    private static bool FitsOldBuffer(int version) => version is > 87 and < 223;

    private static World Load(string path)
    {
        var (world, error) = World.LoadWorld(path);
        if (error != null) throw new InvalidDataException(path, error);
        Pin(world);
        return world;
    }

    // Older files do not hold these, so loading sets them from the clock.
    private static void Pin(World world)
    {
        world.WorldGUID = new Guid("11111111-2222-3333-4444-555555555555");
        world.CreationTime = 638000000000000000;
        world.LastPlayed = 638000000000000001;
    }

    private static string Save(World world, string folder, int version)
    {
        string path = Path.Combine(folder, "save.wld");
        string sidecar = Path.ChangeExtension(path, ".twld");
        uint original = world.Version;
        var revision = world.FileRevision;
        File.Delete(sidecar);
        World.SaveAsync(world, path, versionOverride: version).GetAwaiter().GetResult();
        world.Version = original;
        world.FileRevision = revision;

        // Compare what was compressed: another runtime may compress the same data differently.
        using var content = new MemoryStream();
        using (var file = File.OpenRead(path))
        {
            ConsoleCompressor.IsCompressed(file).ShouldBe(world.IsConsole, path);
            if (world.IsConsole)
            {
                using var data = ConsoleCompressor.DecompressStream(file);
                file.Position = sizeof(int);
                using var header = new BinaryReader(file);
                ((long)header.ReadInt32()).ShouldBe(data.Length, "The header must hold the uncompressed length.");
                data.CopyTo(content);
            }
            else
            {
                file.CopyTo(content);
            }
        }
        if (File.Exists(sidecar))
        {
            using var zip = new GZipStream(File.OpenRead(sidecar), CompressionMode.Decompress);
            zip.CopyTo(content);
        }
        return Hash(content.ToArray());
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // Random may change between runtimes.
    private static uint Next(ref uint state) => (state = state * 1664525 + 1013904223) >> 8;

    private static World Synthetic(bool smallTiles)
    {
        const int width = 420, height = 260;
        var world = new World(height, width, "Synthetic", 7)
        {
            Version = 319, WorldId = 7, SpawnX = 200, SpawnY = 60, GroundLevel = 80, RockLevel = 120,
            RightWorld = width * 16, BottomWorld = height * 16, Tiles = new Tile[width, height]
        };
        Pin(world);
        uint random = 1;
        int flags = 0;
        for (int x = 0; x < width; x++)
        for (int y = 0; y < height;)
        {
            var tile = new Tile
            {
                Type = (ushort)(Next(ref random) % 752), U = (short)Next(ref random), V = (short)Next(ref random),
                Wall = (ushort)(Next(ref random) % 2 == 0 ? 0 : Next(ref random) % 366),
                TileColor = (byte)(Next(ref random) % 32), WallColor = (byte)(Next(ref random) % 32),
                LiquidAmount = (byte)(Next(ref random) % 2 == 0 ? 0 : Next(ref random)),
                // Old files can hold values that the enums do not name.
                LiquidType = (LiquidType)(Next(ref random) % 12), BrickStyle = (BrickStyle)(Next(ref random) % 16),
                Actuator = (flags & 1) != 0, InActive = (flags & 2) != 0, IsActive = (flags & 4) != 0,
                WireBlue = (flags & 8) != 0, WireGreen = (flags & 16) != 0, WireRed = (flags & 32) != 0,
                WireYellow = (flags & 64) != 0, InvisibleBlock = (flags & 128) != 0, InvisibleWall = (flags & 256) != 0,
                FullBrightBlock = (flags & 512) != 0, FullBrightWall = (flags & 1024) != 0
            };
            flags = (flags + 1) % 2048;
            if (smallTiles)
            {
                tile.Wall %= 225;
                if (Next(ref random) % 2 == 0)
                {
                    tile.TileColor = 0;
                    tile.FullBrightBlock = false;
                    tile.LiquidAmount = 0;
                }
                else
                {
                    tile.Wall = 0;
                }
            }

            // Runs of up to 300 equal tiles, with a cache and a legacy light that must not split them.
            int run = Next(ref random) % 50 == 0 ? 300 : 1 + (int)(Next(ref random) % 4);
            for (; run > 0 && y < height; run--, y++)
            {
                tile.v0_Lit = Next(ref random) % 2 == 0;
                tile.hasLazyChecked = !tile.v0_Lit;
                tile.uvTileCache = (ushort)Next(ref random);
                world.Tiles[x, y] = tile;
            }
        }
        return world;
    }

    private static void Edit(World world, int count, uint random)
    {
        for (int i = 0; i < count; i++)
        {
            int x = (int)(Next(ref random) % world.TilesWide);
            int y = (int)(Next(ref random) % world.TilesHigh);
            uint value = Next(ref random);
            bool on = Next(ref random) % 2 == 0;
            ref Tile tile = ref world.Tiles[x, y];
            switch (Next(ref random) % 22)
            {
                case 0: tile.Actuator = on; break;
                case 1: tile.InActive = on; break;
                case 2: tile.IsActive = on; break;
                case 3: tile.WireBlue = on; break;
                case 4: tile.WireGreen = on; break;
                case 5: tile.WireRed = on; break;
                case 6: tile.WireYellow = on; break;
                case 7: tile.InvisibleBlock = on; break;
                case 8: tile.InvisibleWall = on; break;
                case 9: tile.FullBrightBlock = on; break;
                case 10: tile.FullBrightWall = on; break;
                case 11: tile.v0_Lit = on; break;
                case 12: tile.Type = (ushort)(value % 4); tile.IsActive = true; break;
                case 13: tile.Wall = (ushort)(value % 60); break;
                case 14: tile.TileColor = (byte)(value % 31); break;
                case 15: tile.WallColor = (byte)(value % 31); break;
                case 16: tile.LiquidAmount = (byte)value; tile.LiquidType = (LiquidType)(1 + value % 3); break;
                case 17: tile.BrickStyle = (BrickStyle)(value % 6); break;
                case 18: tile.ClearTile(); break;
                case 19: tile.Reset(); break;
                case 20: tile.CopyForegroundFrom(in world.Tiles[(x + 7) % world.TilesWide, y]); break;
                case 21: tile = tile with { WireRed = !tile.HasWire, LiquidAmount = 9, LiquidType = LiquidType.Water }; break;
            }
        }
    }
}
