using System.Globalization;
using Shouldly;
using TEdit.Converters;

namespace TEdit.Tests.Converters;

public class MaximumTileIndexConverterTests
{
    private readonly MaximumTileIndexConverter _converter = new();

    [Test]
    [Arguments(0, 0)]
    [Arguments(1, 0)]
    [Arguments(4200, 4199)]
    public void Convert_ReturnsLastValidTileIndex(int size, int expected)
    {
        _converter.Convert(size, typeof(double), null!, CultureInfo.InvariantCulture).ShouldBe(expected);
    }
}
