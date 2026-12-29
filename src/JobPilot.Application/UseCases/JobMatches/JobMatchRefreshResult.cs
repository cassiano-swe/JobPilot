namespace JobPilot.Application.UseCases.JobMatches;

public sealed record JobMatchRefreshResult(int Evaluated, int Created, int Updated, int Unchanged,
    int Eligible, int Reviewable, int Excluded);
