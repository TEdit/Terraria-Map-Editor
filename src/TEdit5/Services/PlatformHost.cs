using TEdit.Editor.Session;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using TEdit5.ViewModels;
using TEdit5.Views;

namespace TEdit5.Services;

/// <summary>
/// Platform extension and override point. Desktop uses default behavior;
/// Android (or other mobile targets) replaces PlatformHost.Current at startup
/// to override viewport rendering, file access, styles/DataTemplates, and shell UX
/// without modifying desktop code.
/// </summary>
public interface IPlatformHost
{
    bool IsMobile { get; }

    Control CreateWorldViewport();

    void ConfigureApplication(App app);

    void CustomizeMainWindow(MainWindow window);

    Control WrapMainWindow(MainWindow window);

    Task<(bool Handled, string? Path)> TryPickOpenWorldAsync(MainWindow owner);

    Task<(bool Handled, string? LocalPath)> TryBrowseWorldFileAsync(Control owner);

    Task<(bool Handled, bool Saved)> TrySaveWorldAsync(MainWindow owner, DocumentViewModel doc, bool saveAs, SaveTarget? target);

    Task<(bool Handled, bool Saved, string? FileName)> TrySaveGeneratedFileAsync(
        Control owner,
        string title,
        string defaultExtension,
        string suggestedFileName,
        IReadOnlyList<FilePickerFileType> choices,
        Func<string, Task> writeLocalFileAsync);

    Task<bool> TryRenderPlayerMapAsync(MainWindow owner, DocumentViewModel doc);

    Task<bool> TryLaunchUrlAsync(string url);
}

public class DesktopPlatformHost : IPlatformHost
{
    public virtual bool IsMobile => false;

    public virtual Control CreateWorldViewport()
    {
#if TEDIT_ANDROID
        throw new PlatformNotSupportedException("Mobile platform must register a Skia world viewport in IPlatformHost.");
#else
        return new Controls.DesktopGlWorldRenderBox();
#endif
    }

    public virtual void ConfigureApplication(App app) { }

    public virtual void CustomizeMainWindow(MainWindow window) { }

    public virtual Control WrapMainWindow(MainWindow window) => window;

    public virtual Task<(bool Handled, string? Path)> TryPickOpenWorldAsync(MainWindow owner) =>
        Task.FromResult((false, (string?)null));

    public virtual Task<(bool Handled, string? LocalPath)> TryBrowseWorldFileAsync(Control owner) =>
        Task.FromResult((false, (string?)null));

    public virtual Task<(bool Handled, bool Saved)> TrySaveWorldAsync(
        MainWindow owner, DocumentViewModel doc, bool saveAs, SaveTarget? target) =>
        Task.FromResult((false, false));

    public virtual Task<(bool Handled, bool Saved, string? FileName)> TrySaveGeneratedFileAsync(
        Control owner,
        string title,
        string defaultExtension,
        string suggestedFileName,
        IReadOnlyList<FilePickerFileType> choices,
        Func<string, Task> writeLocalFileAsync) =>
        Task.FromResult((false, false, (string?)null));

    public virtual Task<bool> TryRenderPlayerMapAsync(MainWindow owner, DocumentViewModel doc) =>
        Task.FromResult(false);

    public virtual Task<bool> TryLaunchUrlAsync(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        return Task.FromResult(true);
    }
}

public static class PlatformHost
{
    public static IPlatformHost Current { get; set; } = new DesktopPlatformHost();
}
