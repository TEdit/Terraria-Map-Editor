using TEdit.Editor.Edits;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TEdit.Common.IO;
using TEdit.Terraria;
using TEdit.ViewModel;

namespace TEdit5.ViewModels.Inspect;

public sealed class NbtExplorerViewModel(World world)
{
    private TagCompound? Root => world.TwldData?.RawTag;

    public NbtNodeViewModel[] Load(string? search) => Root?.Select(kv => NbtNodeViewModel.FromTag(kv.Key, kv.Value))
        .Where(node => string.IsNullOrWhiteSpace(search) || node.MatchesSearch(search)).ToArray() ?? [];

    internal static NbtNodeViewModel? FindEntity(NbtNodeViewModel[] roots, ObjectTarget target)
    {
        var kind = target.Source switch
        {
            Chest => NbtEntityKind.Chest,
            Sign => NbtEntityKind.Sign,
            TileEntity => NbtEntityKind.TileEntity,
            _ => NbtEntityKind.None
        };
        if (kind == NbtEntityKind.None) return null;
        foreach (var root in roots)
            if (root.FindEntity(kind, target.X, target.Y) is { } node) return node;
        return null;
    }

    public object? FindObject(NbtNodeViewModel node) => node.EntityKind switch
    {
        NbtEntityKind.Chest => world.Chests.FirstOrDefault(c => c.X == node.CoordX && c.Y == node.CoordY),
        NbtEntityKind.Sign => world.Signs.FirstOrDefault(s => s.X == node.CoordX && s.Y == node.CoordY),
        NbtEntityKind.TileEntity => world.TileEntities.FirstOrDefault(e => e.PosX == node.CoordX && e.PosY == node.CoordY),
        _ => null
    };

    // A list may contain several compounds with identical keys and values. Only the parent
    // of the exact selected node is eligible. List indices are not compound keys.
    internal static TagCompound? Parent(TagCompound? parent, IEnumerable<NbtNodeViewModel> children, NbtNodeViewModel selected)
    {
        foreach (var child in children)
        {
            if (ReferenceEquals(child, selected)) return parent;
            if (child.Children.Count > 0 && Parent(child.RawValue as TagCompound, child.Children, selected) is { } found)
                return found;
        }
        return null;
    }

    public TagCompound? EditableParent(NbtNodeViewModel[] roots, NbtNodeViewModel node)
        => node.IsEditable ? Parent(Root, roots, node) : null;

    public static bool Apply(TagCompound parent, NbtNodeViewModel node, string value)
    {
        if (!parent.ContainsKey(node.Name) || !Equals(parent[node.Name], node.RawValue)) return false;
        node.EditableValue = value;
        return node.ApplyEdit(parent);
    }

    public static string ValueText(NbtNodeViewModel node) =>
        System.Convert.ToString(node.RawValue, CultureInfo.InvariantCulture) ?? string.Empty;
}
