using System;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.Views;

public partial class SponsorLinks : UserControl
{
    public SponsorLinks()
    {
        InitializeComponent();
        Patreon.Text = Language.ResourceManager.GetString("sponsor_patreon")!.ToUpper(CultureInfo.CurrentUICulture);
        Discord.Text = Language.ResourceManager.GetString("sponsor_discord");
        GitHub.Text = Language.ResourceManager.GetString("sponsor_github");
    }

    private void SupportClicked(object? sender, RoutedEventArgs e) => Launch("https://www.patreon.com/bePatron?u=2278324");
    private void DiscordClicked(object? sender, RoutedEventArgs e) => Launch("https://discord.gg/xHcHd7mfpn");
    private void GitHubClicked(object? sender, RoutedEventArgs e) => Launch("https://github.com/TEdit/Terraria-Map-Editor");

    private async void Launch(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception e) { await DialogService.MessageAsync(this, Language.common_error, e.Message); }
    }
}
