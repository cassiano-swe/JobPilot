namespace JobPilot.WebApi.BackgroundJobs;

public sealed class BackgroundJobSettings
{
    public const string SectionName = "BackgroundJobs";
    public const string RecurringJobId = "jobpilot-daily-greenhouse-discovery";
    public bool Enabled { get; init; } = true;
    public string Cron { get; init; } = "0 8 * * *";
    public string TimeZone { get; init; } = "America/Sao_Paulo";

    public TimeZoneInfo ResolveTimeZone()
    {
        if (string.IsNullOrWhiteSpace(Cron))
            throw new InvalidOperationException("BackgroundJobs:Cron must be configured.");
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new InvalidOperationException("BackgroundJobs:TimeZone is not available on this host.", exception);
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new InvalidOperationException("BackgroundJobs:TimeZone is invalid on this host.", exception);
        }
    }
}
