using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;

namespace DotNetAzureHarness.Rest;

/// <summary>Azure Bastion (<c>Microsoft.Network/bastionHosts</c>).</summary>
public sealed class Bastions(ArmClient arm, string subscriptionId, string resourceGroup)
{
    private readonly ArmScope scope = new(arm, subscriptionId, resourceGroup);

    private string Path(string name) => scope.Path("Microsoft.Network", "bastionHosts", name);

    /// <summary>The host, or null.</summary>
    public Task<JsonNode?> GetAsync(string name, CancellationToken ct = default) => arm.GetOrNullAsync(Path(name), ApiVersions.Network, ct);

    /// <summary>
    /// Creates a Developer host when missing: no public address and no dedicated subnet; used from the portal, one session at a
    /// time, only in some regions.
    /// </summary>
    public Task<JsonNode> EnsureDeveloperAsync(string name, string location, string vnetId, IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default) =>
        scope.EnsureAsync(Path(name), ApiVersions.Network, () =>
        {
            var body = ArmScope.Resource(location, tags, new JsonObject { ["virtualNetwork"] = ArmScope.Ref(vnetId) });
            body["sku"] = new JsonObject { ["name"] = "Developer" };
            return body;
        }, ct);

    /// <summary>Creates a Basic or Standard host when missing.</summary>
    /// <param name="name">Resource name.</param>
    /// <param name="location">Region.</param>
    /// <param name="bastionSubnetId">The subnet named <c>AzureBastionSubnet</c>, /26 or larger.</param>
    /// <param name="publicIpId">A Standard public IP.</param>
    /// <param name="sku"><c>Basic</c> or <c>Standard</c>.</param>
    /// <param name="tags">Tags.</param>
    /// <param name="ct">Cancellation.</param>
    public Task<JsonNode> EnsureAsync(string name, string location, string bastionSubnetId, string publicIpId, string sku = "Basic",
        IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default) =>
        scope.EnsureAsync(Path(name), ApiVersions.Network, () =>
        {
            var body = ArmScope.Resource(location, tags, new JsonObject
            {
                ["ipConfigurations"] = new JsonArray(new JsonObject
                {
                    ["name"] = "default",
                    ["properties"] = new JsonObject { ["subnet"] = ArmScope.Ref(bastionSubnetId), ["publicIPAddress"] = ArmScope.Ref(publicIpId) },
                }),
            });
            body["sku"] = new JsonObject { ["name"] = sku };
            return body;
        }, ct);

    /// <summary>Deletes the host and waits.</summary>
    public Task<bool> DeleteAsync(string name, CancellationToken ct = default) => arm.DeleteAsync(Path(name), ApiVersions.Network, ct);
}
