using TUnit.Assertions.Enums;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.VisualTree;
using TEdit.Properties;
using TEdit.Terraria;
using TEdit5.Editor;
using TEdit5.Services;
using TEdit5.ViewModels;
using TEdit5.Views;
using TEdit5.Views.Tools;

namespace TEdit5.Tests.Tools;

public sealed class SettingsWorkflowTests
{
    [Test]
    public async Task FolderPickerPrefersExistingDraftThenDetectedPath()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var custom = root.CreateSubdirectory("Custom Worlds").FullName;
            await Assert.That(SettingsDialog.ExistingFolder($"  {custom}  ", root.FullName)).IsEqualTo(custom);
            await Assert.That(SettingsDialog.ExistingFolder(Path.Combine(custom, "missing"), root.FullName)).IsEqualTo(root.FullName);
            await Assert.That(SettingsDialog.ExistingFolder(null, root.FullName)).IsEqualTo(root.FullName);
            await Assert.That(SettingsDialog.ExistingFolder(".", null)).IsNull();
        }
        finally { root.Delete(true); }
    }

    [Test]
    public async Task RestartCommandOnlyRetainsDesktopBackendAndManagedEntryPoint()
    {
        var native = MainWindow.LanguageRestartCommand("TEdit5.exe", "TEdit5.dll", ["old.wld", "--unused"]);
        await Assert.That(native.UseShellExecute).IsFalse();
        await Assert.That(native.ArgumentList).IsEmpty();
        var hosted = MainWindow.LanguageRestartCommand("dotnet", "App folder/TEdit5.dll", ["--wayland", "world.wld"]);
        await Assert.That(hosted.ArgumentList).IsEquivalentTo(new[] { "App folder/TEdit5.dll", "--wayland" }, CollectionOrdering.Matching);
    }

    [Test, TestExecutor<HeadlessExecutor>]
    public async Task LanguageRestartHonorsUserChoiceAndUnsavedWorldWithoutLaunching()
    {
        var model = new MainWindowViewModel(new DocumentService(), new ToolSelectionViewModel([new ArrowTool()]));
        var world = new World(450, 200, "test") { Tiles = new Tile[200, 450], Version = WorldConfiguration.CompatibleVersion };
        var doc = new DocumentViewModel(world, model.ToolSelection, model.ToolSelection.TilePicker);
        model.ReplaceDocument(doc);
        var window = new MainWindow { DataContext = model };
        window.FindControl<ContentControl>("GameHost")!.ContentTemplate =
            new FuncDataTemplate<DocumentViewModel>((_, _) => new Border());
        int requests = 0;
        try
        {
            window.Show();
            doc.MarkModified();
            var label = Language.menu_language_de;
            await window.OfferLanguageRestartAsync(label);
            await Assert.That(window.OwnedWindows).IsEmpty();
            var pending = window.ConfirmLanguageRestartAsync(label, () => requests++);
            var prompt = window.OwnedWindows.ShouldHaveSingleItem();
            await Assert.That(prompt.Title).IsEqualTo(Language.dialog_language_restart_title);
            await Assert.That(prompt.GetVisualDescendants().OfType<TextBlock>()).Contains(text => text.Text == string.Format(Language.dialog_language_restart_prompt, label));
            prompt.Close(1);
            await pending;
            await Assert.That(requests).IsEqualTo(0);
            await Assert.That(window.IsVisible).IsTrue();

            foreach (var decision in new[] { 2, 1 })
            {
                pending = window.ConfirmLanguageRestartAsync(label, () => requests++);
                window.OwnedWindows.ShouldHaveSingleItem().Close(0);
                for (int i = 0; i < 50 && !window.OwnedWindows.Any(); i++) await Task.Delay(10);
                var unsaved = window.OwnedWindows.ShouldHaveSingleItem();
                await Assert.That(unsaved.Title).IsEqualTo(Language.dialog_unsaved_title);
                unsaved.Close(decision);
                await pending;
                await Assert.That(requests).IsEqualTo(decision == 1 ? 1 : 0);
                await Assert.That(window.IsVisible).IsEqualTo(decision != 1);
            }
        }
        finally
        {
            if (window.IsVisible)
            {
                foreach (var prompt in window.OwnedWindows.ToArray()) prompt.Close(2);
                doc.MarkSaved("");
                window.Close();
            }
        }
    }
}
