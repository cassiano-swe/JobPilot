using JobPilot.WebApi.BackgroundJobs;
using Xunit;

namespace JobPilot.WebApi.UnitTests;

public sealed class BackgroundJobSettingsTests
{
    [Fact]
    public void DefaultsUseApprovedDailySaoPauloSchedule()
    {
        var settings = new BackgroundJobSettings();

        Assert.True(settings.Enabled);
        Assert.Equal("0 8 * * *", settings.Cron);
        Assert.Equal("America/Sao_Paulo", settings.ResolveTimeZone().Id);
    }

    [Fact]
    public void InvalidTimeZoneIsRejectedAtStartup()
    {
        var settings = new BackgroundJobSettings { TimeZone = "Not/A-Time-Zone" };

        Assert.Throws<InvalidOperationException>(settings.ResolveTimeZone);
    }
}
