namespace TEdit.ViewModel;

public enum WindowLaunchMode
{
    Default,        // OS-determined placement
    CenterScreen,   // Center on primary monitor
    Maximized,      // Start maximized
    RememberLastPosition
}

public enum UpdateMode
{
    Disabled,       // Never check for updates
    NotifyOnly,     // Check on startup, badge + toast, no download
    AutoDownload,   // Check, download, badge + toast, prompt restart
    AutoInstall     // Check, download, prompt restart immediately
}

public enum UpdateChannel
{
    Stable,
    Beta,
    Alpha
}
