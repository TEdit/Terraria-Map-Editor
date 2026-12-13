using System;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class MainWindow
{
    private WindowNotificationManager? _updateNotices;
    private PortableRelease? _portableUpdate;

    internal void SetUpdateAvailable(bool visible)
    {
        _portableUpdate = null;
        UpdateBadge.Content = Language.menu_file_update;
        AutomationProperties.SetName(UpdateBadge, Language.menu_file_update);
        ToolTip.SetTip(UpdateBadge, null);
        UpdateBadge.IsVisible = visible;
    }

    internal void ShowPortableUpdate(PortableRelease release)
    {
        _portableUpdate = release;
        var label = string.Format(Language.update_download_version, release.Version);
        UpdateBadge.Content = release.Version;
        AutomationProperties.SetName(UpdateBadge, label);
        ToolTip.SetTip(UpdateBadge, label);
        UpdateBadge.IsVisible = true;
        ShowUpdateNotice(Language.update_available_notify + Environment.NewLine + label, () =>
        {
            if (_portableUpdate == release) _ = LaunchAsync(release.Download.AbsoluteUri);
        });
    }

    internal void ShowUpdateNotice(string message, Action? onClick = null) =>
        (_updateNotices ??= new WindowNotificationManager(this)).Show(
            new Notification(Language.update_title, message, onClick: onClick));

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
