using System;
using System.Diagnostics;
using System.IO;
using TEdit.Utility;

namespace TEdit.Editor.Undo;

public sealed class TemporaryUndoStorage : IUndoStorage
{
    public string CacheDirectory { get; } = Directory.CreateTempSubdirectory("TEdit-undo-").FullName;

    public CacheCleanupResult Clear()
    {
        int deleted = 0, failed = 0;
        long bytes = 0;
        foreach (var file in new DirectoryInfo(CacheDirectory).EnumerateFiles())
        {
            try
            {
                long size = file.Length;
                file.Delete();
                deleted++;
                bytes += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                ReportError(ex);
            }
        }
        return new(deleted, bytes, failed);
    }

    public void ReportError(Exception error) => Trace.TraceWarning(error.ToString());

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(CacheDirectory)) Directory.Delete(CacheDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportError(ex);
        }
    }
}
