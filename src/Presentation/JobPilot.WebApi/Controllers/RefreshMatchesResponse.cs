namespace JobPilot.WebApi.Controllers;

public sealed record RefreshMatchesResponse(int Evaluated, int Created, int Updated, int Unchanged,
    int Eligible, int Reviewable, int Excluded);
