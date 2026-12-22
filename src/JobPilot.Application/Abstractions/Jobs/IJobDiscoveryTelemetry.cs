using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobDiscoveryTelemetry
{
    void Record(
        Guid owner,
        string board,
        string trigger,
        JobSourceDiscoveryResult result,
        TimeSpan elapsed);
}
