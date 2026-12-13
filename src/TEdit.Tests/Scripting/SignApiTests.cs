using Shouldly;
using TEdit.Scripting.Api;
using TEdit.Terraria;

namespace TEdit.Tests.Scripting;

public class SignApiTests
{
    private readonly World _world;
    private readonly SignApi _api;

    public SignApiTests()
    {
        _world = TestWorldFactory.CreateWorldWithChestsAndSigns();
        _api = new SignApi(_world);
    }

    [Test]
    public void Count_ReturnsSignCount()
    {
        _api.Count.ShouldBe(1);
    }

    [Test]
    public void GetAll_ReturnsAllSigns()
    {
        var signs = _api.GetAll();
        signs.Count.ShouldBe(1);
        signs[0]["text"].ShouldBe("Hello from TEdit!");
    }

    [Test]
    public void GetAt_ReturnsSignAtPosition()
    {
        var sign = _api.GetAt(15, 40);
        sign.ShouldNotBeNull();
        sign!["text"].ShouldBe("Hello from TEdit!");
    }

    [Test]
    public void GetAt_ReturnsNullForNoSign()
    {
        var sign = _api.GetAt(0, 0);
        sign.ShouldBeNull();
    }

    [Test]
    public void SetText_UpdatesSignText()
    {
        _api.SetText(15, 40, "New text!");

        var sign = _world.GetSignAtTile(15, 40);
        sign.ShouldNotBeNull();
        sign!.Text.ShouldBe("New text!");
    }
}
