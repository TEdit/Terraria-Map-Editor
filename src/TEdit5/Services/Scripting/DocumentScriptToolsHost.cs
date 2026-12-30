using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using TEdit.Editor;
using TEdit.ViewModel;
using TEdit5.Views;
using TEdit5.Services.Scripting;
using TEdit5.ViewModels.Inspect;
using TEdit5.ViewModels.Tools;

namespace TEdit.Scripting.Api;

/// <summary>Local sidebar only. Interpreter calls run on the worker, UI operations on the dispatcher.</summary>
internal sealed class DocumentScriptToolsHost : IScriptToolsHost
{
    private readonly DocumentScriptHost _host;
    private readonly ISelection _selection;
    private readonly string[] _tools;
    private readonly string _folder;
    private readonly string? _steamFolder;
    private readonly CancellationToken _cancellation;

    internal DocumentScriptToolsHost(DocumentScriptHost host, ISelection selection, string? worldFolder, CancellationToken cancellation,
        string? steamFolder)
    {
        _host = host;
        _selection = selection;
        _tools = host.Document.ToolSelection.Tools.Select(ToolSlot.ToolName).ToArray();
        _folder = string.IsNullOrWhiteSpace(worldFolder) ? WorldExplorerViewModel.DefaultWorldFolder() : worldFolder;
        _steamFolder = steamFolder;
        _cancellation = cancellation;
    }

    public List<string> ListTools() => [.. _tools];
    public int GetTilePickerTile() => Dispatcher.UIThread.Invoke(() => _host.Document.TilePicker.Tile);
    public int GetTilePickerWall() => Dispatcher.UIThread.Invoke(() => _host.Document.TilePicker.Wall);
    public void SetTilePickerTile(int tileType) => Dispatcher.UIThread.Invoke(() => _host.Document.TilePicker.Tile = tileType);
    public void SetTilePickerWall(int wallType) => Dispatcher.UIThread.Invoke(() => _host.Document.TilePicker.Wall = wallType);

    public string GetFilePath() => Dispatcher.UIThread.Invoke(() => _host.Document.FilePath ?? "");
    public void SetFilePath(string path) => Dispatcher.UIThread.Invoke(() => _host.Document.FilePath = path);
    public string GetWorldsFolder() => _folder;
    public string GetSteamWorldsFolder()
    {
        if (!string.IsNullOrWhiteSpace(_steamFolder) && Directory.Exists(_steamFolder))
            return Path.GetFullPath(_steamFolder);
        return DependencyChecker.GetAllSteamCloudWorldPaths().FirstOrDefault().WorldsPath ?? "";
    }

    public List<Dictionary<string, string>> GetCloudWorldsFolders() => DependencyChecker.GetAllSteamCloudWorldPaths()
        .Select(p => new Dictionary<string, string> { ["userId"] = p.UserId, ["path"] = p.WorldsPath }).ToList();

    public bool Save() => _host.Document.World.IsWinPhone
        ? RunFileOperation(GetFilePath(), path => _host.SaveAsync(path), keepName: true)
        : SaveAs(GetFilePath());
    public bool SaveAs(string filename, int version = 0) => RunFileOperation(filename, path => _host.SaveAsync(path, version));
    public bool Load(string filename) => RunFileOperation(filename, _host.LoadAsync);

    private bool RunFileOperation(string filename, Func<string, Task<bool>> operation, bool keepName = false)
    {
        if (Dispatcher.UIThread.CheckAccess() || string.IsNullOrWhiteSpace(filename)) return false;
        _cancellation.ThrowIfCancellationRequested();
        if (!keepName && !filename.EndsWith(".wld", StringComparison.OrdinalIgnoreCase)) filename += ".wld";
        if (string.IsNullOrEmpty(Path.GetDirectoryName(filename))) filename = Path.Combine(_folder, filename);
        return Dispatcher.UIThread.InvokeAsync(() => operation(filename)).GetAwaiter().GetResult();
    }

    public void CopySelection()
    {
        _cancellation.ThrowIfCancellationRequested();
        var document = _host.Document;
        var world = document.World;
        var area = _selection.SelectionArea;
        if (!_selection.IsActive || area.Width <= 0 || area.Height <= 0 || area.X < 0 || area.Y < 0 ||
            area.Width > world.TilesWide - area.X || area.Height > world.TilesHigh - area.Y) return;
        var buffer = ClipboardPanel.CopySelection(document, area, (_selection as Selection)?.Region ?? SelectionRegion.Rectangle(area));
        buffer.Name = world.Title;
        Dispatcher.UIThread.Invoke(() =>
        {
            _cancellation.ThrowIfCancellationRequested();
            document.Schematics.Add(buffer);
            document.SelectedSchematic = buffer;
            document.OpenPanel(SidebarTab.Clipboard);
        });
    }
}
