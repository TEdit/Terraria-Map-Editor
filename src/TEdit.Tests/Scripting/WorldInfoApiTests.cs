using Shouldly;
using TEdit.Scripting.Api;
using TEdit.Terraria;

namespace TEdit.Tests.Scripting;

public class WorldInfoApiTests
{
    private readonly World _world;
    private readonly WorldInfoApi _api;

    public WorldInfoApiTests()
    {
        _world = TestWorldFactory.CreateSmallWorld();
        _api = new WorldInfoApi(_world);
    }

    [Test]
    public void Width_ReturnsWorldWidth()
    {
        _api.Width.ShouldBe(100);
    }

    [Test]
    public void Height_ReturnsWorldHeight()
    {
        _api.Height.ShouldBe(100);
    }

    [Test]
    public void Title_ReturnsWorldTitle()
    {
        _api.Title.ShouldBe("Test World");
    }

    [Test]
    public void SpawnX_ReturnsSpawnPosition()
    {
        _api.SpawnX.ShouldBe(50);
    }

    [Test]
    public void SurfaceLevel_ReturnsGroundLevel()
    {
        _api.SurfaceLevel.ShouldBe(35);
    }
}
