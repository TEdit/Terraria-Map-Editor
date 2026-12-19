using TEdit.Editor.Session;
using TEdit.Scripting.Api;
using TEdit.Scripting.Engine;
using TEdit.Scripting.Execution;

namespace TEdit.Cli;

internal sealed class CliScriptHost(EditorSession session) : IScriptExecutionHost, IScriptToolsHost
{
    public object CurrentWorld => session.World;

    public Task InvokeAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    public ScriptApi CreateApi(ScriptExecutionContext context) =>
        new(session.World, session.UndoManager, session.Selection, context)
        {
            Tools = new ToolsApi(this)
        };

    public Task FinalizeExecutionAsync(ScriptApi api) => api.EndExecutionAsync();

    // Only the command publishes files. Keep the no-file defaults for script load and save.
    public string GetFilePath() => session.FilePath ?? "";
    public List<string> ListTools() => [];
    public int GetTilePickerTile() => session.TilePicker.Tile;
    public int GetTilePickerWall() => session.TilePicker.Wall;
    public void SetTilePickerTile(int tileType) => session.TilePicker.Tile = tileType;
    public void SetTilePickerWall(int wallType) => session.TilePicker.Wall = wallType;
    public void CopySelection() => throw new NotSupportedException("The CLI has no clipboard.");
}
