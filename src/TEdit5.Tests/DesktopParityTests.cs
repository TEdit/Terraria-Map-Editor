using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;

namespace TEdit5.Tests;

public class DesktopParityTests
{
    [Test]
    public async Task EachSatelliteContainsEverySharedLabelAndPreservesFormatFields()
    {
        var resourceManager = Language.ResourceManager;
        var fields = new Regex(@"(?<!\{)\{\d+[^}]*\}");
        string[] Formats(string text) => fields.Matches(text).Select(m => m.Value).Order().ToArray();
        var neutral = resourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
        var labels = neutral.Cast<DictionaryEntry>().Where(e => e.Value is string)
            .ToDictionary(e => (string)e.Key, e => Formats((string)e.Value!));
        await Assert.That(labels.Keys).Contains("world_explorer_cloud_user");
        foreach (var (locale, _) in MainWindow.Languages())
        {
            var satellite = resourceManager.GetResourceSet(CultureInfo.GetCultureInfo(locale), true, false);
            await Assert.That(satellite).IsNotNull();
            foreach (var (key, expected) in labels)
            {
                var label = satellite.GetString(key);
                await Assert.That(label).IsNotNull().Because($"{locale} / {key}");
                await Assert.That(Formats(label).SequenceEqual(expected)).IsTrue().Because($"{locale} / {key}");
            }
        }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task NoticeDismissalSurvivesStartupWithoutBlockingTheEditor()
    {
        var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]));
        var window = new MainWindow { Width = 800, Height = 500, DataContext = model };
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            window.Show();
            var notice = window.FindControl<Border>("TextureNotice")!;
            await window.ShowTextureNoticeAsync(model.Preferences, Task.CompletedTask);
            await Assert.That(notice.IsVisible).IsFalse();
            var current = window.ShowTextureNoticeAsync(model.Preferences, loading.Task);
            window.UpdateLayout();
            await Assert.That(notice.IsVisible).IsTrue();
            await Assert.That(notice.Bounds.Width).IsBetween(1, 420);
            window.FindControl<CheckBox>("SkipTextureNotice")!.IsChecked = true;
            window.FindControl<Button>("CloseTextureNotice")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await current;
            await Assert.That(model.Preferences.ShowTextureLoadingNotice).IsFalse();
            await Assert.That(notice.IsVisible).IsFalse();
            await Assert.That(window.ShowTextureNoticeAsync(model.Preferences, loading.Task).IsCompletedSuccessfully).IsTrue();
            await Assert.That(loading.Task.IsCompleted).IsFalse();
        }
        finally { loading.TrySetResult(); window.Close(); }
    }
}
