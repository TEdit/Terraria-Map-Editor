using System;
using TEdit.Geometry;
using WorldTileType = TEdit.Terraria.TileType;

namespace TEdit.Terraria;

public struct Tile : IEquatable<Tile>
{
    public bool IsEmpty { get => !IsActive && Wall == 0 && !HasLiquid && !HasWire && !Actuator; }
    public bool HasWire { get => WireBlue || WireRed || WireGreen || WireYellow; }
    public bool HasLiquid { get => LiquidAmount > 0 && LiquidType != LiquidType.None; }
    public bool HasMultipleWires
    {
        get
        {
            if (WireRed && (WireGreen || WireBlue || WireYellow)) return true;
            if (WireGreen && (WireBlue || WireYellow)) return true;
            if (WireBlue && WireYellow) return true;

            return false;
        }
    }

    public bool Actuator;
    public BrickStyle BrickStyle;
    public bool InActive;
    public bool IsActive;
    public bool v0_Lit;
    public byte LiquidAmount;
    public LiquidType LiquidType;
    public byte TileColor;
    public ushort Type;
    public Int16 U;
    public Int16 V;
    public ushort Wall;
    public byte WallColor;
    public bool WireBlue;
    public bool WireGreen;
    public bool WireRed;
    public bool WireYellow;
    public bool InvisibleBlock;
    public bool InvisibleWall;
    public bool FullBrightBlock;
    public bool FullBrightWall;

    /* Heathtech */
    public ushort uvTileCache; //Caches the UV position of a tile, since it is costly to generate each frame
    /* Heathtech */
    public ushort uvWallCache; //Caches the UV position of a wall tile
    /* Heathtech */
    public byte lazyMergeId; //The ID here refers to a number that helps blocks know whether they are actually merged with a nearby tile
    /* Heathtech */
    public bool hasLazyChecked; //Whether the above check has taken place

    /// <summary>
    /// Initializes cache fields to sentinel values.
    /// Note: new Tile[,] arrays use default(Tile) which skips this constructor.
    /// </summary>
    public Tile()
    {
        uvTileCache = 0xFFFF;
        uvWallCache = 0xFFFF;
        lazyMergeId = 0xFF;
    }

    /// <summary>
    /// Resets all cache fields to their "not computed" sentinel values.
    /// Call after deserialization or when invalidating render caches.
    /// </summary>
    public void ResetCache()
    {
        uvTileCache = 0xFFFF;
        uvWallCache = 0xFFFF;
        lazyMergeId = 0xFF;
        hasLazyChecked = false;
    }

    public Vector2Short GetUV() => new Vector2Short(U, V);

    public void SetFrame(short u, short v)
    {
        U = u;
        V = v;
        if (Type != (ushort)WorldTileType.Platform || u < 0 || u % 18 != 0) return;

        // Terraria reframes platforms from their slope when the world loads.
        int column = u / 18;
        if (column is 8 or 9 or 19 or 21 or 23 or 25)
            BrickStyle = BrickStyle.SlopeTopRight;
        else if (column is 10 or 11 or 20 or 22 or 24 or 26)
            BrickStyle = BrickStyle.SlopeTopLeft;
        else if (column <= 26 && BrickStyle is BrickStyle.SlopeTopRight or BrickStyle.SlopeTopLeft)
            BrickStyle = BrickStyle.Full;
    }

    public override bool Equals(object obj)
    {
        return obj is Tile other && Equals(other);
    }

    /// <summary>
    /// Compares serialized tile properties. Ignores cache fields.
    /// </summary>
    public bool Equals(Tile other)
    {
        return IsActive == other.IsActive &&
               Type == other.Type &&
               U == other.U &&
               V == other.V &&
               TileColor == other.TileColor &&
               Wall == other.Wall &&
               WallColor == other.WallColor &&
               LiquidAmount == other.LiquidAmount &&
               LiquidType == other.LiquidType &&
               WireRed == other.WireRed &&
               WireGreen == other.WireGreen &&
               WireBlue == other.WireBlue &&
               WireYellow == other.WireYellow &&
               BrickStyle == other.BrickStyle &&
               Actuator == other.Actuator &&
               InActive == other.InActive &&
               InvisibleBlock == other.InvisibleBlock &&
               InvisibleWall == other.InvisibleWall &&
               FullBrightBlock == other.FullBrightBlock &&
               FullBrightWall == other.FullBrightWall;
    }

    public override int GetHashCode()
    {
        int hashCode = -1661845228;
        hashCode = hashCode * -1521134295 + IsActive.GetHashCode();
        hashCode = hashCode * -1521134295 + Type.GetHashCode();
        hashCode = hashCode * -1521134295 + U.GetHashCode();
        hashCode = hashCode * -1521134295 + V.GetHashCode();
        hashCode = hashCode * -1521134295 + TileColor.GetHashCode();
        hashCode = hashCode * -1521134295 + Wall.GetHashCode();
        hashCode = hashCode * -1521134295 + WallColor.GetHashCode();
        hashCode = hashCode * -1521134295 + LiquidAmount.GetHashCode();
        hashCode = hashCode * -1521134295 + LiquidType.GetHashCode();
        hashCode = hashCode * -1521134295 + WireRed.GetHashCode();
        hashCode = hashCode * -1521134295 + WireGreen.GetHashCode();
        hashCode = hashCode * -1521134295 + WireBlue.GetHashCode();
        hashCode = hashCode * -1521134295 + WireYellow.GetHashCode();
        hashCode = hashCode * -1521134295 + BrickStyle.GetHashCode();
        hashCode = hashCode * -1521134295 + Actuator.GetHashCode();
        hashCode = hashCode * -1521134295 + InActive.GetHashCode();
        hashCode = hashCode * -1521134295 + InvisibleBlock.GetHashCode();
        hashCode = hashCode * -1521134295 + InvisibleWall.GetHashCode();
        hashCode = hashCode * -1521134295 + FullBrightBlock.GetHashCode();
        hashCode = hashCode * -1521134295 + FullBrightWall.GetHashCode();
        return hashCode;
    }

    public static bool operator ==(Tile left, Tile right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(Tile left, Tile right)
    {
        return !left.Equals(right);
    }

    // Added legacy enums back
    public enum WallType : int
    {
        Sky = 0,
        StoneWall = 1,
        DirtWall = 2
    }

    public enum TileType : int
    {
        DirtBlock = 0,
        StoneBlock = 1,
        GrassBlock = 2,
        AshBlock = 57
    }

    /// <summary>Copies the foreground block, leaving walls, liquids, and wiring in place.</summary>
    public void CopyForegroundFrom(in Tile source)
    {
        IsActive = source.IsActive;
        Type = source.Type;
        U = source.U;
        V = source.V;
        TileColor = source.TileColor;
        BrickStyle = source.BrickStyle;
        InvisibleBlock = source.InvisibleBlock;
        FullBrightBlock = source.FullBrightBlock;
    }

    /// <summary>Clears tile-only fields (Type, U, V, color, style, coatings). Preserves wall, liquid, and wire state.</summary>
    public void ClearTile()
    {
        IsActive = false;
        InActive = false;
        Actuator = false;
        Type = 0;
        U = 0;
        V = 0;
        TileColor = 0;
        BrickStyle = 0;
        InvisibleBlock = false;
        FullBrightBlock = false;
    }

    public void Reset()
    {
        Actuator = false;
        BrickStyle = 0;
        InActive = false;
        IsActive = false;
        LiquidAmount = 0;
        LiquidType = 0;
        TileColor = 0;
        Type = 0;
        U = 0;
        V = 0;
        Wall = 0;
        WallColor = 0;
        WireBlue = false;
        WireGreen = false;
        WireRed = false;
        WireYellow = false;
        FullBrightBlock = false;
        FullBrightWall = false;
        InvisibleBlock = false;
        InvisibleWall = false;
    }

    public bool IsTileEntity() => TileTypes.IsTileEntity(Type);
    public bool IsChest() => TileTypes.IsChest(Type);
    public bool IsSign() => TileTypes.IsSign(Type);
    public bool StopsWallsFloodFill() => TileTypes.StopsWallsFloodFill(Type);
}
