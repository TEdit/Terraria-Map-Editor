using Avalonia;
using Avalonia.Headless;
using ReactiveUI.Avalonia;
using TEdit5.Services;

[assembly: AvaloniaTestApplication(typeof(TEdit5.Tests.TestApp))]

namespace TEdit5.Tests;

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
