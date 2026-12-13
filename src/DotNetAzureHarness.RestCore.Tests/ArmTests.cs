using System.Net;
using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.RestCore.Tests;

public class ArmTests
{
    private const string Sub = "11111111-2222-3333-4444-555555555555";

    [Fact]
    public void Resource_id_round_trips_and_exposes_parts()
    {
        var text = $"/subscriptions/{Sub}/resourceGroups/rg-iot/providers/Microsoft.DeviceRegistry/namespaces/ns1/registryDevices/robot-01";
        var id = ResourceId.Parse(text);

        Assert.Equal(Sub, id.SubscriptionId);
        Assert.Equal("rg-iot", id.ResourceGroup);
        Assert.Equal("Microsoft.DeviceRegistry", id.ProviderNamespace);
        Assert.Equal("Microsoft.DeviceRegistry/namespaces/registryDevices", id.ResourceType);
        Assert.Equal("robot-01", id.Name);
        Assert.Equal(text, id.ToString());
        Assert.Equal($"/subscriptions/{Sub}/resourceGroups/rg-iot/providers/Microsoft.DeviceRegistry/namespaces/ns1", id.Parent!.ToString());
        Assert.Equal($"/subscriptions/{Sub}/resourceGroups/rg-iot", id.Parent!.Parent!.ToString());
        Assert.Equal($"/subscriptions/{Sub}", id.Parent!.Parent!.Parent!.ToString());
        Assert.Null(id.Parent!.Parent!.Parent!.Parent);
    }

    [Fact]
    public void Resource_id_keywords_are_case_insensitive_and_built_ids_match_parsed_ones()
    {
        var parsed = ResourceId.Parse($"/SUBSCRIPTIONS/{Sub}/resourcegroups/rg/PROVIDERS/Microsoft.Devices/IotHubs/hub1");
        var built = ResourceId.Create(Sub, "rg", "Microsoft.Devices", "IotHubs", "hub1");
        Assert.Equal(built, parsed);
        Assert.Equal("hub1", parsed.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/resourceGroups/rg")]
    [InlineData("/subscriptions/s/resourceGroups/rg/providers/Microsoft.Devices/IotHubs")]
    [InlineData("/subscriptions/s/foo/bar")]
    public void Resource_id_rejects_malformed(string text) => Assert.False(ResourceId.TryParse(text, out _));

    [Fact]
    public void Resource_id_rejects_names_with_slash() =>
        Assert.Throws<ArgumentException>(() => ResourceId.Create(Sub, "rg", "Microsoft.Devices", "IotHubs", "a/b"));

    [Fact]
    public void BuildUri_adds_api_version_and_keeps_existing_query()
    {
        var arm = new ArmClient(new RestClient(), new StaticTokens());
        Assert.Equal("https://management.azure.com/subscriptions/s/resourcegroups?api-version=2021-04-01", arm.BuildUri("/subscriptions/s/resourcegroups", "2021-04-01").ToString());
        Assert.Equal("https://management.azure.com/x?$filter=a&api-version=1", arm.BuildUri("x?$filter=a", "1").ToString());
        Assert.Throws<ArgumentException>(() => arm.BuildUri("https://evil.example.com/x", "1"));
    }

    [Fact]
    public async Task Put_with_Azure_AsyncOperation_polls_status_then_gets_the_resource()
    {
        var (client, h, delays, _) = Make.Client();
        h.Enqueue(HttpStatusCode.Created, """{"properties":{"provisioningState":"Accepted"}}""",
                ("Azure-AsyncOperation", "https://management.azure.com/op/1?api-version=x"), ("Retry-After", "10"))
         .Enqueue(HttpStatusCode.OK, """{"status":"InProgress"}""")
         .Enqueue(HttpStatusCode.OK, """{"status":"Succeeded"}""")
         .Enqueue(HttpStatusCode.OK, """{"name":"hub1","properties":{"provisioningState":"Succeeded"}}""");
        var arm = new ArmClient(client, new StaticTokens());

        var result = await arm.PutAsync("/subscriptions/s/resourceGroups/rg/providers/Microsoft.Devices/IotHubs/hub1", "2023-06-30", new JsonObject { ["location"] = "westeurope" });

        Assert.Equal("hub1", result!["name"]!.GetValue<string>());
        Assert.Equal(4, h.Requests.Count);
        Assert.Equal("https://management.azure.com/op/1?api-version=x", h.Requests[1].Uri.ToString());
        Assert.Equal(HttpMethod.Get, h.Requests[3].Method);
        Assert.Equal(TimeSpan.FromSeconds(10), delays[0]);
        Assert.All(h.Requests, r => Assert.Equal("Bearer tok", r.Authorization));
    }

    [Fact]
    public async Task Failed_async_operation_throws_with_error()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.Accepted, "", ("Azure-AsyncOperation", "https://management.azure.com/op/2"))
         .Enqueue(HttpStatusCode.OK, """{"status":"Failed","error":{"code":"InvalidCsr","message":"bad csr"}}""");
        var arm = new ArmClient(client, new StaticTokens());

        var ex = await Assert.ThrowsAsync<LongRunningOperationException>(() => arm.PostAsync("/x/revokeCertificates", "1"));

        Assert.Equal("Failed", ex.Status);
        Assert.Equal("InvalidCsr", ex.ErrorCode);
    }

    [Fact]
    public async Task Delete_with_Location_polls_until_not_202()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.Accepted, "", ("Location", "https://management.azure.com/loc/1"))
         .Enqueue(HttpStatusCode.Accepted, "")
         .Enqueue(HttpStatusCode.NoContent, "");
        var arm = new ArmClient(client, new StaticTokens());

        Assert.True(await arm.DeleteAsync("/x", "1"));
        Assert.Equal(3, h.Requests.Count);
    }

    [Fact]
    public async Task Delete_of_missing_resource_returns_false()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.NotFound, """{"error":{"code":"ResourceNotFound"}}""");
        Assert.False(await new ArmClient(client, new StaticTokens()).DeleteAsync("/x", "1"));
    }

    [Fact]
    public async Task Put_without_headers_polls_provisioningState()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.OK, """{"properties":{"provisioningState":"Creating"}}""")
         .Enqueue(HttpStatusCode.OK, """{"properties":{"provisioningState":"Creating"}}""")
         .Enqueue(HttpStatusCode.OK, """{"properties":{"provisioningState":"Succeeded"},"name":"ns1"}""");
        var arm = new ArmClient(client, new StaticTokens());

        var r = await arm.PutAsync("/x", "2026-11-01", new JsonObject());

        Assert.Equal("ns1", r!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Provisioning_failed_throws()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.OK, """{"properties":{"provisioningState":"Failed","error":{"code":"Quota","message":"no"}}}""");
        await Assert.ThrowsAsync<LongRunningOperationException>(() => new ArmClient(client, new StaticTokens()).PutAsync("/x", "1", new JsonObject()));
    }

    [Fact]
    public async Task Lro_times_out()
    {
        var time = new FakeTime(Make.T0);
        var (client, h, _, _) = Make.Client(time: time);
        h.Enqueue(HttpStatusCode.Accepted, "", ("Azure-AsyncOperation", "https://management.azure.com/op/3"), ("Retry-After", "600"));
        for (var i = 0; i < 10; i++)
            h.Enqueue(HttpStatusCode.OK, """{"status":"Running"}""", ("Retry-After", "600"));
        var arm = new ArmClient(client, new StaticTokens(), lro: new LroOptions { Timeout = TimeSpan.FromMinutes(30) });

        await Assert.ThrowsAsync<TimeoutException>(() => arm.PostAsync("/x", "1"));
    }

    [Theory]
    [InlineData("Failed", typeof(LongRunningOperationException))]
    [InlineData("Running", typeof(TimeoutException))]
    public async Task Lro_errors_do_not_show_the_subscription_id(string status, Type expected)
    {
        const string id = "00000000-0000-0000-0000-000000000001";
        var time = new FakeTime(Make.T0);
        var (client, h, _, _) = Make.Client(time: time);
        h.Enqueue(HttpStatusCode.Accepted, "", ("Azure-AsyncOperation", "https://management.azure.com/op/4"), ("Retry-After", "600"));
        for (var i = 0; i < 10; i++)
            h.Enqueue(HttpStatusCode.OK, $$$"""{"status":"{{{status}}}","error":{"code":"Conflict","message":"in use by /subscriptions/{{{id}}}/x"}}""", ("Retry-After", "600"));
        var arm = new ArmClient(client, new StaticTokens(), lro: new LroOptions { Timeout = TimeSpan.FromMinutes(30) });

        var ex = await Assert.ThrowsAsync(expected, () => arm.PostAsync($"/subscriptions/{id}/x", "1"));

        Assert.DoesNotContain(id, ex.ToString());
        Assert.Contains("<subscription-id>", ex.Message);
    }

    [Fact]
    public async Task Lro_refuses_a_status_url_on_another_host()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.Accepted, "", ("Azure-AsyncOperation", "https://evil.example.com/op"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ArmClient(client, new StaticTokens()).PutAsync("/x", "1", new JsonObject()));
        Assert.Single(h.Requests);
    }

    [Fact]
    public async Task Dry_run_put_returns_null_without_polling()
    {
        var (client, h, _, observer) = Make.Client(DryRunMode.Mutations);
        var r = await new ArmClient(client, new StaticTokens()).PutAsync("/subscriptions/s/resourcegroups/rg", "2021-04-01", new JsonObject { ["location"] = "westeurope" });
        Assert.Null(r);
        Assert.Empty(h.Requests);
        Assert.Equal("PUT", observer.Exchanges.Single().Method);
    }

    [Fact]
    public async Task GetOrNull_returns_null_on_404()
    {
        var (client, h, _, _) = Make.Client();
        h.Enqueue(HttpStatusCode.NotFound, """{"error":{"code":"ResourceGroupNotFound"}}""");
        Assert.Null(await new ArmClient(client, new StaticTokens()).GetOrNullAsync("/subscriptions/s/resourcegroups/missing", "2021-04-01"));
    }
}
