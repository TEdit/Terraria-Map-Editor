using System;
using System.Linq;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Editor;

/// <summary>World and picker operations shared by the two desktop command adapters.</summary>
public static class EditorActions
{
    public static bool MovePoint(this World world, string name, Vector2Int32 point)
    {
        if (!world.ValidTileLocation(point)) return false;
        var npc = world.NPCs.FirstOrDefault(n => n.Name == name);
        if (npc != null)
        {
            npc.Home = point;
            npc.Position = new Vector2FloatObservable(point.X * 16, point.Y * 16);
        }
        else if (string.Equals(name, "Spawn", StringComparison.OrdinalIgnoreCase))
        {
            world.SpawnX = point.X;
            world.SpawnY = point.Y;
        }
        else if (string.Equals(name, "Dungeon", StringComparison.OrdinalIgnoreCase))
        {
            world.DungeonX = point.X;
            world.DungeonY = point.Y;
        }
        else
        {
            for (int i = 0; i < World.TeamCount && i < world.TeamSpawns.Count; i++)
            {
                if (!string.Equals(name, $"Team {World.TeamNames[i]}", StringComparison.OrdinalIgnoreCase)) continue;
                world.TeamSpawns[i].X = point.X;
                world.TeamSpawns[i].Y = point.Y;
                return true;
            }
            return false;
        }
        return true;
    }

    public static bool SampleTile(this TilePicker picker, Tile tile)
    {
        bool framed = WorldConfiguration.GetTileProperties(tile.Type).IsFramed;
        if (!framed) picker.Tile = tile.IsActive ? tile.Type : -1;
        picker.Wall = tile.Wall;
        picker.WallColor = tile.WallColor;
        picker.TileColor = tile.TileColor;
        picker.LiquidType = tile.LiquidType;
        picker.BrickStyle = tile.BrickStyle;
        picker.RedWireActive = tile.WireRed;
        picker.BlueWireActive = tile.WireBlue;
        picker.GreenWireActive = tile.WireGreen;
        picker.YellowWireActive = tile.WireYellow;
        picker.Actuator = tile.Actuator;
        picker.ActuatorInActive = tile.InActive;
        picker.TileCoatingEcho = tile.InvisibleBlock;
        picker.TileCoatingIlluminant = tile.FullBrightBlock;
        picker.WallCoatingEcho = tile.InvisibleWall;
        picker.WallCoatingIlluminant = tile.FullBrightWall;
        picker.EnableTileCoating = tile.InvisibleBlock || tile.FullBrightBlock;
        picker.EnableWallCoating = tile.InvisibleWall || tile.FullBrightWall;
        picker.JunctionBoxMode = tile.Type != (int)TileType.JunctionBox ? JunctionBoxMode.None : tile.U switch
        {
            0 => JunctionBoxMode.Normal,
            18 => JunctionBoxMode.Left,
            36 => JunctionBoxMode.Right,
            _ => picker.JunctionBoxMode
        };
        picker.LiquidAmountMode = LiquidLevels.First(level => (byte)level >= tile.LiquidAmount);
        return framed;
    }

    private static readonly LiquidAmountMode[] LiquidLevels = Enum.GetValues<LiquidAmountMode>();

    public static void SampleMask(this TileMaskSettings mask, Tile tile)
    {
        if (mask.MaskPreset == MaskPreset.ExactMatch)
        {
            mask.SetFromTile(tile);
            return;
        }
        if (mask.MaskPreset == MaskPreset.Off) mask.MaskPreset = MaskPreset.Custom;
        if (!WorldConfiguration.GetTileProperties(tile.Type).IsFramed)
        {
            mask.TileMaskValue = tile.IsActive ? tile.Type : -1;
            if (mask.TileMaskMode == MaskMode.Off) mask.TileMaskMode = MaskMode.Match;
        }
        mask.WallMaskValue = tile.Wall;
        if (mask.WallMaskMode == MaskMode.Off) mask.WallMaskMode = MaskMode.Match;
    }

    public static void ClearArea(this World world, RectangleInt32 area, IUndoManager undo, Action<int, int> changed, SelectionRegion? region = null)
    {
        if (area.Width <= 0 || area.Height <= 0 || area.Left < 0 || area.Top < 0 ||
            area.Right > world.TilesWide || area.Bottom > world.TilesHigh) return;

        for (int x = area.Left; x < area.Right; x++)
        for (int y = area.Top; y < area.Bottom; y++)
        {
            if (region != null && !region.Contains(x, y)) continue;
            undo.SaveTile(world, x, y);
            world.Tiles[x, y].Reset();
            changed(x, y);
        }
        bool Included(int x, int y) => area.Contains(x, y) && (region == null || region.Contains(x, y));
        foreach (var entity in world.TileEntities.Where(t => Included(t.PosX, t.PosY)).ToList())
            world.TileEntities.Remove(entity);
        foreach (var chest in world.Chests.Where(c => Included(c.X, c.Y)).ToList())
            world.Chests.Remove(chest);
        foreach (var sign in world.Signs.Where(s => Included(s.X, s.Y)).ToList())
            world.Signs.Remove(sign);
    }
}
