namespace JobPilot.Application.UseCases.JobMatches;

public sealed record JobMatch(Guid Id, Guid ProfileId, Guid JobPostingId, long Version,
    JobMatchPostingSummary Posting, string Status, IReadOnlyList<RestrictionResult> Restrictions,
    bool IsDismissed, DateTimeOffset? DismissedAt, DateTimeOffset EvaluatedAt,
    long EvaluatedSearchProfileVersion, long EvaluatedJobPostingVersion, bool IsStale,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
