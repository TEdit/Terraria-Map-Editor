using System;
using System.Windows;
using Wpf.Ui.Controls;
using TEdit.UI;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;

namespace TEdit.Editor.Plugins;

public partial class BlockShufflePluginView : FluentWindow
{
    public int Seed { get; private set; }
    public bool OnlySelection { get; private set; }
    public bool IncludeTileEntities { get; private set; }
    public bool TilesOnly { get; private set; }
    public bool SensitivePlatform { get; private set; }
    public bool EnableUndo { get; private set; }
    public int ReplaceEmptyPercentage { get; private set; }
    public bool ConsiderWallEmpty { get; private set; }
    public bool ConsiderLiquidEmpty { get; private set; }
    public bool ConsiderEverything { get; private set; }

    public BlockShufflePluginView(bool activeSelection)
    {
        InitializeComponent();
        WindowSizing.SizeFromContent(this);
        if (activeSelection)
            SelectionRadio.IsChecked = true;
        else
        {
            SelectionRadio.IsEnabled = false;
            WorldRadio.IsChecked = true; //Doesn't update when set in .xaml
        }
    }

    private void OkButtonClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (SeedTextBox.Text == "") Seed = (int)DateTime.Now.Ticks;
            else Seed = SeedTextBox.Text.GetHashCode();
            OnlySelection = SelectionRadio.IsChecked ?? false;
            TilesOnly = TilesOnlyCheckBox.IsChecked == true;
            IncludeTileEntities = !TilesOnly && IncludeTileEntitiesCheckBox.IsChecked == true;
            SensitivePlatform = SensitivePlatformCheckBox.IsChecked ?? false;
            EnableUndo = UndoCheckBox.IsChecked ?? false;
            ReplaceEmptyPercentage = (int)ReplaceEmptySlider.Value;
            if (ReplaceEmptyPercentage > 100) ReplaceEmptyPercentage = 100;
            if (ReplaceEmptyPercentage < 5) ReplaceEmptyPercentage = 5;
            ConsiderWallEmpty = ReplaceWallCheckBox.IsChecked ?? false;
            ConsiderLiquidEmpty = ReplaceLiquidCheckBox.IsChecked ?? false;
            ConsiderEverything = ReplaceEverythingCheckBox.IsChecked ?? false;
            this.DialogResult = true;
            this.Close();
        }
        catch (System.Exception)
        {
            this.DialogResult = false;
            this.Close();
        }
    }

    private void CancelButtonClick(object sender, RoutedEventArgs e)
    {
        this.DialogResult = false;
        this.Close();
    }

    private void ReplaceEverythingCheckBox_Checked(object sender, RoutedEventArgs e)
    {
        ReplaceWallCheckBox.IsEnabled = false;
        ReplaceLiquidCheckBox.IsEnabled = false;
    }
    private void ReplaceEverythingCheckBox_Unchecked(object sender, RoutedEventArgs e)
    {
        ReplaceWallCheckBox.IsEnabled = true;
        ReplaceLiquidCheckBox.IsEnabled = true;
    }

    private void IncludeTileEntitiesCheckBox_Checked(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(Properties.Language.plugin_blockshuffle_entity_info,
                        Properties.Language.plugin_blockshuffle_entity_info_title, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
