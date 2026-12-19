using System.Collections.Generic;

namespace TEdit.Scripting.Api;

public interface IScriptToolsHost
{
    List<string> ListTools();
    int GetTilePickerTile();
    int GetTilePickerWall();
    void SetTilePickerTile(int tileType);
    void SetTilePickerWall(int wallType);
    string GetFilePath() => "";
    void SetFilePath(string path) { }
    string GetWorldsFolder() => "";
    string GetSteamWorldsFolder() => "";
    List<Dictionary<string, string>> GetCloudWorldsFolders() => [];
    bool Save() => false;
    bool SaveAs(string filename, int version) => false;
    bool Load(string filename) => false;
    void CopySelection();
}

public sealed class ToolsApi(IScriptToolsHost host)
{
    public List<string> ListTools() => host.ListTools();
    public int GetTilePickerTile() => host.GetTilePickerTile();
    public int GetTilePickerWall() => host.GetTilePickerWall();
    public void SetTilePickerTile(int tileType) => host.SetTilePickerTile(tileType);
    public void SetTilePickerWall(int wallType) => host.SetTilePickerWall(wallType);
    public string GetFilePath() => host.GetFilePath();
    public void SetFilePath(string path) => host.SetFilePath(path);
    public string GetWorldsFolder() => host.GetWorldsFolder();
    public string GetSteamWorldsFolder() => host.GetSteamWorldsFolder();
    public List<Dictionary<string, string>> GetCloudWorldsFolders() => host.GetCloudWorldsFolders();
    public bool Save() => host.Save();
    public bool SaveAs(string filename, int version = 0) => host.SaveAs(filename, version);
    public bool Load(string filename) => host.Load(filename);
    public void CopySelection() => host.CopySelection();
}
