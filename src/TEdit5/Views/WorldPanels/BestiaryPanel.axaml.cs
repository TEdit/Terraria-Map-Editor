using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit5.ViewModels.WorldPanels;
using TEdit.Properties;
using TEdit5.Services;

namespace TEdit5.Views.WorldPanels;

public partial class BestiaryPanel : UserControl
{
    public BestiaryPanel() => InitializeComponent();

    private BestiaryViewModel Model => (BestiaryViewModel)DataContext!;

    private void Sort(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: NpcColumn column }) Model.Sort(column);
    }

    private void Load(object? sender, RoutedEventArgs e) => Model.Load();
    private void Tally(object? sender, RoutedEventArgs e) => Model.UpdateKillTally();

    private async void Reset(object? sender, RoutedEventArgs e)
    {
        if (await DialogService.ConfirmAsync(this, Language.dialog_reset_bestiary_title, Language.dialog_reset_bestiary_prompt))
            Model.Reset();
    }

    private async void Complete(object? sender, RoutedEventArgs e)
    {
        if (await DialogService.ConfirmAsync(this, Language.dialog_complete_bestiary_title, Language.dialog_complete_bestiary_prompt))
            Model.Complete();
    }

    private async void Save(object? sender, RoutedEventArgs e)
    {
        if (await DialogService.ConfirmAsync(this, Language.dialog_save_bestiary_title, Language.dialog_save_bestiary_prompt))
            Model.Save();
    }
}
