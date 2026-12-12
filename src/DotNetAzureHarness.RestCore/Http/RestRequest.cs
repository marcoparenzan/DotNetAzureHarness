using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Auth;

namespace DotNetAzureHarness.RestCore.Http;

/// <summary>How a request is authenticated.</summary>
public abstract class RestAuth
{
    private RestAuth()
    {
    }

    /// <summary>No Authorization header (for example X.509 mutual TLS, handled by the HttpClient handler).</summary>
    public static RestAuth None { get; } = new NoneAuth();

    /// <summary>Entra ID bearer token for <paramref name="resource"/>.</summary>
    public static RestAuth Bearer(ITokenProvider tokens, string resource) => new BearerAuth(tokens ?? throw new ArgumentNullException(nameof(tokens)), Audiences.Normalize(resource));

    /// <summary>A shared access signature, created on each attempt (so a retry never reuses an expired one).</summary>
    public static RestAuth Sas(Func<string> createToken) => new SasAuth(createToken ?? throw new ArgumentNullException(nameof(createToken)));

    /// <summary>The value of the Authorization header, or null.</summary>
    internal abstract ValueTask<string?> GetHeaderAsync(CancellationToken ct);

    /// <summary>What a dry run shows instead of the real header.</summary>
    internal abstract string? Describe();

    private sealed class NoneAuth : RestAuth
    {
        internal override ValueTask<string?> GetHeaderAsync(CancellationToken ct) => ValueTask.FromResult<string?>(null);

        internal override string? Describe() => null;
    }

    private sealed class BearerAuth(ITokenProvider tokens, string resource) : RestAuth
    {
        internal override async ValueTask<string?> GetHeaderAsync(CancellationToken ct) =>
            "Bearer " + (await tokens.GetTokenAsync(resource, ct).ConfigureAwait(false)).Token;

        internal override string Describe() => $"Bearer <token for {resource}>";
    }

    private sealed class SasAuth(Func<string> createToken) : RestAuth
    {
        internal override ValueTask<string?> GetHeaderAsync(CancellationToken ct) => ValueTask.FromResult<string?>(createToken());

        internal override string Describe() => "SharedAccessSignature <sas>";
    }
}

/// <summary>One HTTP request to an Azure endpoint.</summary>
public sealed class RestRequest
{
    /// <summary>Creates a request.</summary>
    public RestRequest(HttpMethod method, Uri uri)
    {
        Method = method ?? throw new ArgumentNullException(nameof(method));
        Uri = uri ?? throw new ArgumentNullException(nameof(uri));
        if (!uri.IsAbsoluteUri)
            throw new ArgumentException("The URI must be absolute.", nameof(uri));
    }

    /// <summary>The HTTP method.</summary>
    public HttpMethod Method { get; }

    /// <summary>The absolute URI, query (api-version) included.</summary>
    public Uri Uri { get; }

    /// <summary>The body, already serialized; null for none.</summary>
    public string? Body { get; init; }

    /// <summary>The content type of <see cref="Body"/>.</summary>
    public string ContentType { get; init; } = "application/json";

    /// <summary>Authentication. Default: none.</summary>
    public RestAuth Auth { get; init; } = RestAuth.None;

    /// <summary>Extra headers.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>Non-2xx status codes that are an expected answer, not an error (for example 404 when checking existence).</summary>
    public IReadOnlyCollection<int> AcceptStatus { get; init; } = [];

    /// <summary>Creates a request with a JSON body.</summary>
    public static RestRequest Json(HttpMethod method, Uri uri, JsonNode? body, RestAuth auth) => new(method, uri)
    {
        Body = body?.ToJsonString(JsonOptions.Compact),
        Auth = auth,
    };

    /// <summary>A copy of this request for another URI with the same authentication (used for polling and paging).</summary>
    public RestRequest Follow(Uri uri) => new(HttpMethod.Get, uri) { Auth = Auth, Headers = Headers, AcceptStatus = AcceptStatus };
}

/// <summary>The answer to a <see cref="RestRequest"/>.</summary>
public sealed class RestResponse
{
    /// <summary>Creates a response.</summary>
    public RestResponse(int statusCode, IReadOnlyDictionary<string, string> headers, string body, bool isDryRun = false)
    {
        StatusCode = statusCode;
        Headers = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
        Body = body ?? "";
        IsDryRun = isDryRun;
    }

    /// <summary>The HTTP status code; 0 for a dry run.</summary>
    public int StatusCode { get; }

    /// <summary>Response and content headers, case-insensitive.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>The body as text.</summary>
    public string Body { get; }

    /// <summary>True when the request was not sent (<see cref="DryRunMode"/>).</summary>
    public bool IsDryRun { get; }

    /// <summary>True for 2xx.</summary>
    public bool IsSuccess => StatusCode is >= 200 and < 300;

    /// <summary>A header value, or null.</summary>
    public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;

    /// <summary>The body parsed as JSON, or null when empty.</summary>
    public JsonNode? Json() => string.IsNullOrWhiteSpace(Body) ? null : JsonNode.Parse(Body);
}

/// <summary>Shared JSON settings.</summary>
public static class JsonOptions
{
    /// <summary>Compact output, property names as written; characters such as &lt; &gt; + are written as is (still valid JSON).</summary>
    public static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Indented output, for documentation and recordings.</summary>
    public static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
