using System;
using System.IO;
using System.Runtime.CompilerServices;
using TEdit.Terraria.TModLoader;

namespace TEdit.Terraria.IO;

/// <summary>Another program changed a world's files after TEdit last read them. Nothing was overwritten.</summary>
public sealed class WorldFileChangedException(string path)
    : IOException($"Another program changed {Path.GetFileName(path)}. Nothing was overwritten.");

/// <summary>
/// The size and time of a world file and its .twld sidecar. <see cref="World.LastSave"/> is not enough to find
/// external changes: it ignores the sidecar, and a save to any other path replaces it.
/// </summary>
public sealed class WorldFileState
{
    private readonly record struct Stamp(long Length, DateTime Modified)
    {
        public static Stamp? Read(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? new Stamp(file.Length, file.LastWriteTimeUtc) : null;
        }
    }

    private static readonly ConditionalWeakTable<World, WorldFileState> Tracked = new();

    private readonly string _path;
    private readonly Stamp? _world;
    private readonly Stamp? _sidecar;

    private WorldFileState(string path)
    {
        _path = Path.GetFullPath(path);
        _world = Stamp.Read(_path);
        _sidecar = Stamp.Read(TwldFile.PairedSidecarPath(_path));
    }

    /// <summary>Reads the state on disk now. Read it before loading, so a change during the load is noticed.</summary>
    public static WorldFileState Read(string path) => new(path);

    /// <summary>Records the files that <paramref name="world"/> was loaded from or saved to.</summary>
    public void Track(World world) => Tracked.AddOrUpdate(world, this);

    /// <summary>Whether <paramref name="world"/> was loaded from or saved to <paramref name="path"/>.</summary>
    public static bool IsTracked(World world, string path) =>
        Tracked.TryGetValue(world, out var state) && WorldFiles.SamePath(state._path, path);

    /// <summary>Returns the file that changed since <paramref name="world"/> was loaded or saved, or null.</summary>
    public string? ExternalChange(World world)
    {
        if (Tracked.TryGetValue(world, out var previous) && WorldFiles.SamePath(previous._path, _path))
            return Difference(previous);
        return _world is { } stamp && stamp.Modified > world.LastSave ? _path : null;
    }

    /// <summary>Throws when the files are no longer in this state.</summary>
    public void ThrowIfChanged()
    {
        if (Read(_path).Difference(this) is { } changed) throw new WorldFileChangedException(changed);
    }

    private string? Difference(WorldFileState other) =>
        _world != other._world ? _path : _sidecar != other._sidecar ? TwldFile.PairedSidecarPath(_path) : null;
}
