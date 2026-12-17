using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using TEdit.Configuration;

namespace TEdit5.Services;

public sealed record WorldViewState(float ScrollX = 0, float ScrollY = 0, float Zoom = 0,
    ContentVersionPreference? ContentVersion = null);

/// <summary>UI-thread state shared by the viewport and picker menu. No path means an in-memory profile.</summary>
public sealed class WorldViewStateStore
{
    private readonly string? _file;
    private readonly Dictionary<string, WorldViewState> _states = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private bool _dirty;

    public WorldViewStateStore(string? filePath = null)
    {
        if (filePath == null) return;
        _file = Path.GetFullPath(filePath);
        try
        {
            if (!File.Exists(_file)) return;
            var states = JsonSerializer.Deserialize(File.ReadAllText(_file), EditorJsonContext.Default.DictionaryStringWorldViewState);
            if (states == null) return;
            foreach (var (path, state) in states)
                if (state != null && Key(path) is { } key) _states[key] = state;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(e.Message);
        }
    }

    private static string? Key(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Path.GetFullPath(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    public WorldViewState? GetState(string? path) =>
        Key(path) is { } key ? _states.GetValueOrDefault(key) : null;

    public ContentVersionPreference? GetContentVersion(string? path) => GetState(path)?.ContentVersion;

    public void SaveState(string? path, float scrollX, float scrollY, float zoom)
    {
        if (Key(path) is not { } key || !float.IsFinite(scrollX) || !float.IsFinite(scrollY)
            || !float.IsFinite(zoom) || zoom <= 0) return;
        var state = new WorldViewState(scrollX, scrollY, zoom, _states.GetValueOrDefault(key)?.ContentVersion);
        if (_states.GetValueOrDefault(key) == state) return;
        _states[key] = state;
        _dirty = true;
    }

    public void SaveContentVersion(string? path, ContentVersionPreference? choice)
    {
        if (Key(path) is not { } key) return;
        var state = _states.GetValueOrDefault(key) ?? new();
        if (state.ContentVersion == choice) return;
        if (choice == null && state.Zoom <= 0) _states.Remove(key);
        else _states[key] = state with { ContentVersion = choice };
        _dirty = true;
        Flush();
    }

    public void Flush()
    {
        if (!_dirty || _file == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(_states, EditorJsonContext.Default.DictionaryStringWorldViewState));
            File.Move(_file + ".tmp", _file, overwrite: true);
            _dirty = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(e.Message);
        }
    }
}
