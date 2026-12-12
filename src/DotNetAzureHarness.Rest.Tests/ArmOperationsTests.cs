using System.Net;
using System.Text.Json.Nodes;

namespace DotNetAzureHarness.Rest.Tests;

public class ArmOperationsTests
{
    [Fact]
    public async Task Resource_group_ensure_creates_only_when_missing()
    {
        var (arm, h) = Make.Arm();
        h.Enqueue(HttpStatusCode.NotFound, "{}").Enqueue(HttpStatusCode.Created, """{"name":"rg","properties":{"provisioningState":"Succeeded"}}""");
        var rg = new ResourceGroups(arm, Make.Sub);
        var created = await rg.EnsureAsync("rg", "uksouth", new Dictionary<string, string> { ["env"] = "dev" });
        Assert.Equal("rg", created["name"]!.GetValue<string>());
        Assert.Equal(HttpMethod.Put, h.Requests[1].Method);
        Assert.Contains("/resourceGroups/rg?api-version=2021-04-01", h.Requests[1].Uri.ToString());
        var body = JsonNode.Parse(h.Requests[1].Body!)!;
        Assert.Equal("uksouth", body["location"]!.GetValue<string>());
        Assert.Equal("dev", body["tags"]!["env"]!.GetValue<string>());

        h.Enqueue(HttpStatusCode.OK, """{"name":"rg"}""");
        await rg.EnsureAsync("rg", "uksouth");
        Assert.Equal(3, h.Requests.Count); // no PUT the second time
    }

    [Fact]
    public async Task Provider_state_and_register()
    {
        var (arm, h) = Make.Arm();
        h.Enqueue(HttpStatusCode.OK, """{"registrationState":"NotRegistered"}""").Enqueue(HttpStatusCode.OK, "{}");
        var rg = new ResourceGroups(arm, Make.Sub);
        Assert.Equal("NotRegistered", await rg.ProviderStateAsync("Microsoft.DeviceRegistry"));
        await rg.RegisterProviderAsync("Microsoft.DeviceRegistry");
        Assert.Equal(HttpMethod.Post, h.Requests[1].Method);
        Assert.Contains("/providers/Microsoft.DeviceRegistry/register?api-version=2021-04-01", h.Requests[1].Uri.ToString());
    }

    [Fact]
    public async Task Role_assignment_uses_the_same_name_on_a_rerun()
    {
        var (arm, handler) = Make.Arm();
        handler.Enqueue(HttpStatusCode.NotFound).Enqueue(HttpStatusCode.Created, "{}")
            .Enqueue(HttpStatusCode.OK, "{}");
        var roles = new RoleAssignments(arm, Make.Sub);
        var scope = $"/subscriptions/{Make.Sub}/resourceGroups/{Make.Rg}";

        Assert.True(await roles.EnsureAsync(scope, RoleAssignments.Contributor, "p1"));
        Assert.False(await roles.EnsureAsync(scope, RoleAssignments.Contributor, "p1"));
        Assert.Equal(handler.Requests[0].Uri.AbsolutePath, handler.Requests[2].Uri.AbsolutePath);
        Assert.Contains("ServicePrincipal", handler.Requests[1].Body);
    }
}
