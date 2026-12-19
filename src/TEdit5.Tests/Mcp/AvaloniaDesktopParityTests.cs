using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using TEdit.Mcp;
using TEdit.Tests.Mcp;
using TEdit5.Services;
using TEdit5.ViewModels;

namespace TEdit5.Tests.Mcp;

public sealed class AvaloniaDesktopParityTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DesktopParityOverLoopback(bool allowEdits)
    {
        var folder = Directory.CreateTempSubdirectory("tedit-parity-");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var settings = new EditorPreferences { Autosave = false };
        using var model = new MainWindowViewModel(new DocumentService(settings, Path.Combine(folder.FullName, "autosaves"), null),
            new ToolSelectionViewModel([]), settings);
        var owner = new Window();
        owner.Show();
        try
        {
            await using var host = new McpServerService(new McpEditor(model), folder.FullName);
            using var socket = new TcpListener(IPAddress.Loopback, 0);
            socket.Start();
            int port = ((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            await host.ApplyAsync(new(true, port, AllowEdits: allowEdits, AllowScripts: allowEdits));
            await Assert.That(host.State).IsEqualTo(HostState.Running);
            var profile = Guid.ParseExact(host.Profiles.Issue("parity")[..32], "N");
            await using var client = await AgentBridge.ConnectAsync(host.Endpoint, profile, folder.FullName, deadline.Token);
            Task<bool>? closing = null;
            Task ShowPrompt()
            {
                closing = DialogService.ConfirmLoadAsync(owner, TEdit.Properties.Language.common_error,
                    TEdit.Properties.Language.dialog_world_corrupt_empty);
                return Task.CompletedTask;
            }
            Task Select()
            {
                model.SelectedDocument!.Selection.SetRectangle(new(10, 10), new(17, 17));
                return Task.CompletedTask;
            }
            Task Undo()
            {
                var doc = model.SelectedDocument!;
                int index = doc.UndoManager.CurrentIndex;
                doc.NavigateHistory(index - 1);
                doc.UndoManager.CurrentIndex.ShouldBe(index - 1);
                return Task.CompletedTask;
            }
            Task Paste(bool active)
            {
                var doc = model.SelectedDocument!;
                if (active)
                {
                    doc.SelectedSchematic = new(new(2, 2));
                    doc.StartPaste();
                    doc.Paste.ShouldNotBeNull();
                }
                else doc.Paste!.Cancel();
                return Task.CompletedTask;
            }
            var suite = new DesktopParity(client, deadline.Token, TestContext.Current!.OutputWriter.WriteLine);
            if (allowEdits)
            {
                await suite.ExerciseAsync(folder, ShowPrompt, Select, Undo, Paste);
                await Assert.That(await closing!.WaitAsync(deadline.Token)).IsFalse();
            }
            else await suite.InspectOnlyAsync();
            await host.RevokeAsync(profile);
        }
        finally
        {
            owner.Close();
            folder.Delete(true);
        }
    }
}
