using System.Net;
using System.Text;
using DotNetAzureHarness.RestCore.Auth;

namespace DotNetAzureHarness.UI.Tests;

/// <summary>A small Azure: two subscriptions, one group, one network. Writes succeed at once.</summary>
internal sealed class FakeAzure : HttpMessageHandler
{
    public const string Sub = "11111111-2222-3333-4444-555555555555";

    public List<(string Method, string Path, string? Body)> Requests { get; } = [];

    public bool NoSubscriptions { get; set; }

    public bool WritesNeedMfa { get; set; }

    public IEnumerable<(string Method, string Path, string? Body)> Writes => Requests.Where(r => r.Method != "GET");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method.Method, path, body));

        if (request.Method == HttpMethod.Put && WritesNeedMfa)
        {
            var refused = Json(HttpStatusCode.Unauthorized, """{"error":{"code":"RequestDisallowedByAzure","message":"MFA is required"}}""");
            refused.Headers.TryAddWithoutValidation("WWW-Authenticate", "Bearer error=\"insufficient_claims\", claims=\"eyJhIjoxfQ==\"");
            return refused;
        }

        if (request.Method == HttpMethod.Put)
            return Json(HttpStatusCode.OK, $$$"""{"id":"{{{path}}}","name":"{{{path[(path.LastIndexOf('/') + 1)..]}}}","location":"westeurope","properties":{"provisioningState":"Succeeded"}}""");
        if (request.Method == HttpMethod.Delete)
            return Json(HttpStatusCode.NoContent, "");
        if (path == "/subscriptions" && NoSubscriptions)
            return Json(HttpStatusCode.OK, """{"value":[]}""");
        if (path == "/subscriptions")
            return Json(HttpStatusCode.OK, $$"""{"value":[{"subscriptionId":"{{Sub}}","displayName":"Lab"},{"subscriptionId":"99999999-2222-3333-4444-555555555555","displayName":"Other"}]}""");
        if (path.EndsWith("/resourcegroups", StringComparison.Ordinal))
            return Json(HttpStatusCode.OK, """{"value":[{"name":"rg-b"},{"name":"rg-a"}]}""");
        if (path.EndsWith("/locations", StringComparison.Ordinal) || path.EndsWith("/virtualNetworks", StringComparison.Ordinal) || path.EndsWith("/subnets", StringComparison.Ordinal))
            return Json(HttpStatusCode.OK, """{"value":[]}""");
        return Json(HttpStatusCode.NotFound, """{"error":{"code":"ResourceNotFound","message":"Not found"}}""");
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}

internal sealed class StaticTokens : ITokenProvider
{
    public ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new AccessToken("tok", DateTimeOffset.UtcNow.AddHours(1)));
}

/// <summary>A sign-in the user never completes.</summary>
internal sealed class WaitingTokens : ITokenProvider
{
    public async ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return default;
    }
}
