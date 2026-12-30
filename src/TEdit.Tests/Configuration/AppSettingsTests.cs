using Microsoft.Extensions.Configuration;
using Shouldly;

namespace TEdit.Tests.Configuration;

public class AppSettingsTests
{
    [Test]
    public void BundledYamlLoadsThroughTheDesktopConfigurationProvider()
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddYamlFile("appsettings.yaml")
            .Build();
        configuration.GetValue<int>("app:clipboardRenderSize").ShouldBeGreaterThan(0);
        configuration.GetSection("shortcuts").GetChildren().ShouldNotBeEmpty();
    }
}
