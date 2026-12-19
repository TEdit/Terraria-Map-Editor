using System.IO;
using System.Reflection;
using Shouldly;
using TEdit.Scripting.Api;
using TEdit.Editor;
using TEdit.Scripting;
using TEdit.Scripting.Engine;
using TEdit.Scripting.Execution;

namespace TEdit.Tests.Scripting;

public class ScriptApiInventoryTests
{
    [Test]
    public void EveryDeclaredApiMemberHasAnExplicitBlockedExposureDecision()
    {
        var members = typeof(ScriptApi).GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .SelectMany(module => module.PropertyType.GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(member => member is MethodInfo or PropertyInfo)
                .Select(member => $"BLOCKED | {module.Name} | {member}"))
            .Order(StringComparer.Ordinal).ToArray();
        // Explicit maintenance mode writes an artifact, never updates acceptance.
        if (Environment.GetEnvironmentVariable("TEDIT_GENERATE_API_INVENTORY") == "1")
        {
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "generated-api-members.txt"), members);
            return;
        }
        var recorded = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "mcp-script-api-members.txt"));
        members.ShouldBe(recorded, "New API members require an exposure decision in the Phase 1 inventory.");
    }

    private sealed class LocalTools : IScriptToolsHost
    {
        public List<(string, int)> Saves { get; } = [];
        private int _tile, _wall;
        public int GetTilePickerTile() => _tile;
        public int GetTilePickerWall() => _wall;
        public void SetTilePickerTile(int tileType) => _tile = tileType;
        public void SetTilePickerWall(int wallType) => _wall = wallType;
        public List<string> ListTools() => [];
        public void CopySelection() { }
        public bool SaveAs(string filename, int version)
        {
            Saves.Add((filename, version));
            return true;
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public void EnginesExposeDocumentedMembersAndBindBothSaveForms(bool lua)
    {
        var context = new ScriptExecutionContext { AccessProfile = ScriptAccessProfile.LocalSidebar };
        var world = TestWorldFactory.CreateSmallWorld();
        var host = new LocalTools();
        using var api = new ScriptApi(world, new NoOpUndoManager(), new Selection(), context) { Tools = new ToolsApi(host) };
        IScriptEngine engine = lua ? new LuaScriptEngine() : new JintScriptEngine();
        var checks = new List<string>();
        foreach (var module in typeof(ScriptApi).GetProperties())
        {
            var name = char.ToLowerInvariant(module.Name[0]) + module.Name[1..];
            var metadata = ScriptApiMetadata.Modules.Single(m => m.Name == name);
            var members = module.PropertyType.GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => m is PropertyInfo or MethodInfo { IsSpecialName: false })
                .Select(m => char.ToLowerInvariant(m.Name[0]) + m.Name[1..]).Distinct().Order().ToArray();
            members.ShouldBe(metadata.Methods.Select(m => m.Name).Distinct().Order().ToArray(), name);
            foreach (var member in members)
            {
                var key = $"{name}.{member}";
                checks.Add(lua ? $"assert({key} ~= nil, '{key}')" : $"if (typeof {key} === 'undefined') throw Error('{key}');");
            }
        }
        checks.Add("tools.setTilePickerTile(2); tools.setTilePickerWall(3); tile.setType(0, 0, tools.getTilePickerTile());");
        checks.Add("tools.saveAs('default'); tools.saveAs('versioned', 123);");
        var result = engine.Execute(string.Join(Environment.NewLine, checks), api, context);
        result.Success.ShouldBeTrue(result.Error);
        world.Tiles[0, 0].Type.ShouldBe((ushort)2);
        host.GetTilePickerWall().ShouldBe(3);
        host.Saves.ShouldBe([("default", 0), ("versioned", 123)]);
        api.Tools.Save().ShouldBeFalse();
        api.Tools.Load("absent").ShouldBeFalse();
    }

    [Test]
    public void ScriptingHasNoUiDependencies()
    {
        typeof(ScriptApi).Assembly.GetReferencedAssemblies().Select(a => a.Name!)
            .Where(n => n.StartsWith("Avalonia") || n is "PresentationCore" or "PresentationFramework" or "TEdit" or "TEdit5")
            .ShouldBeEmpty();
    }
}
