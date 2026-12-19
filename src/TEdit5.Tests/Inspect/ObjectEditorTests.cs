using TEdit.Editor.Undo;
using TEdit.Editor.Session;
using TEdit.Editor.Edits;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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

    [Test]
    public async Task EntityMetadataChangesAreValidatedBeforeAnyWrite()
    {
        var world = CreateWorld();
        var sensor = new TileEntity { EntityType = TileEntityType.LogicSensor, PosX = 1, PosY = 1, Id = 42 };
        world.TileEntities.Add(sensor);
        world.TileEntities.Add(new TileEntity { PosX = 5, PosY = 5, Id = 43 });
        using var session = new EditorSession(world, new(), new TemporaryUndoStorage());
        var draft = new ObjectDraft(world, ObjectTarget.From(sensor));
        var regions = new List<(int, int, int, int)>();
        session.TilesChanged += (x, y, h, w) => regions.Add((x, y, h, w));
        using var other = new EditorSession(CreateWorld(), new(), new TemporaryUndoStorage());
        draft.Commit(other).ShouldBeFalse();
        other.IsModified.ShouldBeFalse();
        var entity = draft.Entity!;
        entity.On = true;
        entity.Id = 43;
        await Assert.That(draft.Commit(session)).IsFalse();
        await Assert.That(sensor.On).IsFalse();
        entity.Id = 44;
        entity.PosX = 2;
        await Assert.That(draft.Commit(session)).IsFalse();
        await Assert.That(sensor.Id).IsEqualTo(42);
        session.IsModified.ShouldBeFalse();
        regions.ShouldBeEmpty();
        world.Tiles[2, 1] = new Tile { IsActive = true, Type = (ushort)TileType.LogicSensor };
        await Assert.That(draft.Commit(session)).IsTrue();
        session.IsModified.ShouldBeTrue();
        regions.ShouldBe([(1, 1, 1, 1), (2, 1, 1, 1)]);
        await Assert.That(sensor.Id).IsEqualTo(44);
        await Assert.That(sensor.PosX).IsEqualTo(2);
        await Assert.That(sensor.On).IsTrue();

        // Moving the source invalidates the draft's original anchor.
        entity.On = false;
        draft.Commit(session).ShouldBeFalse();
        sensor.On.ShouldBeTrue();
        regions.Count.ShouldBe(2);
    }

    [Test]
    public async Task MannequinSlotsUseEquipmentAndDyeLabelsAndRejectChangedCollections()
    {
        var world = CreateWorld();
        var mannequin = TileEntity.CreateForTile(new Tile { Type = (ushort)TileType.DisplayDoll }, 1, 1, 1);
        world.TileEntities.Add(mannequin);
        using var session = new EditorSession(world, new(), new TemporaryUndoStorage());
        var draft = new ObjectDraft(world, ObjectTarget.From(mannequin));
        await Assert.That(draft.Slots[0].Label).Contains(Language.specialtile_label_head);
        await Assert.That(draft.Slots[0].Choices).IsSameReferenceAs(WorldConfiguration.ArmorHeadItems);
        await Assert.That(draft.Slots[8].Label).Contains(Language.specialtile_label_mount);
        await Assert.That(draft.Slots[9].Label).Contains(Language.player_equip_label_dye);
        await Assert.That(draft.Slots[9].Choices).IsSameReferenceAs(WorldConfiguration.DyeItems);
        await Assert.That(draft.Slots[^1].Label).Contains(Language.specialtile_label_weapon);
        draft.Slots[0].Replace(new Item(1, 1));
        mannequin.Items.Clear();
        await Assert.That(draft.Commit(session)).IsFalse();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task BulkChestCommandsOperateOnDraftAndSlotCommandsPreservePrefix()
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
            await Assert.That(window.GetVisualDescendants().OfType<TEdit5.Views.TilePreview>()).Contains(preview => preview.Kind == "Item" && preview.Id == 1);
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
            var list = editor.GetVisualDescendants().OfType<ListBox>().Single(l => l.ItemsSource is List<SlotDraft>);
            var row = list.ContainerFromIndex(0)!.TranslatePoint(new Point(10, 10), window)!.Value;
            window.MouseMove(row);
            window.MouseDown(row, MouseButton.Left);
            window.MouseUp(row, MouseButton.Left);
            window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.A, RawInputModifiers.Control);
            list.SelectedItems!.Count.ShouldBe(chest.Items.Count);
            Click(Language.menu_pasteall);
            await Assert.That(chest.Items[1].NetId).IsEqualTo(0);
            Click(Language.specialtile_button_save);
            foreach (var i in chest.Items) i.Prefix.ShouldBe((byte)2);
            await Assert.That(chest.Items[1]).IsNotSameReferenceAs(chest.Items[0]);
            Click(Language.chest_clear_all_items_tooltip);
            Click(Language.specialtile_button_cancel);
            Click(Language.menu_edit_copy);
            Click(Language.common_clear);
            Click(Language.menu_edit_paste, 0);
            Click(Language.specialtile_button_save);
            await Assert.That(chest.Items[0].NetId).IsEqualTo(1);
            await Assert.That(chest.Items[0].Prefix).IsEqualTo(2);
            await Assert.That(chest.Items[1].NetId).IsEqualTo(1);
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task EntityPanelSelectsFirstRowAndCommitsNetIdAndNamedPrefixOnSave()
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
            var input = idLabel.Parent.ShouldBeOfType<Grid>().Children.OfType<NumericUpDown>().Single();
            input.Value = 2;
            var prefix = window.GetVisualDescendants().OfType<SlotPicker<byte>>().Single();
            var popup = prefix.Flyout.ShouldBeOfType<Flyout>();
            prefix.Focus();
            popup.ShowAt(prefix);
            Dispatcher.UIThread.RunJobs();
            var choices = popup.Content.ShouldBeOfType<DockPanel>().Children.OfType<ListBox>().Single();
            choices.SelectedItem = (byte)1;
            choices.SelectedItem.ShouldBe((byte)1);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            await Assert.That(frame.NetId).IsEqualTo(1);
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, Language.specialtile_button_save));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Assert.That(frame.NetId).IsEqualTo(2);
            await Assert.That(frame.Prefix).IsEqualTo(1);
        }
        finally { window.Close(); }
    }
}
