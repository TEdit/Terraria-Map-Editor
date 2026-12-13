using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using Microsoft.AspNetCore.DataProtection;

namespace TEdit.Mcp;

internal static class ProfileLog
{
    internal static void LogWarn(string message) => Trace.TraceWarning(message);
}

[UnsupportedOSPlatform("windows")]
internal static class UnixProfileProtector
{
    // The stdio child must be able to decrypt the current user's profiles.
    // Keep the local key ring private even with a permissive umask.
    internal static IDataProtector Create(string directory)
    {
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        var path = Directory.CreateDirectory(Path.Combine(directory, "keys"), mode);
        if (path.LinkTarget != null || (File.GetUnixFileMode(path.FullName) & ~mode) != 0)
            throw new System.UnauthorizedAccessException();
        return DataProtectionProvider.Create(path).CreateProtector("TEdit5.Mcp.Profiles.v1");
    }
}
