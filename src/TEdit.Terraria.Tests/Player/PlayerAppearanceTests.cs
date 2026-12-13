using Shouldly;
using TEdit.Terraria.Player;

namespace TEdit.Terraria.Tests.Player;

public class PlayerAppearanceTests
{
    [Test]
    [Arguments(0, true)]
    [Arguments(1, true)]
    [Arguments(3, true)]
    [Arguments(4, false)]
    [Arguments(5, false)]
    [Arguments(9, false)]
    public void Male_DerivedFromSkinVariant(byte skinVariant, bool expectedMale)
    {
        var appearance = new PlayerAppearance { SkinVariant = skinVariant };
        appearance.Male.ShouldBe(expectedMale);
    }

    [Test]
    public void DefaultColors_AreNotBlack()
    {
        var appearance = new PlayerAppearance();
        appearance.HairColor.R.ShouldBeGreaterThan((byte)0);
        appearance.SkinColor.R.ShouldBeGreaterThan((byte)0);
        appearance.EyeColor.R.ShouldBeGreaterThan((byte)0);
    }
}
