using System.Text;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetAzureHarness.RestCore.Auth;

internal readonly record struct TokenResult(AccessToken Token, string? RefreshToken);

/// <summary>The OAuth2 v2 endpoints of one tenant: form posts and the parsing of token and error responses.</summary>
internal sealed partial class EntraTokenEndpoint
{
    private readonly HttpClient http;
    private readonly TimeProvider time;

    public EntraTokenEndpoint(TokenProviderOptions options, string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (!TenantPattern().IsMatch(tenantId))
            throw new ArgumentException($"'{tenantId}' is not a tenant id or domain.", nameof(tenantId));
        var host = new Uri(options.AuthorityHost, UriKind.Absolute);
        if (host.Scheme != Uri.UriSchemeHttps)
            throw new ArgumentException("The authority host must use https.", nameof(options));
        http = options.HttpOrShared;
        time = options.Time;
        Authority = $"{options.AuthorityHost.TrimEnd('/')}/{tenantId}";
    }

    public string Authority { get; }

    public string TokenUri => $"{Authority}/oauth2/v2.0/token";

    public string DeviceCodeUri => $"{Authority}/oauth2/v2.0/devicecode";

    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>Posts a form and returns the JSON body; throws <see cref="TokenAcquisitionException"/> on an OAuth2 error.</summary>
    public async Task<JsonElement> PostAsync(string uri, IEnumerable<KeyValuePair<string, string>> form, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new FormUrlEncodedContent(form) };
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        JsonElement root;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            root = doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new TokenAcquisitionException("invalid_response", $"HTTP {(int)response.StatusCode}, body is not JSON", ex);
        }

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
        {
            var description = root.TryGetProperty("error_description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            throw new TokenAcquisitionException(error.GetString()!, FirstLine(description));
        }

        if (!response.IsSuccessStatusCode)
            throw new TokenAcquisitionException("http_error", $"HTTP {(int)response.StatusCode}");
        return root;
    }

    /// <summary>The JSON of a claims challenge, which services send base64 or base64url encoded.</summary>
    public static string DecodeClaims(string claims)
    {
        var text = claims.Replace('-', '+').Replace('_', '/').TrimEnd('=');
        return Encoding.UTF8.GetString(Convert.FromBase64String(text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=')));
    }

    public TokenResult ReadToken(JsonElement e) => ReadToken(e, Now);

    /// <summary>Reads <c>access_token</c>, <c>expires_in</c> or <c>expires_on</c>, and <c>refresh_token</c>.</summary>
    public static TokenResult ReadToken(JsonElement e, DateTimeOffset now)
    {
        if (!e.TryGetProperty("access_token", out var at) || at.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(at.GetString()))
            throw new TokenAcquisitionException("invalid_response", "no access_token in the response");

        DateTimeOffset expires;
        if (TryReadSeconds(e, "expires_in", out var seconds))
            expires = now.AddSeconds(seconds);
        else if (TryReadSeconds(e, "expires_on", out var epoch))
            expires = DateTimeOffset.FromUnixTimeSeconds(epoch);
        else
            expires = now.AddMinutes(5); // unknown lifetime: assume short, the cache will ask again soon

        var refresh = e.TryGetProperty("refresh_token", out var rt) && rt.ValueKind == JsonValueKind.String ? rt.GetString() : null;
        return new TokenResult(new AccessToken(at.GetString()!, expires), refresh);
    }

    internal static bool TryReadSeconds(JsonElement e, string name, out long value)
    {
        value = 0;
        if (!e.TryGetProperty(name, out var p))
            return false;
        return p.ValueKind switch
        {
            JsonValueKind.Number => p.TryGetInt64(out value),
            JsonValueKind.String => long.TryParse(p.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value),
            _ => false,
        };
    }

    // Entra descriptions carry trace ids and timestamps on later lines; the first line is the useful part.
    private static string? FirstLine(string? s) => s?.Split('\n', 2)[0].Trim();

    [GeneratedRegex("^[A-Za-z0-9.-]+$")]
    private static partial Regex TenantPattern();
}
