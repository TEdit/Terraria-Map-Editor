using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Services;
using TEdit5.ViewModels.WorldPanels;

namespace TEdit5.Views.WorldPanels;

public partial class NewWorldDialog : Window
{
    private CancellationTokenSource? _generation;

    public NewWorldDialog() : this(false) { }

    public NewWorldDialog(bool canGenerateOres)
    {
        InitializeComponent();
        DataContext = new NewWorldViewModel();
        GenerateOres.IsEnabled = canGenerateOres;
    }

    public static Task<World?> ShowAsync(Window owner, bool canGenerateOres = false) =>
        new NewWorldDialog(canGenerateOres) { MaxHeight = Math.Max(320, owner.Bounds.Height) }.ShowDialog<World?>(owner);

    private void Cancel(object? sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_generation != null)
        {
            _generation.Cancel();
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

    private async void Create(object? sender, RoutedEventArgs e)
    {
        if (_generation != null || DataContext is not NewWorldViewModel model) return;
        if (string.IsNullOrWhiteSpace(model.Draft.Title))
        {
            WorldName.Focus();
            return;
        }

        using var generation = _generation = new CancellationTokenSource();
        Options.IsEnabled = CreateButton.IsEnabled = false;
        ProgressArea.IsVisible = true;
        World? result;
        try
        {
            var progress = new Progress<int>(value => GenerationProgress.Value = value);
            result = await model.CreateAsync(progress, generation.Token);
        }
        catch (OperationCanceledException)
        {
            result = null;
        }
        catch (Exception ex)
        {
            await DialogService.MessageAsync(this, Language.common_error, ex.Message);
            return;
        }
        finally
        {
            _generation = null;
            Options.IsEnabled = CreateButton.IsEnabled = true;
            ProgressArea.IsVisible = false;
        }
        Close(generation.IsCancellationRequested ? null : result);
    }
}
