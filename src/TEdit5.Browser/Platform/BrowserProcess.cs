using System;
using System.Collections.Generic;
using System.IO;

namespace TEdit5.Platform;

public sealed class BrowserStartInfo(string fileName)
{
    public string FileName { get; } = fileName;
    public bool UseShellExecute { get; set; }
    public List<string> ArgumentList { get; } = [];
}

/// <summary>Shared code starts processes only to open a link or a local file such as the log.</summary>
public sealed class BrowserProcess : IDisposable
{
    public static BrowserProcess? Start(BrowserStartInfo info)
    {
        if (Uri.TryCreate(info.FileName, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
            Page.OpenUrl(uri.AbsoluteUri);
        else if (File.Exists(info.FileName)) BrowserFiles.Download(info.FileName);
        else throw new FileNotFoundException(null, info.FileName);
        return null;
    }

    public static BrowserProcess GetCurrentProcess() => new();
    public long WorkingSet64 => GC.GetTotalMemory(false);
    public void Refresh() { }
    public void Dispose() { }
}
