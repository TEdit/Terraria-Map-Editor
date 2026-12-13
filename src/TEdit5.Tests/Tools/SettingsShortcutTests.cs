using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.ViewModels.Tools;
using TEdit5.Views;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public class SettingsShortcutTests
{
    private static ShortcutDefinition Command(string id) =>
        ShortcutBindings.Definitions.Single(action => action.Id == id);

    [AvaloniaFact]
    public void AddRemoveResetAndExplicitUnbindingPersistOnlyAfterApply()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]));
        var preferences = model.Preferences;
        var settings = new SettingsViewModel(preferences, MainWindow.Languages());
        var action = Command("file.save");
        var save = KeyGesture.Parse("Ctrl+S");
        var alternate = KeyGesture.Parse("Ctrl+Shift+F2");
        int changes = 0;
        preferences.ShortcutsChanged += () => changes++;
        Assert.Equal(save, ShortcutBindings.GetGesture(preferences, action.Id));
        Assert.Null(settings.Shortcuts.Add(action, alternate));
        Assert.Null(settings.Shortcuts.Add(action, alternate));
        Assert.Equal(2, settings.Shortcuts.Keys(action.Id).Count);
        settings.Shortcuts.Remove(action, save);
        Assert.Equal(save, ShortcutBindings.GetGesture(preferences, action.Id));
        Assert.Equal(0, changes);
        Assert.True(settings.Apply(model));
        Assert.Equal(1, changes);
        var roundTrip = JsonSerializer.Deserialize<EditorPreferences>(JsonSerializer.Serialize(preferences))!;
        Assert.Equal(alternate, ShortcutBindings.GetGesture(roundTrip, action.Id));
        settings.Shortcuts.Remove(action, alternate);
        Assert.True(settings.Apply(model));
        Assert.Null(ShortcutBindings.GetGesture(preferences, action.Id));
        Assert.Empty(preferences.Shortcuts[action.Id]);
        Assert.Null(settings.Shortcuts.Reset(action));
        Assert.True(settings.Apply(model));
        Assert.DoesNotContain(action.Id, preferences.Shortcuts.Keys);
        Assert.Equal(save, ShortcutBindings.GetGesture(preferences, action.Id));
    }

    [Fact]
    public void ConflictingKeysAreRejectedAndPasteActionsCanBeRebound()
    {
        var preferences = new EditorPreferences { Shortcuts = { ["edit.copy"] = ["bad-gesture"] } };
        var draft = new ShortcutDraft(preferences);
        var copy = Command("edit.copy");
        var paste = Command("paste.accept");
        Assert.Equal(KeyGesture.Parse("Ctrl+C"), Assert.Single(draft.Keys(copy.Id)).Keyboard);
        Assert.Contains(Language.input_edit_paste, draft.Add(copy, KeyGesture.Parse("Ctrl+V"))!);
        Assert.Contains(Language.input_paste_accept, draft.Add(copy, KeyGesture.Parse("Enter"))!);
        Assert.Single(draft.Keys(copy.Id));
        draft.Remove(paste, KeyGesture.Parse("Enter"));
        draft.Add(paste, KeyGesture.Parse("Ctrl+F8"));
        Assert.Equal(KeyGesture.Parse("Ctrl+F8"), Assert.Single(draft.Keys(paste.Id)).Keyboard);
    }

    [AvaloniaFact]
    public async Task CaptureIgnoresStandaloneModifiersAndEscapeCancels()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var capture = new InputCaptureWindow();
            var result = capture.ShowDialog<ShortcutGesture?>(owner);
            Press(capture, Key.LeftCtrl, KeyModifiers.Control);
            Assert.False(result.IsCompleted);
            Press(capture, Key.K, KeyModifiers.Control | KeyModifiers.Shift);
            Assert.Equal(KeyGesture.Parse("Ctrl+Shift+K"), (await result)?.Keyboard);
            var cancelled = new InputCaptureWindow();
            var cancelResult = cancelled.ShowDialog<ShortcutGesture?>(owner);
            Press(cancelled, Key.Escape, KeyModifiers.None);
            Assert.Null(await cancelResult);
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public async Task ShortcutRowCapturesAndResetsWithoutTouchingPreferences()
    {
        var owner = new Window();
        var preferences = new EditorPreferences();
        var draft = new ShortcutDraft(preferences);
        var action = Command("tool.brush");
        var row = new InputCaptureRow(owner, draft, action);
        owner.Content = row;
        owner.Show();
        try
        {
            void Click(string tooltip) => row.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == tooltip)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click(Language.settings_keybind_remove_tooltip);
            Assert.Empty(draft.Keys(action.Id));
            Click(Language.settings_keybind_add_tooltip);
            var capture = Assert.IsType<InputCaptureWindow>(Assert.Single(owner.OwnedWindows));
            Press(capture, Key.F8, KeyModifiers.Alt);
            await Task.Yield();
            Assert.Equal(KeyGesture.Parse("Alt+F8"), Assert.Single(draft.Keys(action.Id)).Keyboard);
            Click(Language.settings_keybind_reset_tooltip);
            Assert.Equal(Key.B, Assert.Single(draft.Keys(action.Id)).Keyboard!.Key);
            Assert.Empty(preferences.Shortcuts);
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public void MenuGestureChangesOnlyAfterSavingTheDraft()
    {
        var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]));
        var window = new MainWindow { DataContext = model };
        window.Show();
        try
        {
            var menu = window.FindControl<Menu>("MainMenu")!;
            var file = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Language.menu_file));
            var save = file.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Language.menu_file_save));
            var settings = new SettingsViewModel(model.Preferences, MainWindow.Languages());
            var action = Command("file.save");
            settings.Shortcuts.Remove(action, KeyGesture.Parse("Ctrl+S"));
            Assert.Equal(KeyGesture.Parse("Ctrl+S"), save.InputGesture);
            Assert.True(settings.Apply(model));
            Assert.Null(save.InputGesture);
            Assert.Null(settings.Shortcuts.Add(action, KeyGesture.Parse("Ctrl+Alt+S")));
            Assert.True(settings.Apply(model));
            Assert.Equal(KeyGesture.Parse("Ctrl+Alt+S"), save.InputGesture);
        }
        finally { window.Close(); }
    }

    [Fact]
    public void DefaultsRoundTripAndContextDependentShortcutsCanBeReset()
    {
        var prefs = new EditorPreferences();
        var draft = new ShortcutDraft(prefs);
        foreach (var definition in ShortcutBindings.Definitions)
        {
            foreach (var binding in draft.Keys(definition.Id).ToArray())
            {
                Assert.Equal(binding, ShortcutGesture.Parse(binding.Serialize()));
                draft.Remove(definition, binding);
            }
            Assert.Empty(draft.Keys(definition.Id));
            Assert.Null(draft.Reset(definition));
            Assert.Equal(definition.Defaults.Length, draft.Keys(definition.Id).Count);
        }
        draft.Apply(prefs);
        Assert.Empty(prefs.Shortcuts);
        Assert.Equal(Key.OemPlus, ShortcutBindings.GetGesture(prefs, "nav.zoom.in")!.Key);
        Assert.Contains(Language.input_nav_zoom_in, draft.Add(Command("tool.brush"), ShortcutGesture.Parse("WheelUp"))!);
    }

    [Fact]
    public void EditorButtonsRoundTripAndRemapByActiveTool()
    {
        var preferences = new EditorPreferences();
        var draft = new ShortcutDraft(preferences);
        var draw = Command("editor.draw");
        var corner = Command("selection.adjust.startpoint");
        draft.Remove(draw, ShortcutGesture.Parse("LeftClick"));
        draft.Remove(corner, ShortcutGesture.Parse("Ctrl+LeftClick"));
        Assert.Null(draft.Add(draw, ShortcutGesture.Parse("Mouse4")));
        Assert.Null(draft.Add(corner, ShortcutGesture.Parse("Alt+Mouse5")));
        draft.Apply(preferences);
        var restored = JsonSerializer.Deserialize<EditorPreferences>(JsonSerializer.Serialize(preferences))!;
        var bindings = new EditorPointerBindings();
        bindings.Reload(restored);
        static PointerPointProperties Buttons(RawInputModifiers flags) =>
            new(flags, PointerUpdateKind.Other, 0, 0, 0, 0, default);
        Assert.True(bindings.Resolve(Buttons(RawInputModifiers.XButton1MouseButton), KeyModifiers.None, "Brush").Left);
        Assert.False(bindings.Resolve(Buttons(RawInputModifiers.LeftMouseButton), KeyModifiers.None, "Brush").Left);
        var start = bindings.Resolve(Buttons(RawInputModifiers.XButton2MouseButton), KeyModifiers.Alt, "Selection");
        Assert.True(start.Left);
        Assert.Equal(KeyModifiers.Control, start.Modifiers);
        Assert.False(bindings.Resolve(Buttons(RawInputModifiers.XButton2MouseButton), KeyModifiers.Alt, "Brush").Left);
        Assert.Equal(KeyModifiers.Control, bindings.Resolve(Buttons(RawInputModifiers.LeftMouseButton),
            KeyModifiers.Control, "Brush").Modifiers);
    }

    [AvaloniaFact]
    public async Task CapturePreservesPointerAndWheelModifiers()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var wheel = new InputCaptureWindow();
            var result = wheel.ShowDialog<ShortcutGesture?>(owner);
            wheel.MouseWheel(new(20, 20), new(0, -1), RawInputModifiers.Shift);
            Assert.True(result.IsCompleted);
            Assert.Equal(ShortcutGesture.Parse("Shift+WheelDown"), await result);
            var click = new InputCaptureWindow();
            result = click.ShowDialog<ShortcutGesture?>(owner);
            click.MouseDown(new(20, 20), MouseButton.Right, RawInputModifiers.Control);
            Assert.True(result.IsCompleted);
            Assert.Equal(ShortcutGesture.Parse("Ctrl+RightClick"), await result);
        }
        finally { owner.Close(); }
    }

    private static (MainWindow Window, DocumentViewModel Doc, ToolSelectionViewModel Tools) CreateWindow()
    {
        var tools = new ToolSelectionViewModel([new ArrowTool(), new SelectTool(), new PencilTool(), new PickerTool()]);
        var model = new MainWindowViewModel(new DocumentService(), tools);
        var world = new World(32, 32, nameof(SettingsShortcutTests)) { Tiles = new Tile[32, 32] };
        var doc = new DocumentViewModel(world, tools, tools.TilePicker);
        model.ReplaceDocument(doc);
        var window = new MainWindow { DataContext = model, Width = 1280, Height = 720 };
        window.FindControl<ContentControl>("GameHost")!.ContentTemplate =
            new FuncDataTemplate<DocumentViewModel>((_, _) => new Border { Background = Avalonia.Media.Brushes.Transparent });
        window.Show();
        return (window, doc, tools);
    }

    [AvaloniaFact]
    public void SelectionShortcutsTakePriorityOverPanAndAreUndoable()
    {
        var (window, doc, tools) = CreateWindow();
        try
        {
            int scrolls = 0;
            doc.PanRequested = (_, _, _) => scrolls++;
            doc.Selection.SetRectangle(new(2, 2), new(5, 5));
            Press(window, Key.Right, KeyModifiers.Shift);
            Assert.Equal(1, scrolls);
            tools.SelectTool("Selection");
            Press(window, Key.Right, KeyModifiers.Shift);
            Assert.Equal(7, doc.Selection.SelectionArea.X);
            Assert.Equal(1, scrolls);
            Press(window, Key.Left, KeyModifiers.Control | KeyModifiers.Shift);
            Assert.Equal(1, doc.Selection.SelectionArea.Width);
            doc.NavigateHistory(0);
            Assert.Equal(4, doc.Selection.SelectionArea.Width);
            Assert.Equal(2, doc.Selection.SelectionArea.X);
            Assert.False(doc.IsModified);
            Press(window, Key.Escape, KeyModifiers.None);
            Assert.False(doc.Selection.IsActive);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task PanAndPickerRestoreOnReleaseEvenWhenModifiersChange()
    {
        var (window, _, tools) = CreateWindow();
        void Release(Key key) => window.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyUpEvent, Key = key, KeyModifiers = KeyModifiers.Shift
        });
        try
        {
            Press(window, Key.Space, KeyModifiers.None);
            Assert.True(window.IsPanHeld);
            Release(Key.Space);
            Assert.False(window.IsPanHeld);
            Press(window, Key.R, KeyModifiers.None);
            Assert.Equal("Picker", tools.ActiveToolName);
            Release(Key.R);
            Assert.Equal("Picker", tools.ActiveToolName);
            tools.SelectTool("Pencil");
            Press(window, Key.R, KeyModifiers.None);
            await Task.Delay(180);
            Press(window, Key.R, KeyModifiers.None);
            Release(Key.R);
            Assert.Equal("Pencil", tools.ActiveToolName);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void WheelCommandsOnlyRunOverTheWorldAndRefreshAfterApply()
    {
        var (window, _, tools) = CreateWindow();
        try
        {
            var model = (MainWindowViewModel)window.DataContext!;
            var draft = new ShortcutDraft(model.Preferences);
            var zoom = Command("nav.zoom.in");
            var wheel = ShortcutGesture.Parse("WheelUp");
            draft.Remove(zoom, wheel);
            Assert.Null(draft.Add(Command("tool.pencil"), wheel));
            var host = window.FindControl<ContentControl>("GameHost")!;
            var point = host.TranslatePoint(new Point(20, 20), window)!.Value;
            window.MouseWheel(point, new(0, 1));
            Assert.Equal("Arrow", tools.ActiveToolName);
            draft.Apply(model.Preferences);
            window.MouseWheel(new(5, 5), new(0, 1));
            Assert.Equal("Arrow", tools.ActiveToolName);
            window.MouseWheel(point, new(0, 1));
            Assert.Equal("Pencil", tools.ActiveToolName);
        }
        finally { window.Close(); }
    }

    private static void Press(Window window, Key key, KeyModifiers modifiers) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
}
