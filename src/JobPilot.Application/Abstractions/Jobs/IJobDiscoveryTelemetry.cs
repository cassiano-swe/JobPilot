using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.Application.Abstractions.Jobs;

public interface IJobDiscoveryTelemetry
{
    IDisposable? BeginSource(Guid owner, string board, string trigger);
    void Record(
        Guid owner,
        string board,
        string trigger,
        JobSourceDiscoveryResult result,
        TimeSpan elapsed);
}
