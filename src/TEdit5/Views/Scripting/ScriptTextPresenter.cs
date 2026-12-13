using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace TEdit5.Views.Scripting;

/// <summary>Keep TextBox's caret, selection, undo and input handling on the same layout as the colored text.</summary>
public sealed class ScriptTextPresenter : TextPresenter
{
    public static readonly StyledProperty<string> ExtensionProperty =
        AvaloniaProperty.Register<ScriptTextPresenter, string>(nameof(Extension), ".js");

    public string Extension
    {
        get => GetValue(ExtensionProperty);
        set => SetValue(ExtensionProperty, value);
    }

    private string? _source;
    private Typeface _typeface;
    private double _fontSize;
    private IReadOnlyList<ValueSpan<TextRunProperties>>? _styles;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ExtensionProperty) return;
        _source = null;
        InvalidateTextLayout();
    }

    protected override TextLayout CreateTextLayout()
    {
        // Keep Avalonia's composition decorations while the input method owns a pending edit.
        if (string.IsNullOrEmpty(Text) || !string.IsNullOrEmpty(PreeditText))
        {
            _source = null;
            _styles = null;
            return base.CreateTextLayout();
        }

        var face = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch, FontVariations);
        if (!ReferenceEquals(_source, Text) || _typeface != face || _fontSize != FontSize)
        {
            _source = Text;
            _typeface = face;
            _fontSize = FontSize;
            _styles = ScriptSyntax.For(Extension).Highlight(Text, face, FontSize);
        }

        // The editor is unwrapped with both axes scrolled by PART_ScrollViewer.
        return new TextLayout(Text, face, FontSize, Foreground, TextAlignment, TextWrapping,
            flowDirection: FlowDirection, lineHeight: LineHeight, letterSpacing: LetterSpacing,
            fontFeatures: FontFeatures, textStyleOverrides: _styles);
    }
}
