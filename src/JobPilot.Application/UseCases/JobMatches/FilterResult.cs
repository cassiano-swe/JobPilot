namespace JobPilot.Application.UseCases.JobMatches;

public sealed record FilterResult(string Status, IReadOnlyList<RestrictionResult> Restrictions);
