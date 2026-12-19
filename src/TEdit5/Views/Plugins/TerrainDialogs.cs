using TEdit.Editor.Edits;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TEdit.Properties;
using TEdit5.Services;
using TEdit5.Services.Plugins;
using TEdit5.ViewModels;

namespace TEdit5.Views.Plugins;

internal sealed class TerrainDialogs : Window
{
    internal StackPanel Fields { get; } = new() { Spacing = 5, Margin = new Thickness(0, 0, 12, 0) };
    internal WrapPanel Actions { get; } = new() { HorizontalAlignment = HorizontalAlignment.Right };
    internal Button Submit { get; }

    internal TerrainDialogs(Window owner, string title, string button, double width = 440, double height = 400)
    {
        Title = title;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(width, Math.Max(300, owner.Bounds.Width));
        Height = Math.Min(height, Math.Max(220, owner.Bounds.Height - 40));
        MinWidth = 280;
        MinHeight = 190;
        var cancel = ActionButton(Language.common_cancel);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close(false);
        Submit = ActionButton(button);
        Submit.IsDefault = true;
        Submit.Click += (_, _) => Close(true);
        Actions.Children.Add(cancel);
        Actions.Children.Add(Submit);
        DockPanel.SetDock(Actions, Dock.Bottom);
        Actions.Margin = new Thickness(0, 10, 0, 0);
        Content = new DockPanel
        {
            Margin = new Thickness(14),
            Children = { Actions, new ScrollViewer { Content = Fields } }
        };
    }

    internal static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    internal static Button ActionButton(string text) => new()
    {
        Content = Label(text), Margin = new Thickness(3), MinWidth = 72, MaxWidth = 220
    };

    internal T Add<T>(T control) where T : Control
    {
        Fields.Children.Add(control);
        return control;
    }

    private CheckBox Check(string text, bool value = false) =>
        Add(new CheckBox { Content = Label(text), IsChecked = value, HorizontalAlignment = HorizontalAlignment.Stretch });

    private TextBox Input(string label)
    {
        Add(Label(label));
        return Add(new TextBox());
    }

    private static int Seed(TextBox input) =>
        string.IsNullOrEmpty(input.Text) ? (int)DateTime.Now.Ticks : input.Text.GetHashCode();

    internal static async Task ShuffleAsync(Window owner, DocumentViewModel doc)
    {
        var form = new TerrainDialogs(owner, Language.plugin_blockshuffle_title, Language.plugin_blockshuffle_shuffle_button, 460, 510);
        var seed = form.Input(Language.plugin_seed_label);
        bool active = doc.Selection.IsActive;
        var selection = new RadioButton { Content = Label(Language.plugin_blockshuffle_scope_selection), IsEnabled = active, IsChecked = active };
        var world = new RadioButton { Content = Label(Language.plugin_blockshuffle_scope_world), IsChecked = !active };
        form.Add(new WrapPanel { Children = { Label(Language.plugin_blockshuffle_shuffle_label), selection, world } });
        var terrain = form.Check(Language.plugin_blockshuffle_tiles_only);
        ToolTip.SetTip(terrain, Language.plugin_blockshuffle_tiles_only_tooltip);
        var framed = form.Check(Language.plugin_blockshuffle_include_entities);
        var supports = form.Check(Language.plugin_blockshuffle_keep_below_entities, true);
        var undo = form.Check(Language.plugin_blockshuffle_enable_undo, true);
        terrain.IsCheckedChanged += (_, _) =>
        {
            framed.IsEnabled = terrain.IsChecked != true;
            supports.Content = Label(terrain.IsChecked == true
                ? Language.plugin_blockshuffle_keep_supports : Language.plugin_blockshuffle_keep_below_entities);
        };
        framed.IsCheckedChanged += async (_, _) =>
        {
            if (framed.IsChecked == true)
                await DialogService.MessageAsync(form, Language.plugin_blockshuffle_entity_info_title, Language.plugin_blockshuffle_entity_info);
        };
        var caption = form.Add(Label(string.Empty));
        var chance = form.Add(new Slider { Minimum = 5, Maximum = 100, Value = 100,
            SmallChange = 5, LargeChange = 10, TickFrequency = 5, IsSnapToTickEnabled = true });
        void UpdateCaption() => caption.Text = $"{Language.plugin_blockshuffle_empty_percent} {chance.Value:0}%";
        chance.ValueChanged += (_, _) => UpdateCaption();
        UpdateCaption();
        var walls = form.Check(Language.plugin_blockshuffle_count_walls, true);
        var liquids = form.Check(Language.plugin_blockshuffle_count_liquids);
        var all = form.Check(Language.plugin_blockshuffle_apply_chance_all);
        all.IsCheckedChanged += (_, _) => walls.IsEnabled = liquids.IsEnabled = all.IsChecked != true;
        if (!await form.ShowDialog<bool>(owner)) return;
        await TerrainTools.ShuffleAsync(doc.Session, new(Seed(seed), selection.IsChecked == true, undo.IsChecked == true,
            terrain.IsChecked == true, framed.IsChecked == true, supports.IsChecked == true, (int)chance.Value,
            walls.IsChecked == true, liquids.IsChecked == true, all.IsChecked == true));
    }

    internal static async Task RandomizeAsync(Window owner, DocumentViewModel doc)
    {
        var form = new TerrainDialogs(owner, Language.plugin_randomizer_title, Language.plugin_randomizer_randomize, 440, 355);
        var seed = form.Input(Language.plugin_seed_label);
        var selected = form.Check(Language.plugin_randomizer_only_selection);
        selected.IsEnabled = doc.Selection.IsActive;
        var undo = form.Check(Language.plugin_randomizer_enable_undo);
        var walls = form.Check(Language.plugin_randomizer_bg_walls);
        var keep = form.Check(Language.plugin_randomizer_no_disappearing);
        var dependent = form.Check(Language.plugin_randomizer_satisfy_conditions);
        var gravity = form.Check(Language.plugin_randomizer_gravity_blocks);
        if (!await form.ShowDialog<bool>(owner)) return;
        await TerrainTools.RandomizeAsync(doc.Session, new(Seed(seed), selected.IsChecked == true, undo.IsChecked == true,
            walls.IsChecked == true, keep.IsChecked == true, dependent.IsChecked == true, gravity.IsChecked == true));
    }

    internal static async Task RemoveAsync(Window owner, DocumentViewModel doc)
    {
        var title = Language.plugin_removetile_title;
        var form = new TerrainDialogs(owner, title, Language.common_remove, 480, 300);
        var blocks = form.Input(Language.plugin_removetile_hint_blocks);
        var walls = form.Input(Language.plugin_removetile_hint_walls);
        void Update() => form.Submit.IsEnabled = !string.IsNullOrWhiteSpace(blocks.Text) || !string.IsNullOrWhiteSpace(walls.Text);
        blocks.TextChanged += (_, _) => Update();
        walls.TextChanged += (_, _) => Update();
        Update();
        if (!await form.ShowDialog<bool>(owner) ||
            !await DialogService.ConfirmAsync(owner, title, Language.dialog_removetile_prompt)) return;
        int removed = await TerrainTools.RemoveAsync(doc.Session, blocks.Text ?? "", walls.Text ?? "");
        await DialogService.MessageAsync(owner, title, string.Format(Language.dialog_removetile_result, removed));
    }

    internal static async Task GenerateOreAsync(Window owner, DocumentViewModel doc)
    {
        var form = new TerrainDialogs(owner, Language.plugin_ore_title, Language.common_generate, 620, 605);
        var choices = new List<(ushort Id, Func<bool> Selected)>();
        void Tier(string label, ushort id, string name, ushort alt, string altName, bool both = false)
        {
            var row = new WrapPanel();
            RadioButton Choice(string caption, bool selected = false)
            {
                var radio = new RadioButton { Content = Label(caption), IsChecked = selected, GroupName = id.ToString(),
                    Margin = new Thickness(0, 0, 8, 0) };
                row.Children.Add(radio);
                return radio;
            }
            var pair = Choice(Language.common_both, both);
            var first = Choice(name);
            var second = Choice(altName);
            Choice(Language.plugin_ore_none, !both);
            choices.Add((id, () => pair.IsChecked == true || first.IsChecked == true));
            choices.Add((alt, () => pair.IsChecked == true || second.IsChecked == true));
            Row(label, row);
        }
        void Row(string tier, Control options)
        {
            var text = Label(tier);
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(options, 1);
            form.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("85,*"), ColumnSpacing = 6, Children = { text, options } });
        }
        void Single(string tier, ushort id, string caption)
        {
            var choice = new CheckBox { Content = Label(caption) };
            Row(tier, choice);
            choices.Add((id, () => choice.IsChecked == true));
        }
        Tier(Language.plugin_ore_tier_1, 7, Language.plugin_ore_copper, 166, Language.plugin_ore_tin, true);
        Tier(Language.plugin_ore_tier_2, 6, Language.plugin_ore_iron, 167, Language.plugin_ore_lead, true);
        Tier(Language.plugin_ore_tier_3, 9, Language.plugin_ore_silver, 168, Language.plugin_ore_tungsten, true);
        Tier(Language.plugin_ore_tier_4, 8, Language.plugin_ore_gold, 169, Language.plugin_ore_platinum, true);
        Single(Language.plugin_ore_tier_5, 37, Language.plugin_ore_meteorite);
        Tier(Language.plugin_ore_tier_6, 22, Language.plugin_ore_demonite, 204, Language.plugin_ore_crimtane);
        Single(Language.plugin_ore_tier_7, 56, Language.plugin_ore_obsidian);
        Single(Language.plugin_ore_tier_8, 58, Language.plugin_ore_hellstone);
        Tier(Language.plugin_ore_tier_9, 107, Language.plugin_ore_cobalt, 221, Language.plugin_ore_palladium);
        Tier(Language.plugin_ore_tier_10, 108, Language.plugin_ore_mythril, 222, Language.plugin_ore_orichalcum);
        Tier(Language.plugin_ore_tier_11, 111, Language.plugin_ore_adamantite, 223, Language.plugin_ore_titanium);
        Single(Language.plugin_ore_tier_12, 211, Language.plugin_ore_chlorophyte);
        Single(Language.plugin_ore_tier_13, 408, Language.plugin_ore_luminite);
        form.Add(new Separator());
        var ash = form.Check(Language.plugin_ore_convert_ash, true);
        var selected = form.Check(Language.plugin_ore_only_selection);
        selected.IsEnabled = doc.Selection.IsActive;
        var undo = form.Check(Language.plugin_ore_enable_undo, true);
        if (!await form.ShowDialog<bool>(owner)) return;
        List<ushort> ores = [];
        foreach (var choice in choices)
            if (choice.Selected()) ores.Add(choice.Id);
        await TerrainTools.OreAsync(doc.Session, ores, selected.IsChecked == true, undo.IsChecked == true, ash.IsChecked == true, (int)DateTime.Now.Ticks);
    }
}
