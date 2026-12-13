global using TUnit.Core.Executors;
using Avalonia;
using Avalonia.Headless;
using ReactiveUI.Avalonia;
using TEdit5.Services;
using TUnit.Core.Interfaces;

namespace TEdit5.Tests;

// One dispatcher serves all UI tests. PerTest creates a fresh application for each dispatched case.
public sealed class HeadlessExecutor : ITestExecutor
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() =>
        HeadlessUnitTestSession.StartNew(typeof(TestApp), AvaloniaTestIsolationLevel.PerTest));

    public async ValueTask ExecuteTest(TestContext context, Func<ValueTask> test)
    {
        await Session.Value.Dispatch(async () =>
        {
            await test();
            return true;
        }, context.Execution.CancellationToken);
    }

    [After(Assembly)]
    public static async Task StopSession()
    {
        if (Session.IsValueCreated) await Session.Value.DisposeAsync();
    }
}

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure(() => new App { StartupPreferences = new() })
        // Use actual text metrics and bitmap dimensions for the layout and preview assertions.
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .UseReactiveUI(_ => { })
        .AfterSetup(_ =>
        {
            // Default tests use the bundled pack. An explicit fixture root also
            // exercises the installed catalog without using the desktop cache.
            if (Environment.GetEnvironmentVariable("TEDIT_TEST_CONTENT") is { Length: > 0 } root)
            {
                if (!Directory.Exists(Path.Combine(root, "Images")))
                    throw new DirectoryNotFoundException(root);
                if (AppTextures.ContentDirectory != root)
                    AppTextures.Start(root, Path.Combine(AppContext.BaseDirectory, "TestTextureCache"), []);
            }
        });
}
