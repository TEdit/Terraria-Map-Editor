using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using ReactiveUI.Primitives;
using TEdit.Configuration;
using TEdit.Editor;
using Interaction = TEdit.Editor.Interaction;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels.Tools;

namespace TEdit5.ViewModels;

public partial class ToolSelectionViewModel : ReactiveObject
{
    internal TEdit.Scripting.Execution.WorldOperationCoordinator Operations { get; } = new();
    private IMouseTool? _activeTool;

    public IMouseTool? ActiveTool => _activeTool;
    public IReadOnlyList<IMouseTool> Tools { get; }
    public ReactiveCommand<IMouseTool, RxVoid> SetToolCommand { get; }
    public IReadOnlyList<ToolSlot> Slots { get; private set; }

    public TilePicker TilePicker { get; }
    public string ReplacementTargets => PaletteTargets.Describe(TilePicker);
    public LayerSettings Layers { get; internal set; } = new();
    public TileMaskSettings MaskSettings { get; } = new();
    public BrushSettings Brush { get; } = new();
    public BrushLibrary Library { get; }
    public ShapeDraft Drawing { get; } = new();
    public int? ShapeThickness
    {
        get => Brush.Width == Brush.Height ? Brush.Width : null;
        set
        {
            if (value == null) return;
            Brush.Width = value.Value;
            if (Brush.Height != Brush.Width) Brush.Height = Brush.Width;
        }
    }
    public bool ShowShape => ActiveToolName == "Shape";
    public bool ShapePaintSupported => TilePicker.PaintMode is PaintMode.TileAndWall or PaintMode.Wire or PaintMode.Liquid;
    public bool CanApplyShape => ShowShape && Drawing.Active && Drawing.Ready && ShapePaintSupported &&
        (!Drawing.TwoTone || Library.HasSecondary);
    public MorphToolOptions Morph => Settings.Morph;

    [Reactive] private ISelection? _selection;
    private DocumentViewModel? _document;

    public DocumentViewModel? Document
    {
        get => _document;
        set
        {
            if (_document == value) return;
            FinishGesture();
            Settings.Selection.CancelPolygon();
            Drawing.Cancel();
            CancelRoute();
            ClearWireTrace();
            foreach (var tool in Tools.OfType<DocumentTool>()) tool.Document = value;
            if (_document != null)
            {
                _document.World.NPCs.CollectionChanged -= NpcsChanged;
                _document.World.PropertyChanged -= WorldChanged;
            }
            if (value != null && MaskSettings.AllMasksOff) value.ShowMaskPreview = false;
            this.RaiseAndSetIfChanged(ref _document, value);
            Library.Refresh();
            this.RaisePropertyChanged(nameof(CanPreviewMask));
            if (value != null)
            {
                value.World.NPCs.CollectionChanged += NpcsChanged;
                value.World.PropertyChanged += WorldChanged;
            }
            RefreshPoints();
        }
    }

    public ObservableCollection<PointItem> Points { get; } = [];
    [Reactive] private PointItem? _selectedPoint;

    private void NpcsChanged(object? sender, NotifyCollectionChangedEventArgs args) => RefreshPoints();

    private void WorldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(World.TeamBasedSpawnsSeed)) RefreshPoints();
    }

    private void RefreshPoints()
    {
        var selected = SelectedPoint?.Name;
        Points.Clear();
        Points.Add(new("Spawn", Language.tool_point_spawn));
        Points.Add(new("Dungeon", Language.tool_point_dungeon));
        if (Document is { } document)
        {
            if (document.World.TeamBasedSpawnsSeed)
            {
                foreach (var team in World.TeamNames)
                {
                    var color = Language.ResourceManager.GetString("player_stats_team_" + team.ToLowerInvariant(), Language.Culture);
                    Points.Add(new($"Team {team}", string.Format(Language.tool_point_team_format, color)));
                }
            }

            foreach (var npc in document.World.NPCs)
                Points.Add(new(npc.Name, WorldConfiguration.NpcById.TryGetValue(npc.SpriteId, out var item)
                    ? item.LocalizedName : npc.Name));
        }

        SelectedPoint = Points.FirstOrDefault(p => p.Name == selected) ?? Points[0];
    }

    public string ActiveToolName => ActiveTool == null ? string.Empty : ToolSlot.ToolName(ActiveTool);
    public bool ShowPaint => ShowShape || ActiveToolName is "Brush" or "Pencil" or "Picker" or "Fill";
    public bool ShowBrush => ActiveToolName is "Brush" or "Hammer" or "Morph";
    public bool ShowMorph => ActiveToolName == "Morph";
    public bool ShowSelection => ActiveToolName == "Selection";
    public bool ShowPoint => ActiveToolName == "Point";

    public bool ShowTargets => TilePicker.PaintMode == PaintMode.TileAndWall;
    public bool ShowPaintAndCoating => ShowTargets || TilePicker.PaintMode == PaintMode.Sprites;
    public bool ShowLiquid => TilePicker.PaintMode == PaintMode.Liquid;
    public bool ShowWires => TilePicker.PaintMode == PaintMode.Wire;
    public bool CanRoute => Settings.CanRoute;
    public bool IsRouting => Settings.IsRouting;
    public bool ShowRoute => ShowWires || ShowTrack || ShowPlatform || IsRouting;
    public Interaction.ToolSettings Settings { get; }
    private WireRoutingPreferences ActiveRouting { get => Settings.ActiveRouting; set => Settings.ActiveRouting = value; }
    public WireRoutingMode? RoutingMode => Settings.RoutingMode;
    public bool? VerticalFirst => Settings.VerticalFirst;
    public bool IsWireModeOff => RoutingMode == null;
    public bool IsWireMode90 => RoutingMode == WireRoutingMode.Elbow90;
    public bool IsWireMode45 => RoutingMode == WireRoutingMode.Miter45;
    public bool IsRouteAuto => VerticalFirst == null;
    public bool IsRouteHorizontal => VerticalFirst == false;
    public bool IsRouteVertical => VerticalFirst == true;
    [Reactive] private HashSet<Vector2Int32>? _wireTraceHighlight;
    [Reactive] private int _wireTraceColor;

    public void ClearWireTrace()
    {
        WireTraceHighlight = null;
        WireTraceColor = 0;
    }

    internal void TraceWire(Vector2Int32 location)
    {
        if (Document is not { } doc) return;
        (WireTraceHighlight, WireTraceColor) = WorldEditor.TraceWire(doc.World, TilePicker, location);
    }

    public bool WireChainMode
    {
        get => Settings.WireChainMode;
        set
        {
            if (Settings.WireChainMode == value) return;
            Settings.WireChainMode = value;
            this.RaisePropertyChanged();
        }
    }
    [Reactive] private bool _instantPaste;
    public Vector2Int32? RouteAnchor => Settings.RouteAnchor;
    public List<Vector2Int32> CalculateRoute(Vector2Int32 end) => Settings.CalculateRoute(end);

    public string DrawingModeText => IsRouting
        ? (ActiveToolName == "Brush" ? Language.drawing_mode_bus + " " : string.Empty)
            + (IsWireMode90 ? Language.drawing_mode_wire90 : Language.drawing_mode_wire45)
            + (VerticalFirst switch { true => " ↓", false => " →", null => " ↔" })
        : ShowWires && CanRoute ? Language.drawing_mode_wire : string.Empty;

    public bool CancelRoute() => Settings.CancelRoute();

    internal void ResetRouting()
    {
        if (!CancelRoute()) SetWireModeOff();
    }

    public void SetWireModeOff() => SetWireMode(null);
    public void SetWireMode90() => SetWireMode(WireRoutingMode.Elbow90);
    public void SetWireMode45() => SetWireMode(WireRoutingMode.Miter45);
    public void CycleWireMode() => SetWireMode(RoutingMode switch
    {
        null => WireRoutingMode.Elbow90,
        WireRoutingMode.Elbow90 => WireRoutingMode.Miter45,
        _ => null
    });

    private void SetWireMode(WireRoutingMode? mode)
    {
        ActiveRouting = ActiveRouting with { Enabled = mode.HasValue, Mode = mode ?? ActiveRouting.ValidMode };
        if (mode == null) CancelRoute();
        NotifyRouting();
    }

    private void NotifyRouting()
    {
        this.RaisePropertyChanged(nameof(RoutingMode));
        this.RaisePropertyChanged(nameof(IsWireModeOff));
        this.RaisePropertyChanged(nameof(IsWireMode90));
        this.RaisePropertyChanged(nameof(IsWireMode45));
        this.RaisePropertyChanged(nameof(IsRouting));
        this.RaisePropertyChanged(nameof(ShowRoute));
        this.RaisePropertyChanged(nameof(VerticalFirst));
        this.RaisePropertyChanged(nameof(IsRouteAuto));
        this.RaisePropertyChanged(nameof(IsRouteHorizontal));
        this.RaisePropertyChanged(nameof(IsRouteVertical));
        this.RaisePropertyChanged(nameof(DrawingModeText));
    }

    public void SetRouteAuto() => SetVerticalFirst(null);
    public void SetRouteHorizontal() => SetVerticalFirst(false);
    public void SetRouteVertical() => SetVerticalFirst(true);
    public void ToggleVerticalFirst() => SetVerticalFirst(VerticalFirst switch
    {
        null => false, false => true, true => null
    });

    private void SetVerticalFirst(bool? value)
    {
        ActiveRouting = ActiveRouting with { VerticalFirst = value };
        NotifyRouting();
    }
    public bool ShowTrack => TilePicker.PaintMode == PaintMode.Track;
    public bool ShowPlatform => TilePicker.PaintMode == PaintMode.Platform;
    public bool ShowTunnel => TilePicker.TrackMode == TrackMode.Track;
    public bool CanPreviewMask => Document != null && !MaskSettings.AllMasksOff;
    public bool CanSwapTile => TilePicker.CanSwapTargetAndMask(MaskSettings, false);
    public bool CanSwapWall => TilePicker.CanSwapTargetAndMask(MaskSettings, true);

    public ToolSelectionViewModel(IEnumerable<IMouseTool> tools, TilePicker? tilePicker = null)
    {
        Tools = tools.ToList();
        Slots = ToolSlot.Create(Tools);
        TilePicker = tilePicker ?? new TilePicker();
        Settings = new(TilePicker, Brush);
        Library = new(this);
        Library.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(BrushLibrary.HasSecondary)) this.RaisePropertyChanged(nameof(CanApplyShape));
        };
        Brush.BrushChanged += (_, _) => Drawing.InvalidateTip();
        Brush.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(Brush.Width) or nameof(Brush.Height)) this.RaisePropertyChanged(nameof(ShapeThickness));
        };
        Drawing.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ShapeDraft.UseSecondary)) Library.Refresh();
            if (args.PropertyName is nameof(ShapeDraft.Active) or nameof(ShapeDraft.Ready) or nameof(ShapeDraft.TwoTone)) this.RaisePropertyChanged(nameof(CanApplyShape));
        };
        Settings.PropertyChanged += (_, e) => this.RaisePropertyChanged(e.PropertyName);
        SetToolCommand = ReactiveCommand.Create<IMouseTool>(SetTool);
        SelectTool("Arrow");
        RefreshPoints();

        TilePicker.PropertyChanged += (_, args) =>
        {
            this.RaisePropertyChanged(nameof(ReplacementTargets));
            if (args.PropertyName == nameof(TilePicker.PaintMode))
            {
                Library.Refresh();
                this.RaisePropertyChanged(nameof(ShapePaintSupported));
                this.RaisePropertyChanged(nameof(CanApplyShape));
                CancelRoute();
                this.RaisePropertyChanged(nameof(IsRouting));
                this.RaisePropertyChanged(nameof(ShowRoute));
                this.RaisePropertyChanged(nameof(ShowTargets));
                this.RaisePropertyChanged(nameof(ShowPaintAndCoating));
                this.RaisePropertyChanged(nameof(ShowLiquid));
                this.RaisePropertyChanged(nameof(ShowWires));
                this.RaisePropertyChanged(nameof(DrawingModeText));
                this.RaisePropertyChanged(nameof(ShowTrack));
                this.RaisePropertyChanged(nameof(ShowPlatform));
            }
            if (args.PropertyName == nameof(TilePicker.TrackMode))
                this.RaisePropertyChanged(nameof(ShowTunnel));
            if (args.PropertyName is nameof(TilePicker.Tile) or nameof(TilePicker.Wall)
                or nameof(TilePicker.IsEraser) or nameof(TilePicker.PaintMode))
                RefreshSwaps();
        };

        MaskSettings.PropertyChanged += (_, args) =>
        {
            if (MaskSettings.AllMasksOff && Document != null) Document.ShowMaskPreview = false;
            this.RaisePropertyChanged(nameof(CanPreviewMask));
            if (args.PropertyName is nameof(MaskSettings.TileMaskMode) or nameof(MaskSettings.WallMaskMode)
                or nameof(MaskSettings.TileMaskValue) or nameof(MaskSettings.WallMaskValue))
                RefreshSwaps();
        };
    }

    private void RefreshSwaps()
    {
        this.RaisePropertyChanged(nameof(CanSwapTile));
        this.RaisePropertyChanged(nameof(CanSwapWall));
    }

    public string SelectionShortcutHint { get; private set; } = string.Empty;
    public IReadOnlyDictionary<SelectionCombine, string> SelectionHints { get; private set; } =
        new Dictionary<SelectionCombine, string>();

    internal void RefreshToolTips(EditorPreferences preferences)
    {
        Slots = ToolSlot.Create(Tools, preferences);
        this.RaisePropertyChanged(nameof(Slots));
        SelectionShortcutHint = string.Join(Environment.NewLine, ShortcutBindings.Definitions
            .Where(action => action.IsSelectionMode)
            .SelectMany(action => ShortcutBindings.GetBindings(preferences, action.Id)
                .Select(gesture => $"{action.Label}  {gesture}")));
        this.RaisePropertyChanged(nameof(SelectionShortcutHint));
        SelectionHints = Enum.GetValues<SelectionCombine>().ToDictionary(mode => mode, mode =>
        {
            var bindings = ShortcutBindings.GetBindings(preferences, "selection." + mode.ToString().ToLowerInvariant());
            return string.Join(", ", bindings);
        });
        this.RaisePropertyChanged(nameof(SelectionHints));
    }

    internal void RestorePreferences(EditorPreferences preferences)
    {
        Library.Restore(preferences.Palette);
        var saved = preferences.PaintTools;
        saved?.Brush?.Restore(Brush);
        saved?.Paint?.Restore(TilePicker, MaskSettings);
        TilePicker.TrackTunnelEnabled = preferences.TrackTunnelEnabled;
        WireChainMode = preferences.WireChainMode;
        InstantPaste = preferences.InstantPaste;
        if (saved?.PencilRouting is { } pencil) Settings.PencilRouting = pencil with { Mode = pencil.ValidMode };
        if (saved?.BrushRouting is { } brush) Settings.BrushRouting = brush with { Mode = brush.ValidMode };
        CancelRoute();
        NotifyRouting();
    }

    internal void CapturePreferences(EditorPreferences preferences)
    {
        preferences.Palette = Library.Capture();
        preferences.PaintTools = new PaintToolPreferences
        {
            Brush = BrushPreferences.Capture(Brush),
            Paint = PaintModePreferences.Capture(TilePicker, MaskSettings),
            PencilRouting = Settings.PencilRouting,
            BrushRouting = Settings.BrushRouting
        };
        preferences.TrackTunnelEnabled = TilePicker.TrackTunnelEnabled;
        preferences.WireChainMode = WireChainMode;
        preferences.InstantPaste = InstantPaste;
    }

    public void SwapTile() => TilePicker.TrySwapTargetAndMask(MaskSettings, false);
    public void SwapWall() => TilePicker.TrySwapTargetAndMask(MaskSettings, true);
    public void ClearMasks() => MaskSettings.ClearAll();

    public void Deselect()
    {
        if (Selection?.IsActive != true || Document?.Operation != null) return;
        if (Document is { } document && document.Selection == Selection)
        {
            using var operation = document.Session.EnterMutation();
            var before = SelectionHistoryState.Capture(document.Selection);
            document.Selection.IsActive = false;
            document.UndoManager.RecordSelectionChange(document.Selection, before, TimeSpan.Zero);
        }
        else
            Selection.IsActive = false;
    }

    public Task<bool> ReplaceAsync(bool selectionOnly) =>
        Document is { Paste: null } document ? document.Session.ReplaceAsync(selectionOnly) : Task.FromResult(false);

    public bool SelectTool(string name)
    {
        var tool = Tools.FirstOrDefault(t => ToolSlot.ToolName(t) == name || t.Name == name);
        if (tool == null) return false;
        SetTool(tool);
        return true;
    }

    private (SelectionHistoryState Before, int EdgeX, int EdgeY)? _resize;
    internal bool IsResizingSelection => _resize.HasValue;

    internal void BeginSelectionResize(int edgeX, int edgeY)
    {
        if (_resize == null && Document is { Operation: null } doc && doc.Selection.IsActive)
            _resize = (SelectionHistoryState.Capture(doc.Selection), edgeX, edgeY);
    }

    internal void ResizeSelection(int x, int y)
    {
        if (_resize is not { } drag || Document is not { Operation: null } doc) return;
        using var operation = doc.Session.EnterMutation();
        var area = drag.Before.Area;
        doc.Selection.SetRectangle(
            new Vector2Int32(drag.EdgeX == -1 ? x : area.Left, drag.EdgeY == -1 ? y : area.Top),
            new Vector2Int32(drag.EdgeX == 1 ? x : area.Right - 1, drag.EdgeY == 1 ? y : area.Bottom - 1));
        if (drag.Before.Shape is { } shape) doc.Selection.SetRegion(shape.Resize(doc.Selection.SelectionArea));
    }

    internal void FinishSelectionResize()
    {
        if (_resize is not { } drag || Document is not { } doc) return;
        using var operation = doc.Session.EnterMutation();
        _resize = null;
        doc.UndoManager.RecordSelectionChange(doc.Selection, drag.Before, TimeSpan.Zero);
    }

    internal void FinishGesture()
    {
        FinishSelectionResize();
        (_activeTool as DocumentTool)?.Finish();
        (_activeTool as StrokeTool)?.ResetLine();
    }

    private void SetTool(IMouseTool tool)
    {
        if (tool is PasteTool)
        {
            Document?.StartPaste();
            return;
        }
        Document?.Paste?.Cancel();
        if (!Tools.Contains(tool) || ReferenceEquals(_activeTool, tool)) return;
        FinishGesture();
        Drawing.Cancel();
        CancelRoute();
        ClearWireTrace();
        if (_activeTool != null) _activeTool.IsActive = false;
        Settings.Select((tool as DocumentTool)?.Tool);
        tool.IsActive = true;
        this.RaiseAndSetIfChanged(ref _activeTool, tool, nameof(ActiveTool));
        this.RaisePropertyChanged(nameof(ActiveToolName));
        this.RaisePropertyChanged(nameof(CanRoute));
        NotifyRouting();
        this.RaisePropertyChanged(nameof(ShowPaint));
        this.RaisePropertyChanged(nameof(ShowBrush));
        this.RaisePropertyChanged(nameof(ShowShape));
        this.RaisePropertyChanged(nameof(CanApplyShape));
        this.RaisePropertyChanged(nameof(ShowMorph));
        this.RaisePropertyChanged(nameof(ShowPoint));
        this.RaisePropertyChanged(nameof(ShowSelection));
        if (tool is SpriteTool) Document?.OpenPanel(SidebarTab.Sprites);
    }
}
