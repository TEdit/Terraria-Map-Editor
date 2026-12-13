using System;
using System.Threading.Tasks;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class MainWindow
{
    internal async Task ShowTextureNoticeAsync(EditorPreferences preferences, Task loading)
    {
        if (!preferences.ShowTextureLoadingNotice || loading.IsCompleted) return;
        var dismissed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void CloseNotice(object? sender, EventArgs args) => dismissed.TrySetResult();
        void Toggle(object? sender, EventArgs args) =>
            preferences.ShowTextureLoadingNotice = SkipTextureNotice.IsChecked != true;
        CloseTextureNotice.Click += CloseNotice;
        Closed += CloseNotice;
        SkipTextureNotice.IsCheckedChanged += Toggle;
        TextureNotice.IsVisible = true;
        try { await Task.WhenAny(loading, dismissed.Task); }
        finally
        {
            TextureNotice.IsVisible = false;
            CloseTextureNotice.Click -= CloseNotice;
            Closed -= CloseNotice;
            SkipTextureNotice.IsCheckedChanged -= Toggle;
        }
    }
}
