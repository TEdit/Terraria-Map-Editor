using System;
using System.Diagnostics;
using System.IO;

namespace TEdit.Editor.Undo;

// The shared manager handles history and world data. Each Avalonia session owns its cache.
public partial class UndoManager
{
    private readonly string Dir = Directory.CreateTempSubdirectory("TEdit-undo-").FullName;
    private string FormatDirectory => Dir.Replace("{", "{{").Replace("}", "}}");
    private string UndoFile => Path.Combine(FormatDirectory, "undo_temp_{0}");
    private string RedoFile => Path.Combine(FormatDirectory, "redo_temp_{0}");

    public void Dispose()
    {
        try
        {
            TakePendingClose().GetAwaiter().GetResult();
            _buffer?.Dispose();
            if (Directory.Exists(Dir))
                Directory.Delete(Dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(ex.ToString());
        }
    }
}
