namespace JobPilot.Application.UseCases.Jobs;

public enum JobSourceDiscoveryStatus
{
    Processed,
    Busy,
    Inactive,
    ProviderFailed,
    LeaseLost,
    InfrastructureFailed
}
