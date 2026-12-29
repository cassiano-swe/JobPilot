using System.Text;
using System.Xml;
using JobPilot.Application.Abstractions.Jobs;

namespace JobPilot.Infrastructure.Jobs;

/// <summary>Projects only a bounded, unambiguous subset of provider markup.</summary>
public sealed class JobDescriptionProjector : IJobDescriptionProjector
{
    private const int MaximumLength = 200000;
    private static readonly HashSet<string> SafeElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "span", "br", "ul", "ol", "li", "strong", "b", "em", "i", "h1", "h2", "h3", "h4", "h5", "h6"
    };
    private static readonly HashSet<string> BreakElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "br", "ul", "ol", "li", "h1", "h2", "h3", "h4", "h5", "h6"
    };

    public string? Project(string provider, string description, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(provider, "greenhouse", StringComparison.Ordinal) || description.Length > MaximumLength || string.IsNullOrWhiteSpace(description))
            return null;

        // Attribute-bearing or malformed markup cannot safely establish visible job-specific text.
        var settings = new XmlReaderSettings { ConformanceLevel = ConformanceLevel.Fragment, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaximumLength };
        try
        {
            using var input = new StringReader(description);
            using var reader = XmlReader.Create(input, settings);
            var text = new StringBuilder();
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (reader.NodeType == XmlNodeType.Element)
                {
                    if (!SafeElements.Contains(reader.Name) || reader.HasAttributes) return null;
                    if (BreakElements.Contains(reader.Name)) text.Append(' ');
                }
                else if (reader.NodeType is XmlNodeType.Text or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                {
                    text.Append(reader.Value);
                    if (text.Length > MaximumLength) return null;
                }
                else if (reader.NodeType == XmlNodeType.EndElement && BreakElements.Contains(reader.Name)) text.Append(' ');
                else if (reader.NodeType == XmlNodeType.EndElement) { }
                else if (reader.NodeType != XmlNodeType.Comment) return null;
            }
            var result = text.ToString().Trim();
            return result.Length == 0 ? null : result;
        }
        catch (XmlException) { return null; }
    }
}
