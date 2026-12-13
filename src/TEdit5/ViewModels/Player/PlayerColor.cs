using System;
using System.Globalization;
using Avalonia.Media;
using TEdit.Common;
using TEdit.Properties;

namespace TEdit5.ViewModels.Player;

public sealed class PlayerColor : ReactiveObject
{
    public static string HueLabel => Language.ResourceManager.GetString("player_color_hue", Language.Culture)!;
    public static string SaturationLabel => Language.ResourceManager.GetString("player_color_saturation", Language.Culture)!;
    public static string LightnessLabel => Language.ResourceManager.GetString("player_color_lightness", Language.Culture)!;

    private readonly Action<TEditColor> _apply;
    private HslColor _color;
    private string _hex;
    public string Label { get; }
    public IBrush Preview => new SolidColorBrush(_color.ToRgb());

    public PlayerColor(string label, TEditColor value, Action<TEditColor> apply)
    {
        Label = label;
        _apply = apply;
        _color = Color.FromRgb(value.R, value.G, value.B).ToHsl();
        _hex = TEditColor.ToHexString(value)[1..7];
    }

    public double Hue { get => _color.H; set => SetColor(new HslColor(1, value, Saturation, Lightness)); }
    public double Saturation { get => _color.S; set => SetColor(new HslColor(1, Hue, value, Lightness)); }
    public double Lightness { get => _color.L; set => SetColor(new HslColor(1, Hue, Saturation, value)); }

    public string Hex
    {
        get => _hex;
        set
        {
            value = value?.Trim().TrimStart('#') ?? "";
            this.RaiseAndSetIfChanged(ref _hex, value);
            if (value.Length == 6 && uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
                SetColor(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb).ToHsl());
        }
    }

    public void Randomize() => SetColor(new HslColor(1, Random.Shared.Next(360), Random.Shared.NextDouble(), Random.Shared.NextDouble()));

    private void SetColor(HslColor color)
    {
        if (_color.Equals(color)) return;
        _color = color;
        var rgb = color.ToRgb();
        var value = new TEditColor(rgb.R, rgb.G, rgb.B);
        _apply(value);
        _hex = TEditColor.ToHexString(value)[1..7];
        this.RaisePropertyChanged(nameof(Hex));
        this.RaisePropertyChanged(nameof(Hue));
        this.RaisePropertyChanged(nameof(Saturation));
        this.RaisePropertyChanged(nameof(Lightness));
        this.RaisePropertyChanged(nameof(Preview));
    }
}
