using System;
using TEdit.Geometry;
using WorldTileType = TEdit.Terraria.TileType;

namespace TEdit.Terraria;

public struct Tile : IEquatable<Tile>
{
    private const ushort ActuatorFlag = 1 << 0;
    private const ushort InActiveFlag = 1 << 1;
    private const ushort IsActiveFlag = 1 << 2;
    private const ushort WireBlueFlag = 1 << 3;
    private const ushort WireGreenFlag = 1 << 4;
    private const ushort WireRedFlag = 1 << 5;
    private const ushort WireYellowFlag = 1 << 6;
    private const ushort InvisibleBlockFlag = 1 << 7;
    private const ushort InvisibleWallFlag = 1 << 8;
    private const ushort FullBrightBlockFlag = 1 << 9;
    private const ushort FullBrightWallFlag = 1 << 10;
    private const ushort v0_LitFlag = 1 << 11;
    private const ushort WireFlags = WireBlueFlag | WireGreenFlag | WireRedFlag | WireYellowFlag;

    private const byte LazyMergeIdMask = 0x7F;
    private const byte LazyCheckedFlag = 0x80;

    // Worlds hold up to 20 million tiles, so each byte here costs up to 20 MB.
    public ushort Type;
    public Int16 U;
    public Int16 V;
    public ushort Wall;

    /* Heathtech */
    public ushort uvTileCache; //Caches the UV position of a tile, since it is costly to generate each frame
    /* Heathtech */
    public ushort uvWallCache; //Caches the UV position of a wall tile

    // Saved state only. The renderer must not write here: setting one flag rewrites them all,
    // which could undo an edit made at the same time on another thread.
    private ushort _flags;

    public byte LiquidAmount;
    public LiquidType LiquidType;
    public byte TileColor;
    public byte WallColor;
    public BrickStyle BrickStyle;

    // Render state: lazyMergeId in the low seven bits, hasLazyChecked in the top bit.
    private byte _lazyMerge;

    public bool Actuator { readonly get => (_flags & ActuatorFlag) != 0; set => SetFlag(ActuatorFlag, value); }
    public bool InActive { readonly get => (_flags & InActiveFlag) != 0; set => SetFlag(InActiveFlag, value); }
    public bool IsActive { readonly get => (_flags & IsActiveFlag) != 0; set => SetFlag(IsActiveFlag, value); }
    public bool WireBlue { readonly get => (_flags & WireBlueFlag) != 0; set => SetFlag(WireBlueFlag, value); }
    public bool WireGreen { readonly get => (_flags & WireGreenFlag) != 0; set => SetFlag(WireGreenFlag, value); }
    public bool WireRed { readonly get => (_flags & WireRedFlag) != 0; set => SetFlag(WireRedFlag, value); }
    public bool WireYellow { readonly get => (_flags & WireYellowFlag) != 0; set => SetFlag(WireYellowFlag, value); }
    public bool InvisibleBlock { readonly get => (_flags & InvisibleBlockFlag) != 0; set => SetFlag(InvisibleBlockFlag, value); }
    public bool InvisibleWall { readonly get => (_flags & InvisibleWallFlag) != 0; set => SetFlag(InvisibleWallFlag, value); }
    public bool FullBrightBlock { readonly get => (_flags & FullBrightBlockFlag) != 0; set => SetFlag(FullBrightBlockFlag, value); }
    public bool FullBrightWall { readonly get => (_flags & FullBrightWallFlag) != 0; set => SetFlag(FullBrightWallFlag, value); }
    public bool v0_Lit { readonly get => (_flags & v0_LitFlag) != 0; set => SetFlag(v0_LitFlag, value); }

    /* Heathtech */
    /// <summary>
    /// Helps blocks know whether they are actually merged with a nearby tile.
    /// Holds 0 to 126, or 0xFF when not computed.
    /// </summary>
    public byte lazyMergeId
    {
        readonly get
        {
            int id = _lazyMerge & LazyMergeIdMask;
            return id == LazyMergeIdMask ? (byte)0xFF : (byte)id;
        }
        set => _lazyMerge = (byte)((_lazyMerge & LazyCheckedFlag) | (value & LazyMergeIdMask));
    }

    /* Heathtech */
    /// <summary>Whether the merge check has taken place.</summary>
    public bool hasLazyChecked
    {
        readonly get => (_lazyMerge & LazyCheckedFlag) != 0;
        set => _lazyMerge = (byte)(value ? _lazyMerge | LazyCheckedFlag : _lazyMerge & LazyMergeIdMask);
    }

    public readonly bool IsEmpty => (_flags & (IsActiveFlag | ActuatorFlag | WireFlags)) == 0 && Wall == 0 && !HasLiquid;
    public readonly bool HasWire => (_flags & WireFlags) != 0;
    public readonly bool HasLiquid => LiquidAmount > 0 && LiquidType != LiquidType.None;
    public readonly bool HasMultipleWires
    {
        get
        {
            int wires = _flags & WireFlags;
            return (wires & (wires - 1)) != 0;
        }
    }

    private void SetFlag(ushort flag, bool value) =>
        _flags = (ushort)(value ? _flags | flag : _flags & ~flag);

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

    public override readonly bool Equals(object obj)
    {
        return obj is Tile other && Equals(other);
    }

    /// <summary>
    /// Compares serialized tile properties. Ignores cache fields and <see cref="v0_Lit"/>.
    /// </summary>
    public readonly bool Equals(Tile other)
    {
        return ((_flags ^ other._flags) & ~v0_LitFlag) == 0 &&
               Type == other.Type &&
               U == other.U &&
               V == other.V &&
               Wall == other.Wall &&
               TileColor == other.TileColor &&
               WallColor == other.WallColor &&
               LiquidAmount == other.LiquidAmount &&
               LiquidType == other.LiquidType &&
               BrickStyle == other.BrickStyle;
    }

    public override readonly int GetHashCode()
    {
        uint hash = Type | ((uint)Wall << 16);
        hash = hash * 2773766641 + ((ushort)U | ((uint)(ushort)V << 16));
        hash = hash * 2773766641 + ((uint)(_flags & ~v0_LitFlag) | ((uint)TileColor << 16) | ((uint)WallColor << 24));
        hash = hash * 2773766641 + (LiquidAmount | ((uint)LiquidType << 8) | ((uint)BrickStyle << 16));
        return (int)(hash ^ (hash >> 15));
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
