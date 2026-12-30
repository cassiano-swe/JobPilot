namespace JobPilot.Application.Abstractions.Jobs;

/// <summary>Produces conservative job-specific text without interpreting active or hidden markup.</summary>
public interface IJobDescriptionProjector
{
    string? Project(string provider, string description, CancellationToken cancellationToken);
}
