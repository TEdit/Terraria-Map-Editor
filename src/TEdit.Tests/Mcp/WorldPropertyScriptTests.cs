using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using TEdit.Mcp.Scripting;
using TEdit.Scripting.Api;
using TEdit.Tests.Scripting;
using Shouldly;

namespace TEdit.Tests.Mcp;

public class WorldPropertyExposureTests
{
    private static readonly HashSet<(string Element, string Attribute)> EditableBindings =
    [
        ("CheckBox", "IsChecked"), ("ComboBox", "SelectedValue"), ("Slider", "Value"),
        ("ui:NumberBox", "Value"), ("TextBox", "Text")
    ];

    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine([AppContext.BaseDirectory, .. parts]));

    /// <summary>World fields the sidebar binds two-way to an input control that is not read-only.</summary>
    private static SortedSet<string> SidebarEditableFields()
    {
        var xaml = Source("TEdit", "View", "Sidebar", "WorldPropertiesView.xaml");
        var fields = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Match element in Regex.Matches(xaml, @"<([\w:.]+)\b([^>]*?)/?>", RegexOptions.Singleline))
        {
            string attributes = element.Groups[2].Value;
            if (attributes.Contains("IsReadOnly=\"True\"")) continue;
            foreach (Match binding in Regex.Matches(attributes, @"(\w+)=""\{Binding\s+(?:Path=)?CurrentWorld\.(\w+)([^}]*)\}"""))
            {
                if (binding.Groups[3].Value.Contains("OneWay")) continue;
                if (EditableBindings.Contains((element.Groups[1].Value, binding.Groups[1].Value)))
                    fields.Add(binding.Groups[2].Value);
            }
        }
        return fields;
    }

    /// <summary>WorldInfoApi member → the World property its setter writes.</summary>
    private static Dictionary<string, string> WorldInfoApiTargets()
    {
        var source = Source("TEdit", "Scripting", "Api", "WorldInfoApi.cs");
        return Regex.Matches(source, @"public\s+[\w?]+\s+(\w+)\s*\{\s*get\s*=>\s*_world\.\w+[^;]*;\s*set\s*=>\s*_world\.(\w+)\s*=")
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
    }

    [Test]
    public void McpExposesExactlyTheSidebarEditableWorldFields()
    {
        var editable = SidebarEditableFields();
        (editable.Count > 100).ShouldBeTrue($"Parsed only {editable.Count} editable fields; the XAML pattern may have changed.");
        var targets = WorldInfoApiTargets();

        var unmapped = McpWorldProperties.Members.Where(m => !targets.ContainsKey(m)).ToArray();
        (unmapped.Length == 0).ShouldBeTrue("Exposed members that are not simple WorldInfoApi wrappers: " + string.Join(", ", unmapped));

        var exposed = new SortedSet<string>(McpWorldProperties.Members.Select(m => targets[m]), StringComparer.Ordinal);
        (editable.Except(exposed).Count() == 0).ShouldBeTrue("Sidebar-editable fields missing from McpWorldProperties (add a WorldInfoApi wrapper and list it): " + string.Join(", ", editable.Except(exposed)));
        (exposed.Except(editable).Count() == 0).ShouldBeTrue("McpWorldProperties lists fields the sidebar does not edit: " + string.Join(", ", exposed.Except(editable)));
    }

    [Test]
    public void ExposedMembersAreReadWrite()
    {
        foreach (var name in McpWorldProperties.Members)
        {
            var property = typeof(WorldInfoApi).GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            (property is { CanRead: true, SetMethod.IsPublic: true }).ShouldBeTrue(name);
        }
    }
}

public class WorldInfoApiByNameTests
{
    private readonly TEdit.Terraria.World _world = TestWorldFactory.CreateSmallWorld();
    private WorldInfoApi Api => new(_world);

    [Test]
    public void SetConvertsScriptNumbersAndReturnsStoredValue()
    {
        Api.Set("hardMode", true).ShouldBe(true);
        _world.HardMode.ShouldBeTrue();
        Api.Set("moonType", 4.0).ShouldBe((byte)4);
        Api.Set("windSpeedSet", 1.25).ShouldBe(1.25f);
        Api.Set("Title", "Renamed").ShouldBe("Renamed");
        Api.Get("title").ShouldBe("Renamed");
    }

    [Test]
    public void GuidRoundTripsAsString()
    {
        var guid = Guid.NewGuid();
        Api.Set("worldGuid", guid.ToString()).ShouldBe(guid.ToString());
        _world.WorldGUID.ShouldBe(guid);
        Should.Throw<Exception>(() => Api.Set("worldGuid", "not-a-guid"))
            .ShouldBeOfType<ArgumentException>().Message.ShouldBe("invalid_value");
    }

    [Test]
    [Arguments("moonType", 256.0)]   // byte overflow
    [Arguments("moonType", -1.0)]
    [Arguments("moonType", 1.5)]     // no rounding
    [Arguments("altarCount", double.NaN)]
    [Arguments("hardMode", 1.0)]     // no truthiness
    [Arguments("title", 3.0)]
    public void SetRejectsValuesThatDoNotFitExactly(string name, object value)
    {
        Should.Throw<Exception>(() => Api.Set(name, value))
            .ShouldBeOfType<ArgumentException>().Message.ShouldBe("invalid_value");
    }

    [Test]
    public void UnknownAndReadOnlyNamesAreRejected()
    {
        Should.Throw<Exception>(() => Api.Get("noSuchField"))
            .ShouldBeOfType<ArgumentException>().Message.ShouldBe("unknown_property");
        Should.Throw<Exception>(() => Api.Set("width", 5.0))
            .ShouldBeOfType<ArgumentException>().Message.ShouldBe("read_only_property");
    }
}

[NotInParallel]
public class WorldPropertyScriptSessionTests
{
    private static Dictionary<string, object?> Args(string language, string source) =>
        new() { ["language"] = language, ["source"] = source };

    [Test]
    [Arguments("javascript", "log.print(world.set('hardMode', true)); log.print(world.set('moonPhase', 4)); log.print(world.get('title'))")]
    [Arguments("lua", "log.print(world.set('hardMode', true)) log.print(world.set('moonPhase', 4)) log.print(world.get('title'))")]
    public async Task ScriptsReadAndWriteSidebarFields(string language, string source)
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        var op = await s.Finish(await s.Start("execute_script", Args(language, source)));
        (op.GetProperty("status").GetString() == "succeeded").ShouldBeTrue(op.ToString());
        var log = op.GetProperty("script").GetProperty("log");
        log[0].GetString()!.ToLowerInvariant().ShouldBe("true");
        log[1].GetString().ShouldBe("4");
        await s.Ui.InvokeAsync(() =>
        {
            s.World.HardMode.ShouldBeTrue();
            s.World.MoonPhase.ShouldBe(4);
            log[2].GetString().ShouldBe(s.World.Title);
        });
    }

    [Test]
    [Arguments("javascript", "world.get('fileRevision')", "unknown_property")]
    [Arguments("lua", "world.set('spawnX', 5)", "unknown_property")]
    [Arguments("javascript", "world.set('moonPhase', 2.5)", "invalid_value")]
    [Arguments("lua", "world.set('hardMode', 1)", "invalid_value")]
    public async Task FieldsOutsideTheSidebarAndBadValuesFail(string language, string source, string expected)
    {
        await using var s = new McpEditorSession();
        await s.Open(scripts: true);
        var op = await s.Finish(await s.Start("execute_script", Args(language, source)));
        (op.GetProperty("errorCode").GetString() == expected).ShouldBeTrue(op.ToString());
    }
}
