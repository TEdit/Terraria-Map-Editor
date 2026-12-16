using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using TEdit.Properties;

namespace TEdit5.Platform;

/// <summary>Chooses a download name and, when there are several, a format.</summary>
internal sealed class SaveNameDialog : BrowserWindow
{
    private readonly TextBox _name = new();
    private readonly ComboBox _type = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly BrowserFileType[] _types;

    public BrowserFileType? SelectedType => _type.SelectedIndex >= 0 ? _types[_type.SelectedIndex] : null;
    public string FileName { get => WithExtension(_name.Text?.Trim() ?? ""); set => _name.Text = value; }

    public SaveNameDialog(BrowserSaveOptions options)
    {
        Title = options.Title;
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        _types = options.FileTypeChoices?.ToArray() ?? [];
        _type.ItemsSource = _types.Select(t => t.Name).ToArray();
        _type.SelectedIndex = _types.Length == 0 ? -1 : Math.Max(0, Array.IndexOf(_types, options.SuggestedFileType!));
        _type.IsVisible = _types.Length > 1;
        AutomationProperties.SetName(_type, Language.browser_save_format);
        AutomationProperties.SetName(_name, Language.browser_save_name);
        FileName = options.SuggestedFileName is { Length: > 0 } name ? name : "TEdit";
        if (_types.Length == 0 && options.DefaultExtension is { } extension && !FileName.Contains('.'))
            FileName += "." + extension.TrimStart('.');
        _type.SelectionChanged += (_, _) => FileName = FileName;

        var save = new Button { Content = Language.common_save, MinWidth = 80, IsDefault = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        var cancel = new Button { Content = Language.common_cancel, MinWidth = 80, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        save.Click += (_, _) => Close(true);
        cancel.Click += (_, _) => Close(false);
        _name.TextChanged += (_, _) => save.IsEnabled = !string.IsNullOrWhiteSpace(_name.Text);
        Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 8,
            Children =
            {
                new TextBlock { Text = Language.browser_save_name },
                _name,
                new TextBlock { Text = Language.browser_save_format, IsVisible = _type.IsVisible },
                _type,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 8, 0, 0), Children = { cancel, save }
                }
            }
        };
        Opened += (_, _) =>
        {
            _name.Focus();
            _name.SelectionStart = 0;
            _name.SelectionEnd = System.IO.Path.GetFileNameWithoutExtension(_name.Text)?.Length ?? 0;
        };
    }

    // The chosen format decides the extension, as it does in a native dialog.
    private string WithExtension(string name)
    {
        if (SelectedType?.Patterns is not { Count: > 0 } patterns) return name;
        var extensions = patterns.Where(p => p.StartsWith("*.", StringComparison.Ordinal) && p.IndexOf('*', 1) < 0)
            .Select(p => p[1..]).ToArray();
        if (name.Length == 0 || extensions.Length == 0 ||
            extensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase))) return name;
        var known = _types.SelectMany(t => t.Patterns ?? []).Where(p => p.StartsWith("*.", StringComparison.Ordinal))
            .Select(p => p[1..]).FirstOrDefault(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
        return (known == null ? name : name[..^known.Length]) + extensions[0];
    }
}
