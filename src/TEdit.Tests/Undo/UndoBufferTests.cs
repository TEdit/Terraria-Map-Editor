using Shouldly;
using TEdit.Terraria;
using TEdit.Geometry;
using System.IO;

namespace TEdit.Editor.Undo.Tests;

public class UndoBufferTests : IDisposable
{
    private readonly string _testDir;
    private readonly List<string> _tempFiles = new();

    public UndoBufferTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "TEditUndoTests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        foreach (var file in _tempFiles)
        {
            if (File.Exists(file))
                File.Delete(file);
        }
        if (Directory.Exists(_testDir))
            Directory.Delete(_testDir, true);
    }

    private string GetTestFileName()
    {
        var fileName = Path.Combine(_testDir, $"undo_{Guid.NewGuid()}.undo");
        _tempFiles.Add(fileName);
        return fileName;
    }

    [Test]
    public void UndoBuffer_RoundTrip_SingleTile()
    {
        // Arrange
        var fileName = GetTestFileName();
        var tile = new Tile { IsActive = true, Type = 1, Wall = 5 };
        var location = new Vector2Int32(100, 200);

        // Act - Write
        using (var buffer = new UndoBuffer(fileName, null!))
        {
            buffer.Add(location, tile);
            buffer.Close();
        }

        // Act - Read
        using var stream = new FileStream(fileName, FileMode.Open);
        using var reader = new BinaryReader(stream);
        var tiles = UndoBuffer.ReadUndoTilesFromStream(reader).ToList();

        // Assert
        tiles.ShouldHaveSingleItem();
        tiles[0].Location.X.ShouldBe(location.X);
        tiles[0].Location.Y.ShouldBe(location.Y);
        tiles[0].Tile.Equals(tile).ShouldBeTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void RepeatedCoordinatePreservesFirstStateAcrossFlush(bool flush)
    {
        var fileName = GetTestFileName();
        var first = new Tile { IsActive = true, Type = 1 };
        var world = TEdit.Tests.Scripting.TestWorldFactory.CreateSmallWorld();
        using (var buffer = new UndoBuffer(fileName, world))
        {
            buffer.Add(first, 3, 4);
            if (flush) buffer.SaveTileData();
            buffer.Add(new Tile { IsActive = true, Type = 2, Wall = 2 }, 3, 4);
            buffer.Close();
        }
        using var reader = new BinaryReader(File.OpenRead(fileName));
        var tiles = UndoBuffer.ReadUndoTilesFromStream(reader).ToList();
        tiles.ShouldHaveSingleItem();
        tiles[0].Tile.ShouldBe(first);
    }

    [Test]
    public void UndoBuffer_RoundTrip_MultipleTiles_AllUnique()
    {
        // Arrange
        var fileName = GetTestFileName();
        var testData = new List<(Vector2Int32 loc, Tile tile)>
        {
            (new Vector2Int32(0, 0), new Tile { IsActive = true, Type = 1 }),
            (new Vector2Int32(10, 20), new Tile { IsActive = true, Type = 2, Wall = 3 }),
            (new Vector2Int32(30, 40), new Tile { IsActive = false, Wall = 5 }),
        };

        // Act - Write
        using (var buffer = new UndoBuffer(fileName, null!))
        {
            foreach (var (loc, tile) in testData)
            {
                buffer.Add(loc, tile);
            }
            buffer.Close();
        }

        // Act - Read
        using var stream = new FileStream(fileName, FileMode.Open);
        using var reader = new BinaryReader(stream);
        var tiles = UndoBuffer.ReadUndoTilesFromStream(reader).ToList();

        // Assert
        tiles.Count.ShouldBe(testData.Count);
        for (int i = 0; i < testData.Count; i++)
        {
            tiles[i].Location.X.ShouldBe(testData[i].loc.X);
            tiles[i].Location.Y.ShouldBe(testData[i].loc.Y);
            tiles[i].Tile.Equals(testData[i].tile).ShouldBeTrue();
        }
    }

    [Test]
    public void UndoBuffer_RoundTrip_IdenticalTiles_Grouped()
    {
        // Arrange - Same tile at multiple locations (tests compression)
        var fileName = GetTestFileName();
        var tile = new Tile { IsActive = true, Type = 42, Wall = 7, TileColor = 3 };
        var locations = new List<Vector2Int32>
        {
            new Vector2Int32(0, 0),
            new Vector2Int32(100, 100),
            new Vector2Int32(50, 75),
            new Vector2Int32(200, 300),
        };

        // Act - Write
        using (var buffer = new UndoBuffer(fileName, null!))
        {
            foreach (var loc in locations)
            {
                buffer.Add(loc, tile);
            }
            buffer.Close();
        }

        // Act - Read
        using var stream = new FileStream(fileName, FileMode.Open);
        using var reader = new BinaryReader(stream);
        var tiles = UndoBuffer.ReadUndoTilesFromStream(reader).ToList();

        // Assert - All tiles restored
        tiles.Count.ShouldBe(locations.Count);

        // Verify all tiles have correct data
        foreach (var undoTile in tiles)
        {
            undoTile.Tile.Equals(tile).ShouldBeTrue("Tile data should match");
        }

        // Verify all locations are present (order may vary within a tile group)
        var readLocations = tiles.Select(t => t.Location).ToHashSet();
        foreach (var expectedLoc in locations)
        {
            readLocations.ShouldContain(expectedLoc);
        }
    }

    [Test]
    public void UndoBuffer_RoundTrip_MixedTiles()
    {
        // Arrange - Mix of unique and repeated tiles
        var fileName = GetTestFileName();
        var tile1 = new Tile { IsActive = true, Type = 1 };
        var tile2 = new Tile { IsActive = true, Type = 2 };
        var tile3 = new Tile { IsActive = true, Type = 3 };

        var testData = new List<(Vector2Int32 loc, Tile tile)>
        {
            (new Vector2Int32(0, 0), tile1),
            (new Vector2Int32(1, 1), tile1),  // Repeat
            (new Vector2Int32(2, 2), tile2),
            (new Vector2Int32(3, 3), tile1),  // Repeat
            (new Vector2Int32(4, 4), tile3),
            (new Vector2Int32(5, 5), tile2),  // Repeat
        };

        // Act - Write
        using (var buffer = new UndoBuffer(fileName, null!))
        {
            foreach (var (loc, tile) in testData)
            {
                buffer.Add(loc, tile);
            }
            buffer.Close();
        }

        // Act - Read
        using var stream = new FileStream(fileName, FileMode.Open);
        using var reader = new BinaryReader(stream);
        var tiles = UndoBuffer.ReadUndoTilesFromStream(reader).ToList();

        // Assert
        tiles.Count.ShouldBe(testData.Count);

        // Verify all locations and tiles are present
        var readData = tiles.ToDictionary(t => t.Location, t => t.Tile);
        foreach (var (loc, expectedTile) in testData)
        {
            readData.ContainsKey(loc).ShouldBeTrue($"Location {loc} should be present");
            readData[loc].Equals(expectedTile).ShouldBeTrue($"Tile at {loc} should match");
        }
    }

    [Test]
    public void UndoBuffer_Compression_SmallerFileSizeWithRepetition()
    {
        // Arrange
        var fileNameHighRepetition = GetTestFileName();
        var fileNameLowRepetition = GetTestFileName();
        var singleTile = new Tile { IsActive = true, Type = 1, Wall = 1, TileColor = 1 };
        const int tileCount = 1000;

        // Write high repetition file (same tile 1000 times)
        using (var buffer = new UndoBuffer(fileNameHighRepetition, null!))
        {
            for (int i = 0; i < tileCount; i++)
            {
                buffer.Add(new Vector2Int32(i, i), singleTile);
            }
            buffer.Close();
        }

        // Write low repetition file (1000 different tiles)
        using (var buffer = new UndoBuffer(fileNameLowRepetition, null!))
        {
            for (int i = 0; i < tileCount; i++)
            {
                var uniqueTile = new Tile { IsActive = true, Type = (ushort)(i % 500), Wall = (ushort)(i % 255) };
                buffer.Add(new Vector2Int32(i, i), uniqueTile);
            }
            buffer.Close();
        }

        // Assert - High repetition file should be smaller
        var highRepSize = new FileInfo(fileNameHighRepetition).Length;
        var lowRepSize = new FileInfo(fileNameLowRepetition).Length;

        (highRepSize < lowRepSize).ShouldBeTrue($"High repetition file ({highRepSize} bytes) should be smaller than low repetition file ({lowRepSize} bytes)");
    }

    [Test]
    public void UndoBuffer_EmptyBuffer_NoTiles()
    {
        // Arrange
        var fileName = GetTestFileName();

        // Act - Write empty buffer
        using (var buffer = new UndoBuffer(fileName, null!))
        {
            buffer.Close();
        }

        // Act - Read
        using var stream = new FileStream(fileName, FileMode.Open);
        using var reader = new BinaryReader(stream);
        var tiles = UndoBuffer.ReadUndoTilesFromStream(reader).ToList();

        // Assert
        tiles.ShouldBeEmpty();
    }

    [Test]
    public void UndoBuffer_TileWithAllProperties()
    {
        // Arrange - Tile with many properties set
        var fileName = GetTestFileName();
        var tile = new Tile
        {
            IsActive = true,
            Type = 19,  // Platforms - isFramed=true (U/V serialized) and isSolid=true (BrickStyle preserved)
            Wall = 45,
            TileColor = 7,
            WallColor = 3,
            LiquidAmount = 128,
            LiquidType = LiquidType.Lava,
            WireRed = true,
            WireBlue = true,
            WireGreen = false,
            WireYellow = true,
            BrickStyle = BrickStyle.SlopeTopLeft,
            Actuator = true,
            InActive = false,
            U = 18,
            V = 36,
        };
        var location = new Vector2Int32(999, 888);

        // Act - Write
        using (var buffer = new UndoBuffer(fileName, null!))
        {
            buffer.Add(location, tile);
            buffer.Close();
        }

        // Act - Read
        using var stream = new FileStream(fileName, FileMode.Open);
        using var reader = new BinaryReader(stream);
        var tiles = UndoBuffer.ReadUndoTilesFromStream(reader).ToList();

        // Assert
        tiles.ShouldHaveSingleItem();
        var readTile = tiles[0].Tile;

        readTile.IsActive.ShouldBe(tile.IsActive);
        readTile.Type.ShouldBe(tile.Type);
        readTile.Wall.ShouldBe(tile.Wall);
        readTile.TileColor.ShouldBe(tile.TileColor);
        readTile.WallColor.ShouldBe(tile.WallColor);
        readTile.LiquidAmount.ShouldBe(tile.LiquidAmount);
        readTile.LiquidType.ShouldBe(tile.LiquidType);
        readTile.WireRed.ShouldBe(tile.WireRed);
        readTile.WireBlue.ShouldBe(tile.WireBlue);
        readTile.WireGreen.ShouldBe(tile.WireGreen);
        readTile.WireYellow.ShouldBe(tile.WireYellow);
        readTile.BrickStyle.ShouldBe(tile.BrickStyle);
        readTile.Actuator.ShouldBe(tile.Actuator);
        readTile.InActive.ShouldBe(tile.InActive);
        readTile.U.ShouldBe(tile.U);
        readTile.V.ShouldBe(tile.V);
    }
}
