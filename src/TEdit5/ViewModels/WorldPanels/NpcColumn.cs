using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Properties;

namespace TEdit5.ViewModels.WorldPanels;

public enum NpcColumn { Id, BestiaryIndex, Name, Stars }

public sealed class NpcSort
{
    public static string IdHeader => Language.ResourceManager.GetString("sidebar_npc_id", Language.Culture)!;
    public static string IndexHeader => Language.ResourceManager.GetString("sidebar_bestiary_id", Language.Culture)!;

    private NpcColumn? _column;
    private bool _descending;

    public void Toggle(NpcColumn column)
    {
        _descending = _column == column && !_descending;
        _column = column;
    }

    public IEnumerable<T> Apply<T>(IEnumerable<T> items, Func<T, int> id, Func<T, int> index,
        Func<T, string> name, Func<T, int>? stars = null) => _column switch
    {
        NpcColumn.Id => _descending ? items.OrderByDescending(id) : items.OrderBy(id),
        NpcColumn.BestiaryIndex => _descending ? items.OrderByDescending(index) : items.OrderBy(index),
        NpcColumn.Name => _descending ? items.OrderByDescending(name) : items.OrderBy(name),
        NpcColumn.Stars when stars != null => _descending ? items.OrderByDescending(stars) : items.OrderBy(stars),
        _ => items
    };
}
