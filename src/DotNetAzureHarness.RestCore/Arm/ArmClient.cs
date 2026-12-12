using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Auth;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.RestCore.Arm;

/// <summary>
/// Azure Resource Manager over REST: GET, PUT, PATCH, DELETE, POST and list, with an explicit api-version on every call,
/// long-running operations and paging. Paths are resource ids (<see cref="ResourceId"/>) or any path below the endpoint.
/// </summary>
public sealed class ArmClient
{
    /// <summary>The public cloud endpoint.</summary>
    public static readonly Uri PublicCloud = new("https://management.azure.com");

    private readonly RestClient rest;
    private readonly RestAuth auth;

    /// <summary>Creates the client.</summary>
    /// <param name="rest">The HTTP pipeline.</param>
    /// <param name="tokens">Token provider; asked for <see cref="Audiences.Arm"/>.</param>
    /// <param name="endpoint">ARM endpoint. Default: <see cref="PublicCloud"/>.</param>
    /// <param name="lro">Waiting settings for long-running operations.</param>
    public ArmClient(RestClient rest, ITokenProvider tokens, Uri? endpoint = null, LroOptions? lro = null)
    {
        this.rest = rest ?? throw new ArgumentNullException(nameof(rest));
        ArgumentNullException.ThrowIfNull(tokens);
        Endpoint = endpoint ?? PublicCloud;
        auth = RestAuth.Bearer(tokens, Audiences.Arm);
        Lro = lro ?? new LroOptions();
    }

    /// <summary>The ARM endpoint.</summary>
    public Uri Endpoint { get; }

    /// <summary>Waiting settings for long-running operations.</summary>
    public LroOptions Lro { get; }

    /// <summary>The HTTP pipeline.</summary>
    public RestClient Rest => rest;

    /// <summary>Builds <c>{endpoint}{path}?api-version={apiVersion}</c>, keeping any query already in the path.</summary>
    public Uri BuildUri(string path, string apiVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiVersion);
        if (Uri.TryCreate(path, UriKind.Absolute, out var absolute) && absolute.Scheme == Uri.UriSchemeHttps)
            throw new ArgumentException("Pass a path, not an absolute URI.", nameof(path));
        var p = path.StartsWith('/') ? path : "/" + path;
        var separator = p.Contains('?') ? '&' : '?';
        return new Uri(Endpoint, p + separator + "api-version=" + Uri.EscapeDataString(apiVersion));
    }

    /// <summary>GET; throws on 404.</summary>
    public async Task<JsonNode?> GetAsync(string path, string apiVersion, CancellationToken cancellationToken = default) =>
        (await rest.SendAsync(Request(HttpMethod.Get, path, apiVersion, null), cancellationToken).ConfigureAwait(false)).Json();

    /// <summary>GET; null when the resource does not exist (404).</summary>
    public async Task<JsonNode?> GetOrNullAsync(string path, string apiVersion, CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(HttpMethod.Get, BuildUri(path, apiVersion)) { Auth = auth, AcceptStatus = [404] };
        var response = await rest.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return response.StatusCode == 404 ? null : response.Json();
    }

    /// <summary>PUT (create or replace) and wait for completion; returns the final resource. Null on a dry run.</summary>
    public Task<JsonNode?> PutAsync(string path, string apiVersion, JsonNode body, CancellationToken cancellationToken = default) =>
        SendAndWaitAsync(Request(HttpMethod.Put, path, apiVersion, body ?? throw new ArgumentNullException(nameof(body))), cancellationToken);

    /// <summary>PATCH (partial update) and wait for completion; returns the final resource. Null on a dry run.</summary>
    public Task<JsonNode?> PatchAsync(string path, string apiVersion, JsonNode body, CancellationToken cancellationToken = default) =>
        SendAndWaitAsync(Request(HttpMethod.Patch, path, apiVersion, body ?? throw new ArgumentNullException(nameof(body))), cancellationToken);

    /// <summary>POST an action (for example <c>listMembers</c>, <c>revokeCertificates</c>) and wait for its result.</summary>
    public Task<JsonNode?> PostAsync(string path, string apiVersion, JsonNode? body = null, CancellationToken cancellationToken = default) =>
        SendAndWaitAsync(Request(HttpMethod.Post, path, apiVersion, body), cancellationToken);

    /// <summary>POST with extra headers (for example <c>If-Match</c>).</summary>
    public Task<JsonNode?> PostAsync(string path, string apiVersion, JsonNode? body, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken = default) =>
        SendAndWaitAsync(new RestRequest(HttpMethod.Post, BuildUri(path, apiVersion)) { Auth = auth, Body = body?.ToJsonString(JsonOptions.Compact), Headers = headers }, cancellationToken);

    /// <summary>DELETE with extra headers (for example <c>If-Match</c>); false when the resource did not exist.</summary>
    public async Task<bool> DeleteAsync(string path, string apiVersion, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(HttpMethod.Delete, BuildUri(path, apiVersion)) { Auth = auth, AcceptStatus = [404], Headers = headers };
        var response = await rest.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is 404 or 204)
            return false;
        await LongRunningOperation.WaitAsync(rest, request, response, Lro, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>DELETE and wait for completion; false when the resource did not exist (404 or 204 without an operation).</summary>
    public async Task<bool> DeleteAsync(string path, string apiVersion, CancellationToken cancellationToken = default)
    {
        var request = new RestRequest(HttpMethod.Delete, BuildUri(path, apiVersion)) { Auth = auth, AcceptStatus = [404] };
        var response = await rest.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is 404 or 204)
            return false;
        await LongRunningOperation.WaitAsync(rest, request, response, Lro, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Lists a collection, following <c>nextLink</c>.</summary>
    public IAsyncEnumerable<JsonNode> ListAsync(string path, string apiVersion, CancellationToken cancellationToken = default) =>
        Paging.ReadAllAsync(rest, Request(HttpMethod.Get, path, apiVersion, null), PageFormat.Arm, cancellationToken);

    private RestRequest Request(HttpMethod method, string path, string apiVersion, JsonNode? body) =>
        RestRequest.Json(method, BuildUri(path, apiVersion), body, auth);

    private async Task<JsonNode?> SendAndWaitAsync(RestRequest request, CancellationToken ct)
    {
        var response = await rest.SendAsync(request, ct).ConfigureAwait(false);
        return await LongRunningOperation.WaitAsync(rest, request, response, Lro, ct).ConfigureAwait(false);
    }
}
