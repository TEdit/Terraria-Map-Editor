using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using TEdit.Editor;
using TEdit.Editor.Undo;
using TEdit.Scripting.Engine;
using TEdit.Terraria;
using TEdit.Terraria.Objects;

namespace TEdit.Scripting.Api;

public class ScriptApi : IDisposable
{
    private IUndoManager _undo;
    private readonly Func<Task>? _render;
    private int _apiCallDepth;

    public TileApi Tile { get; private set; }
    public GeometryApi Geometry { get; private set; }
    public ChestApi Chests { get; private set; }
    public SignApi Signs { get; private set; }
    public NpcApi Npcs { get; private set; }
    public WorldInfoApi World { get; private set; }
    public SelectionApi Selection { get; private set; }
    public MetadataApi Metadata { get; private set; }
    public LogApi Log { get; private set; }
    public BatchApi Batch { get; private set; }
    public ToolsApi? Tools { get; internal set; }
    public FinderApi Finder { get; private set; }
    public SpriteApi Sprites { get; private set; }
    public DrawApi Draw { get; private set; }
    public TileEntityApi TileEntities { get; private set; }
    public GenerateApi Generate { get; private set; }


    /// <summary>
    /// Creates the API for a captured world.
    /// </summary>
    public ScriptApi(World world, IUndoManager undo, ISelection selection, ScriptExecutionContext context,
        Func<Task>? render = null, IReadOnlyList<SpriteSheet>? sheets = null)
    {
        _render = render;
        Metadata = new MetadataApi();
        Log = new LogApi(context);
        Finder = new FinderApi(context);
        BindWorld(world, undo, selection, context, sheets);
    }

    // Both engines resolve module methods on every call. Do not replace a world
    // inside a batch callback: the outer method is still iterating the old world.
    internal bool CanLoad => _apiCallDepth <= 1;

    [MemberNotNull(nameof(_undo), nameof(Tile), nameof(Geometry), nameof(Chests), nameof(Signs), nameof(TileEntities),
        nameof(Npcs), nameof(World), nameof(Selection), nameof(Batch), nameof(Sprites), nameof(Draw), nameof(Generate))]
    internal void BindWorld(World world, IUndoManager undo, ISelection selection, ScriptExecutionContext context,
        IReadOnlyList<SpriteSheet>? sheets = null)
    {
        _undo = undo;
        Tile = new TileApi(world, undo);
        Geometry = new GeometryApi(world, undo);
        Chests = new ChestApi(world);
        Signs = new SignApi(world);
        TileEntities = new TileEntityApi(world);
        Npcs = new NpcApi(world);
        World = new WorldInfoApi(world);
        Selection = new SelectionApi(selection);
        Batch = new BatchApi(world, selection, undo, context);
        Sprites = new SpriteApi(world, undo, sheets);
        Draw = new DrawApi(world, undo, selection, context.CancellationToken, Sprites);
        Generate = new GenerateApi(world, undo, selection);
    }

    internal void EnterApiCall() => _apiCallDepth++;
    internal void ExitApiCall() => _apiCallDepth--;

    public void BeginExecution()
    {
        // Undo frame is managed implicitly - SaveTile records each tile before modification
    }

    public async Task EndExecutionAsync()
    {
        await _undo.SaveUndoAsync();
        if (_render != null) await _render();
    }

    public void Dispose()
    {
    }
}
