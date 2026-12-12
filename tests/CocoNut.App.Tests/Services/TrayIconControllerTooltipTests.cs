using System.Globalization;
using CocoNut.App.Services;
using CocoNut.Core.Ups;
using CocoNut.Localization;

namespace CocoNut.App.Tests.Services;

public class TrayIconControllerTooltipTests
{
    public TrayIconControllerTooltipTests() => Strings.Culture = CultureInfo.GetCultureInfo("en");

    [Fact]
    public void A_short_ups_name_and_status_are_not_truncated()
    {
        var tooltip = TrayIconController.BuildTooltip("ups", "Connected");

        Assert.Equal("ups – Connected", tooltip);
        Assert.True(tooltip.Length <= TrayIconController.MaxTooltipLength);
    }

    [Fact]
    public void A_long_ups_name_and_status_are_truncated_to_the_windows_tooltip_limit()
    {
        var longName = new string('x', 80);

        var tooltip = TrayIconController.BuildTooltip(longName, "Reconnecting");

        Assert.Equal(TrayIconController.MaxTooltipLength, tooltip.Length);
    }

    [Fact]
    public void The_tooltip_limit_matches_windows_notifyicon_text()
    {
        Assert.Equal(63, TrayIconController.MaxTooltipLength);
    }

    [Fact]
    public void The_battery_text_is_appended_when_there_is_one()
    {
        var tooltip = TrayIconController.BuildTooltip("ups", "Connected", "92%, 0:48:00");

        Assert.Equal("ups – Connected – 92%, 0:48:00", tooltip);
    }

    [Fact]
    public void A_battery_text_that_does_not_fit_is_left_out_rather_than_cut()
    {
        var name = new string('x', 40);

        var tooltip = TrayIconController.BuildTooltip(name, "Connected", "92%, 0:48:00");

        Assert.Equal($"{name} – Connected", tooltip);
    }

    [Fact]
    public void A_battery_text_that_fits_exactly_is_kept()
    {
        // "x…x – Connected – 92%, 0:48:00" with the name padded to exactly MaxTooltipLength characters.
        const string Tail = " – Connected – 92%, 0:48:00";
        var name = new string('x', TrayIconController.MaxTooltipLength - Tail.Length);

        var tooltip = TrayIconController.BuildTooltip(name, "Connected", "92%, 0:48:00");

        Assert.Equal(TrayIconController.MaxTooltipLength, tooltip.Length);
        Assert.EndsWith("0:48:00", tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fractional_charge_keeps_one_decimal()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            Assert.Equal("92.5%", TrayIconController.BuildBatteryText(Reading(charge: 92.5)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void The_battery_text_has_the_charge_and_the_runtime()
    {
        var reading = Reading(charge: 92, runtime: TimeSpan.FromMinutes(48));

        Assert.Equal("92%, 0:48:00", TrayIconController.BuildBatteryText(reading));
    }

    [Fact]
    public void The_battery_text_has_only_what_the_ups_reports()
    {
        Assert.Equal("80%", TrayIconController.BuildBatteryText(Reading(charge: 80)));
        Assert.Equal("0:05:00", TrayIconController.BuildBatteryText(Reading(runtime: TimeSpan.FromMinutes(5))));
        Assert.Null(TrayIconController.BuildBatteryText(Reading()));
        Assert.Null(TrayIconController.BuildBatteryText(null));
    }

    private static UpsReading Reading(double? charge = null, TimeSpan? runtime = null) => new()
    {
        Timestamp = DateTimeOffset.UnixEpoch,
        Status = UpsStatus.OL,
        BatteryCharge = charge,
        BatteryRuntime = runtime,
    };
}
