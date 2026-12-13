using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit5.ViewModels.WorldPanels;
using System;
using System.ComponentModel;

namespace TEdit5.Views.WorldPanels;

public partial class WorldPropertiesPanel : UserControl
{
    public WorldPropertiesPanel() => InitializeComponent();

    private WorldPropertiesViewModel? _subscribed;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        AttachModel();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        DetachModel();
        base.OnUnloaded(e);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (IsLoaded) AttachModel();
    }

    private void AttachModel()
    {
        DetachModel();
        if (DataContext is not WorldPropertiesViewModel model) return;
        _subscribed = model;
        model.World.PropertyChanged += OnWorldChanged;
        model.Refresh();
    }

    private void DetachModel()
    {
        if (_subscribed == null) return;
        _subscribed.World.PropertyChanged -= OnWorldChanged;
        _subscribed = null;
    }

    private void OnWorldChanged(object? sender, PropertyChangedEventArgs e) => _subscribed?.Refresh(e.PropertyName);
}
