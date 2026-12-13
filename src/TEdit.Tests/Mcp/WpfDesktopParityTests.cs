using System.Reactive.Threading.Tasks;
using TEdit.Configuration;
using TEdit.Editor.Clipboard;
using TEdit.Editor.Tools;
using TEdit.Framework.Threading;
using Xunit;
using Xunit.Abstractions;

namespace TEdit.Tests.Mcp;

[Collection("Production editor")]
public sealed class WpfDesktopParityTests(ITestOutputHelper output)
{
    [Fact]
    public async Task DesktopParityOverLoopbackInspectOnly()
    {
        Assert.True(AppDataPaths.IsPortable);
        await using var session = new McpEditorSession();
        await session.Open(edits: false);
        await new DesktopParity(session.Writer, session.Deadline.Token, output.WriteLine).InspectOnlyAsync();
    }

    [Fact]
    public async Task DesktopParityOverLoopback()
    {
        Assert.True(AppDataPaths.IsPortable);
        await using var session = new McpEditorSession();
        session.Deadline.CancelAfter(TimeSpan.FromSeconds(90));
        await session.Open(scripts: true);
        await session.Ui.InvokeAsync(TaskFactoryHelper.Initialize);
        Wpf.Ui.Controls.MessageBox? dialog = null;
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? closing = null;
        async Task ShowPrompt()
        {
            closing = session.Ui.InvokeAsync(async () =>
            {
                dialog = new Wpf.Ui.Controls.MessageBox
                {
                    ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -20000, Top = -20000
                };
                dialog.Loaded += (_, _) => shown.TrySetResult();
                await App.DialogService.ShowEditorPromptAsync("world_load_confirmation", dialog);
            }).Task.Unwrap();
            await await Task.WhenAny(shown.Task, closing).WaitAsync(session.Deadline.Token);
        }
        async Task Paste(bool active) => await session.Ui.InvokeAsync(() =>
        {
            var vm = session.Vm;
            if (!active)
            {
                ((PasteTool)vm.ActiveTool).CancelPaste();
                return;
            }
            App.Input.Initialize();
            vm.Clipboard.InstantPaste = false;
            vm.Clipboard.Buffer = new ClipboardBufferPreview(new ClipboardBuffer(new(2, 2)));
            var paste = new PasteTool(vm);
            vm.SetActiveTool(paste);
            paste.MouseDown(new() { LeftButton = System.Windows.Input.MouseButtonState.Pressed, Location = new(10, 10) });
            Assert.True(paste.IsFloatingPaste);
        });
        async Task Select() => await session.Ui.InvokeAsync(() => session.Vm.Selection.SetRectangle(new(10, 10), new(17, 17)));
        async Task Undo() => await session.Ui.InvokeAsync(async () =>
        {
            int index = session.Vm.UndoManager.CurrentIndex;
            await session.Vm.UndoCommand.Execute().ToTask();
            Assert.Equal(index - 1, session.Vm.UndoManager.CurrentIndex);
        }).Task.Unwrap();
        try
        {
            var suite = new DesktopParity(session.Writer, session.Deadline.Token, output.WriteLine);
            await suite.ExerciseAsync(session.Temp, ShowPrompt, Select, Undo, Paste);
            await closing!.WaitAsync(session.Deadline.Token);
        }
        finally
        {
            await session.Ui.InvokeAsync(() => { if (dialog?.IsVisible == true) dialog.Close(); });
        }
    }
}
