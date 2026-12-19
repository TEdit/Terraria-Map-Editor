namespace TEdit5.Views;

public sealed partial class ActivityBar
{
    partial void CreateScriptPanel(ref IScriptPanel? panel) => panel = new Scripting.ScriptingPanel();
}
