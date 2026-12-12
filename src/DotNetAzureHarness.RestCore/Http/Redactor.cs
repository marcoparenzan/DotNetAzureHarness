using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DotNetAzureHarness.RestCore.Http;

/// <summary>
/// Removes secrets from what is logged, recorded or put in exception messages: Authorization headers, SAS signatures,
/// keys and connection strings in JSON bodies. Optionally replaces subscription and tenant ids with placeholders
/// (always on for recordings that may end up in a public repository).
/// </summary>
public sealed partial class Redactor
{
    /// <summary>The placeholder that replaces a secret.</summary>
    public const string Mask = "***";

    /// <summary>Redacts secrets only.</summary>
    public static Redactor Default { get; } = new();

    /// <summary>Redacts secrets and subscription/tenant ids.</summary>
    public static Redactor ForRecording { get; } = new() { RedactIds = true };

    /// <summary>Also replace subscription and tenant ids with <c>&lt;subscription-id&gt;</c> / <c>&lt;tenant-id&gt;</c>.</summary>
    public bool RedactIds { get; init; }

    /// <summary>Redacts a URI (SAS signature and other secret query parameters, ids).</summary>
    public string Uri(Uri uri) => Text(SecretQuery().Replace(uri.ToString(), m => m.Groups[1].Value + Mask));

    /// <summary>Redacts header values: Authorization keeps only its scheme.</summary>
    public IReadOnlyDictionary<string, string> Headers(IEnumerable<KeyValuePair<string, string>> headers)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            if (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals("X-IDENTITY-HEADER", StringComparison.OrdinalIgnoreCase))
            {
                var space = value.IndexOf(' ');
                result[name] = space > 0 ? value[..space] + " " + Mask : Mask;
            }
            else
            {
                result[name] = Text(value);
            }
        }

        return result;
    }

    /// <summary>Redacts a body. JSON bodies are walked; other text gets the pattern-based redaction.</summary>
    public string? Body(string? body)
    {
        if (string.IsNullOrEmpty(body))
            return body;
        var trimmed = body.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            try
            {
                var node = JsonNode.Parse(body);
                if (node is not null)
                {
                    Walk(node);
                    return Text(node.ToJsonString(JsonOptions.Compact));
                }
            }
            catch (JsonException)
            {
                // not JSON after all: fall through to the text rules
            }
        }

        return Text(body);
    }

    /// <summary>Pattern-based redaction of free text (connection strings, SAS tokens, ids).</summary>
    public string Text(string text)
    {
        var s = SasToken().Replace(text, "SharedAccessSignature " + Mask);
        s = ConnectionStringSecret().Replace(s, m => m.Groups[1].Value + Mask);
        s = SecretQuery().Replace(s, m => m.Groups[1].Value + Mask);
        if (RedactIds)
            s = SubscriptionPath().Replace(s, "/subscriptions/<subscription-id>");
        return s;
    }

    private void Walk(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var name in obj.Select(p => p.Key).ToList())
                {
                    var child = obj[name];
                    if (child is JsonValue && IsSecretName(name))
                        obj[name] = Mask;
                    else if (child is JsonValue && RedactIds && name.Equals("subscriptionId", StringComparison.OrdinalIgnoreCase))
                        obj[name] = "<subscription-id>";
                    else if (child is JsonValue && RedactIds && name.Equals("tenantId", StringComparison.OrdinalIgnoreCase))
                        obj[name] = "<tenant-id>";
                    else if (child is not null)
                        Walk(child);
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    if (item is not null)
                        Walk(item);
                }

                break;
        }
    }

    internal static bool IsSecretName(string name) => SecretName().IsMatch(name);

    // Property names ending like these hold secrets: primaryKey, client_secret, connectionString, access_token, device_code...
    [GeneratedRegex(@"(?:key|secret|password|connectionstring|sharedaccesssignature|token|device_code)$", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    [GeneratedRegex(@"SharedAccessSignature\s+sr=[^\s""',]+", RegexOptions.IgnoreCase)]
    private static partial Regex SasToken();

    [GeneratedRegex(@"((?:SharedAccessKey|AccountKey|SharedAccessSignature|Password)=)[^;""'\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex ConnectionStringSecret();

    [GeneratedRegex(@"([?&](?:sig|code|client_secret|token|access_token|refresh_token)=)[^&#\s""']+", RegexOptions.IgnoreCase)]
    private static partial Regex SecretQuery();

    [GeneratedRegex(@"/subscriptions/[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.IgnoreCase)]
    private static partial Regex SubscriptionPath();
}
