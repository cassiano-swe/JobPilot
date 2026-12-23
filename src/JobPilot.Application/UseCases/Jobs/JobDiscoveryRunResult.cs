namespace JobPilot.Application.UseCases.Jobs;

public sealed record JobDiscoveryRunResult(int Received, int Processed, int Busy, int Inactive, int Failed)
{
    public static JobDiscoveryRunResult Empty { get; } = new(0, 0, 0, 0, 0);

    public JobDiscoveryRunResult Add(JobSourceDiscoveryResult result) => result.Status switch
    {
        JobSourceDiscoveryStatus.Processed => this with { Received = Received + result.Received, Processed = Processed + 1 },
        JobSourceDiscoveryStatus.Busy => this with { Busy = Busy + 1 },
        JobSourceDiscoveryStatus.Inactive => this with { Inactive = Inactive + 1 },
        JobSourceDiscoveryStatus.ProviderFailed => this with { Failed = Failed + 1 },
        JobSourceDiscoveryStatus.LeaseLost => this with { Failed = Failed + 1 },
        JobSourceDiscoveryStatus.InfrastructureFailed => this with { Failed = Failed + 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };
}
