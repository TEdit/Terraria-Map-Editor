using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Controls;
using TEdit5.Services;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.ViewModels;

namespace TEdit5.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        string? content = SpritePreviews.ContentDirectory;
        string? exe = content == null ? null : Path.Combine(Path.GetDirectoryName(content)!, "Terraria.exe");
        string? terrariaVersion = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion : null;
        var info = new StringBuilder();
        info.AppendLine($"{MainWindowViewModel.Product} {typeof(App).Assembly.GetName().Version}").AppendLine();
        void Field(string name, string value) => info.AppendLine($"{name}  {value}");
        Field(Language.about_compatible_version, WorldConfiguration.CompatibleVersion.ToString());
        Field(Language.about_terraria_version, terrariaVersion ?? Language.about_terraria_not_found);
        Field(Language.about_textures_available, SpritePreviews.IsAvailable ? Language.common_yes : Language.common_no);
        info.AppendLine(Language.about_content_path).AppendLine(content ?? Language.about_terraria_not_found);
        info.AppendLine().AppendLine(Language.about_data_stats);
        Field(Language.about_tiles_loaded, WorldConfiguration.TileProperties.Count.ToString("N0"));
        Field(Language.about_walls_loaded, WorldConfiguration.WallProperties.Count.ToString("N0"));
        Field(Language.about_items_loaded, WorldConfiguration.ItemProperties.Count.ToString("N0"));
        info.AppendLine().AppendLine(Language.about_system);
        Field(Language.ResourceManager.GetString("about_os")!, RuntimeInformation.OSDescription);
        Field(Language.ResourceManager.GetString("about_runtime")!, RuntimeInformation.FrameworkDescription);
        Info.Text = info.ToString();
    }
}
