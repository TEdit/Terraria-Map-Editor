using System.Globalization;
using Shouldly;
using TEdit.Converters;
using TEdit.Properties;

namespace TEdit.Tests.Converters;

public class RainTimeSliderConverterTests
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    private readonly RainTimeSliderConverter _slider = new();
    private readonly RainTimeDisplayConverter _display = new();
    private readonly PermanentRainTimeConverter _permanent = new();

    [Test]
    [Arguments(0, 0)]
    [Arguments(RainTimeValues.OneHour, RainTimeValues.OneHourSliderValue)]
    [Arguments(RainTimeValues.OneYear, RainTimeValues.OneYearSliderValue)]
    public void Convert_MapsLandmarksToExpectedSliderPositions(int rainTime, double sliderValue)
    {
        ((double)_slider.Convert(rainTime, typeof(double), null!, Culture)).ShouldBe(sliderValue, 0.000001);
    }

    [Test]
    [Arguments(99.5, RainTimeValues.OneYear)]
    [Arguments(RainTimeValues.OneYearSliderValue, RainTimeValues.OneYear)]
    public void ConvertBack_SnapsToSpecialRainTimes(double sliderValue, int rainTime)
    {
        _slider.ConvertBack(sliderValue, typeof(int), null!, Culture).ShouldBe(rainTime);
    }

    [Test]
    public void PermanentOverride_UsesTheGamePermanentValue()
    {
        _permanent.Convert(RainTimeValues.Permanent, typeof(bool), null!, Culture).ShouldBe(true);
        _permanent.Convert(RainTimeValues.OneYear, typeof(bool), null!, Culture).ShouldBe(false);
        _permanent.ConvertBack(true, typeof(int), null!, Culture).ShouldBe(RainTimeValues.Permanent);
        _permanent.ConvertBack(false, typeof(int), null!, Culture).ShouldBe(RainTimeValues.OneYear);
    }

    [Test]
    [Arguments(60000)]
    [Arguments(RainTimeValues.MaximumNormal)]
    [Arguments(1000000)]
    [Arguments(86400000)]
    public void SliderMapping_RoundTripsRepresentativeValues(int rainTime)
    {
        double sliderValue = (double)_slider.Convert(rainTime, typeof(double), null!, Culture);
        int roundTripped = (int)_slider.ConvertBack(sliderValue, typeof(int), null!, Culture);

        roundTripped.ShouldBe(rainTime);
    }

    [Test]
    [Arguments(RainTimeValues.Permanent)]
    [Arguments(RainTimeValues.OneYear)]
    [Arguments(3600)]
    [Arguments(216000)]
    public void Display_UsesLocalizedHumanReadableDurations(int rainTime)
    {
        string expected = rainTime switch
        {
            RainTimeValues.Permanent => Language.tool_wp_rain_duration_permanent,
            RainTimeValues.OneYear => Language.tool_wp_rain_duration_one_year,
            3600 => string.Format(Culture, Language.tool_wp_rain_duration_minutes, 1),
            _ => string.Format(Culture, Language.tool_wp_rain_duration_hours, 1),
        };

        _display.Convert(rainTime, typeof(string), null!, Culture).ShouldBe(expected);
    }

    [Test]
    public void Display_DoesNotTreatLongerDurationsAsPermanent()
    {
        const int rainTime = 31207680;
        string expected = string.Format(Culture, Language.tool_wp_rain_duration_days, 6.02);

        _display.Convert(rainTime, typeof(string), null!, Culture).ShouldBe(expected);
    }
}
