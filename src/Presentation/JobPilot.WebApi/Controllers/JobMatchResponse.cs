namespace JobPilot.WebApi.Controllers;

public sealed record JobMatchResponse(Guid Id, Guid ProfileId, Guid JobPostingId, string Version,
    MatchPostingResponse Posting, string Status, IReadOnlyList<MatchRestrictionResponse> Restrictions,
    bool IsDismissed, DateTimeOffset? DismissedAt, DateTimeOffset EvaluatedAt,
    string EvaluatedSearchProfileVersion, string EvaluatedJobPostingVersion, bool IsStale,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
