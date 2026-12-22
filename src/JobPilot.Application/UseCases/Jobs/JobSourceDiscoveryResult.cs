namespace JobPilot.Application.UseCases.Jobs;

public sealed record JobSourceDiscoveryResult(JobSourceDiscoveryStatus Status, int Received);
