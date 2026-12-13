using System;
using System.ComponentModel;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using TEdit.Properties;
using TEdit.Terraria.DataModel;

namespace TEdit5.Views.Tools;

/// <summary>Bind the enum itself. The display label can change without changing the model value.</summary>
public sealed class ToolOptions : ComboBox
{
    protected override Type StyleKeyOverride => typeof(ComboBox);

    public Type Options
    {
        set => ItemsSource = Enum.GetValues(value);
    }

    public ToolOptions()
    {
        ItemTemplate = new FuncDataTemplate<Enum>((option, _) =>
        {
            if (option == null) return null;
            var label = Label(option);
            var text = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(text, label);
            return text;
        });
    }

    public static string Label(Enum option) => option switch
    {
        MorphMode.SafeConvert => Language.MorphBiome_SafeConversion,
        MorphMode.GenerateBiome => Language.MorphBiome_DestructiveConversion,
        _ => Language.ResourceManager.GetString($"{option.GetType().Name}_{option}", Language.Culture)
            ?? Language.ResourceManager.GetString($"enum_{option.GetType().Name}_{option}", Language.Culture)
            ?? option.GetType().GetField(option.ToString())?.GetCustomAttribute<DescriptionAttribute>()?.Description
            ?? Language.common_none
    };
}
