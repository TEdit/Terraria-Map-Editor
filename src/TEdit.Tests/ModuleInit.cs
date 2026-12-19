using System.Runtime.CompilerServices;
using System.Windows.Threading;
using ReactiveUI.Builder;
using ReactiveUI.Primitives.Concurrency;

namespace TEdit.Terraria.Tests;

internal static class ModuleInit
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        TestWorldArchives.Prepare();
        TEdit.Editor.EditorText.Resolver = key => TEdit.Properties.Language.ResourceManager.GetString(key, TEdit.Properties.Language.Culture);
        // The test host has no WPF Application. ReactiveUI 28's WithWpf() resolves its main-thread
        // sequencer lazily on whichever thread first schedules (e.g. a Throttle timer on the thread
        // pool), which throws and crashes the test host. Bind the sequencer to this thread's
        // dispatcher explicitly, matching the pre-28 behavior.
        var dispatcher = Dispatcher.CurrentDispatcher;
        RxAppBuilder.CreateReactiveUIBuilder()
            .WithWpf()
            .WithMainThreadScheduler(new DispatcherSequencer(dispatcher))
            .BuildApp();
    }
}
