using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;

namespace DotNetAzureHarness.Rest;

/// <summary>Public IP addresses, Standard and static (<c>Microsoft.Network/publicIPAddresses</c>).</summary>
public sealed class PublicIpAddresses(ArmClient arm, string subscriptionId, string resourceGroup)
{
    private readonly ArmScope scope = new(arm, subscriptionId, resourceGroup);

    private string Path(string name) => scope.Path("Microsoft.Network", "publicIPAddresses", name);

    /// <summary>The address, or null.</summary>
    public Task<JsonNode?> GetAsync(string name, CancellationToken ct = default) => arm.GetOrNullAsync(Path(name), ApiVersions.Network, ct);

    /// <summary>Creates the address when missing.</summary>
    /// <param name="name">Resource name.</param>
    /// <param name="location">Region.</param>
    /// <param name="zoneRedundant">Zones 1, 2 and 3, as the <c>AZ</c> VPN gateway SKUs require.</param>
    /// <param name="tags">Tags.</param>
    /// <param name="ct">Cancellation.</param>
    public Task<JsonNode> EnsureAsync(string name, string location, bool zoneRedundant = false, IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default) =>
        scope.EnsureAsync(Path(name), ApiVersions.Network, () =>
        {
            var body = ArmScope.Resource(location, tags, new JsonObject { ["publicIPAllocationMethod"] = "Static" });
            body["sku"] = new JsonObject { ["name"] = "Standard" };
            if (zoneRedundant)
                body["zones"] = new JsonArray("1", "2", "3");
            return body;
        }, ct);

    /// <summary>Deletes the address. False when it did not exist.</summary>
    public Task<bool> DeleteAsync(string name, CancellationToken ct = default) => arm.DeleteAsync(Path(name), ApiVersions.Network, ct);

    /// <summary>The address itself, or null while it is not assigned.</summary>
    public static string? Address(JsonNode? publicIp) => publicIp?["properties"]?["ipAddress"]?.GetValue<string>();
}
