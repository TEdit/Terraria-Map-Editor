using System;
using System.IO;
using Microsoft.Win32;

using TEdit.ViewModel;

namespace TEdit.Editor.Plugins
{
    public class PlayerMapRenderer : BasePlugin
    {
        // Constructor for PlayerMapRenderer
        public PlayerMapRenderer(WorldViewModel worldViewModel) : base(worldViewModel)
        {
            Name = "Render Player .map File";
            TitleKey = "plugin_playermap_menu";
        }

        // Method to execute the plugin functionality
        protected override async System.Threading.Tasks.Task ExecuteCoreAsync()
        {
            // Ensure the world is loaded
            if (_wvm.CurrentWorld == null) return;

            // Prompt user to select the player file
            OpenFileDialog openFileDialog = new()
            {
                InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\Terraria\Players"),
                Filter = "Player Files (*.plr)|*.plr",
                Title = Properties.Language.dialog_select_player_file
            };

            if (openFileDialog.ShowDialog() == true)
            {
                // Use a try statement
                try
                {
                    string selectedFilePath = openFileDialog.FileName;

                    // Extract the filename without extension
                    string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(selectedFilePath);

                    // Create a new folder with the filename in the InitialDirectory path
                    string newFolderPath = Path.Combine(openFileDialog.InitialDirectory, fileNameWithoutExtension);
                    Directory.CreateDirectory(newFolderPath);

                    // Generate the .map file and save it to the players folder
                    await PlayerMapFile.BuildMapAsync(_wvm.CurrentWorld, newFolderPath);

                    // Show the completion
                    await App.DialogService.ShowAlertAsync(Properties.Language.plugin_playermap_title, Properties.Language.plugin_playermap_completed);
                }
                catch (Exception ex)
                {
                    await App.DialogService.ShowExceptionAsync(ex.ToString());
                }
            }
            else
            {
                // Handle the case where the user cancels the file selection
                await App.DialogService.ShowAlertAsync(Properties.Language.plugin_playermap_title, Properties.Language.plugin_playermap_no_file);
            }
        }
    }
}
