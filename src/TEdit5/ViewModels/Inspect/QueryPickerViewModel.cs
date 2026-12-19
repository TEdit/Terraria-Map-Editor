using TEdit.Editor.Search;
using System;
using System.Collections.Generic;
using System.Linq;
using TEdit.Properties;

namespace TEdit5.ViewModels.Inspect;

public sealed class QueryRow(QueryChoice choice, Action<QueryRow> changed) : ReactiveObject
{
    public QueryChoice Choice { get; } = choice;
    public string Label { get; } = choice.ToString();
    private bool _isChecked;
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            this.RaiseAndSetIfChanged(ref _isChecked, value);
            changed(this);
        }
    }
}

/// <summary>Keep checked items across searches and tab switches without materializing every tab up front.</summary>
public sealed class QueryPickerViewModel : ReactiveObject
{
    private readonly Dictionary<QueryCategory, QueryRow[]> _pages = [];
    private readonly HashSet<QueryChoice> _selection = [];
    private readonly QueryCategory[] _categories;

    private readonly DocumentViewModel? _document;

    public QueryPickerViewModel(bool filter, DocumentViewModel? document = null)
    {
        _document = document;
        _categories = filter
            ? [QueryCategory.Tiles, QueryCategory.Walls, QueryCategory.Liquids, QueryCategory.Wires, QueryCategory.Sprites]
            : [QueryCategory.Items, QueryCategory.Tiles, QueryCategory.Walls, QueryCategory.Sprites];
        Tabs = _categories.Select(category => category switch
        {
            QueryCategory.Items => Language.find_tab_chests,
            QueryCategory.Tiles => Language.menu_filter_header_tiles,
            QueryCategory.Walls => Language.menu_filter_header_walls,
            QueryCategory.Liquids => Language.menu_filter_header_liquids,
            QueryCategory.Wires => Language.menu_filter_header_wires,
            _ => Language.menu_filter_header_sprites
        }).ToArray();
    }

    public string[] Tabs { get; }
    public int Count => _selection.Count;
    public WorldQuery Snapshot() => new(_selection);

    internal void RefreshSprites()
    {
        if (!_pages.Remove(QueryCategory.Sprites, out var rows)) return;
        foreach (var row in rows) row.IsChecked = false;
        if (_categories[Tab] == QueryCategory.Sprites) this.RaisePropertyChanged(nameof(Rows));
    }

    internal void RefreshContentVersion()
    {
        foreach (var page in _pages.Values)
            foreach (var row in page)
                if (row.IsChecked && !row.Choice.IsAllowed) row.IsChecked = false;
        this.RaisePropertyChanged(nameof(Rows));
    }

    private int _tab;
    public int Tab
    {
        get => _tab;
        set
        {
            if ((uint)value >= _categories.Length || _tab == value) return;
            this.RaiseAndSetIfChanged(ref _tab, value);
            _search = "";
            this.RaisePropertyChanged(nameof(Search));
            this.RaisePropertyChanged(nameof(Rows));
        }
    }

    private string _search = "";
    public string Search
    {
        get => _search;
        set
        {
            this.RaiseAndSetIfChanged(ref _search, value ?? "");
            this.RaisePropertyChanged(nameof(Rows));
        }
    }

    public QueryRow[] Rows
    {
        get
        {
            var category = _categories[Tab];
            if (!_pages.TryGetValue(category, out var rows))
                _pages[category] = rows = QueryChoices.For(category, _document).Select(c => new QueryRow(c, OnCheckChanged)).ToArray();
            var term = Search.Trim();
            return rows.Where(row => row.Choice.IsAllowed && (term.Length == 0 ||
                row.Label.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                row.Choice.Identity?.Contains(term, StringComparison.OrdinalIgnoreCase) == true)).ToArray();
        }
    }

    private void OnCheckChanged(QueryRow row)
    {
        if (row.IsChecked && !row.Choice.IsAllowed) { row.IsChecked = false; return; }
        if (row.IsChecked) _selection.Add(row.Choice);
        else _selection.Remove(row.Choice);
        this.RaisePropertyChanged(nameof(Count));
    }

    public void Clear()
    {
        foreach (var page in _pages.Values)
            foreach (var row in page) row.IsChecked = false;
        Search = "";
    }
}
