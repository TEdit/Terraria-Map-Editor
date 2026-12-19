namespace TEdit.Scripting.Execution;

public enum ScriptAccessProfile { Unspecified, LocalSidebar, InspectOnly, McpEditing }

public static class ScriptAccessPolicy
{
    // Only the local sidebar may bind the full ScriptApi. MCP evaluates source in its
    // isolated worker and exposes the audited scalar operations from ScriptWorker.Api.
    public static string? GetDenial(ScriptAccessProfile profile) => profile switch
    {
        ScriptAccessProfile.Unspecified => Editor.EditorText.Get("scripting_profile"),
        ScriptAccessProfile.LocalSidebar => null,
        ScriptAccessProfile.InspectOnly => Editor.EditorText.Get("scripting_inspect"),
        ScriptAccessProfile.McpEditing => Editor.EditorText.Get("scripting_mcp"),
        _ => Editor.EditorText.Get("scripting_unknown")
    };
}
