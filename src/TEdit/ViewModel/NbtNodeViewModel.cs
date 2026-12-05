using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using ReactiveUI;
using ReactiveUI.SourceGenerators;
using TEdit.Common.IO;

namespace TEdit.ViewModel;

public enum NbtEntityKind
{
    None,
    Chest,
    Sign,
    TileEntity,
}

/// <summary>
/// Represents a node in the NBT Explorer TreeView.
/// Supports TagCompound, List, byte[], int[], and primitive types.
/// </summary>
[IReactiveObject]
public partial class NbtNodeViewModel
{
    private const int ListPageSize = 128;
    private int _listStart;
    private bool _childrenLoaded;

    public string Name { get; init; } = string.Empty;
    public string TypeLabel { get; init; } = string.Empty;
    public string ValuePreview { get; init; } = string.Empty;
    public object? RawValue { get; set; }
    public bool IsLeaf { get; init; }
    public bool IsEditable { get; init; }

    /// <summary>Whether this compound node has x/y coordinate keys.</summary>
    public bool HasCoordinates { get; init; }

    /// <summary>X coordinate if HasCoordinates is true.</summary>
    public int CoordX { get; init; }

    /// <summary>Y coordinate if HasCoordinates is true.</summary>
    public int CoordY { get; init; }

    /// <summary>The NBT entity type for nodes that can be opened in an editor.</summary>
    public NbtEntityKind EntityKind { get; init; } = NbtEntityKind.None;

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            if (value) EnsureChildren();
            this.RaiseAndSetIfChanged(ref _isExpanded, value);
        }
    }

    [Reactive]
    private string _editableValue = string.Empty;

    public ObservableCollection<NbtNodeViewModel> Children { get; } = [];
    public int ChildCount { get; private init; }

    /// <summary>
    /// Display text for the node: "Name: Value" for leaves, "Name (Type, Count)" for containers.
    /// </summary>
    public string DisplayText => IsLeaf
        ? $"{Name}: {ValuePreview}"
        : $"{Name} ({TypeLabel}, {ChildCount})";

    /// <summary>
    /// Creates a node without allocating view models for its descendants.
    /// </summary>
    public static NbtNodeViewModel FromTag(string key, object? value)
    {
        return value switch
        {
            TagCompound compound => FromCompound(key, compound),
            byte[] bytes => FromByteArray(key, bytes),
            int[] ints => FromIntArray(key, ints),
            IList list => FromList(key, list),
            _ => FromPrimitive(key, value)
        };
    }

    private static (bool has, int x, int y) ExtractCoordinates(TagCompound compound)
    {
        // lowercase x/y (chests, signs)
        if (compound.ContainsKey("x") && compound.ContainsKey("y"))
            return (true, compound.GetInt("x"), compound.GetInt("y"));
        // uppercase X/Y (tile entities)
        if (compound.ContainsKey("X") && compound.ContainsKey("Y"))
            return (true, compound.GetShort("X"), compound.GetShort("Y"));
        return (false, 0, 0);
    }

    private static NbtNodeViewModel FromCompound(string key, TagCompound compound)
    {
        var (hasCoords, cx, cy) = ExtractCoordinates(compound);
        var entityKind = DetectEntityKind(compound);

        var node = new NbtNodeViewModel
        {
            Name = key,
            TypeLabel = "Compound",
            ValuePreview = hasCoords ? $"({cx}, {cy})" : string.Empty,
            RawValue = compound,
            IsLeaf = false,
            IsEditable = false,
            HasCoordinates = hasCoords,
            CoordX = cx,
            CoordY = cy,
            EntityKind = entityKind,
            ChildCount = compound.Count,
        };

        if (node.ChildCount > 0) node.Children.Add(new());
        return node;
    }

    private static NbtEntityKind DetectEntityKind(TagCompound compound)
    {
        bool hasLower = compound.ContainsKey("x") && compound.ContainsKey("y");
        bool hasUpper = compound.ContainsKey("X") && compound.ContainsKey("Y");

        // Chest entries have "items" list and lowercase x/y
        if (hasLower && compound.ContainsKey("items"))
            return NbtEntityKind.Chest;

        // Tile entity entries have "mod"+"name" and uppercase X/Y
        if (hasUpper && compound.ContainsKey("mod") && compound.ContainsKey("name"))
            return NbtEntityKind.TileEntity;

        // Sign-like entries have "text" and x/y
        if (hasLower && compound.ContainsKey("text"))
            return NbtEntityKind.Sign;

        return NbtEntityKind.None;
    }

    private static NbtNodeViewModel FromList(string key, IList list)
    {
        // Determine element type label
        string elementType = list.Count > 0 && list[0] != null
            ? GetTypeLabel(list[0])
            : "?";

        return FromListRange(key, list, $"List<{elementType}>", 0, list.Count);
    }

    private static NbtNodeViewModel FromListRange(string key, IList list, string type, int start, int count)
    {
        var node = new NbtNodeViewModel
        {
            Name = key,
            TypeLabel = type,
            RawValue = list,
            ChildCount = count,
            _listStart = start
        };
        // TreeView needs a child before it displays the expander.
        if (count > 0) node.Children.Add(new());
        return node;
    }

    private void EnsureChildren()
    {
        if (_childrenLoaded || ChildCount == 0) return;
        _childrenLoaded = true;
        Children.Clear();

        if (RawValue is TagCompound compound)
        {
            foreach (var (key, value) in compound)
                Children.Add(FromTag(key, value));
        }
        else if (RawValue is IList list)
        {
            int end = _listStart + ChildCount;
            if (ChildCount <= ListPageSize)
            {
                for (int i = _listStart; i < end; i++)
                    Children.Add(FromTag($"[{i}]", list[i]));
                return;
            }

            // Subdivide very large lists without creating thousands of page nodes.
            int pageSize = ListPageSize;
            while ((ChildCount - 1) / pageSize >= ListPageSize)
                pageSize *= ListPageSize;
            for (int start = _listStart; start < end;)
            {
                int count = Math.Min(pageSize, end - start);
                Children.Add(FromListRange($"[{start}…{start + count - 1}]", list, TypeLabel, start, count));
                start += count;
            }
        }
    }

    private static string FormatByteArray(byte[] bytes)
    {
        string preview = bytes.Length <= 16
            ? BitConverter.ToString(bytes).Replace("-", " ")
            : BitConverter.ToString(bytes, 0, 16).Replace("-", " ") + "...";
        return $"[{bytes.Length}] {preview}";
    }

    private static NbtNodeViewModel FromByteArray(string key, byte[] bytes)
    {
        return new NbtNodeViewModel
        {
            Name = key,
            TypeLabel = "Byte[]",
            ValuePreview = FormatByteArray(bytes),
            RawValue = bytes,
            IsLeaf = true,
            IsEditable = false,
        };
    }

    private static string FormatIntArray(int[] ints)
    {
        string preview = ints.Length <= 8
            ? string.Join(", ", ints)
            : string.Join(", ", ints[..8]) + "...";
        return $"[{ints.Length}] {preview}";
    }

    private static NbtNodeViewModel FromIntArray(string key, int[] ints)
    {
        return new NbtNodeViewModel
        {
            Name = key,
            TypeLabel = "Int[]",
            ValuePreview = FormatIntArray(ints),
            RawValue = ints,
            IsLeaf = true,
            IsEditable = false,
        };
    }

    private static string GetPrimitivePreview(object? value) => value switch
    {
        string s when s.Length > 100 => s[..100] + "...",
        _ => value?.ToString() ?? "(null)"
    };

    private static NbtNodeViewModel FromPrimitive(string key, object? value)
    {
        string typeLabel = GetTypeLabel(value);
        return new NbtNodeViewModel
        {
            Name = key,
            TypeLabel = typeLabel,
            ValuePreview = GetPrimitivePreview(value),
            RawValue = value,
            IsLeaf = true,
            IsEditable = value is byte or short or int or long or float or double or string,
            EditableValue = value?.ToString() ?? string.Empty,
        };
    }

    private static string GetTypeLabel(object? value) => value switch
    {
        TagCompound => "Compound",
        byte => "Byte",
        short => "Short",
        int => "Int",
        long => "Long",
        float => "Float",
        double => "Double",
        string => "String",
        byte[] => "Byte[]",
        int[] => "Int[]",
        IList => "List",
        bool => "Bool",
        null => "null",
        _ => value.GetType().Name
    };

    /// <summary>
    /// Parses EditableValue back to the correct type and updates the parent TagCompound.
    /// </summary>
    public bool ApplyEdit(TagCompound parent)
    {
        if (!IsEditable || RawValue == null) return false;

        try
        {
            object? newValue = RawValue switch
            {
                byte => byte.Parse(EditableValue, CultureInfo.InvariantCulture),
                short => short.Parse(EditableValue, CultureInfo.InvariantCulture),
                int => int.Parse(EditableValue, CultureInfo.InvariantCulture),
                long => long.Parse(EditableValue, CultureInfo.InvariantCulture),
                float => float.Parse(EditableValue, CultureInfo.InvariantCulture),
                double => double.Parse(EditableValue, CultureInfo.InvariantCulture),
                string => EditableValue,
                _ => null
            };

            if (newValue == null) return false;

            parent.Set(Name, newValue);
            RawValue = newValue;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Checks if this node or any descendant matches the search text.
    /// </summary>
    public bool MatchesSearch(string searchText)
    {
        if (string.IsNullOrWhiteSpace(searchText)) return true;

        if (Name.Contains(searchText, StringComparison.OrdinalIgnoreCase))
            return true;

        if (IsLeaf && ValuePreview.Contains(searchText, StringComparison.OrdinalIgnoreCase))
            return true;

        return !IsLeafValue(RawValue) && ContainsText(RawValue, searchText, _listStart, ChildCount);
    }

    internal NbtNodeViewModel? FindEntity(NbtEntityKind kind, int x, int y)
    {
        var path = new Stack<(string? Key, int Index)>();
        if (!FindEntityPath(RawValue, kind, x, y, path)) return null;

        var node = this;
        while (path.TryPop(out var step))
        {
            node.IsExpanded = true;
            if (step.Key != null)
            {
                var child = node.Children.FirstOrDefault(child => child.Name == step.Key);
                if (child == null) return null;
                node = child;
                continue;
            }

            // Descend through the pages containing the original list index.
            while (node.ChildCount > ListPageSize)
            {
                var page = node.Children.FirstOrDefault(page =>
                    step.Index >= page._listStart && step.Index < page._listStart + page.ChildCount);
                if (page == null) return null;
                node = page;
                node.IsExpanded = true;
            }
            int childIndex = step.Index - node._listStart;
            if ((uint)childIndex >= node.Children.Count) return null;
            node = node.Children[childIndex];
        }
        return node;
    }

    private static bool FindEntityPath(object? value, NbtEntityKind kind, int x, int y,
        Stack<(string? Key, int Index)> path)
    {
        switch (value)
        {
            case TagCompound compound:
                if (DetectEntityKind(compound) == kind)
                {
                    var (has, cx, cy) = ExtractCoordinates(compound);
                    if (has && cx == x && cy == y) return true;
                }
                foreach (var (key, child) in compound)
                {
                    if (!FindEntityPath(child, kind, x, y, path)) continue;
                    path.Push((key, 0));
                    return true;
                }
                break;
            // NBT lists are homogeneous. Primitive lists cannot contain entities.
            case IList list when list.Count > 0 && !IsLeafValue(list[0]):
                for (int i = 0; i < list.Count; i++)
                {
                    if (!FindEntityPath(list[i], kind, x, y, path)) continue;
                    path.Push((null, i));
                    return true;
                }
                break;
        }
        return false;
    }

    private static string GetSearchPreview(object? value) => value switch
    {
        byte[] bytes => FormatByteArray(bytes),
        int[] ints => FormatIntArray(ints),
        _ => GetPrimitivePreview(value)
    };

    private static bool IsLeafValue(object? value) =>
        value is not TagCompound && (value is not IList || value is byte[] or int[]);

    private static bool ContainsText(object? value, string searchText, int start = 0, int? count = null)
    {
        const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
        if (IsLeafValue(value)) return GetSearchPreview(value).Contains(searchText, comparison);

        switch (value)
        {
            case TagCompound compound:
                foreach (var (key, child) in compound)
                    if (key.Contains(searchText, comparison) || ContainsText(child, searchText)) return true;
                break;
            case List<short> shorts:
                return SearchShortList(shorts, start, count ?? shorts.Count, searchText);
            case IList list:
                int end = start + (count ?? list.Count);
                for (int i = start; i < end; i++)
                    if ($"[{i}]".Contains(searchText, comparison) || ContainsText(list[i], searchText)) return true;
                break;
        }
        return false;
    }

    // Mods can store millions of packed shorts in a homogeneous NBT list.
    private static bool SearchShortList(List<short> values, int start, int count, string searchText)
    {
        const string digits = "0123456789";
        bool checkIndex = searchText.AsSpan().IndexOfAnyExcept("0123456789[]".AsSpan()) < 0;
        var negativeSign = CultureInfo.CurrentCulture.NumberFormat.NegativeSign;
        bool checkValue = searchText.AsSpan().IndexOfAnyExcept((digits + negativeSign).AsSpan()) < 0;
        if (!checkIndex && !checkValue) return false;

        // Reuse these buffers instead of allocating strings for every list entry.
        Span<char> index = stackalloc char[12];
        index[0] = '[';
        Span<char> value = stackalloc char[5 + negativeSign.Length];
        for (int i = start; i < start + count; i++)
        {
            if (checkIndex)
            {
                i.TryFormat(index[1..^1], out int indexLength);
                index[indexLength + 1] = ']';
                if (index[..(indexLength + 2)].Contains(searchText, StringComparison.Ordinal))
                    return true;
            }
            if (checkValue && values[i].TryFormat(value, out int length) &&
                value[..length].Contains(searchText, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
