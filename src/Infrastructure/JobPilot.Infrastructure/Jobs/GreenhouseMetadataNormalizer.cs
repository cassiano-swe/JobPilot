using System.Globalization;
using System.Text.Json;
using JobPilot.Application.UseCases.JobMatches;
using JobPilot.Application.UseCases.Jobs;

namespace JobPilot.Infrastructure.Jobs;

/// <summary>Reads only explicit job-level fields; malformed optional fields remain unknown.</summary>
internal static class GreenhouseMetadataNormalizer
{
    public static (NormalizedJobMetadata Metadata, string? Company, bool? Remote, DateTimeOffset? PublishedAt, decimal? Salary) Normalize(JsonElement item)
    {
        string? location = null;
        var locationObserved = item.TryGetProperty("location", out var locationField) && locationField.ValueKind != JsonValueKind.Object;
        if (locationField.ValueKind == JsonValueKind.Object && locationField.TryGetProperty("name", out var name))
        {
            locationObserved = true;
            if (name.ValueKind == JsonValueKind.String)
            {
                var value = name.GetString()?.Trim();
                if (!string.IsNullOrEmpty(value) && value.Length <= 200 && !value.Contains('\0')) { location = value.Normalize(System.Text.NormalizationForm.FormC); locationObserved = true; }
            }
        }
        string? company = null;
        var companyObserved = false;
        if (item.TryGetProperty("company", out var companyField))
        {
            if (companyField.ValueKind == JsonValueKind.Null) companyObserved = true;
            else
            {
                if (companyField.ValueKind == JsonValueKind.Object && companyField.TryGetProperty("name", out var companyName)) companyField = companyName;
                if (companyField.ValueKind == JsonValueKind.String)
                {
                    var value = companyField.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(value) && value.Length <= 200 && !value.Contains('\0')) { company = value.Normalize(System.Text.NormalizationForm.FormC); companyObserved = true; }
                }
            }
        }
        bool? remote = null;
        var remoteObserved = false;
        if (item.TryGetProperty("workplace_type", out var workplace))
        {
            remoteObserved = true;
            var value = workplace.ValueKind == JsonValueKind.String ? workplace.GetString()?.Trim() : null;
            bool? attendance = item.TryGetProperty("onsite_required", out var field) && field.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? field.GetBoolean() : null;
            if (value?.Equals("remote", StringComparison.OrdinalIgnoreCase) == true && attendance != true) remote = true;
            else if (value?.Equals("onsite", StringComparison.OrdinalIgnoreCase) == true && attendance != false) remote = false;
            else if (value?.Equals("hybrid", StringComparison.OrdinalIgnoreCase) == true && attendance == true) remote = false;
        }
        else if (item.TryGetProperty("onsite_required", out _)) remoteObserved = true;
        DateTimeOffset? published = null;
        var publishedObserved = false;
        if (item.TryGetProperty("published_at", out var publishedField))
        {
            publishedObserved = true;
            if (publishedField.ValueKind == JsonValueKind.String)
            {
                var value = publishedField.GetString();
                if (value is not null && (value.EndsWith('Z') || HasTimezoneOffset(value)) &&
                    DateTimeOffset.TryParseExact(value, ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                { published = parsed.ToUniversalTime(); publishedObserved = true; }
            }
        }
        decimal? salary = null, minimum = null, maximum = null;
        string? currency = null, period = null;
        var salaryObserved = false; var currencyObserved = false; var periodObserved = false;
        if (item.TryGetProperty("salary", out var pay) && pay.ValueKind != JsonValueKind.Object) { salaryObserved = true; currencyObserved = true; periodObserved = true; }
        else if (pay.ValueKind == JsonValueKind.Object)
        {
            currencyObserved = pay.TryGetProperty("currency", out var c);
            periodObserved = pay.TryGetProperty("period", out var p);
            if (currencyObserved && c.ValueKind == JsonValueKind.String)
            {
                var code = c.GetString()?.Trim().ToUpperInvariant();
                if (SupportedSalaryCurrencies.Contains(code)) currency = code;
            }
            if (periodObserved && p.ValueKind == JsonValueKind.String)
            {
                var value = p.GetString()?.Trim().ToLowerInvariant();
                if (value is "hour" or "month" or "year") period = value;
            }
            var hasAmount = pay.TryGetProperty("amount", out _); var hasLow = pay.TryGetProperty("min", out _); var hasHigh = pay.TryGetProperty("max", out _);
            salaryObserved = hasAmount || hasLow || hasHigh;
            var amount = Number(pay, "amount"); var low = Number(pay, "min"); var high = Number(pay, "max");
            if (hasAmount && !hasLow && !hasHigh) salary = amount;
            else if (!hasAmount && hasLow && hasHigh && low is not null && high is not null && low <= high) { minimum = low; maximum = high; }
        }
        // An explicit salary object is one observation, including an empty or partial object.
        if (pay.ValueKind == JsonValueKind.Object && !salaryObserved && !currencyObserved && !periodObserved)
            salaryObserved = true;
        if (pay.ValueKind == JsonValueKind.Object)
        {
            if (HasDuplicate(pay, "currency")) { currency = null; currencyObserved = true; }
            if (HasDuplicate(pay, "period")) { period = null; periodObserved = true; }
            if (HasDuplicate(pay, "amount") || HasDuplicate(pay, "min") || HasDuplicate(pay, "max"))
            { salary = null; minimum = null; maximum = null; salaryObserved = true; }
        }
        if (HasDuplicate(item, "salary"))
        { salary = null; minimum = null; maximum = null; currency = null; period = null; salaryObserved = true; currencyObserved = true; periodObserved = true; }
        if (HasDuplicate(item, "location") || (locationField.ValueKind == JsonValueKind.Object && HasDuplicate(locationField, "name")))
        { location = null; locationObserved = true; }
        if (HasDuplicate(item, "company") || (item.TryGetProperty("company", out var companyObject) && companyObject.ValueKind == JsonValueKind.Object && HasDuplicate(companyObject, "name")))
        { company = null; companyObserved = true; }
        if (HasDuplicate(item, "workplace_type") || HasDuplicate(item, "onsite_required")) { remote = null; remoteObserved = true; }
        if (HasDuplicate(item, "published_at")) { published = null; publishedObserved = true; }
        IReadOnlyList<string>? eligibility = null;
        bool? exclusive = null;
        var eligibilityObserved = false;
        if (item.TryGetProperty("hiring_eligibility", out var regions))
        {
            eligibilityObserved = true;
            if (regions.ValueKind == JsonValueKind.Array && regions.GetArrayLength() <= 20)
            {
                var labels = new List<string>();
                var valid = true; var hasExclusiveLabel = false;
                foreach (var element in regions.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.String) { valid = false; break; }
                    var value = element.GetString()?.Trim();
                    if (string.IsNullOrEmpty(value) || value.Length > 200 || value.Contains('\0')) { valid = false; break; }
                    var normalizedLabel = value.Normalize(System.Text.NormalizationForm.FormC);
                    if (normalizedLabel.Equals("US residents only", StringComparison.OrdinalIgnoreCase) ||
                        normalizedLabel.Equals("USA residents only", StringComparison.OrdinalIgnoreCase) ||
                        normalizedLabel.Equals("United States residents only", StringComparison.OrdinalIgnoreCase))
                    { normalizedLabel = "US"; hasExclusiveLabel = true; }
                    labels.Add(normalizedLabel);
                }
                if (valid)
                {
                    eligibility = labels.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                    eligibilityObserved = true;
                    if (eligibility.Count > 0 && item.TryGetProperty("hiring_eligibility_exclusive", out var only) && only.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        exclusive = only.GetBoolean();
                    if (hasExclusiveLabel)
                    {
                        if (eligibility.Count != 1 || exclusive == false) { eligibility = null; exclusive = null; }
                        else exclusive = true;
                    }
                }
            }
        }
        else if (item.TryGetProperty("hiring_eligibility_exclusive", out _)) eligibilityObserved = true;
        if (HasDuplicate(item, "hiring_eligibility") || HasDuplicate(item, "hiring_eligibility_exclusive"))
        { eligibility = null; exclusive = null; eligibilityObserved = true; }
        return (new(location, locationObserved, currency, period, minimum, maximum, salaryObserved,
            eligibility, exclusive, eligibilityObserved, remoteObserved, publishedObserved, currencyObserved, periodObserved, companyObserved), company, remote, published, salary);
    }

    internal static bool HasDuplicate(JsonElement item, string property)
    {
        var found = false;
        foreach (var element in item.EnumerateObject())
        {
            if (!element.NameEquals(property)) continue;
            if (found) return true;
            found = true;
        }
        return false;
    }

    private static decimal? Number(JsonElement value, string property) =>
        value.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.Number &&
        element.TryGetDecimal(out var number) && number > 0 && number <= 999999999999.99m && decimal.Round(number, 2) == number ? number : null;

    private static bool HasTimezoneOffset(string value) => value.Length >= 6 &&
        (value[^6] is '+' or '-') && value[^3] == ':' && char.IsAsciiDigit(value[^5]) && char.IsAsciiDigit(value[^4]) && char.IsAsciiDigit(value[^2]) && char.IsAsciiDigit(value[^1]);
}
