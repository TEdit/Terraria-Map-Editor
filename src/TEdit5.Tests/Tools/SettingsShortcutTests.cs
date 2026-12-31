using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Input;
using TEdit.Editor;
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

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task AddRemoveResetAndExplicitUnbindingPersistOnlyAfterApply()
    {
        using var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([]));
        var preferences = model.Preferences;
        var settings = new SettingsViewModel(preferences, MainWindow.Languages());
        var action = Command("file.save");
        var save = KeyGesture.Parse("Ctrl+S");
        var alternate = KeyGesture.Parse("Ctrl+Shift+F2");
        int changes = 0;
        preferences.ShortcutsChanged += () => changes++;
        await Assert.That(ShortcutBindings.GetGesture(preferences, action.Id)).IsEqualTo(save);
        await Assert.That(settings.Shortcuts.Add(action, alternate)).IsNull();
        await Assert.That(settings.Shortcuts.Add(action, alternate)).IsNull();
        await Assert.That(settings.Shortcuts.Keys(action.Id).Count).IsEqualTo(2);
        settings.Shortcuts.Remove(action, save);
        await Assert.That(ShortcutBindings.GetGesture(preferences, action.Id)).IsEqualTo(save);
        await Assert.That(changes).IsEqualTo(0);
        await Assert.That(settings.Apply(model)).IsTrue();
        await Assert.That(changes).IsEqualTo(1);
        var roundTrip = JsonSerializer.Deserialize<EditorPreferences>(JsonSerializer.Serialize(preferences))!;
        await Assert.That(ShortcutBindings.GetGesture(roundTrip, action.Id)).IsEqualTo(alternate);
        settings.Shortcuts.Remove(action, alternate);
        await Assert.That(settings.Apply(model)).IsTrue();
        await Assert.That(ShortcutBindings.GetGesture(preferences, action.Id)).IsNull();
        await Assert.That(preferences.Shortcuts[action.Id]).IsEmpty();
        await Assert.That(settings.Shortcuts.Reset(action)).IsNull();
        await Assert.That(settings.Apply(model)).IsTrue();
        await Assert.That(preferences.Shortcuts.Keys).DoesNotContain(action.Id);
        await Assert.That(ShortcutBindings.GetGesture(preferences, action.Id)).IsEqualTo(save);
    }

    [Test]
    public async Task ConflictingKeysAreRejectedAndPasteActionsCanBeRebound()
    {
        var preferences = new EditorPreferences { Shortcuts = { ["edit.copy"] = ["bad-gesture"] } };
        var draft = new ShortcutDraft(preferences);
        var copy = Command("edit.copy");
        var paste = Command("paste.accept");
        await Assert.That(draft.Keys(copy.Id).ShouldHaveSingleItem().Keyboard).IsEqualTo(KeyGesture.Parse("Ctrl+C"));
        await Assert.That(draft.Add(copy, KeyGesture.Parse("Ctrl+V"))!).Contains(Language.input_edit_paste);
        await Assert.That(draft.Add(copy, KeyGesture.Parse("Enter"))!).Contains(Language.input_paste_accept);
        await Assert.That(draft.Keys(copy.Id)).HasSingleItem();
        draft.Remove(paste, KeyGesture.Parse("Enter"));
        draft.Add(paste, KeyGesture.Parse("Ctrl+F8"));
        await Assert.That(draft.Keys(paste.Id).ShouldHaveSingleItem().Keyboard).IsEqualTo(KeyGesture.Parse("Ctrl+F8"));
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CaptureIgnoresStandaloneModifiersAndEscapeCancels()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var capture = new InputCaptureWindow();
            var result = capture.ShowDialog<ShortcutGesture?>(owner);
            Press(capture, Key.LeftCtrl, KeyModifiers.Control);
            await Assert.That(result.IsCompleted).IsFalse();
            Press(capture, Key.K, KeyModifiers.Control | KeyModifiers.Shift);
            await Assert.That((await result)?.Keyboard).IsEqualTo(KeyGesture.Parse("Ctrl+Shift+K"));
            var cancelled = new InputCaptureWindow();
            var cancelResult = cancelled.ShowDialog<ShortcutGesture?>(owner);
            Press(cancelled, Key.Escape, KeyModifiers.None);
            await Assert.That(await cancelResult).IsNull();
        }
        finally { owner.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
            await Assert.That(draft.Keys(action.Id)).IsEmpty();
            Click(Language.settings_keybind_add_tooltip);
            var capture = owner.OwnedWindows.ShouldHaveSingleItem().ShouldBeOfType<InputCaptureWindow>();
            Press(capture, Key.F8, KeyModifiers.Alt);
            await Task.Yield();
            await Assert.That(draft.Keys(action.Id).ShouldHaveSingleItem().Keyboard).IsEqualTo(KeyGesture.Parse("Alt+F8"));
            Click(Language.settings_keybind_reset_tooltip);
            await Assert.That(draft.Keys(action.Id).ShouldHaveSingleItem().Keyboard!.Key).IsEqualTo(Key.B);
            await Assert.That(preferences.Shortcuts).IsEmpty();
        }
        finally { owner.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task MenuGestureChangesOnlyAfterSavingTheDraft()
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
            await Assert.That(save.InputGesture).IsEqualTo(KeyGesture.Parse("Ctrl+S"));
            await Assert.That(settings.Apply(model)).IsTrue();
            await Assert.That(save.InputGesture).IsNull();
            await Assert.That(settings.Shortcuts.Add(action, KeyGesture.Parse("Ctrl+Alt+S"))).IsNull();
            await Assert.That(settings.Apply(model)).IsTrue();
            await Assert.That(save.InputGesture).IsEqualTo(KeyGesture.Parse("Ctrl+Alt+S"));
        }
        finally { window.Close(); }
    }

    [Test]
    public async Task DefaultsRoundTripAndContextDependentShortcutsCanBeReset()
    {
        var prefs = new EditorPreferences();
        var draft = new ShortcutDraft(prefs);
        foreach (var definition in ShortcutBindings.Definitions)
        {
            foreach (var binding in draft.Keys(definition.Id).ToArray())
            {
                await Assert.That(ShortcutGesture.Parse(binding.Serialize())).IsEqualTo(binding);
                draft.Remove(definition, binding);
            }
            await Assert.That(draft.Keys(definition.Id)).IsEmpty();
            await Assert.That(draft.Reset(definition)).IsNull();
            await Assert.That(draft.Keys(definition.Id).Count).IsEqualTo(definition.Defaults.Length);
        }
        draft.Apply(prefs);
        await Assert.That(prefs.Shortcuts).IsEmpty();
        await Assert.That(ShortcutBindings.GetGesture(prefs, "nav.zoom.in")!.Key).IsEqualTo(Key.OemPlus);
        await Assert.That(draft.Add(Command("tool.brush"), ShortcutGesture.Parse("WheelUp"))!).Contains(Language.input_nav_zoom_in);
    }

    [Test]
    public async Task EditorButtonsRoundTripAndRemapByActiveTool()
    {
        var preferences = new EditorPreferences();
        var draft = new ShortcutDraft(preferences);
        var draw = Command("editor.draw");
        var corner = Command("selection.adjust.startpoint");
        draft.Remove(draw, ShortcutGesture.Parse("LeftClick"));
        draft.Remove(corner, ShortcutGesture.Parse("Ctrl+LeftClick"));
        await Assert.That(draft.Add(draw, ShortcutGesture.Parse("Mouse4"))).IsNull();
        await Assert.That(draft.Add(corner, ShortcutGesture.Parse("Alt+Mouse5"))).IsNull();
        draft.Apply(preferences);
        var restored = JsonSerializer.Deserialize<EditorPreferences>(JsonSerializer.Serialize(preferences))!;
        var bindings = new EditorPointerBindings();
        bindings.Reload(restored);
        static PointerPointProperties Buttons(RawInputModifiers flags) =>
            new(flags, PointerUpdateKind.Other, 0, 0, 0, 0, default);
        await Assert.That(bindings.Resolve(Buttons(RawInputModifiers.XButton1MouseButton), KeyModifiers.None, "Brush").Left).IsTrue();
        await Assert.That(bindings.Resolve(Buttons(RawInputModifiers.LeftMouseButton), KeyModifiers.None, "Brush").Left).IsFalse();
        var start = bindings.Resolve(Buttons(RawInputModifiers.XButton2MouseButton), KeyModifiers.Alt, "Selection");
        await Assert.That(start.Left).IsTrue();
        await Assert.That(start.Modifiers).IsEqualTo(KeyModifiers.Control);
        await Assert.That(bindings.Resolve(Buttons(RawInputModifiers.XButton2MouseButton), KeyModifiers.Alt, "Brush").Left).IsFalse();
        await Assert.That(bindings.Resolve(Buttons(RawInputModifiers.LeftMouseButton),
            KeyModifiers.Control, "Brush").Modifiers).IsEqualTo(KeyModifiers.Control);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task CapturePreservesPointerAndWheelModifiers()
    {
        var owner = new Window();
        owner.Show();
        try
        {
            var wheel = new InputCaptureWindow();
            var result = wheel.ShowDialog<ShortcutGesture?>(owner);
            wheel.MouseWheel(new(20, 20), new(0, -1), RawInputModifiers.Shift);
            await Assert.That(result.IsCompleted).IsTrue();
            await Assert.That(await result).IsEqualTo(ShortcutGesture.Parse("Shift+WheelDown"));
            var click = new InputCaptureWindow();
            result = click.ShowDialog<ShortcutGesture?>(owner);
            click.MouseDown(new(20, 20), MouseButton.Right, RawInputModifiers.Control);
            await Assert.That(result.IsCompleted).IsTrue();
            await Assert.That(await result).IsEqualTo(ShortcutGesture.Parse("Ctrl+RightClick"));
        }
        finally { owner.Close(); }
    }

    [Test]
    public void SelectionModifiersAreScopedToTheToolAndFollowRebinding()
    {
        var bindings = new EditorPointerBindings();
        var preferences = new EditorPreferences();
        bindings.Reload(preferences);
        var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other, 0, 0, 0, 0, default);
        foreach (var action in ShortcutBindings.Definitions.Where(action => action.IsSelectionMode))
        {
            var modifiers = ShortcutGesture.Parse(action.Defaults.Single()).Modifiers;
            var press = bindings.Resolve(left, modifiers, "Selection");
            press.Left.ShouldBeTrue();
            press.Modifiers.ShouldBe(modifiers);
            bindings.SelectionModifiers(modifiers).ShouldBe(press.Modifiers);
            EditorPointerBindings.Applicable(action.Id, "Arrow").ShouldBeFalse();
        }
        bindings.Resolve(left, KeyModifiers.Shift, "Pencil").Modifiers.ShouldBe(KeyModifiers.Shift);
        bindings.Resolve(left, KeyModifiers.Alt, "Pencil").Modifiers.ShouldBe(KeyModifiers.Alt);
        preferences.Shortcuts["selection.add"] = ["Meta+LeftClick"];
        bindings.Reload(preferences);
        bindings.SelectionModifiers(KeyModifiers.Shift).ShouldBe(KeyModifiers.None);
        bindings.SelectionModifiers(KeyModifiers.Meta).ShouldBe(KeyModifiers.Shift);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void SavedClicksOverrideNewSelectionDefaultsInTheRouterSettingsAndTooltip()
    {
        var preferences = new EditorPreferences();
        preferences.Shortcuts["selection.adjust.endpoint"] = ["Ctrl+Alt+LeftClick"];
        preferences.Shortcuts["editor.pan"] = ["Ctrl+Shift+LeftClick"];
        preferences.Shortcuts["editor.draw.line"] = ["Shift+LeftClick", "Shift+Mouse4"];
        var tools = new ToolSelectionViewModel([]);
        tools.RefreshToolTips(preferences);
        var bindings = new EditorPointerBindings();
        bindings.Reload(preferences);
        var left = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other, 0, 0, 0, 0, default);
        bindings.Resolve(left, KeyModifiers.Control | KeyModifiers.Alt, "Selection").Modifiers
            .ShouldBe(EditorPointerBindings.LogicalModifiers("selection.adjust.endpoint"));
        tools.SelectionShortcutHint.ShouldNotContain("Ctrl+Alt+LeftClick");
        bindings.Resolve(left, KeyModifiers.Control | KeyModifiers.Shift, "Selection").Pan.ShouldBeTrue();
        var draft = new ShortcutDraft(preferences);
        draft.Keys("selection.xor").ShouldBeEmpty();
        draft.Keys("selection.replace").ShouldBeEmpty();
        draft.Keys("selection.add").ShouldHaveSingleItem();
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public void SelectionCursorTracksToolbarKeysAndGestureWithoutPointerMovement()
    {
        var (window, doc, tools) = CreateWindow();
        try
        {
            var host = window.FindControl<ContentControl>("GameHost")!;
            var normal = host.Cursor;
            tools.SelectTool("Selection");
            var select = tools.ActiveTool.ShouldBeOfType<SelectTool>();
            var options = tools.Settings.Selection;
            var replace = host.Cursor.ShouldNotBeNull();
            Press(window, Key.Space, KeyModifiers.None);
            host.Cursor.ShouldBe(normal);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space });
            host.Cursor.ShouldBeSameAs(replace);
            var picker = window.GetVisualDescendants().OfType<SelectionModeStrip>().Single(c => c.Name == "SelectionModePicker");
            ToolTip.GetTip(picker).ShouldBeOfType<string>().ShouldContain(Language.SelectionCombine_Add);
            ToolTip.GetTip(picker).ShouldBeOfType<string>().ShouldContain("Shift+LeftClick");
            Press(window, Key.LeftShift, KeyModifiers.Shift);
            var add = host.Cursor.ShouldNotBeNull();
            add.ShouldNotBeSameAs(replace);
            select.Start(doc.WorldEditor, new(2, 2), true, false, KeyModifiers.Shift);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.LeftShift });
            host.Cursor.ShouldBeSameAs(add);
            select.Finish();
            host.Cursor.ShouldBeSameAs(replace);
            options.Combine = SelectionCombine.Add;
            host.Cursor.ShouldBeSameAs(add);
            var cursors = new HashSet<Cursor> { replace, add };
            foreach (var mode in new[] { SelectionCombine.Subtract, SelectionCombine.Intersect, SelectionCombine.Xor })
            {
                options.Combine = mode;
                cursors.Add(host.Cursor.ShouldNotBeNull()).ShouldBeTrue();
            }
            options.Shape = TEdit.Editor.Interaction.SelectionShape.Move;
            cursors.Contains(host.Cursor.ShouldNotBeNull()).ShouldBeFalse();
            options.Shape = TEdit.Editor.Interaction.SelectionShape.Polygon;
            select.Start(doc.WorldEditor, new(2, 2), true, false, KeyModifiers.Shift);
            select.Finish();
            host.Cursor.ShouldBeSameAs(add);
            Press(window, Key.Escape, KeyModifiers.None);
            host.Cursor.ShouldNotBeSameAs(add);
            var model = (MainWindowViewModel)window.DataContext!;
            var draft = new ShortcutDraft(model.Preferences);
            draft.Remove(Command("selection.add"), ShortcutGesture.Parse("Shift+LeftClick"));
            draft.Add(Command("selection.add"), ShortcutGesture.Parse("Meta+LeftClick")).ShouldBeNull();
            draft.Apply(model.Preferences);
            ToolTip.GetTip(picker).ShouldBeOfType<string>().ShouldContain("Meta+LeftClick");
            Press(window, Key.LeftShift, KeyModifiers.Shift);
            host.Cursor.ShouldNotBeSameAs(add);
            Press(window, Key.LWin, KeyModifiers.Meta);
            host.Cursor.ShouldBeSameAs(add);
            tools.SelectTool("Arrow");
            host.Cursor.ShouldBe(normal);
        }
        finally { window.Close(); }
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

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task SelectionShortcutsTakePriorityOverPanAndAreUndoable()
    {
        var (window, doc, tools) = CreateWindow();
        try
        {
            int scrolls = 0;
            doc.PanRequested = (_, _, _) => scrolls++;
            doc.Selection.SetRectangle(new(2, 2), new(5, 5));
            Press(window, Key.Right, KeyModifiers.Shift);
            await Assert.That(scrolls).IsEqualTo(1);
            tools.SelectTool("Selection");
            Press(window, Key.Right, KeyModifiers.Shift);
            await Assert.That(doc.Selection.SelectionArea.X).IsEqualTo(7);
            await Assert.That(scrolls).IsEqualTo(1);
            Press(window, Key.Left, KeyModifiers.Control | KeyModifiers.Shift);
            await Assert.That(doc.Selection.SelectionArea.Width).IsEqualTo(1);
            doc.NavigateHistory(0);
            await Assert.That(doc.Selection.SelectionArea.Width).IsEqualTo(4);
            await Assert.That(doc.Selection.SelectionArea.X).IsEqualTo(2);
            await Assert.That(doc.IsModified).IsFalse();
            Press(window, Key.Escape, KeyModifiers.None);
            await Assert.That(doc.Selection.IsActive).IsFalse();
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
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
            await Assert.That(window.IsPanHeld).IsTrue();
            Release(Key.Space);
            await Assert.That(window.IsPanHeld).IsFalse();
            Press(window, Key.R, KeyModifiers.None);
            await Assert.That(tools.ActiveToolName).IsEqualTo("Picker");
            Release(Key.R);
            await Assert.That(tools.ActiveToolName).IsEqualTo("Picker");
            tools.SelectTool("Pencil");
            Press(window, Key.R, KeyModifiers.None);
            await Task.Delay(180);
            Press(window, Key.R, KeyModifiers.None);
            Release(Key.R);
            await Assert.That(tools.ActiveToolName).IsEqualTo("Pencil");
        }
        finally { window.Close(); }
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task WheelCommandsOnlyRunOverTheWorldAndRefreshAfterApply()
    {
        var (window, _, tools) = CreateWindow();
        try
        {
            var model = (MainWindowViewModel)window.DataContext!;
            var draft = new ShortcutDraft(model.Preferences);
            var zoom = Command("nav.zoom.in");
            var wheel = ShortcutGesture.Parse("WheelUp");
            draft.Remove(zoom, wheel);
            await Assert.That(draft.Add(Command("tool.pencil"), wheel)).IsNull();
            var host = window.FindControl<ContentControl>("GameHost")!;
            var point = host.TranslatePoint(new Point(20, 20), window)!.Value;
            window.MouseWheel(point, new(0, 1));
            await Assert.That(tools.ActiveToolName).IsEqualTo("Arrow");
            draft.Apply(model.Preferences);
            window.MouseWheel(new(5, 5), new(0, 1));
            await Assert.That(tools.ActiveToolName).IsEqualTo("Arrow");
            window.MouseWheel(point, new(0, 1));
            await Assert.That(tools.ActiveToolName).IsEqualTo("Pencil");
        }
        finally { window.Close(); }
    }

    private static void Press(Window window, Key key, KeyModifiers modifiers) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
}
