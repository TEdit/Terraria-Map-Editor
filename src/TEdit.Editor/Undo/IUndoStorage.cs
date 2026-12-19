using System;
using System.IO;
using TEdit.Utility;

namespace TEdit.Editor.Undo;

public interface IUndoStorage : IDisposable
{
    string CacheDirectory { get; }
    string UndoPath(int index) => Path.Combine(CacheDirectory, $"undo_temp_{index}");
    string RedoPath(int index) => Path.Combine(CacheDirectory, $"redo_temp_{index}");
    CacheCleanupResult Clear();
    void ReportError(Exception error);
}
