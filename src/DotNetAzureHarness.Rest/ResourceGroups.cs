using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;

namespace DotNetAzureHarness.Rest;

/// <summary>Resource groups and resource providers.</summary>
public sealed class ResourceGroups(ArmClient arm, string subscriptionId)
{
    private string Path(string name) => ResourceId.Group(subscriptionId, name).ToString();

    /// <summary>The resource group, or null when it does not exist.</summary>
    public Task<JsonNode?> GetAsync(string name, CancellationToken ct = default) =>
        arm.GetOrNullAsync(Path(name), ApiVersions.ResourceGroups, ct);

    /// <summary>Creates the group when missing and returns it. An existing group is returned unchanged (its location cannot change).</summary>
    public async Task<JsonNode> EnsureAsync(string name, string location, IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default)
    {
        var existing = await GetAsync(name, ct).ConfigureAwait(false);
        if (existing is not null)
            return existing;
        var body = new JsonObject { ["location"] = location };
        if (tags is { Count: > 0 })
            body["tags"] = ArmTags.ToJson(tags);
        return (await arm.PutAsync(Path(name), ApiVersions.ResourceGroups, body, ct).ConfigureAwait(false))!;
    }

    /// <summary>Deletes the group and everything in it, and waits. False when it did not exist.</summary>
    public Task<bool> DeleteAsync(string name, CancellationToken ct = default) =>
        arm.DeleteAsync(Path(name), ApiVersions.ResourceGroups, ct);

    /// <summary>Lists the resources of a group (all types).</summary>
    public IAsyncEnumerable<JsonNode> ListResourcesAsync(string name, CancellationToken ct = default) =>
        arm.ListAsync(Path(name) + "/resources", ApiVersions.ResourceGroups, ct);

    /// <summary>Registration state of a resource provider (for example <c>Microsoft.DeviceRegistry</c>), or null when unknown.</summary>
    public async Task<string?> ProviderStateAsync(string providerNamespace, CancellationToken ct = default) =>
        (await arm.GetOrNullAsync($"/subscriptions/{subscriptionId}/providers/{providerNamespace}", ApiVersions.Providers, ct).ConfigureAwait(false))?["registrationState"]?.GetValue<string>();

    /// <summary>Registers a resource provider (idempotent).</summary>
    public async Task RegisterProviderAsync(string providerNamespace, CancellationToken ct = default) =>
        await arm.PostAsync($"/subscriptions/{subscriptionId}/providers/{providerNamespace}/register", ApiVersions.Providers, null, ct).ConfigureAwait(false);
}
