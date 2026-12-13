using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using TEdit.Properties;
using TEdit5.ViewModels;
using TEdit5.Views.Plugins;

namespace TEdit5.Views;

public partial class MainWindow
{
    private ReplayRecorderWindow? _recorder;
    private bool HasRecording => _recorder?.HasRecording == true;
    private Task<bool> ConfirmRecordingAsync() => _recorder?.ConfirmStopAsync() ?? Task.FromResult(true);

    partial void RegisterMediaPlugins(Dictionary<string, Func<DocumentViewModel, Task>> actions)
    {
        actions[nameof(Language.plugin_pixelart_menu)] = _ =>
        {
            new PixelArtWindow(Model).Show(this);
            return Task.CompletedTask;
        };
        actions[nameof(Language.plugin_replay_title)] = doc =>
        {
            if (_recorder != null) _recorder.Activate();
            else
            {
                _recorder = new ReplayRecorderWindow(Model, doc, CanReplaceAsync);
                _recorder.Closed += (_, _) => _recorder = null;
                _recorder.Show(this);
            }
            return Task.CompletedTask;
        };
    }
}
