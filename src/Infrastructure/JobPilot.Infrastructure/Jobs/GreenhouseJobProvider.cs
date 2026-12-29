using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using JobPilot.Application.Abstractions.Jobs;
using JobPilot.Application.UseCases.Jobs;
using Microsoft.Extensions.Configuration;

namespace JobPilot.Infrastructure.Jobs;

public sealed partial class GreenhouseJobProvider : IJobProvider
{
    private const int MaxBytes = 5 * 1024 * 1024;
    private readonly HttpClient client;
    public IReadOnlyList<string> Boards { get; }

    public GreenhouseJobProvider(HttpClient client, IConfiguration configuration)
    {
        this.client = client;
        var boards = configuration.GetSection("Greenhouse:AuthorizedBoards").Get<string[]>() ?? [];
        if (boards.Length > 20 || boards.Any(b => b is null || !BoardPattern().IsMatch(b)) || boards.Distinct(StringComparer.OrdinalIgnoreCase).Count() != boards.Length)
            throw new InvalidOperationException("Invalid Greenhouse board configuration.");
        Boards = Array.AsReadOnly(boards.Select(b => b.ToLowerInvariant()).ToArray());
    }

    public async Task<IReadOnlyList<ProviderJob>> FetchAsync(string board, CancellationToken cancellationToken)
    {
        if (!Boards.Contains(board, StringComparer.Ordinal)) throw new JobProviderException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://boards-api.greenhouse.io/v1/boards/{board}/jobs?content=true");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new JobProviderException(IsTransient(response.StatusCode), GetRetryAfter(response));
            if (response.Content.Headers.ContentLength > MaxBytes) throw new JobProviderException();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token)) != 0)
            {
                if (buffer.Length + read > MaxBytes) throw new JobProviderException();
                await buffer.WriteAsync(chunk.AsMemory(0, read), timeout.Token);
            }
            buffer.Position = 0;
            using var document = await JsonDocument.ParseAsync(buffer, cancellationToken: timeout.Token);
            return Parse(document.RootElement, timeout.Token);
        }
        catch (JobProviderException) { throw; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new JobProviderException(isTransient: true);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            throw new JobProviderException(isTransient: true);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            throw new JobProviderException();
        }
    }

    private static bool IsTransient(HttpStatusCode statusCode) => statusCode is
        HttpStatusCode.TooManyRequests or
        HttpStatusCode.InternalServerError or
        HttpStatusCode.BadGateway or
        HttpStatusCode.ServiceUnavailable or
        HttpStatusCode.GatewayTimeout;

    private static TimeSpan? GetRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta) return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        if (retryAfter?.Date is { } date)
        {
            var delay = date - DateTimeOffset.UtcNow;
            return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        }
        return null;
    }

    private static IReadOnlyList<ProviderJob> Parse(JsonElement root, CancellationToken cancellationToken)
    {
        if (GreenhouseMetadataNormalizer.HasDuplicate(root, "jobs")) throw new JobProviderException();
        var array = root.GetProperty("jobs");
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > 1000) throw new JobProviderException();
        var result = new List<ProviderJob>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (new[] { "id", "title", "absolute_url", "content" }.Any(name => GreenhouseMetadataNormalizer.HasDuplicate(item, name)))
                throw new JobProviderException();
            if (!item.GetProperty("id").TryGetInt64(out var id) || id <= 0) throw new JobProviderException();
            var externalId = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!ids.Add(externalId)) throw new JobProviderException();
            var title = Required(item, "title", 200);
            var url = Required(item, "absolute_url", 2048);
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)) throw new JobProviderException();
            var description = "";
            if (item.TryGetProperty("content", out var content) && content.ValueKind != JsonValueKind.Null)
            {
                if (content.ValueKind != JsonValueKind.String) throw new JobProviderException();
                description = WebUtility.HtmlDecode(content.GetString() ?? "").Trim();
            }
            if (description.Length > 200000 || description.Contains('\0')) throw new JobProviderException();
            var (normalized, company, remote, published, salary) = GreenhouseMetadataNormalizer.Normalize(item);
            var hashInput = JsonSerializer.Serialize(new { externalId, title, url, description, company, remote, published, salary, normalized });
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)));
            result.Add(new(externalId, title, company, description, remote, published, salary, url, hash, Normalized: normalized));
        }
        return result;
    }

    private static string Required(JsonElement item, string name, int maximum)
    {
        var property = item.GetProperty(name);
        if (property.ValueKind != JsonValueKind.String) throw new JobProviderException();
        var value = property.GetString()?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > maximum || value.Contains('\0')) throw new JobProviderException();
        return value;
    }

    [GeneratedRegex("^[a-zA-Z0-9_-]{1,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex BoardPattern();
}
