using Shouldly;
using System.IO;

namespace TEdit.Terraria.Tests;

public class CreativePowersTests
{
    [Test]
    [Arguments(CreativePowerId.biomespread_setfrozen)]
    [Arguments(CreativePowerId.time_setfrozen)]
    [Arguments(CreativePowerId.rain_setfrozen)]
    [Arguments(CreativePowerId.wind_setfrozen)]
    public void FreezePower_MissingFromWorld_CanBeEnabledAndDisabledAcrossReloads(CreativePowerId id)
    {
        var powers = new CreativePowers();
        powers.GetPowerBool(id).ShouldBeNull();

        powers.SetPowerStateSafe(id, isEnabled: true);
        powers = Reload(powers);
        powers.GetPowerBool(id).ShouldBe(true);

        powers.SetPowerStateSafe(id, isEnabled: false);
        powers = Reload(powers);
        powers.GetPowerBool(id).ShouldBe(false);
    }

    [Test]
    public void FreezePower_NullValue_DoesNotAddOrChangeSetting()
    {
        var powers = new CreativePowers();
        powers.SetPowerStateSafe(CreativePowerId.biomespread_setfrozen);
        Reload(powers).GetPowerBool(CreativePowerId.biomespread_setfrozen).ShouldBeNull();

        powers.SetPowerState(new CreativePowerArgs
        {
            Id = CreativePowerId.biomespread_setfrozen,
            IsActive = true
        });
        powers.SetPowerStateSafe(CreativePowerId.biomespread_setfrozen);
        Reload(powers).GetPowerBool(CreativePowerId.biomespread_setfrozen).ShouldBe(true);
    }

    private static CreativePowers Reload(CreativePowers powers)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            World.SaveCreativePowers(powers, writer);
        }

        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var world = new World { Version = 326 };
        World.LoadCreativePowers(reader, world);
        stream.Position.ShouldBe(stream.Length);
        return world.CreativePowers;
    }
}
