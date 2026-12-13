using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using TEdit.Properties;
using TEdit.ViewModel;
using TEdit5.ViewModels;

namespace TEdit5.Views;

public partial class MainWindow
{
    private void BuildLayers(MenuItem menu, MenuItem debug)
    {
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not MainWindowViewModel model) return;
            var layers = model.ToolSelection.Layers;
            menu.Items.Clear();
            debug.Items.Clear();

            void Toggle(string label, string name, MenuItem? parent = null)
            {
                var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.CheckBox };
                item.Bind(MenuItem.IsCheckedProperty, new Binding(name) { Source = layers, Mode = BindingMode.TwoWay });
                (parent ?? menu).Items.Add(item);
            }

            void Range(string label, string name, double min, double max, double step)
            {
                var slider = new Slider { Width = 82, Minimum = min, Maximum = max, TickFrequency = step,
                    IsSnapToTickEnabled = true, SmallChange = step };
                slider.Bind(Slider.ValueProperty, new Binding(name) { Source = layers, Mode = BindingMode.TwoWay });
                var value = new TextBlock { Width = 32, VerticalAlignment = VerticalAlignment.Center };
                value.Bind(TextBlock.TextProperty, new Binding(name) { Source = layers, StringFormat = "{0:0.##}" });
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children =
                    { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, slider, value } };
                if (name == nameof(layers.LightGlowIntensity))
                    row.Bind(IsEnabledProperty, new Binding(nameof(layers.ShowGlowMasks)) { Source = layers });
                menu.Items.Add(new MenuItem { Header = row, StaysOpenOnClick = true });
            }

            Toggle(Language.menu_layers_textures, nameof(layers.ShowTextures));
            var colors = new MenuItem { Header = Language.menu_layers_color_mode };
            foreach (var (mode, text) in new[] { (PixelMapColorMode.Default, Language.menu_layers_color_default),
                (PixelMapColorMode.Realistic, Language.menu_layers_color_realistic),
                (PixelMapColorMode.Minimap, Language.menu_layers_color_minimap) })
            {
                var item = new MenuItem { Header = text, ToggleType = MenuItemToggleType.Radio,
                    IsChecked = layers.ColorMode == mode };
                item.Click += (_, _) => layers.ColorMode = mode;
                layers.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(layers.ColorMode)) item.IsChecked = layers.ColorMode == mode;
                };
                colors.Items.Add(item);
            }
            menu.Items.Add(colors);
            Toggle(Language.menu_layers_grid, nameof(layers.ShowGrid));
            menu.Items.Add(new Separator());
            Toggle(Language.menu_layers_backgrounds, nameof(layers.ShowBackgrounds));
            Toggle(Language.menu_layers_walls, nameof(layers.ShowWalls));
            Toggle(Language.menu_layers_tiles, nameof(layers.ShowTiles));
            Toggle(Language.tool_paint_coating, nameof(layers.ShowCoatings));
            Toggle(Language.show_glow_masks, nameof(layers.ShowGlowMasks));
            Range(Language.light_glow_intensity, nameof(layers.LightGlowIntensity), 0, 1, .05);
            Toggle(Language.menu_layers_liquid, nameof(layers.ShowLiquid));
            menu.Items.Add(new Separator());
            Toggle(Language.menu_layers_actuators, nameof(layers.ShowActuators));
            Toggle(Language.menu_layers_wire_red, nameof(layers.ShowRedWires));
            Toggle(Language.menu_layers_wire_blue, nameof(layers.ShowBlueWires));
            Toggle(Language.menu_layers_wire_green, nameof(layers.ShowGreenWires));
            Toggle(Language.menu_layers_wire_yellow, nameof(layers.ShowYellowWires));
            Toggle(Language.menu_layers_wire_all, nameof(layers.ShowAllWires));
            Toggle(Language.menu_layers_wire_transparency, nameof(layers.ShowWireTransparency));
            menu.Items.Add(new Separator());
            Toggle(Language.menu_layers_points, nameof(layers.ShowPoints));
            Toggle(Language.menu_layers_buff_radii, nameof(layers.ShowBuffRadii));
            Toggle(Language.menu_layers_minimap_background, nameof(layers.MinimapBackground));
            menu.Items.Add(new Separator());
            Toggle(Language.menu_layers_world_border, nameof(layers.ShowWorldBorder));
            Toggle(Language.menu_layers_world_border_overlay, nameof(layers.WorldBorderOverlay));
            menu.Items.Add(new Separator());
            Range(Language.menu_layers_textures_visible, nameof(layers.TextureVisibilityZoomLevel), 3, 10, 1);
            Range(Language.menu_layers_bg_scale, nameof(layers.BackgroundScaleZoom), 7, 12, 1);
            Toggle(Language.menu_debug_show_nbt, nameof(layers.ShowNbtOverlay), debug);
        };
    }
}
