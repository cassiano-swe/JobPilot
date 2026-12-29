namespace JobPilot.Application.UseCases.JobMatches;

public sealed class JobMatchCapacityException : Exception
{
    public JobMatchCapacityException() : base("The match refresh exceeded its processing limit.") { }
}
