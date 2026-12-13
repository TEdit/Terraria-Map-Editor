using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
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
    // Like the WPF item clipboard this survives changing chests and tabs. It never holds
    // a live Item belonging to an open world.
    private static Item? _itemClipboard;
    private readonly DocumentViewModel _document;
    private readonly bool _entitiesOnly;
    private readonly TextBox _search = new() { PlaceholderText = Language.picker_search_placeholder };
    private readonly ListBox _targets = new() { MaxHeight = 160 };
    private readonly StackPanel _fields = new() { Spacing = 6 };
    private readonly Button _save = Button(Language.specialtile_button_save);
    private readonly Button _cancel = Button(Language.specialtile_button_cancel);
    private readonly Button _focus = Button(Language.nbt_zoom_to_tile_tooltip);
    private readonly TextBlock _status = Label("");
    private ObjectDraft? _draft;
    private bool _rebuildingTargets;
    private ObjectTarget[] _all = [];
    private ListBox? _slots;
    private TextBox? _sign;

    public ObjectEditor(DocumentViewModel document, bool entitiesOnly)
    {
        _document = document;
        _entitiesOnly = entitiesOnly;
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
                return;
            }
            document.MarkModified();
            document.NotifyRegion(_draft.Target.X, _draft.Target.Y);
            if (_draft.Entity is { } entity && (entity.PosX != _draft.Target.X || entity.PosY != _draft.Target.Y))
                document.NotifyRegion(entity.PosX, entity.PosY);
            Refresh(_draft.Target.Source);
        };
        _cancel.Click += (_, _) => Edit(_draft?.Target);
        _focus.Click += (_, _) =>
        {
            if (_draft != null && document.CanFocus) document.RequestFocus(_draft.Target.X, _draft.Target.Y);
        };
        var refresh = Button(Language.common_refresh, () => Refresh(null));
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
        var bottom = new StackPanel { Spacing = 4, Children = { _status, _focus, Row("*,*", _cancel, _save) } };
        Content = Panel(entitiesOnly ? Language.sidebar_tileentity_title : Language.editor_tabs_special,
            new ScrollViewer { Content = _fields }, top, bottom);
        SizeChanged += (_, _) => ResizeFields();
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

    private void ResizeFields()
    {
        _targets.MaxHeight = Math.Clamp(Bounds.Height / 4, 54, 160);
        var available = Bounds.Height - _targets.Bounds.Height - (_focus.IsVisible ? 30 : 0);
        if (_sign != null) _sign.Height = Math.Max(145, available - 155);
        if (_slots != null) _slots.MaxHeight = Math.Max(110, available - 345);
    }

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
        _fields.Children.Clear();
        _sign = null;
        _slots = null;
        _save.IsEnabled = _cancel.IsEnabled = target != null;
        _focus.IsEnabled = target != null && _document.CanFocus;
        _focus.IsVisible = _focus.IsEnabled;
        _draft = null;
        _status.Text = "";
        if (target == null)
        {
            _fields.Children.Add(Label(_entitiesOnly ? Language.find_no_results : Language.specialtile_tooltip));
            return;
        }

        var draft = _draft = new ObjectDraft(_document.World, target, _document.Layers.ShowAllWeaponRackItems);
        var heading = Label(target.ToString());
        heading.FontWeight = FontWeight.Bold;
        _fields.Children.Add(heading);
        switch (target.Source)
        {
            case Sign or Chest:
                var sign = target.Source is Sign;
                var text = new TextBox { Text = draft.Text, AcceptsReturn = sign, MinHeight = sign ? 150 : 24,
                    TextWrapping = sign ? TextWrapping.Wrap : TextWrapping.NoWrap };
                text.TextChanged += (_, _) => draft.Text = text.Text ?? "";
                if (sign)
                {
                    _fields.Children.Add(_sign = text);
                    ResizeFields();
                }
                else _fields.Children.Add(Row("Auto,*", Label(Language.specialtile_label_chestname), text));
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
            var slots = _slots = new ListBox { ItemsSource = draft.Slots };
            void ShowEditor() => editor.Content = slots.SelectedItem is SlotDraft slot ?
                ItemFields(slot, target.Source is Chest ? ApplySelected : null) : null;
            void ApplySelected(Action<SlotDraft> action)
            {
                if (slots.SelectedItems == null) return;
                foreach (var selected in slots.SelectedItems.OfType<SlotDraft>()) action(selected);
            }
            slots.ItemTemplate = new FuncDataTemplate<SlotDraft>((slot, _) =>
            {
                if (slot == null) return null;
                var label = RowLabel(slot.Label);
                var preview = ItemPreview(slot.Item.NetId);
                void Update(object? sender, PropertyChangedEventArgs? args)
                {
                    label.Text = slot.Label;
                    ToolTip.SetTip(label, slot.Label);
                    preview.SetItem(slot.Item);
                }
                label.AttachedToVisualTree += (_, _) => { Update(null, null); slot.PropertyChanged += Update; };
                label.DetachedFromVisualTree += (_, _) => slot.PropertyChanged -= Update;
                if (target.Source is not Chest) return Row("Auto,*", preview, label);
                void RefreshSlot()
                {
                    if (slots.SelectedItem == slot) ShowEditor();
                }
                return Row("Auto,*,Auto,Auto,Auto", preview, label,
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
                            if (_itemClipboard != null)
                            {
                                ApplySelected(s => s.Replace(_itemClipboard));
                                ShowEditor();
                            }
                            break;
                        default: return;
                    }
                    e.Handled = true;
                }, RoutingStrategies.Tunnel);
            }
            slots.SelectionChanged += (_, _) => ShowEditor();
            slots.SelectedIndex = 0;
            _fields.Children.Add(Label(Language.specialtile_label_editselecteditem));
            _fields.Children.Add(editor);
            if (target.Source is Chest)
            {
                void ApplyAll(Action<SlotDraft> action)
                {
                    foreach (var slot in draft.Slots) action(slot);
                    ShowEditor();
                }
                _fields.Children.Add(Row("*,Auto,Auto,Auto,Auto", Label(Language.specialtile_label_chestcontents),
                    ActionButton("Copy20", Language.menu_copyfirstitem, () => _itemClipboard = draft.Slots[0].Item.Copy()),
                    ActionButton("ClipboardPaste20", Language.menu_pasteall, () =>
                    {
                        if (_itemClipboard != null) ApplyAll(s => s.Replace(_itemClipboard));
                    }),
                    ActionButton("ArrowUp20", Language.chest_max_stack, () =>
                    {
                        ApplySelected(s => s.Maximize());
                        ShowEditor();
                    }),
                    ActionButton("Dismiss20", Language.chest_clear_all_items_tooltip, () => ApplyAll(s => s.Replace(null)))));
            }
            _fields.Children.Add(slots);
            ResizeFields();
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
        item == null ? null : Row("Auto,*,Auto", ItemPreview(item.Id), RowLabel(item.LocalizedName), Label($"[{item.Id}]")));

    private Control ItemFields(SlotDraft slot, Action<Action<SlotDraft>>? applySelected = null)
    {
        bool updating = false;
        var search = new TextBox { PlaceholderText = Language.picker_search_items_placeholder };
        var current = Label("");
        var preview = ItemPreview(slot.Item.NetId);
        var list = new ListBox { MaxHeight = 120, IsVisible = false, ItemTemplate = ItemTemplate };
        var prefix = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var prefixSearch = new TextBox { PlaceholderText = Language.picker_search_prefix_placeholder };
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
        var showAll = new CheckBox { Content = Language.specialtile_show_all_items, IsVisible = slot.Choices != null };

        byte[] prefixes = [];
        void FilterPrefixes()
        {
            var names = WorldConfiguration.ItemPrefix;
            var selected = slot.Item.Prefix;
            var term = prefixSearch.Text?.Trim() ?? "";
            string Caption(byte id) => id == 0 ? Language.common_none : $"{names.GetValueOrDefault(id)} [{id}]";
            // Keep the actual ID (including unknown mod prefixes) until a user chooses an entry.
            prefixes = names.Keys.Append((byte)0).Append(selected).Distinct().Order()
                .Where(id => Caption(id).Contains(term, StringComparison.OrdinalIgnoreCase) || id.ToString() == term)
                .ToArray();
            updating = true;
            prefix.ItemsSource = prefixes.Select(Caption).ToArray();
            prefix.SelectedIndex = Array.IndexOf(prefixes, selected);
            updating = false;
        }
        prefixSearch.TextChanged += (_, _) => FilterPrefixes();
        prefix.SelectionChanged += (_, _) =>
        {
            if (updating || prefix.SelectedIndex < 0) return;
            slot.Change(i =>
            {
                i.Prefix = prefixes[prefix.SelectedIndex];
                i.ModPrefixName = i.ModPrefixMod = null;
            });
            prefixSearch.Clear();
        };

        void Update()
        {
            updating = true;
            var item = slot.Item;
            preview.SetItem(item);
            current.Text = item.StackSize > 0 || item.IsModItem ? $"{item.Name} [{item.NetId}]" : Language.common_none;
            netId.Value = item.NetId;
            var max = WorldConfiguration.ItemLookupTable.GetValueOrDefault(item.NetId)?.MaxStackSize ?? 0;
            stack.Maximum = max <= 0 ? short.MaxValue : Math.Max(max, item.StackSize);
            stack.Minimum = item.StackSize == 0 ? 0 : 1;
            stack.Value = item.StackSize;
            stack.IsEnabled = prefix.IsEnabled = prefixSearch.IsEnabled = item.StackSize > 0;
            prefixSearch.Clear();
            FilterPrefixes();
        }

        void Search()
        {
            var term = search.Text?.Trim();
            list.IsVisible = !string.IsNullOrEmpty(term);
            list.ItemsSource = string.IsNullOrEmpty(term) ? null :
                slot.VisibleChoices(showAll.IsChecked == true).Where(i => i.Id > 0 && (i.Id.ToString() == term ||
                    i.LocalizedName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    i.Name.Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray();
        }
        search.TextChanged += (_, _) => Search();
        search.ObserveContentVersion(Search);
        showAll.IsCheckedChanged += (_, _) => Search();
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is not ItemProperty choice) return;
            slot.Replace(new Item(1, choice.Id));
            search.Text = "";
            Update();
        };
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

        var fields = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Row("Auto,*,Auto,Auto,Auto,Auto", preview, current, copy, paste, maxStack, clear),
                search, showAll, list
            }
        };
        if (_entitiesOnly)
            fields.Children.Add(Row("Auto,*", Label(Language.ResourceManager.GetString("tileentity_net_id")!), netId));
        fields.Children.Add(Row("Auto,*", Label(Language.tileentity_stack), stack));
        fields.Children.Add(Row("Auto,*", Label(Language.tileentity_prefix), prefixSearch));
        fields.Children.Add(prefix);
        return fields;
    }
}
