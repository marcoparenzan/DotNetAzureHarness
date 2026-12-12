using System.Net;
using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.RestCore.Tests;

public class HttpTests
{
    private static readonly Uri Arm = new("https://management.azure.com/subscriptions/11111111-2222-3333-4444-555555555555/resourcegroups/rg?api-version=2021-04-01");

    [Fact]
    public async Task Bearer_token_and_client_request_id_are_sent()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.OK, "{}");
        var tokens = new StaticTokens("abc");

        await client.SendAsync(new RestRequest(HttpMethod.Get, Arm) { Auth = RestAuth.Bearer(tokens, "https://management.azure.com/") });

        Assert.Equal("Bearer abc", h.Requests[0].Authorization);
        Assert.Equal(["https://management.azure.com"], tokens.Asked);
    }

    [Fact]
    public async Task Retries_429_honouring_Retry_After_then_succeeds()
    {
        var (client, h, delays, observer) = Make.Client();
        h.Enqueue(HttpStatusCode.TooManyRequests, "{}", ("Retry-After", "7"))
         .Enqueue(HttpStatusCode.OK, """{"ok":true}""");

        var r = await client.SendAsync(RestRequest.Json(HttpMethod.Post, Arm, new JsonObject(), RestAuth.None));

        Assert.Equal(200, r.StatusCode);
        Assert.Equal([TimeSpan.FromSeconds(7)], delays);
        Assert.Equal([0, 1], observer.Exchanges.Select(e => e.Attempt));
    }

    [Fact]
    public async Task Retries_503_for_PUT_with_x_ms_retry_after_ms()
    {
        var (client, h, delays, _) = Make.Client();
        h.Enqueue(HttpStatusCode.ServiceUnavailable, "", ("x-ms-retry-after-ms", "1500")).Enqueue(HttpStatusCode.OK, "{}");

        await client.SendAsync(RestRequest.Json(HttpMethod.Put, Arm, new JsonObject(), RestAuth.None));

        Assert.Equal([TimeSpan.FromMilliseconds(1500)], delays);
    }

    [Fact]
    public async Task Does_not_retry_503_for_POST()
    {
        var (client, h, delays, _) = Make.Client();
        h.Enqueue(HttpStatusCode.ServiceUnavailable, """{"error":{"code":"ServiceUnavailable","message":"busy"}}""");

        var ex = await Assert.ThrowsAsync<AzureRestException>(() => client.SendAsync(RestRequest.Json(HttpMethod.Post, Arm, null, RestAuth.None)));

        Assert.Equal(503, ex.StatusCode);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Retries_network_errors_for_GET()
    {
        var (client, h, delays, observer) = Make.Client();
        h.Throw(new HttpRequestException("connection reset")).Enqueue(HttpStatusCode.OK, "{}");

        var r = await client.SendAsync(new RestRequest(HttpMethod.Get, Arm));

        Assert.Equal(200, r.StatusCode);
        Assert.Single(delays);
        Assert.Equal("connection reset", observer.Exchanges[0].Failure);
    }

    [Fact]
    public async Task Gives_up_after_MaxRetries()
    {
        var (client, h, delays, _) = Make.Client();
        for (var i = 0; i < 5; i++)
            h.Enqueue(HttpStatusCode.TooManyRequests, "{}", ("Retry-After", "1"));

        var ex = await Assert.ThrowsAsync<AzureRestException>(() => client.SendAsync(new RestRequest(HttpMethod.Get, Arm)));

        Assert.Equal(429, ex.StatusCode);
        Assert.Equal(4, delays.Count);
    }

    [Fact]
    public async Task Accepted_status_is_returned_not_thrown()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.NotFound, """{"error":{"code":"ResourceNotFound"}}""");

        var r = await client.SendAsync(new RestRequest(HttpMethod.Get, Arm) { AcceptStatus = [404] });

        Assert.Equal(404, r.StatusCode);
    }

    [Theory]
    [InlineData("""{"error":{"code":"AuthorizationFailed","message":"The client does not have authorization"}}""", null, "AuthorizationFailed", "The client does not have authorization")]
    [InlineData("""{"errorCode":401002,"trackingId":"trk-1","message":"Unauthorized"}""", null, "401002", "Unauthorized")]
    [InlineData("""{"Message":"ErrorCode:IotHubUnauthorizedAccess;Unauthorized","ExceptionMessage":"Tracking ID:abc"}""", null, "IotHubUnauthorizedAccess", "Unauthorized")]
    [InlineData("""{"requestId":"req-9","errorCode":"ItemDisplayNameAlreadyInUse","message":"Name in use"}""", null, "ItemDisplayNameAlreadyInUse", "Name in use")]
    [InlineData("not json at all", "QuotaExceeded", "QuotaExceeded", "not json at all")]
    public async Task Error_shapes_of_the_services_are_parsed(string body, string? headerCode, string code, string message)
    {
        var (client, h, _, _) = Make.Client();
        var headers = headerCode is null ? [] : new[] { ("x-ms-error-code", headerCode) };
        h.Enqueue(HttpStatusCode.Forbidden, body, headers);

        var ex = await Assert.ThrowsAsync<AzureRestException>(() => client.SendAsync(new RestRequest(HttpMethod.Get, Arm)));

        Assert.Equal(code, ex.ErrorCode);
        Assert.Equal(message, ex.ErrorMessage);
    }

    [Fact]
    public async Task Dry_run_mutations_sends_GET_but_not_PUT_and_asks_no_token()
    {
        var (client, h, _, observer) = Make.Client(DryRunMode.Mutations);
        h.Enqueue(HttpStatusCode.OK, "{}");
        var tokens = new StaticTokens();

        await client.SendAsync(new RestRequest(HttpMethod.Get, Arm) { Auth = RestAuth.Bearer(tokens, "https://management.azure.com") });
        var put = await client.SendAsync(RestRequest.Json(HttpMethod.Put, Arm, new JsonObject { ["location"] = "westeurope" }, RestAuth.Bearer(tokens, "https://management.azure.com")));

        Assert.Single(h.Requests);
        Assert.True(put.IsDryRun);
        Assert.Single(tokens.Asked);
        var shown = observer.Exchanges[^1];
        Assert.True(shown.DryRun);
        Assert.Equal("Bearer <token for https://management.azure.com>", shown.RequestHeaders["Authorization"]);
        Assert.Equal("""{"location":"westeurope"}""", shown.RequestBody);
    }

    [Fact]
    public async Task Observer_never_sees_tokens_or_keys()
    {
        var (client, h, _, observer) = Make.Client();
        h.Enqueue(HttpStatusCode.OK, """{"properties":{"authorizationPolicies":[{"keyName":"iothubowner","primaryKey":"PK==","secondaryKey":"SK=="}]},"connectionString":"HostName=h;SharedAccessKeyName=x;SharedAccessKey=abc="}""");

        await client.SendAsync(new RestRequest(HttpMethod.Get, Arm) { Auth = RestAuth.Bearer(new StaticTokens("very-secret"), "https://management.azure.com") });

        var e = observer.Exchanges.Single();
        Assert.Equal("Bearer ***", e.RequestHeaders["Authorization"]);
        Assert.DoesNotContain("very-secret", string.Join(" ", e.RequestHeaders.Values));
        Assert.DoesNotContain("PK==", e.ResponseBody);
        Assert.DoesNotContain("SK==", e.ResponseBody);
        Assert.DoesNotContain("abc=", e.ResponseBody);
        Assert.Contains("iothubowner", e.ResponseBody);
    }

    [Fact]
    public async Task Sas_is_created_per_attempt()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.TooManyRequests, "").Enqueue(HttpStatusCode.OK, "{}");
        var n = 0;

        await client.SendAsync(new RestRequest(HttpMethod.Get, new Uri("https://hub.azure-devices.net/devices?api-version=2021-04-12")) { Auth = RestAuth.Sas(() => "SharedAccessSignature sr=x&sig=" + ++n + "&se=1") });

        Assert.Equal("SharedAccessSignature sr=x&sig=1&se=1", h.Requests[0].Authorization);
        Assert.Equal("SharedAccessSignature sr=x&sig=2&se=1", h.Requests[1].Authorization);
    }

    [Fact]
    public void Retry_After_as_http_date()
    {
        var r = new RestResponse(429, new Dictionary<string, string> { ["Retry-After"] = "Fri, 11 Dec 2026 10:00:30 GMT" }, "");
        Assert.Equal(TimeSpan.FromSeconds(30), RestClient.RetryAfter(r, Make.T0));
    }

    [Fact]
    public void Redactor_for_recording_replaces_subscription_and_tenant_ids()
    {
        var r = Redactor.ForRecording;
        var body = r.Body("""{"id":"/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups/rg","subscriptionId":"11111111-2222-3333-4444-555555555555","tenantId":"t"}""")!;
        Assert.DoesNotContain("50a6222f", body);
        Assert.Contains("/subscriptions/<subscription-id>/resourceGroups/rg", body);
        Assert.Contains("<tenant-id>", body);
        Assert.Equal("https://h/x?sig=***&se=1", r.Uri(new Uri("https://h/x?sig=abc%2B&se=1")));
    }

    [Fact]
    public async Task Paging_follows_nextLink_on_the_same_host_only()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.OK, """{"value":[{"n":1},{"n":2}],"nextLink":"https://management.azure.com/next?page=2"}""")
         .Enqueue(HttpStatusCode.OK, """{"value":[{"n":3}]}""");

        var items = new List<int>();
        await foreach (var i in Paging.ReadAllAsync(client, new RestRequest(HttpMethod.Get, Arm), PageFormat.Arm))
            items.Add(i["n"]!.GetValue<int>());

        Assert.Equal([1, 2, 3], items);
    }

    [Fact]
    public async Task Paging_refuses_a_nextLink_to_another_host()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.OK, """{"value":[],"nextLink":"https://evil.example.com/steal"}""");

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in Paging.ReadAllAsync(client, new RestRequest(HttpMethod.Get, Arm) { Auth = RestAuth.Bearer(new StaticTokens(), "https://management.azure.com") }, PageFormat.Arm))
            {
            }
        });
        Assert.Single(h.Requests);
    }

    [Fact]
    public async Task Paging_Fabric_uses_continuationUri()
    {
        var (client, h, _, _) = Make.Client();
        var first = new Uri("https://api.fabric.microsoft.com/v1/workspaces/w/items");
        h.Enqueue(HttpStatusCode.OK, """{"value":[{"id":"a"}],"continuationToken":"t","continuationUri":"https://api.fabric.microsoft.com/v1/workspaces/w/items?continuationToken=t"}""")
         .Enqueue(HttpStatusCode.OK, """{"value":[{"id":"b"}]}""");

        var ids = new List<string>();
        await foreach (var i in Paging.ReadAllAsync(client, new RestRequest(HttpMethod.Get, first), PageFormat.Fabric))
            ids.Add(i["id"]!.GetValue<string>());

        Assert.Equal(["a", "b"], ids);
    }
}
