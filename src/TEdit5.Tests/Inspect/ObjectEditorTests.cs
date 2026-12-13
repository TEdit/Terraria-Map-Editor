using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using TEdit5.Views.Inspect;

namespace TEdit5.Tests.Inspect;

public class ObjectEditorTests
{
    private static World CreateWorld() => new(10, 12, nameof(ObjectEditorTests)) { Tiles = new Tile[12, 10] };

    [Fact]
    public void EntityMetadataChangesAreValidatedBeforeAnyWrite()
    {
        var world = CreateWorld();
        var sensor = new TileEntity { EntityType = TileEntityType.LogicSensor, PosX = 1, PosY = 1, Id = 42 };
        world.TileEntities.Add(sensor);
        world.TileEntities.Add(new TileEntity { PosX = 5, PosY = 5, Id = 43 });
        var draft = new ObjectDraft(world, ObjectTarget.From(sensor));
        var entity = draft.Entity!;
        entity.On = true;
        entity.Id = 43;
        Assert.False(draft.Save(world));
        Assert.False(sensor.On);
        entity.Id = 44;
        entity.PosX = 2;
        Assert.False(draft.Save(world));
        Assert.Equal(42, sensor.Id);
        world.Tiles[2, 1] = new Tile { IsActive = true, Type = (ushort)TileType.LogicSensor };
        Assert.True(draft.Save(world));
        Assert.Equal(44, sensor.Id);
        Assert.Equal(2, sensor.PosX);
        Assert.True(sensor.On);
    }

    [Fact]
    public void MannequinSlotsUseEquipmentAndDyeLabelsAndRejectChangedCollections()
    {
        var world = CreateWorld();
        var mannequin = TileEntity.CreateForTile(new Tile { Type = (ushort)TileType.DisplayDoll }, 1, 1, 1);
        world.TileEntities.Add(mannequin);
        var draft = new ObjectDraft(world, ObjectTarget.From(mannequin));
        Assert.Contains(Language.specialtile_label_head, draft.Slots[0].Label);
        Assert.Same(WorldConfiguration.ArmorHeadItems, draft.Slots[0].Choices);
        Assert.Contains(Language.specialtile_label_mount, draft.Slots[8].Label);
        Assert.Contains(Language.player_equip_label_dye, draft.Slots[9].Label);
        Assert.Same(WorldConfiguration.DyeItems, draft.Slots[9].Choices);
        Assert.Contains(Language.specialtile_label_weapon, draft.Slots[^1].Label);
        draft.Slots[0].Replace(new Item(1, 1));
        mannequin.Items.Clear();
        Assert.False(draft.Save(world));
    }

    [AvaloniaFact]
    public void BulkChestCommandsOperateOnDraftAndSlotCommandsPreservePrefix()
    {
        var world = CreateWorld();
        var chest = new Chest(3, 3);
        chest.Items[0] = new Item(1, 1, 2);
        world.Chests.Add(chest);
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(world, tools, tools.TilePicker);
        document.Inspection.OpenObject(chest);
        var editor = InspectPanelFactory.Create(SidebarTab.SpecialTiles, document);
        var window = new Window { Width = 380, Height = 750, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.Contains(window.GetVisualDescendants().OfType<TEdit5.Views.TilePreview>(),
                preview => preview.Kind == "Item" && preview.Id == 1);
            void Click(string label, int? slotIndex = null)
            {
                window.UpdateLayout();
                var button = window.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.GetVisualAncestors().OfType<ListBoxItem>().FirstOrDefault()?.DataContext ==
                        (slotIndex == null ? null : window.GetVisualDescendants().OfType<ListBox>()
                            .Single(list => list.ItemsSource is List<SlotDraft>).Items[slotIndex.Value]))
                    .Single(b => Equals(AutomationProperties.GetName(b), label) || Equals(b.Content, label));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            Click(Language.menu_copyfirstitem);
            Click(Language.menu_pasteall);
            Assert.Equal(0, chest.Items[1].NetId);
            Click(Language.specialtile_button_save);
            Assert.All(chest.Items, i => Assert.Equal(2, i.Prefix));
            Assert.NotSame(chest.Items[0], chest.Items[1]);
            Click(Language.chest_clear_all_items_tooltip);
            Click(Language.specialtile_button_cancel);
            Click(Language.menu_edit_copy);
            Click(Language.common_clear);
            Click(Language.menu_edit_paste, 0);
            Click(Language.specialtile_button_save);
            Assert.Equal(1, chest.Items[0].NetId);
            Assert.Equal(2, chest.Items[0].Prefix);
            Assert.Equal(1, chest.Items[1].NetId);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void EntityPanelSelectsFirstRowAndCommitsNetIdAndNamedPrefixOnSave()
    {
        var world = CreateWorld();
        var frame = new TileEntity { EntityType = TileEntityType.ItemFrame, NetId = 1, StackSize = 1 };
        world.TileEntities.Add(frame);
        var tools = new ToolSelectionViewModel([]);
        using var document = new DocumentViewModel(world, tools, tools.TilePicker);
        var editor = InspectPanelFactory.Create(SidebarTab.TileEntities, document);
        var window = new Window { Width = 380, Height = 680, Content = editor };
        try
        {
            window.Show();
            window.UpdateLayout();
            var idLabel = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(t => t.Text == Language.ResourceManager.GetString("tileentity_net_id"));
            var input = Assert.IsType<Grid>(idLabel.Parent).Children.OfType<NumericUpDown>().Single();
            input.Value = 2;
            var prefix = window.GetVisualDescendants().OfType<ComboBox>().Single();
            prefix.SelectedIndex = 1;
            Assert.Equal(1, frame.NetId);
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.specialtile_button_save));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, frame.NetId);
            Assert.Equal(1, frame.Prefix);
        }
        finally { window.Close(); }
    }
}
