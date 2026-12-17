using System.IO;
using Shouldly;
using TEdit.Geometry;

namespace TEdit.Terraria.Tests;

/// <summary>Loads every test world, edits it, saves it and checks the reloaded file.</summary>
public class WorldEditRoundTripTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "WorldFiles");

    public static IEnumerable<string> Worlds() => WorldSaveBytesTests.FindWorlds(Fixtures);

    [Test]
    [MethodDataSource(nameof(Worlds))]
    public async Task EditedWorld_ReloadsWithTheSameContent(string name)
    {
        var folder = Directory.CreateTempSubdirectory("tedit-edit-").FullName;
        try
        {
            string file = Path.Combine(folder, Path.GetFileName(name));
            File.Copy(Path.Combine(Fixtures, name), file);
            string sidecar = Path.ChangeExtension(Path.Combine(Fixtures, name), ".twld");
            if (File.Exists(sidecar)) File.Copy(sidecar, Path.ChangeExtension(file, ".twld"));

            var (world, error) = World.LoadWorld(file);
            error.ShouldBeNull();
            uint version = world.Version;
            var edits = Edits(world).ToArray();
            var places = EmptyPlaces(world, edits.Length);
            for (int i = 0; i < edits.Length; i++) world.Tiles[places[i].X, places[i].Y] = edits[i];
            var removed = RemoveBlock(world);
            var chest = world.Chests.FirstOrDefault();
            if (chest != null)
            {
                chest.Items[0].NetId = 8;
                chest.Items[0].StackSize = 5;
            }
            var sign = world.Signs.FirstOrDefault();
            if (sign != null) sign.Text = "Edited";

            // Twice: the second save starts from the state that the first one leaves.
            for (int pass = 1; pass <= 2; pass++)
            {
                await World.SaveAsync(world, file, versionOverride: world.IsV0 ? -38 : 0);
                var (reloaded, reloadError) = World.LoadWorld(file);
                reloadError.ShouldBeNull();

                reloaded.Version.ShouldBe(version);
                reloaded.Title.ShouldBe(world.Title);
                for (int i = 0; i < edits.Length; i++)
                    Describe(reloaded.Tiles[places[i].X, places[i].Y]).ShouldBe(Describe(edits[i]), $"edit {i}, save {pass}");
                reloaded.Tiles[removed.X, removed.Y].IsActive.ShouldBeFalse();
                WorldAssert.SameTiles(world, reloaded);

                reloaded.Chests.Count.ShouldBe(world.Chests.Count);
                reloaded.Signs.Count.ShouldBe(world.Signs.Count);
                reloaded.NPCs.Count.ShouldBe(world.NPCs.Count);
                reloaded.TileEntities.Count.ShouldBe(world.TileEntities.Count);
                if (chest != null)
                {
                    var item = reloaded.Chests.Single(c => c.X == chest.X && c.Y == chest.Y).Items[0];
                    item.NetId.ShouldBe(8);
                    item.StackSize.ShouldBe(5);
                }
                if (sign != null) reloaded.Signs.Single(s => s.X == sign.X && s.Y == sign.Y).Text.ShouldBe("Edited");
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // Only what the format can store.
    private static IEnumerable<Tile> Edits(World world)
    {
        uint version = world.IsV0 ? 0 : world.Version;
        // Versions 1 to 87 load blocks that have no frame with -1.
        short noFrame = (short)(version is > 0 and < 88 ? -1 : 0);
        var stone = new Tile { IsActive = true, Type = 1, U = noFrame, V = noFrame };
        yield return stone;
        yield return stone with { Type = 0 };
        yield return new Tile { Wall = 4 };
        yield return new Tile { LiquidAmount = 200, LiquidType = LiquidType.Water };
        yield return stone with { Wall = 4, LiquidAmount = 128, LiquidType = LiquidType.Lava };
        if (version >= 33) yield return new Tile { WireRed = true };
        // Early Windows Phone worlds have no paint, shapes or actuators.
        bool basic = world.IsWinPhone && version < 58;
        if (version >= 42 && !basic) yield return stone with { Actuator = true, InActive = true };
        if (version >= 43)
        {
            yield return new Tile { WireGreen = true };
            yield return new Tile { WireBlue = true };
            yield return stone with { WireRed = true, WireGreen = true, WireBlue = true };
        }
        if (version >= 48 && !basic) yield return stone with { TileColor = 5, Wall = 4, WallColor = 7 };
        if (version >= 49 && !basic)
            foreach (var style in Enum.GetValues<BrickStyle>()) yield return stone with { BrickStyle = style };
        if (version >= 51) yield return new Tile { LiquidAmount = 255, LiquidType = LiquidType.Honey };
        if (version >= 194)
        {
            yield return new Tile { WireYellow = true };
            yield return new Tile { IsActive = true, Type = 367 };
        }
        if (version >= 248) yield return new Tile { Wall = 300 };
        if (version >= 269)
        {
            yield return new Tile { LiquidAmount = 90, LiquidType = LiquidType.Shimmer };
            yield return stone with { InvisibleBlock = true };
            yield return stone with { FullBrightBlock = true };
            yield return new Tile { Wall = 4, InvisibleWall = true };
            yield return new Tile { Wall = 4, FullBrightWall = true };
            yield return new Tile
            {
                IsActive = true, Type = 367, Wall = 300, TileColor = 30, WallColor = 29, BrickStyle = BrickStyle.HalfBrick,
                LiquidAmount = 17, LiquidType = LiquidType.Shimmer, Actuator = true, InActive = true,
                WireRed = true, WireGreen = true, WireBlue = true, WireYellow = true,
                InvisibleBlock = true, InvisibleWall = true, FullBrightBlock = true, FullBrightWall = true
            };
        }
    }

    private static List<Vector2Int32> EmptyPlaces(World world, int count)
    {
        // Saving clears slopes from the outer 20 tiles.
        var places = new List<Vector2Int32>();
        for (int y = 30; y < world.TilesHigh - 30; y++)
            for (int x = 30; x < world.TilesWide - 30; x += 7)
            {
                if (!world.Tiles[x, y].IsEmpty) continue;
                places.Add(new Vector2Int32(x, y));
                if (places.Count == count) return places;
            }
        throw new InvalidOperationException("The world has too few empty tiles.");
    }

    private static Vector2Int32 RemoveBlock(World world)
    {
        for (int y = world.TilesHigh - 30; y >= 30; y--)
            for (int x = 30; x < world.TilesWide - 30; x++)
                if (world.Tiles[x, y] is { IsActive: true } tile && !WorldConfiguration.GetTileProperties(tile.Type).IsFramed)
                {
                    world.Tiles[x, y].ClearTile();
                    return new Vector2Int32(x, y);
                }
        throw new InvalidOperationException("The world has no plain blocks.");
    }

    private static string Describe(Tile t) => WorldAssert.Describe(t);
}

internal static class WorldAssert
{
    public static void SameTiles(World expected, World actual)
    {
        actual.TilesWide.ShouldBe(expected.TilesWide);
        actual.TilesHigh.ShouldBe(expected.TilesHigh);
        for (int x = 0; x < expected.TilesWide; x++)
            for (int y = 0; y < expected.TilesHigh; y++)
                if (!expected.Tiles[x, y].Equals(actual.Tiles[x, y]))
                    Describe(actual.Tiles[x, y]).ShouldBe(Describe(expected.Tiles[x, y]), $"tile {x}, {y}");
    }

    // Reads each member, so it does not depend on Tile.Equals.
    public static string Describe(Tile t) =>
        $"active={t.IsActive} type={t.Type} uv={t.U},{t.V} wall={t.Wall} paint={t.TileColor},{t.WallColor} " +
        $"liquid={t.LiquidType} {t.LiquidAmount} shape={t.BrickStyle} actuator={t.Actuator},{t.InActive} " +
        $"wires={t.WireRed},{t.WireGreen},{t.WireBlue},{t.WireYellow} " +
        $"coating={t.InvisibleBlock},{t.InvisibleWall},{t.FullBrightBlock},{t.FullBrightWall}";
}
