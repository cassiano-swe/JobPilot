namespace JobPilot.Application.UseCases.Jobs.LinkedInAlerts;

public static class LinkedInAlertLimits
{
    public const int MaximumBytes = 1024 * 1024;
    public const int MaximumJobs = 100;
    public const int MaximumMimeParts = 25;
    public const int MaximumHeaders = 50;
}
