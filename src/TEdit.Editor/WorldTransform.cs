#nullable enable
using System;
using System.IO;
using TEdit.Geometry;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit.Editor;

/// <summary>Build a detached world for the desktop Crop and Expand commands.</summary>
public static class WorldTransform
{
    public const int MaxWidth = 8400;
    public const int MaxHeight = 2400;

    // These formats have additional position-dependent data outside the standard world sections.
    public static bool CanResize(World world) => !world.IsWinPhone && !world.IsTModLoader && world.TwldData == null;

    public static World Expand(World source, int width, int height, IProgress<int>? progress = null)
    {
        if (width < source.TilesWide || width > Math.Max(MaxWidth, source.TilesWide))
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height < source.TilesHigh || height > Math.Max(MaxHeight, source.TilesHigh))
            throw new ArgumentOutOfRangeException(nameof(height));
        var area = new RectangleInt32(0, 0, source.TilesWide, source.TilesHigh);
        return Transform(source, area, width, height, progress);
    }

    public static World Crop(World source, RectangleInt32 selection, bool addBorders, IProgress<int>? progress = null)
    {
        // Terraria's off-screen margins are 41 tiles on the left/top and 42 on the right/bottom.
        int margin = addBorders ? 41 + 42 : 0;
        return Transform(source, selection, checked(selection.Width + margin), checked(selection.Height + margin), progress);
    }

    private static World Transform(World source, RectangleInt32 area, int width, int height, IProgress<int>? progress)
    {
        if (!CanResize(source)) throw new NotSupportedException();
        if (area.Width <= 0 || area.Height <= 0 || area.Left < 0 || area.Top < 0 ||
            area.Left > source.TilesWide - area.Width || area.Top > source.TilesHigh - area.Height)
            throw new ArgumentOutOfRangeException(nameof(area));

        var world = CopyHeader(source);
        world.CreationTime = world.LastPlayed = DateTime.Now.ToBinary();
        world.TilesWide = width;
        world.TilesHigh = height;
        world.RightWorld = width * 16;
        world.BottomWorld = height * 16;

        int left = (width - area.Width) / 2;
        int top = (height - area.Height) / 2;
        int dx = left - area.Left;
        int dy = top - area.Top;
        var offset = new Vector2Int32(dx, dy);

        double ground = source.GroundLevel + dy;
        double rock = source.RockLevel + dy;
        world.GroundLevel = ground < 0 || ground >= height ? Math.Min(350, height) : ground;
        world.RockLevel = rock < 0 || rock >= height ? Math.Min(480, height) : rock;
        world.SafeGroundLayers = source.SafeGroundLayers;
        int fallbackY = (int)world.GroundLevel;
        int ShiftX(int x) => x >= area.Left && x < area.Right ? x + dx : width / 2;
        int ShiftY(int y, int fallback) => y >= area.Top && y < area.Bottom ? y + dy : fallback;
        world.SpawnX = ShiftX(source.SpawnX);
        world.SpawnY = ShiftY(source.SpawnY, fallbackY / 2);
        world.DungeonX = ShiftX(source.DungeonX);
        world.DungeonY = ShiftY(source.DungeonY, fallbackY / 4);
        foreach (var point in world.TeamSpawns)
        {
            point.X = ShiftX(point.X);
            point.Y = ShiftY(point.Y, world.SpawnY);
        }
        if (source.InvasionX > 0) world.InvasionX = Math.Clamp(source.InvasionX + dx, 0, width - 1);

        // Region setters enforce an increasing sequence. Reset lower bounds before assigning right to left.
        int Boundary(int x) => Math.Clamp(x + dx, 0, width);
        world.TreeX0 = 0;
        world.TreeX1 = 0;
        world.TreeX2 = Boundary(source.TreeX2);
        world.TreeX1 = Boundary(source.TreeX1);
        world.TreeX0 = Boundary(source.TreeX0);
        world.CaveBackX0 = 0;
        world.CaveBackX1 = 0;
        world.CaveBackX2 = Boundary(source.CaveBackX2);
        world.CaveBackX1 = Boundary(source.CaveBackX1);
        world.CaveBackX0 = Boundary(source.CaveBackX0);

        world.Tiles = new Tile[width, height];
        int lastPercent = -1;
        for (int x = 0; x < area.Width; x++)
        {
            // Tiles are value types. Each column occupies a contiguous range in the rectangular array.
            Array.Copy(source.Tiles, (area.Left + x) * source.TilesHigh + area.Top,
                world.Tiles, (left + x) * height + top, area.Height);
            int percent = (x + 1) * 100 / area.Width;
            if (percent == lastPercent) continue;
            lastPercent = percent;
            progress?.Report(percent);
        }

        foreach (var item in source.Chests)
        {
            if (!area.Contains(item.X, item.Y)) continue;
            var chest = item.Copy();
            chest.X += dx;
            chest.Y += dy;
            world.Chests.Add(chest);
        }
        foreach (var item in source.Signs)
        {
            if (area.Contains(item.X, item.Y))
                world.Signs.Add(new Sign(item.X + dx, item.Y + dy, item.Text) { Name = item.Name });
        }
        foreach (var item in source.TileEntities)
        {
            if (!area.Contains(item.PosX, item.PosY)) continue;
            var entity = item.Copy();
            entity.Id = item.Id;
            entity.PosX = checked((short)(item.PosX + dx));
            entity.PosY = checked((short)(item.PosY + dy));
            world.TileEntities.Add(entity);
        }
        foreach (var plate in source.PressurePlates)
        {
            if (area.Contains(plate.PosX, plate.PosY))
                world.PressurePlates.Add(new PressurePlate { PosX = plate.PosX + dx, PosY = plate.PosY + dy });
        }
        foreach (var room in source.PlayerRooms)
        {
            if (area.Contains(room.Home))
                world.PlayerRooms.Add(new TownManager { NpcId = room.NpcId, Home = room.Home + offset });
        }

        // Home coordinates are tiles, while actual NPC and mob positions use pixels.
        foreach (var npc in source.NPCs)
        {
            var copy = CopyNpc(npc);
            if (npc.Home is { } home && area.Contains(home.X, home.Y))
                copy.Home = home.ToVector2Int32() + offset;
            else if (npc.Name == "Old Man")
                copy.Home = new Vector2Int32(world.DungeonX, world.DungeonY);
            else
            {
                copy.Home = new Vector2Int32(world.SpawnX, world.SpawnY);
                copy.IsHomeless = true;
            }
            copy.Position = ShiftPosition(npc) ?? new Vector2FloatObservable(copy.Home.X * 16, copy.Home.Y * 16);
            world.NPCs.Add(copy);
        }
        foreach (var mob in source.Mobs)
        {
            if (ShiftPosition(mob) is not { } position) continue;
            var copy = CopyNpc(mob);
            copy.Position = position;
            copy.Home = new Vector2Int32((int)(position.X / 16), (int)(position.Y / 16));
            world.Mobs.Add(copy);
        }
        return world;

        Vector2FloatObservable? ShiftPosition(NPC npc) => npc.Position is { } p && area.Contains(p.X / 16, p.Y / 16)
            ? new Vector2FloatObservable(p.X + dx * 16, p.Y + dy * 16)
            : null;
    }

    private static NPC CopyNpc(NPC source) => new()
    {
        SpriteId = source.SpriteId, Name = source.Name, DisplayName = source.DisplayName,
        IsHomeless = source.IsHomeless, HomelessDespawn = source.HomelessDespawn,
        TownNpcVariationIndex = source.TownNpcVariationIndex
    };

    private static World CopyHeader(World source)
    {
        // SaveV2 validates and modifies the live world. Use the shared header codec directly and
        // copy tile/object data separately so a canceled or failed resize leaves the original intact.
        var world = new World
        {
            Version = source.Version, FileRevision = source.FileRevision, IsFavorite = source.IsFavorite,
            IsConsole = source.IsConsole, IsChinese = source.IsChinese, IsV0 = source.IsV0,
            TileFrameImportant = (bool[])source.TileFrameImportant.Clone()
        };
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int endOfHeader = World.SaveHeaderFlags(source, writer, (int)source.Version);
        source.CreativePowers.Save(writer);
        writer.Flush();
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        World.LoadHeaderFlags(reader, world, endOfHeader);
        stream.Position = endOfHeader;
        world.CreativePowers.Load(reader, source.Version);
        world.Bestiary = source.Bestiary.Copy(source.Version);
        world.WorldGUID = source.WorldGUID;
        world.Seed = source.Seed;
        world.ShimmeredTownNPCs.Clear();
        foreach (int id in source.ShimmeredTownNPCs) world.ShimmeredTownNPCs.Add(id);
        foreach (var name in source.CharacterNames) world.CharacterNames.Add(new NpcName(name.Id, name.Name));
        return world;
    }
}
