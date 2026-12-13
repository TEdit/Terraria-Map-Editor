using System;
using System.Threading.Tasks;
using Avalonia.Controls.Notifications;
using TEdit.Properties;

namespace TEdit5.Views;

public partial class MainWindow
{
    private WindowNotificationManager? _updateNotices;

    internal void ShowUpdateNotice(string message) =>
        (_updateNotices ??= new WindowNotificationManager(this)).Show(new Notification(Language.update_title, message));

    internal async Task RestartForUpdateAsync(Action scheduleRestart)
    {
        if (_closing || !Model.IsIdle || Model.SelectedDocument?.Paste != null) return;
        _closing = true;
        try
        {
            if (!await CanReplaceAsync() || !await SidebarView.ConfirmDiscardAsync(this) || !Model.IsIdle) return;
            bool resumeMcp = Model.McpServer != null;
            await Model.ShutdownMcpAsync();
            try { scheduleRestart(); }
            catch
            {
                if (resumeMcp) await Model.InitializeMcpAsync();
                throw;
            }
            _confirmed = true;
            Close();
        }
        finally { _closing = false; }
    }
}
