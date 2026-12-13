// The linked WPF filter only needs the two lock defaults and a warning sink.
global using UserSettings = TEdit5.Services.EditorPreferences;

namespace TEdit.Configuration;

internal static class ErrorLogging
{
    public static void LogWarn(string message) => System.Diagnostics.Trace.TraceWarning(message);
}
