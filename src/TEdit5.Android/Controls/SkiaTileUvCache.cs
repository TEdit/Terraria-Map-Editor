using System;
using System.Collections.Generic;

namespace TEdit5.Android.Controls;

/// <summary>
/// Renderer-owned chunked UV cache for tile and wall framing.
/// Decouples the Android Skia renderer from mutating Tile.uvTileCache / uvWallCache / hasLazyChecked
/// on upstream TEdit.Terraria.Tile structs, with bounded LRU eviction for large worlds.
/// Guarded by a lock because invalidation is posted from the UI thread while drawing runs on the
/// Avalonia render thread.
/// </summary>
internal sealed class SkiaTileUvCache
{
    public const ushort Uncached = 0xFFFF;
    private const int ChunkShift = 7; // 128x128 tiles per chunk
    private const int ChunkSize = 1 << ChunkShift;
    private const int ChunkMask = ChunkSize - 1;
    private const int ChunkCellCount = ChunkSize * ChunkSize;
    private const int MaxChunks = 64;

    private sealed class UvChunk
    {
        public readonly ushort[] TileUv;
        public readonly ushort[] WallUv;
        public long Stamp;

        public UvChunk(long stamp)
        {
            TileUv = new ushort[ChunkCellCount];
            WallUv = new ushort[ChunkCellCount];
            Array.Fill(TileUv, Uncached);
            Array.Fill(WallUv, Uncached);
            Stamp = stamp;
        }
    }

    private readonly object _gate = new();
    private readonly Dictionary<(int Cx, int Cy), UvChunk> _chunks = new();
    private long _stamp;

    public long CurrentStamp
    {
        get { lock (_gate) return _stamp; }
    }

    public ushort GetTileUv(int x, int y)
    {
        lock (_gate)
        {
            if (!_chunks.TryGetValue((x >> ChunkShift, y >> ChunkShift), out var chunk))
                return Uncached;
            chunk.Stamp = ++_stamp;
            return chunk.TileUv[((y & ChunkMask) << ChunkShift) | (x & ChunkMask)];
        }
    }

    public void SetTileUv(int x, int y, ushort value)
    {
        lock (_gate)
        {
            var chunk = GetOrCreateChunk(x >> ChunkShift, y >> ChunkShift);
            chunk.TileUv[((y & ChunkMask) << ChunkShift) | (x & ChunkMask)] = value;
        }
    }

    public ushort GetWallUv(int x, int y)
    {
        lock (_gate)
        {
            if (!_chunks.TryGetValue((x >> ChunkShift, y >> ChunkShift), out var chunk))
                return Uncached;
            chunk.Stamp = ++_stamp;
            return chunk.WallUv[((y & ChunkMask) << ChunkShift) | (x & ChunkMask)];
        }
    }

    public void SetWallUv(int x, int y, ushort value)
    {
        lock (_gate)
        {
            var chunk = GetOrCreateChunk(x >> ChunkShift, y >> ChunkShift);
            chunk.WallUv[((y & ChunkMask) << ChunkShift) | (x & ChunkMask)] = value;
        }
    }

    public void InvalidateRange(int x, int y, int width, int height)
    {
        lock (_gate)
        {
            if (_chunks.Count == 0) return;

            // Expand by 1 tile on all sides so neighbor tile/wall framing recomputes cleanly.
            int x0 = Math.Max(0, x - 1);
            int y0 = Math.Max(0, y - 1);
            int x1 = x + Math.Max(1, width);
            int y1 = y + Math.Max(1, height);

            int cx0 = x0 >> ChunkShift;
            int cy0 = y0 >> ChunkShift;
            int cx1 = x1 >> ChunkShift;
            int cy1 = y1 >> ChunkShift;

            for (int cy = cy0; cy <= cy1; cy++)
            {
                int chunkTop = cy << ChunkShift;
                int ly0 = Math.Max(0, y0 - chunkTop);
                int ly1 = Math.Min(ChunkSize - 1, y1 - chunkTop);

                for (int cx = cx0; cx <= cx1; cx++)
                {
                    if (!_chunks.TryGetValue((cx, cy), out var chunk)) continue;

                    int chunkLeft = cx << ChunkShift;
                    int lx0 = Math.Max(0, x0 - chunkLeft);
                    int lx1 = Math.Min(ChunkSize - 1, x1 - chunkLeft);
                    int spanLen = lx1 - lx0 + 1;
                    if (spanLen <= 0) continue;

                    for (int ly = ly0; ly <= ly1; ly++)
                    {
                        int rowStart = (ly << ChunkShift) | lx0;
                        chunk.TileUv.AsSpan(rowStart, spanLen).Fill(Uncached);
                        chunk.WallUv.AsSpan(rowStart, spanLen).Fill(Uncached);
                    }
                }
            }
        }
    }

    public void EvictIfNeeded(long minKeepStamp)
    {
        lock (_gate)
        {
            if (_chunks.Count <= MaxChunks) return;

            int toEvict = _chunks.Count - (MaxChunks * 3 / 4);
            var candidates = new List<((int Cx, int Cy) Key, long Stamp)>(_chunks.Count);
            foreach (var kv in _chunks)
            {
                if (kv.Value.Stamp < minKeepStamp)
                    candidates.Add((kv.Key, kv.Value.Stamp));
            }
            if (candidates.Count == 0) return;

            candidates.Sort((a, b) => a.Stamp.CompareTo(b.Stamp));
            int count = Math.Min(toEvict, candidates.Count);
            for (int i = 0; i < count; i++)
                _chunks.Remove(candidates[i].Key);
        }
    }

    public void Clear()
    {
        lock (_gate) _chunks.Clear();
    }

    private UvChunk GetOrCreateChunk(int cx, int cy)
    {
        long stamp = ++_stamp;
        if (_chunks.TryGetValue((cx, cy), out var chunk))
        {
            chunk.Stamp = stamp;
            return chunk;
        }
        chunk = new UvChunk(stamp);
        _chunks[(cx, cy)] = chunk;
        return chunk;
    }
}
