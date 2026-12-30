using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.Exceptions;
using JobPilot.Application.UseCases.Jobs;
using JobPilot.Application.UseCases.Jobs.LinkedInAlerts;

namespace JobPilot.Infrastructure.Jobs;

public sealed class LinkedInAlertParser : ILinkedInAlertParser
{
    private const int MaximumHeaderValueLength = 1500;
    private const int MaximumRawHeaderValueLength = MaximumHeaderValueLength * 4;
    private static readonly HashSet<string> TechnicalHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "content-type",
        "content-transfer-encoding",
        "mime-version"
    };
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly Regex AnchorPattern = new("<a\\b[^>]*\\bhref\\s*=\\s*(?:\"(?<url>[^\"]+)\"|'(?<url>[^']+)'|(?<url>[^\\s>]+))[^>]*>(?<text>.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex PlainJobAnchorPattern = new("^<a\\s+href\\s*=\\s*(?:\"[^\"]+\"|'[^']+')\\s*>[^<>]+</a\\s*>$", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex UrlPattern = new("https?://[^\\s<>\"']+", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex JobPathPattern = new("^/jobs/view/(?:[^/?#]*-)?(?<id>[0-9]{5,20})/?$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex TagPattern = new("<[^>]+>", RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex WhitespacePattern = new("\\s+", RegexOptions.None, TimeSpan.FromSeconds(1));

    public async Task<ParsedLinkedInAlert> ParseAsync(Stream content, string? sourceFileName, CancellationToken cancellationToken)
    {
        var bytes = await ReadBoundedAsync(content, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var raw = Encoding.Latin1.GetString(bytes);
        if (string.IsNullOrWhiteSpace(raw)) throw new InvalidLinkedInAlertException("The alert content is required.");

        var message = ParsePart(raw, string.Equals(Path.GetExtension(sourceFileName), ".eml", StringComparison.OrdinalIgnoreCase));
        var bodies = new List<string>();
        var partCount = 0;
        ExtractBodies(message.Headers, message.Body, bodies, ref partCount, 0, cancellationToken);

        var metadata = BuildMetadata(message.Headers, sourceFileName);
        var jobs = ExtractJobs(bodies, metadata, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return new(
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            GetHeader(message.Headers, "message-id", 255),
            GetHeader(message.Headers, "subject", 500),
            sourceFileName,
            metadata,
            jobs);
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream content, CancellationToken cancellationToken)
    {
        await using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await content.ReadAsync(chunk, cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > LinkedInAlertLimits.MaximumBytes)
                throw new InvalidLinkedInAlertException($"LinkedIn alerts may be at most {LinkedInAlertLimits.MaximumBytes} bytes.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        return buffer.ToArray();
    }

    private static MessagePart ParsePart(string value, bool emlFile = false)
    {
        var separator = value.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var separatorLength = 4;
        if (separator < 0)
        {
            separator = value.IndexOf("\n\n", StringComparison.Ordinal);
            separatorLength = 2;
        }
        if (separator < 0) return new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), value);

        var headerBlock = value[..separator];
        var lines = headerBlock.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var hasTechnicalMimeHeader = lines.Any(line =>
            TryGetHeaderName(line, out var name) && TechnicalHeaders.Contains(name));
        var startsWithMailHeader = TryGetHeaderName(lines[0], out var firstHeaderName) && IsMailHeader(firstHeaderName);
        if (!emlFile && !hasTechnicalMimeHeader && !startsWithMailHeader)
            return new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), value);

        var hasPreviousHeader = false;
        foreach (var line in lines)
        {
            if (line.StartsWith(' ') || line.StartsWith('\t'))
            {
                if (!hasPreviousHeader) throw new InvalidLinkedInAlertException("The alert contains malformed MIME headers.");
                continue;
            }
            if (!TryGetHeaderName(line, out _))
                throw new InvalidLinkedInAlertException("The alert contains malformed MIME headers.");
            hasPreviousHeader = true;
        }
        var headers = ParseHeaders(headerBlock);
        return headers.Count == 0
            ? new(headers, value)
            : new(headers, value[(separator + separatorLength)..]);
    }

    private static bool TryGetHeaderName(string line, out string name)
    {
        name = string.Empty;
        if (line.StartsWith(' ') || line.StartsWith('\t')) return false;
        var colon = line.IndexOf(':');
        if (colon < 1 || colon > 100 || !line[..colon].All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_') ||
            line.AsSpan(colon + 1).StartsWith("//", StringComparison.Ordinal)) return false;
        name = line[..colon].ToLowerInvariant();
        return true;
    }

    private static bool IsMailHeader(string name) =>
        name is "from" or "to" or "subject" or "date" or "message-id" or "mime-version" or "content-type" or "content-transfer-encoding";

    private static Dictionary<string, string> ParseHeaders(string block)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var retainedMetadataCount = 0;
        string? current = null;
        foreach (var line in block.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (line.StartsWith(' ') || line.StartsWith('\t'))
            {
                if (current is not null)
                    headers[current] = Bound(headers[current] + " " + line.Trim(), MaximumRawHeaderValueLength);
                continue;
            }
            current = null;
            var colon = line.IndexOf(':');
            if (colon is < 1 or > 100) continue;
            var name = line[..colon].Trim();
            if (!name.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')) continue;
            var normalizedName = name.ToLowerInvariant();
            var isTechnical = TechnicalHeaders.Contains(normalizedName);
            if (!isTechnical && !headers.ContainsKey(normalizedName))
            {
                if (retainedMetadataCount >= LinkedInAlertLimits.MaximumHeaders) continue;
                retainedMetadataCount++;
            }
            current = normalizedName;
            headers[current] = Bound(line[(colon + 1)..].Trim(), MaximumRawHeaderValueLength);
        }
        foreach (var name in headers.Keys.ToArray()) headers[name] = Bound(DecodeHeaderText(headers[name]), MaximumHeaderValueLength);
        return headers;
    }

    private static string DecodeHeaderText(string value)
    {
        try { return StrictUtf8.GetString(Encoding.Latin1.GetBytes(value)); }
        catch (DecoderFallbackException) { return value; }
    }

    private static void ExtractBodies(IReadOnlyDictionary<string, string> headers, string body, List<string> bodies, ref int partCount, int depth, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (depth > 4 || ++partCount > LinkedInAlertLimits.MaximumMimeParts)
            throw new InvalidLinkedInAlertException("The alert contains too many MIME parts.");

        var contentType = GetHeader(headers, "content-type", 500) ?? "text/plain";
        if (contentType.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
        {
            var boundary = GetParameter(contentType, "boundary");
            if (string.IsNullOrWhiteSpace(boundary)) throw new InvalidLinkedInAlertException("The multipart alert boundary is missing.");
            foreach (var segment in ParseMultipartSegments(body, boundary, cancellationToken))
            {
                var part = ParsePart(segment);
                ExtractBodies(part.Headers, part.Body, bodies, ref partCount, depth + 1, cancellationToken);
            }
            return;
        }

        if (!contentType.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase) &&
            !contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return;
        bodies.Add(DecodeBody(body, GetHeader(headers, "content-transfer-encoding", 100), GetParameter(contentType, "charset"), cancellationToken));
    }

    private static IReadOnlyList<string> ParseMultipartSegments(string body, string boundary, CancellationToken cancellationToken)
    {
        const string boundarySymbols = "'()+_,-./:=?";
        if (boundary.Length is < 1 or > 70 || boundary.EndsWith(' ') ||
            boundary.Any(character => !char.IsAsciiLetterOrDigit(character) && character != ' ' && !boundarySymbols.Contains(character)))
            throw new InvalidLinkedInAlertException("The multipart alert boundary is invalid.");

        var delimiter = "--" + boundary;
        var closingDelimiter = delimiter + "--";
        var normalized = body.Replace("\r\n", "\n", StringComparison.Ordinal);
        var segments = new List<string>();
        var current = new StringBuilder();
        var opened = false;
        var closed = false;
        var lineNumber = 0;

        foreach (var line in normalized.Split('\n'))
        {
            if ((lineNumber++ & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            var delimiterCandidate = line.TrimEnd(' ', '\t');
            if (string.Equals(delimiterCandidate, delimiter, StringComparison.Ordinal))
            {
                if (opened) segments.Add(CompleteSegment(current));
                opened = true;
                current.Clear();
                continue;
            }
            if (string.Equals(delimiterCandidate, closingDelimiter, StringComparison.Ordinal))
            {
                if (!opened) throw new InvalidLinkedInAlertException("The multipart alert structure is invalid.");
                segments.Add(CompleteSegment(current));
                closed = true;
                break;
            }
            if (opened) current.Append(line).Append('\n');
        }

        if (!opened || !closed || segments.Count == 0)
            throw new InvalidLinkedInAlertException("The multipart alert structure is invalid.");
        return segments;
    }

    private static string CompleteSegment(StringBuilder segment)
    {
        if (segment.Length > 0) segment.Length--;
        return segment.ToString();
    }

    private static string DecodeBody(string body, string? transferEncoding, string? charset, CancellationToken cancellationToken)
    {
        try
        {
            byte[] bytes = transferEncoding?.Trim().ToLowerInvariant() switch
            {
                "base64" => Convert.FromBase64String(string.Concat(body.Where(character => !char.IsWhiteSpace(character)))),
                "quoted-printable" => DecodeQuotedPrintable(body, cancellationToken),
                null or "" or "7bit" or "8bit" or "binary" => Encoding.Latin1.GetBytes(body),
                _ => throw new InvalidLinkedInAlertException("The alert contains an unsupported MIME encoding.")
            };
            cancellationToken.ThrowIfCancellationRequested();
            if (bytes.Length > LinkedInAlertLimits.MaximumBytes) throw new InvalidLinkedInAlertException();
            return charset?.Trim(' ', '"').ToLowerInvariant() switch
            {
                null or "" or "utf-8" or "utf8" => StrictUtf8.GetString(bytes),
                "iso-8859-1" => Encoding.Latin1.GetString(bytes),
                "us-ascii" => Encoding.GetEncoding("us-ascii", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes),
                _ => throw new InvalidLinkedInAlertException("The alert contains an unsupported character set.")
            };
        }
        catch (Exception exception) when (exception is FormatException or DecoderFallbackException)
        {
            throw new InvalidLinkedInAlertException("The alert contains invalid MIME encoding.");
        }
    }

    private static byte[] DecodeQuotedPrintable(string value, CancellationToken cancellationToken)
    {
        var input = Encoding.Latin1.GetBytes(value);
        using var output = new MemoryStream();
        for (var index = 0; index < input.Length; index++)
        {
            if ((index & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (input[index] == '=')
            {
                if (index + 1 >= input.Length) throw new InvalidLinkedInAlertException("The alert contains invalid MIME encoding.");
                if (input[index + 1] == '\n') { index++; continue; }
                if (input[index + 1] == '\r' && index + 2 < input.Length && input[index + 2] == '\n') { index += 2; continue; }
                if (index + 2 < input.Length && TryDecodeHex(input[index + 1], input[index + 2], out var decoded))
                {
                    output.WriteByte(decoded);
                    index += 2;
                    continue;
                }
                throw new InvalidLinkedInAlertException("The alert contains invalid MIME encoding.");
            }
            output.WriteByte(input[index]);
        }
        return output.ToArray();
    }

    private static bool TryDecodeHex(byte high, byte low, out byte value)
    {
        static int Digit(byte character) => character switch
        {
            >= (byte)'0' and <= (byte)'9' => character - '0',
            >= (byte)'A' and <= (byte)'F' => character - 'A' + 10,
            >= (byte)'a' and <= (byte)'f' => character - 'a' + 10,
            _ => -1
        };

        var highValue = Digit(high);
        var lowValue = Digit(low);
        value = (byte)((highValue << 4) | lowValue);
        return highValue >= 0 && lowValue >= 0;
    }

    private static IReadOnlyDictionary<string, string> BuildMetadata(IReadOnlyDictionary<string, string> headers, string? sourceFileName)
    {
        var metadata = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(sourceFileName)) metadata["alert.sourceFileName"] = Bound(sourceFileName, 255);
        foreach (var (name, value) in headers.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (name is "content-type" or "content-transfer-encoding" or "mime-version") continue;
            metadata["header." + name.ToLowerInvariant()] = Bound(value, MaximumHeaderValueLength);
        }
        return metadata;
    }

    private static IReadOnlyList<ProviderJob> ExtractJobs(IEnumerable<string> bodies, IReadOnlyDictionary<string, string> alertMetadata, CancellationToken cancellationToken)
    {
        var jobs = new Dictionary<string, ProviderJob>(StringComparer.Ordinal);
        foreach (var body in bodies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (Match anchor in AnchorPattern.Matches(body))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var text = CleanText(anchor.Groups["text"].Value);
                var reliable = string.Equals(body.Trim(), anchor.Value, StringComparison.Ordinal) && PlainJobAnchorPattern.IsMatch(anchor.Value) && !text.Contains(':') &&
                    !text.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(text);
                AddJob(jobs, WebUtility.HtmlDecode(anchor.Groups["url"].Value), reliable ? text : null, true, alertMetadata);
            }
            foreach (Match link in UrlPattern.Matches(WebUtility.HtmlDecode(body)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddJob(jobs, link.Value.TrimEnd('.', ',', ';', ')', ']', '}'), null, false, alertMetadata);
            }
        }
        return jobs.Values.OrderBy(job => job.ExternalId, StringComparer.Ordinal).ToArray();
    }

    private static void AddJob(Dictionary<string, ProviderJob> jobs, string candidateUrl, string? anchorTitle, bool isAnchor, IReadOnlyDictionary<string, string> alertMetadata)
    {
        if (!TryCanonicalize(candidateUrl, out var externalId, out var canonicalUrl)) return;
        if (jobs.TryGetValue(externalId, out var existing))
        {
            var observedUrl = Bound(WebUtility.HtmlDecode(candidateUrl), 2048);
            if (existing.Metadata?.TryGetValue("linkedin.originalUrl", out var previousUrl) == true &&
                string.CompareOrdinal(observedUrl, previousUrl) < 0)
            {
                var existingMetadata = new SortedDictionary<string, string>(StringComparer.Ordinal);
                foreach (var entry in existing.Metadata) existingMetadata.Add(entry.Key, entry.Value);
                existingMetadata["linkedin.originalUrl"] = observedUrl;
                existing = existing with
                {
                    Metadata = existingMetadata,
                    ContentHash = HashJob(existing.ExternalId, existing.Title, existing.Description, existing.Url, existingMetadata)
                };
                jobs[externalId] = existing;
            }
            string? state = null;
            existing.Metadata?.TryGetValue(LinkedInTitleEvidence.Key, out state);
            if (isAnchor && state is null)
            {
                jobs[externalId] = WithTitleEvidence(existing, anchorTitle, anchorTitle is null ? LinkedInTitleEvidence.Untrusted : LinkedInTitleEvidence.Trusted);
            }
            else if (isAnchor && state == LinkedInTitleEvidence.Trusted &&
                     (anchorTitle is null || !string.Equals(existing.Title, anchorTitle, StringComparison.Ordinal)))
                jobs[externalId] = WithTitleEvidence(existing, null, LinkedInTitleEvidence.Untrusted);
            return;
        }
        if (jobs.Count >= LinkedInAlertLimits.MaximumJobs)
            throw new InvalidLinkedInAlertException($"An alert may contain at most {LinkedInAlertLimits.MaximumJobs} jobs.");

        var title = anchorTitle ?? $"LinkedIn job {externalId}";
        var metadata = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in alertMetadata) metadata[item.Key] = item.Value;
        metadata["linkedin.originalUrl"] = Bound(WebUtility.HtmlDecode(candidateUrl), 2048);
        if (isAnchor) metadata[LinkedInTitleEvidence.Key] = anchorTitle is null ? LinkedInTitleEvidence.Untrusted : LinkedInTitleEvidence.Trusted;
        var description = metadata.TryGetValue("header.subject", out var subject) && !string.IsNullOrWhiteSpace(subject)
            ? Bound(subject, 200000)
            : "Imported from a user-provided LinkedIn alert.";
        var contentHash = HashJob(externalId, title, description, canonicalUrl, metadata);
        jobs[externalId] = new(externalId, title, null, description, null, null, null, canonicalUrl, contentHash, metadata);
    }

    private static ProviderJob WithTitleEvidence(ProviderJob existing, string? title, string state)
    {
        var metadata = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in existing.Metadata!) metadata.Add(entry.Key, entry.Value);
        metadata[LinkedInTitleEvidence.Key] = state;
        var effectiveTitle = title ?? $"LinkedIn job {existing.ExternalId}";
        return existing with
        {
            Title = effectiveTitle,
            Metadata = metadata,
            ContentHash = HashJob(existing.ExternalId, effectiveTitle, existing.Description, existing.Url, metadata)
        };
    }

    private static bool TryCanonicalize(string value, out string externalId, out string canonicalUrl)
    {
        externalId = canonicalUrl = string.Empty;
        if (!Uri.TryCreate(WebUtility.HtmlDecode(value), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") ||
            !(string.Equals(uri.Host, "linkedin.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".linkedin.com", StringComparison.OrdinalIgnoreCase)))
            return false;
        var match = JobPathPattern.Match(uri.AbsolutePath);
        if (!match.Success) return false;
        externalId = match.Groups["id"].Value;
        canonicalUrl = $"https://www.linkedin.com/jobs/view/{externalId}";
        return true;
    }

    private static string CleanText(string value)
    {
        var withoutTags = TagPattern.Replace(WebUtility.HtmlDecode(value), " ");
        return Bound(WhitespacePattern.Replace(withoutTags, " ").Trim(), 200);
    }

    private static string HashJob(string externalId, string title, string description, string url, IReadOnlyDictionary<string, string> metadata)
    {
        var canonical = string.Join('\n', new[] { externalId, title, description, url }
            .Concat(metadata.Select(item => item.Key + "=" + item.Value)));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static string? GetHeader(IReadOnlyDictionary<string, string> headers, string name, int maximum) =>
        headers.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? Bound(value.Trim(), maximum) : null;

    private static string? GetParameter(string value, string name)
    {
        foreach (var part in value.Split(';').Skip(1))
        {
            var separator = part.IndexOf('=');
            if (separator < 1 || !string.Equals(part[..separator].Trim(), name, StringComparison.OrdinalIgnoreCase)) continue;
            return part[(separator + 1)..].Trim().Trim('"');
        }
        return null;
    }

    private static string Bound(string value, int maximum) => value.Length <= maximum ? value : value[..maximum];

    private sealed record MessagePart(IReadOnlyDictionary<string, string> Headers, string Body);
}
