using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using TEdit.Terraria.Player;
using TEdit5.ViewModels.Player;

namespace TEdit5.Views.Player;

public partial class PlayerSlotsPanel : UserControl
{
    public PlayerSlotsPanel()
    {
        InitializeComponent();
        SlotList.SizeChanged += (_, e) => SlotList.Classes.Set("compact", e.NewSize.Width < 300);
        this.ObserveContentVersion(() => Slots?.RefreshContentVersion());
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Slots is { } model)
            SlotList.SelectionMode = model.Stackable ? SelectionMode.Multiple : SelectionMode.Single;
    }

    private PlayerSlotsViewModel? Slots => DataContext as PlayerSlotsViewModel;
    private void CopyItem(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PlayerSlot slot }) Slots?.Copy(slot);
    }

    private void PasteItem(object? sender, RoutedEventArgs e) => ApplySelection(sender, (slots, item) => slots.Paste(item));
    private void ClearItem(object? sender, RoutedEventArgs e) => ApplySelection(sender, (slots, item) => slots.Clear(item));
    private void MaxStack(object? sender, RoutedEventArgs e) => ApplySelection(sender, (slots, item) => slots.MaxStack(item));

    private void ApplySelection(object? sender, Action<PlayerSlotsViewModel, PlayerSlot> action)
    {
        if (Slots is not { } slots) return;
        var selected = SlotList.SelectedItems?.OfType<PlayerSlot>().ToArray() ?? [];
        if (sender is Button { DataContext: PlayerSlot row } && (!slots.Stackable || !selected.Contains(row)))
            action(slots, row);
        else
            foreach (var item in selected) action(slots, item);
    }

    private void ApplyDye(object? sender, RoutedEventArgs e)
    {
        if (Slots is not { } slots || DyePicker.SelectedItem is not ItemChoice dye || !slots.DyeChoices.Contains(dye)) return;
        slots.AssignDye(new PlayerItem(dye.Id, 1));
        DyePicker.SelectedItem = null;
        DyePicker.Text = string.Empty;
    }

    private void ClearDye(object? sender, RoutedEventArgs e) => Slots?.AssignDye(new PlayerItem());

    private void ApplyItem(object? sender, RoutedEventArgs e)
    {
        if (Slots is not { } slots || ItemPicker.SelectedItem is not ItemChoice item || !slots.Choices.Contains(item)) return;
        slots.Assign(new PlayerItem(item.Id, 1));
        ItemPicker.SelectedItem = null;
        ItemPicker.Text = string.Empty;
    }
}
