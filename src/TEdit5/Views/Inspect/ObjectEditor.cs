using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using TEdit.Configuration;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit.Terraria.Objects;
using TEdit.ViewModel;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Inspect;
using static TEdit5.Views.Inspect.InspectPanelFactory;

namespace TEdit5.Views.Inspect;

internal sealed class ObjectEditor : UserControl
{
    private const double TargetRowHeight = 28;
    // Like the WPF item clipboard this survives changing chests and tabs. It never holds
    // a live Item belonging to an open world.
    private static Item? _itemClipboard;
    private readonly DocumentViewModel _document;
    private readonly bool _entitiesOnly;
    private readonly TextBox _search = new() { PlaceholderText = Language.picker_search_placeholder };
    private readonly ListBox _targets = new() { MaxHeight = 160 };
    private readonly DockPanel _body = new() { VerticalSpacing = 4 };
    private readonly ScrollViewer _editor = new() { IsScrollChainingEnabled = false };
    private readonly StackPanel _fields = new() { Spacing = 6, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Button _save = Button(Language.specialtile_button_save);
    private readonly Button _cancel = Button(Language.specialtile_button_cancel);
    private readonly Button _focus;
    private readonly TextBlock _status = Label("");
    // Keep edits attached to the original world object, never to a filtered row
    // index or coordinates that a different object could occupy after an edit.
    private readonly ConditionalWeakTable<object, ObjectDraft> _pending = new();
    private ObjectDraft? _draft;
    private bool _rebuildingTargets;
    private ObjectTarget[] _all = [];

    public ObjectEditor(DocumentViewModel document, bool entitiesOnly)
    {
        _document = document;
        _entitiesOnly = entitiesOnly;
        ScrollViewer.SetIsScrollChainingEnabled(_targets, false);
        _targets.Styles.Add(new Style(s => s.OfType<ListBoxItem>())
        {
            Setters = { new Setter(HeightProperty, TargetRowHeight), new Setter(PaddingProperty, new Thickness(7, 2)) }
        });
        CompactListScroll.Attach(_targets, TargetRowHeight);
        _targets.ItemTemplate = new FuncDataTemplate<ObjectTarget>((target, _) =>
        {
            if (target == null) return null;
            var text = RowLabel(target.ToString());
            var world = document.World;
            if (!world.ValidTileLocation(target.X, target.Y)) return text;
            var tile = world.Tiles[target.X, target.Y];
            if (!tile.IsActive) return text;
            return Row("Auto,*", new TilePreview { Id = tile.Type, U = tile.U, V = tile.V,
                Width = 22, Height = 22 }, text);
        });
        _search.TextChanged += (_, _) => FilterList();
        _targets.SelectionChanged += (_, _) =>
        {
            if (_rebuildingTargets) return;
            Edit(_targets.SelectedItem as ObjectTarget);
            PublishSelection();
        };
        _save.Click += (_, _) =>
        {
            if (_draft == null) return;
            using var operation = document.TryBeginOperation(Language.editor_tabs_special);
            if (operation == null) return;
            if (!_draft.Save(document.World))
            {
                _status.Text = Language.common_error;
                _status.IsVisible = true;
                return;
            }
            document.MarkModified();
            document.NotifyRegion(_draft.Target.X, _draft.Target.Y);
            if (_draft.Entity is { } entity && (entity.PosX != _draft.Target.X || entity.PosY != _draft.Target.Y))
                document.NotifyRegion(entity.PosX, entity.PosY);
            var source = _draft.Target.Source;
            _draft = null;
            Refresh(source);
        };
        _cancel.Click += (_, _) =>
        {
            var target = _draft?.Target;
            _draft = null;
            Edit(target);
        };
        _focus = ActionButton("ZoomIn20", Language.nbt_zoom_to_tile_tooltip, () =>
        {
            if (_draft != null && document.CanFocus) document.RequestFocus(_draft.Target.X, _draft.Target.Y);
        });
        var refresh = ActionButton("ArrowClockwise20", Language.common_refresh, () => Refresh(null));
        Grid searchRow;
        if (!entitiesOnly && document.World.TwldData != null)
        {
            var viewNbt = ActionButton("Database20", Language.nbt_explorer_title, () =>
            {
                document.Inspection.PendingNbtTarget = _draft?.Target;
                document.OpenPanel(SidebarTab.NbtExplorer);
            });
            searchRow = Row("*,Auto,Auto", _search, refresh, viewNbt);
        }
        else searchRow = Row("*,Auto", _search, refresh);
        var top = new StackPanel { Spacing = 4, Children = { searchRow, _targets } };
        _cancel.Background = SolidColorBrush.Parse("#D74637");
        _save.Background = SolidColorBrush.Parse("#398A3E");
        _cancel.Foreground = _save.Foreground = Brushes.White;
        var bottom = new StackPanel { Spacing = 4, Children = { _status, Row("Auto,*,*", _focus, _cancel, _save) } };
        DockPanel.SetDock(_editor, Dock.Top);
        _body.Children.Add(_editor);
        Content = Panel(entitiesOnly ? Language.sidebar_tileentity_title : Language.editor_tabs_special,
            _body, top, bottom);
        SizeChanged += (_, _) => SizeTargets();
        _body.SizeChanged += (_, _) => SizeEditor();
        AttachedToVisualTree += (_, _) =>
        {
            document.Inspection.PropertyChanged += OnObjectChanged;
            if (_draft == null || (!entitiesOnly && document.Inspection.SelectedObject is { } source &&
                !ReferenceEquals(source, _draft.Target.Source))) Refresh(entitiesOnly ? null : document.Inspection.SelectedObject);
            else PublishSelection();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            document.Inspection.PropertyChanged -= OnObjectChanged;
            if (!_entitiesOnly && ReferenceEquals(document.Inspection.SelectedObject, _draft?.Target.Source))
                document.Inspection.SelectedObject = null;
        };
        Edit(null);
    }

    // The viewport observes this selection. Publishing a local list change must
    // not trigger a second Edit that discards text or resets the search box.
    private void PublishSelection()
    {
        if (!_entitiesOnly) _document.Inspection.SelectedObject = _draft?.Target.Source;
    }

    private void SizeTargets() => _targets.MaxHeight = _draft?.Target.Source is Chest && Bounds.Height < 340
        ? TargetRowHeight : Math.Clamp(Bounds.Height / 5, 50, 160);

    // The inventory takes the remaining height. Even a tall mannequin editor on
    // a short sidebar leaves room to reach a slot without scrolling its parent.
    private void SizeEditor() => _editor.MaxHeight = _body.Children.Count == 1
        ? double.PositiveInfinity : Math.Max(0, _body.Bounds.Height - 40);

    private void OnObjectChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (!_entitiesOnly && args.PropertyName == nameof(InspectionState.SelectedObject) &&
            !ReferenceEquals(_draft?.Target.Source, _document.Inspection.SelectedObject))
            Refresh(_document.Inspection.SelectedObject);
    }

    private void Refresh(object? source)
    {
        var world = _document.World;
        IEnumerable<object> objects = world.TileEntities;
        if (!_entitiesOnly)
        {
            objects = world.Chests.Cast<object>().Concat(world.Signs).Concat(objects);
            if (source is TreeAnchor tree) objects = objects.Prepend(tree);
        }
        _all = objects.Select(ObjectTarget.From).ToArray();
        _search.Text = "";
        var selected = _entitiesOnly && source == null ? _all.FirstOrDefault() :
            _all.FirstOrDefault(o => ReferenceEquals(o.Source, source));
        SetTargets(_all, selected);
        Edit(selected);
        PublishSelection();
        if (selected != null) _targets.ScrollIntoView(selected);
    }

    private void FilterList()
    {
        var term = _search.Text?.Trim();
        var matches = string.IsNullOrEmpty(term) ? _all :
            _all.Where(item => item.ToString().Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        var selected = _draft?.Target;
        SetTargets(matches, selected != null && matches.Contains(selected) ? selected : null);
        if (selected != null && _targets.SelectedItem == null)
        {
            Edit(null);
            PublishSelection();
        }
    }

    private void SetTargets(ObjectTarget[] items, ObjectTarget? selected)
    {
        _rebuildingTargets = true;
        try
        {
            _targets.ItemsSource = items;
            _targets.SelectedItem = selected;
        }
        finally { _rebuildingTargets = false; }
    }

    private void Edit(ObjectTarget? target)
    {
        if (_draft is { HasChanges: true }) _pending.AddOrUpdate(_draft.Target.Source, _draft);
        if (_body.Children.Count > 1) _body.Children.RemoveAt(1);
        SizeEditor();
        _fields.Children.Clear();
        _editor.Content = _fields;
        _editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _editor.Offset = default;
        _save.IsEnabled = _cancel.IsEnabled = target != null;
        _focus.IsEnabled = target != null && _document.CanFocus;
        _focus.IsVisible = _focus.IsEnabled;
        _draft = target == null ? null : _pending.Remove(target.Source, out var pending)
            ? pending : new ObjectDraft(_document.World, target, _document.Layers.ShowAllWeaponRackItems);
        SizeTargets();
        _status.IsVisible = false;
        if (target == null || _draft == null)
        {
            _fields.Children.Add(Label(_entitiesOnly ? Language.find_no_results : Language.specialtile_tooltip));
            return;
        }

        var draft = _draft;
        var heading = RowLabel(target.ToString());
        heading.FontWeight = FontWeight.Bold;
        if (target.Source is Sign)
        {
            // Fit the text editor to the remaining pane. Only the text box scrolls.
            var text = new TextBox { Text = draft.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            text.TextChanging += (_, _) => draft.Text = text.Text ?? "";
            // Match WPF's Enter guard, including wrapped lines. Existing text
            // and pasted text are left intact even when longer than ten lines.
            text.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key == Key.Enter && text.GetLineCount() >= 10) e.Handled = true;
            }, RoutingStrategies.Tunnel);
            ScrollViewer.SetVerticalScrollBarVisibility(text, ScrollBarVisibility.Auto);
            DockPanel.SetDock(heading, Dock.Top);
            _editor.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _editor.Content = new DockPanel { VerticalSpacing = 6, Children = { heading, text } };
            return;
        }
        if (target.Source is not Chest) _fields.Children.Add(heading);
        TextBox? chestName = null;
        switch (target.Source)
        {
            case Chest:
                chestName = new TextBox { Text = draft.Text, PlaceholderText = Language.specialtile_label_chestname };
                AutomationProperties.SetName(chestName, Language.specialtile_label_chestname);
                chestName.TextChanging += (_, _) => draft.Text = chestName.Text ?? "";
                if (draft.Slots.Count < 2) _fields.Children.Add(Row("Auto,*", Label(Language.specialtile_label_chestname), chestName));
                break;
            case TileEntity:
                EntityFields(draft.Entity!);
                break;
            case TreeAnchor:
                Decoration(Language.specialtile_label_xmas_star, WorldConfiguration.XmasStarToppers, 0, 7);
                Decoration(Language.specialtile_label_xmas_garland, WorldConfiguration.XmasGarlands, 3, 7);
                Decoration(Language.specialtile_label_xmas_bulbs, WorldConfiguration.XmasBulbs, 6, 15);
                Decoration(Language.specialtile_label_xmas_lights, WorldConfiguration.XmasLights, 10, 15);
                break;
        }

        if (draft.Slots.Count > 0)
        {
            if (draft.Slots.Count == 1)
            {
                _fields.Children.Add(ItemFields(draft.Slots[0]));
                return;
            }
            var editor = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var slots = new ListBox { ItemsSource = draft.Slots };
            ScrollViewer.SetIsScrollChainingEnabled(slots, false);
            void ShowEditor() => editor.Content = slots.SelectedItem is SlotDraft slot ?
                ItemFields(slot, target.Source is Chest ? ApplySelected : null) : null;
            void ApplySelected(Action<SlotDraft> action)
            {
                if (slots.SelectedItems == null) return;
                foreach (var selected in slots.SelectedItems.OfType<SlotDraft>()) action(selected);
            }
            void PasteSelected()
            {
                if (_itemClipboard == null) return;
                ApplySelected(slot => slot.Replace(_itemClipboard));
                ShowEditor();
            }
            slots.ItemTemplate = new FuncDataTemplate<SlotDraft>((slot, _) =>
            {
                if (slot == null) return null;
                var label = RowLabel(slot.Label);
                var number = Label("");
                number.Opacity = .7;
                var preview = ItemPreview(slot.Item.NetId);
                void Update(object? sender, PropertyChangedEventArgs? args)
                {
                    var item = slot.Item;
                    var prefix = item.ModPrefixName ?? (item.Prefix > 0 ? WorldConfiguration.ItemPrefix.GetValueOrDefault(item.Prefix) : null);
                    label.Text = target.Source is Chest && !string.IsNullOrEmpty(prefix) ? $"{prefix} · {slot.Label}" : slot.Label;
                    number.Text = item.NetId == 0 || item.IsModItem ? "" : $"[{item.NetId}]";
                    ToolTip.SetTip(label, label.Text);
                    preview.SetItem(slot.Item);
                }
                label.AttachedToVisualTree += (_, _) => { Update(null, null); slot.PropertyChanged += Update; };
                label.DetachedFromVisualTree += (_, _) => slot.PropertyChanged -= Update;
                if (target.Source is not Chest) return Row("Auto,*", preview, label);
                void RefreshSlot()
                {
                    if (slots.SelectedItem == slot) ShowEditor();
                }
                return Row("Auto,*,Auto,Auto,Auto,Auto", preview, label, number,
                    ActionButton("Copy20", Language.menu_edit_copy, () => _itemClipboard = slot.Item.Copy()),
                    ActionButton("ClipboardPaste20", Language.menu_edit_paste, () =>
                    {
                        if (_itemClipboard == null) return;
                        slot.Replace(_itemClipboard);
                        RefreshSlot();
                    }),
                    ActionButton("ArrowUp20", Language.chest_max_stack, () =>
                    {
                        slot.Maximize();
                        RefreshSlot();
                    }));
            });
            if (target.Source is Chest)
            {
                slots.SelectionMode = SelectionMode.Multiple;
                slots.AddHandler(KeyDownEvent, (_, e) =>
                {
                    if (e.Source is TextBox || e.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta)) return;
                    switch (e.Key)
                    {
                        case Key.A:
                            slots.SelectAll();
                            break;
                        case Key.C or Key.X:
                            if (slots.SelectedItem is SlotDraft selected)
                            {
                                _itemClipboard = selected.Item.Copy();
                                if (e.Key == Key.X)
                                {
                                    selected.Replace(null);
                                    ShowEditor();
                                }
                            }
                            break;
                        case Key.V:
                            PasteSelected();
                            break;
                        default: return;
                    }
                    e.Handled = true;
                }, RoutingStrategies.Tunnel);
            }
            slots.SelectionChanged += (_, _) => ShowEditor();
            slots.SelectedIndex = 0;
            if (chestName != null)
            {
                void ApplyAll(Action<SlotDraft> action)
                {
                    foreach (var slot in draft.Slots) action(slot);
                    ShowEditor();
                }
                var actions = Row("Auto,Auto,Auto,Auto",
                    ActionButton("Copy20", Language.menu_copyfirstitem, () => _itemClipboard = draft.Slots[0].Item.Copy()),
                    ActionButton("ClipboardPaste20", Language.menu_pasteall, PasteSelected),
                    ActionButton("ArrowUp20", Language.chest_max_stack, () =>
                    {
                        ApplySelected(s => s.Maximize());
                        ShowEditor();
                    }),
                    ActionButton("Dismiss20", Language.chest_clear_all_items_tooltip, () => ApplyAll(s => s.Replace(null))));
                _editor.Content = ChestFields(chestName, editor, actions);
            }
            else
            {
                _fields.Children.Add(Label(Language.specialtile_label_editselecteditem));
                _fields.Children.Add(editor);
            }
            _body.Children.Add(slots);
            SizeEditor();
        }
        else if (!_entitiesOnly && target.Source is TileEntity { EntityType: TileEntityType.TeleportationPylon }) _save.IsEnabled = false;

        void Decoration(string name, IReadOnlyList<XmasDecoProperty> choices, int shift, int mask)
        {
            var decorations = choices.Where(choice => choice.Value != 0)
                .Prepend(new XmasDecoProperty { Value = 0, LocalizedName = Language.common_none }).ToArray();
            var picker = new ComboBox
            {
                ItemsSource = decorations, SelectedItem = decorations.FirstOrDefault(c => c.Value == ((draft.TreeData >> shift) & mask)),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is XmasDecoProperty choice)
                    draft.TreeData = (draft.TreeData & ~(mask << shift)) | ((choice.Value & mask) << shift);
            };
            _fields.Children.Add(Row("Auto,*", Label(name), picker));
        }
    }

    private Control ChestFields(TextBox name, Control item, Control actions)
    {
        var selected = Label(Language.specialtile_label_editselecteditem);
        var contents = Label(Language.specialtile_label_chestcontents);
        var nameRow = Row("Auto,*", Label(Language.specialtile_label_chestname), name);
        var fields = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
            ColumnSpacing = 6, RowSpacing = 4, Children = { nameRow, selected, item, contents, actions }
        };
        Grid.SetRow(selected, 1);
        Grid.SetColumnSpan(selected, 2);
        Grid.SetRow(item, 2);
        Grid.SetColumnSpan(item, 2);
        Grid.SetRow(contents, 3);
        Grid.SetColumn(actions, 1);
        void ArrangeChest()
        {
            bool compact = _body.Bounds.Height < 230;
            fields.RowSpacing = compact ? 2 : 4;
            selected.IsVisible = contents.IsVisible = !compact;
            Grid.SetColumnSpan(nameRow, compact ? 1 : 2);
            Grid.SetRow(actions, compact ? 0 : 3);
        }
        fields.AttachedToVisualTree += (_, _) => { _body.SizeChanged += Resize; ArrangeChest(); };
        fields.DetachedFromVisualTree += (_, _) => _body.SizeChanged -= Resize;
        void Resize(object? sender, SizeChangedEventArgs e) => ArrangeChest();
        return fields;
    }

    private void EntityFields(TileEntity entity)
    {
        if (_entitiesOnly)
        {
            var world = _document.World;
            _fields.Children.Add(Row("Auto,*,Auto,*",
                Label(Language.ResourceManager.GetString("tileentity_x")!),
                Number(entity.PosX, 0, Math.Min(world.TilesWide - 1, short.MaxValue), value => entity.PosX = (short)value),
                Label(Language.ResourceManager.GetString("tileentity_y")!),
                Number(entity.PosY, 0, Math.Min(world.TilesHigh - 1, short.MaxValue), value => entity.PosY = (short)value)));
            _fields.Children.Add(Row("Auto,*,Auto",
                Label(Language.ResourceManager.GetString("tileentity_id")!),
                Number(entity.Id, 0, int.MaxValue, value => entity.Id = value),
                Label($"{Language.tileentity_items} · {entity.Items.Count}")));
        }
        switch (entity.EntityType)
        {
            case TileEntityType.TrainingDummy:
                _fields.Children.Add(Row("Auto,*", Label(Language.editor_tabs_npc),
                    Number(entity.Npc, -1, short.MaxValue, value => entity.Npc = (short)value)));
                break;
            case TileEntityType.LogicSensor:
                var on = new CheckBox { Content = Language.tileentity_on, IsChecked = entity.On };
                on.IsCheckedChanged += (_, _) => entity.On = on.IsChecked == true;
                _fields.Children.Add(Row("Auto,*,Auto", Label(Language.tileentity_logic),
                    Number(entity.LogicCheck, 0, 7, value => entity.LogicCheck = (byte)value), on));
                break;
            case TileEntityType.DisplayDoll:
                var poses = Enum.GetValues<DisplayDollPoseID>();
                var pose = new ComboBox
                {
                    ItemsSource = poses.Select(value => Language.ResourceManager.GetString($"DisplayDollPoseID_{value}")).ToArray(),
                    SelectedIndex = Array.IndexOf(poses, entity.DisplayDollPose), HorizontalAlignment = HorizontalAlignment.Stretch
                };
                pose.SelectionChanged += (_, _) =>
                {
                    if (pose.SelectedIndex >= 0) entity.DisplayDollPose = poses[pose.SelectedIndex];
                };
                _fields.Children.Add(Row("Auto,*", Label(Language.specialtile_label_pose), pose));
                break;
            case TileEntityType.CritterAnchor or TileEntityType.KiteAnchor:
                bool kite = entity.EntityType == TileEntityType.KiteAnchor;
                var items = kite ? WorldConfiguration.KiteItems : WorldConfiguration.CritterItems;
                var picker = new ComboBox
                {
                    ItemTemplate = ItemTemplate,
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                picker.ObserveContentVersion(() =>
                {
                    picker.ItemsSource = items.Values.Where(i => ContentVersionFilter.IsItemAllowed(i.Id))
                        .OrderBy(i => i.LocalizedName).ToArray();
                    picker.SelectedItem = ContentVersionFilter.IsItemAllowed(entity.NetId) ? items.GetValueOrDefault(entity.NetId) : null;
                });
                picker.SelectionChanged += (_, _) =>
                {
                    if (picker.SelectedItem is ItemProperty item) entity.NetId = item.Id;
                };
                _fields.Children.Add(Row("Auto,*", Label(kite ? Language.specialtile_label_kite : Language.specialtile_label_critter), picker));
                break;
        }
    }

    private static NumericUpDown Number(int value, int min, int max, Action<int> update)
    {
        var input = new NumericUpDown
        {
            Minimum = Math.Min(value, min), Maximum = Math.Max(value, max), Value = value, FormatString = "0"
        };
        input.SizeChanged += (_, args) => input.ShowButtonSpinner = args.NewSize.Width >= 100;
        input.ValueChanged += (_, _) =>
        {
            if (input.Value is { } next) update((int)next);
        };
        return input;
    }

    private static Button ActionButton(string icon, string tooltip, Action action)
    {
        var button = Button(tooltip, action);
        button.Content = EditorIcons.Create(icon, 13);
        button.Width = 24;
        button.Padding = new Thickness(2);
        ToolTip.SetTip(button, tooltip);
        AutomationProperties.SetName(button, tooltip);
        return button;
    }

    private static TilePreview ItemPreview(int id) =>
        new() { Kind = "Item", Id = id, Width = 22, Height = 22 };

    private static readonly FuncDataTemplate<ItemProperty> ItemTemplate = new((item, _) =>
        item == null ? null : ItemChoice(item.Id, item.LocalizedName, item));

    private static Control ItemChoice(int id, string name, ItemProperty? definition, Item? instance = null)
    {
        var preview = ItemPreview(id);
        if (instance != null) preview.SetItem(instance);
        var number = Label($"[{id}]");
        number.Opacity = .7;
        number.IsVisible = id != 0 && instance?.IsModItem != true;
        var row = Row("Auto,*,Auto", preview, RowLabel(name), number);
        if (definition != null)
        {
            var color = definition.RarityColor;
            row.Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B), .3);
        }
        ToolTip.SetTip(row, number.IsVisible ? $"{name} [{id}]" : name);
        return row;
    }

    private Control ItemFields(SlotDraft slot, Action<Action<SlotDraft>>? applySelected = null)
    {
        bool updating = false;
        var showAll = new CheckBox { Content = Language.specialtile_show_all_items, IsVisible = slot.Choices != null };
        var picker = new SlotPicker<ItemProperty>(Language.picker_search_items_placeholder,
            term => slot.VisibleChoices(showAll.IsChecked == true).Where(item => item.Id > 0 &&
                (term.Length == 0 || item.Id.ToString().Contains(term) ||
                 item.LocalizedName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                 item.Name.Contains(term, StringComparison.OrdinalIgnoreCase))),
            item => !slot.Item.IsModItem && slot.Item.NetId == item.Id,
            item => ItemChoice(item.Id, item.LocalizedName, item));
        picker.ObserveContentVersion(picker.RefreshChoices);
        showAll.IsCheckedChanged += (_, _) => picker.RefreshChoices();

        static string PrefixName(byte id) => id == 0 ? Language.common_none :
            WorldConfiguration.ItemPrefix.GetValueOrDefault(id) ?? $"[{id}]";
        var prefix = new SlotPicker<byte>(Language.picker_search_prefix_placeholder,
            term => WorldConfiguration.ItemPrefix.Keys.Append((byte)0).Append(slot.Item.Prefix).Distinct().Order()
                .Where(id => PrefixName(id).Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    $"[{id}]".Contains(term, StringComparison.Ordinal)),
            id => id == slot.Item.Prefix, id => RowLabel(PrefixName(id)));
        var stack = Number(slot.Item.StackSize, 0, short.MaxValue, value =>
        {
            if (!updating) slot.Change(i => i.StackSize = value);
        });
        var netId = new NumericUpDown
        {
            Minimum = Math.Min(0, slot.Item.NetId), Maximum = Math.Max(short.MaxValue, slot.Item.NetId), FormatString = "0"
        };
        netId.ValueChanged += (_, _) =>
        {
            if (netId.Value is not { } value) return;
            int id = (int)value;
            if (updating || id == slot.Item.NetId) return;
            slot.Replace(id == 0 ? null : new Item(1, id));
            Update();
        };
        picker.Chosen += choice =>
        {
            if (!slot.Item.IsModItem && slot.Item.NetId == choice.Id) return;
            slot.Replace(new Item(1, choice.Id));
            Update();
        };

        prefix.Chosen += id =>
        {
            if (id == slot.Item.Prefix && slot.Item.ModPrefixName == null) return;
            slot.Change(item =>
            {
                item.Prefix = id;
                item.ModPrefixName = item.ModPrefixMod = null;
            });
            Update();
        };

        void Update()
        {
            updating = true;
            var item = slot.Item;
            var definition = item.IsModItem ? null : WorldConfiguration.ItemLookupTable.GetValueOrDefault(item.NetId);
            var name = item.StackSize > 0 || item.IsModItem ? item.Name : Language.common_none;
            picker.Display(ItemChoice(item.NetId, name, definition, item), name);
            var prefixName = item.ModPrefixName ?? PrefixName(item.Prefix);
            prefix.Display(RowLabel(prefixName), prefixName);
            netId.Value = item.NetId;
            var max = WorldConfiguration.ItemLookupTable.GetValueOrDefault(item.NetId)?.MaxStackSize ?? 0;
            stack.Maximum = max <= 0 ? short.MaxValue : Math.Max(max, item.StackSize);
            stack.Minimum = item.StackSize == 0 ? 0 : 1;
            stack.Value = item.StackSize;
            stack.IsEnabled = prefix.IsEnabled = item.StackSize > 0;
            updating = false;
        }
        var copy = ActionButton("Copy20", Language.menu_edit_copy, () => _itemClipboard = slot.Item.Copy());
        var paste = ActionButton("ClipboardPaste20", Language.menu_edit_paste, () =>
        {
            if (_itemClipboard == null) return;
            if (applySelected == null) slot.Replace(_itemClipboard);
            else applySelected(s => s.Replace(_itemClipboard));
            Update();
        });
        var maxStack = ActionButton("ArrowUp20", Language.chest_max_stack, () =>
        {
            if (applySelected == null) slot.Maximize();
            else applySelected(s => s.Maximize());
            Update();
        });
        var clear = ActionButton("Dismiss20", Language.common_clear, () =>
        {
            slot.Replace(null);
            Update();
        });
        Update();

        var itemRow = Row("*,Auto,Auto,Auto,Auto", picker, copy, paste, maxStack, clear);
        if (applySelected != null)
        {
            return new StackPanel { Spacing = 4, Children =
            {
                itemRow, Row("Auto,*,Auto,110", Label(Language.tileentity_prefix), prefix, Label(Language.tileentity_stack), stack)
            } };
        }
        var fields = new StackPanel { Spacing = 4, Children = { itemRow, showAll } };
        if (_entitiesOnly)
            fields.Children.Add(Row("Auto,*", Label(Language.ResourceManager.GetString("tileentity_net_id")!), netId));
        fields.Children.Add(Row("Auto,*", Label(Language.tileentity_stack), stack));
        fields.Children.Add(Row("Auto,*", Label(Language.tileentity_prefix), prefix));
        return fields;
    }
}
