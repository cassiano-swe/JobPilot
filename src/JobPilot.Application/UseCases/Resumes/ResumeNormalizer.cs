namespace JobPilot.Application.UseCases.Resumes;

public static class ResumeNormalizer
{
    public static string NormalizeName(string value) => value.Trim();

    public static string NormalizeText(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
}
