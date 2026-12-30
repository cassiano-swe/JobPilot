namespace JobPilot.Application.UseCases.JobMatches;

/// <summary>Tokenized criteria reusable across all postings in one refresh.</summary>
public sealed class PreparedFilterProfile
{
    internal PreparedFilterProfile(FilterProfile profile, string[][] titles, string[][] skills)
    {
        Profile = profile;
        Titles = titles;
        Skills = skills;
    }

    internal FilterProfile Profile { get; }
    internal string[][] Titles { get; }
    internal string[][] Skills { get; }
}
