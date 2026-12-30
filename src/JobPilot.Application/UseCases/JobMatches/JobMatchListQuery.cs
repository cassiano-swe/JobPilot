namespace JobPilot.Application.UseCases.JobMatches;

public sealed record JobMatchListQuery(int Limit = 50, int Offset = 0, string? Status = null, bool IncludeDismissed = false);
