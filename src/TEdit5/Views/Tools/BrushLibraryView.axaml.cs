using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit5.ViewModels;

namespace TEdit5.Views.Tools;

public partial class BrushLibraryView : UserControl
{
    public BrushLibraryView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Watch(VisualRoot == null ? null : DataContext as ToolSelectionViewModel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Watch(DataContext as ToolSelectionViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Watch(null);
        base.OnDetachedFromVisualTree(e);
    }

    private ToolSelectionViewModel? _tools;
    private void Watch(ToolSelectionViewModel? tools)
    {
        if (_tools != null)
        {
            _tools.Brush.PropertyChanged -= Changed;
            _tools.TilePicker.PropertyChanged -= Changed;
        }
        _tools = tools;
        if (_tools == null) return;
        _tools.Brush.PropertyChanged += Changed;
        _tools.TilePicker.PropertyChanged += Changed;
        Refresh();
    }

    private void Changed(object? sender, PropertyChangedEventArgs args) => Refresh();

    private void Refresh(bool available = true)
    {
        if (DataContext is not ToolSelectionViewModel tools) return;
        Primary.Text = BrushPreset.Capture(tools).Description;
        Unavailable.IsVisible = !available;
    }

    private void CopyPrimary(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolSelectionViewModel tools) Refresh(tools.Library.SetSecondary());
    }

    private void SwapBrushes(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ToolSelectionViewModel tools) return;
        tools.Library.Swap();
        Refresh();
    }

    private void SaveBrushClick(object? sender, RoutedEventArgs e) => Save(false);
    private void SaveMaskClick(object? sender, RoutedEventArgs e) => Save(true);

    private void Save(bool mask)
    {
        if (DataContext is not ToolSelectionViewModel tools) return;
        if (string.IsNullOrWhiteSpace(PresetName.Text))
        {
            PresetName.Focus();
            return;
        }
        bool saved = tools.Library.Save(PresetName.Text, mask);
        Refresh(saved);
        if (!saved) return;
        PresetName.Clear();
        Lists.SelectedIndex = 0;
    }

    private void LoadEntry(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolSelectionViewModel tools && sender is Button { DataContext: PaletteEntry entry })
            Refresh(tools.Library.Load(entry));
    }

    private void LoadRecentMask(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolSelectionViewModel tools && sender is Button { DataContext: PaletteEntry { Mask: { } mask } })
            Refresh(tools.Library.Load(new PaletteEntry("", null, mask)));
    }

    private void AssignEntry(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolSelectionViewModel tools && sender is Button { DataContext: PaletteEntry { Brush: { } brush } })
            Refresh(tools.Library.SetSecondary(brush));
    }

    private void RemoveEntry(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ToolSelectionViewModel tools && sender is Button { DataContext: PaletteEntry entry })
            tools.Library.Saved.Remove(entry);
    }
}
