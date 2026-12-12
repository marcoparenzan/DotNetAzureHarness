using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;

namespace DotNetAzureHarness.Rest;

/// <summary>Site-to-site VPN: the virtual network gateway, the description of the remote gateway and the connection.</summary>
/// <remarks>
/// A virtual network gateway takes 30 to 45 minutes to create: give the <see cref="ArmClient"/> a longer
/// <see cref="LroOptions.Timeout"/> than the default 30 minutes.
/// </remarks>
public sealed class VpnGateways(ArmClient arm, string subscriptionId, string resourceGroup)
{
    private readonly ArmScope scope = new(arm, subscriptionId, resourceGroup);

    private string GatewayPath(string name) => scope.Path("Microsoft.Network", "virtualNetworkGateways", name);

    private string LocalPath(string name) => scope.Path("Microsoft.Network", "localNetworkGateways", name);

    private string ConnectionPath(string name) => scope.Path("Microsoft.Network", "connections", name);

    /// <summary>The gateway, or null.</summary>
    public Task<JsonNode?> GetAsync(string name, CancellationToken ct = default) => arm.GetOrNullAsync(GatewayPath(name), ApiVersions.Network, ct);

    /// <summary>Creates a route-based VPN gateway when missing.</summary>
    /// <param name="name">Resource name.</param>
    /// <param name="location">Region.</param>
    /// <param name="gatewaySubnetId">The subnet named <c>GatewaySubnet</c>.</param>
    /// <param name="publicIpId">A Standard public IP (zone redundant for an <c>AZ</c> SKU).</param>
    /// <param name="sku">For example <c>VpnGw1AZ</c>.</param>
    /// <param name="tags">Tags.</param>
    /// <param name="ct">Cancellation.</param>
    public Task<JsonNode> EnsureAsync(string name, string location, string gatewaySubnetId, string publicIpId, string sku = "VpnGw1AZ",
        IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default) =>
        scope.EnsureAsync(GatewayPath(name), ApiVersions.Network, () => ArmScope.Resource(location, tags, new JsonObject
        {
            ["gatewayType"] = "Vpn",
            ["vpnType"] = "RouteBased",
            ["sku"] = new JsonObject { ["name"] = sku, ["tier"] = sku },
            ["ipConfigurations"] = new JsonArray(new JsonObject
            {
                ["name"] = "default",
                ["properties"] = new JsonObject
                {
                    ["privateIPAllocationMethod"] = "Dynamic",
                    ["subnet"] = ArmScope.Ref(gatewaySubnetId),
                    ["publicIPAddress"] = ArmScope.Ref(publicIpId),
                },
            }),
        }), ct);

    /// <summary>Creates the description of the remote gateway (its public address and networks) when missing.</summary>
    public Task<JsonNode> EnsureLocalGatewayAsync(string name, string location, string remoteIp, IReadOnlyCollection<string> remotePrefixes,
        IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteIp);
        ArgumentNullException.ThrowIfNull(remotePrefixes);
        var prefixes = remotePrefixes.Select(p => (JsonNode)JsonValue.Create(Ipv4Cidr.Parse(p.Trim()).ToString())!).ToArray();
        return scope.EnsureAsync(LocalPath(name), ApiVersions.Network, () => ArmScope.Resource(location, tags, new JsonObject
        {
            ["gatewayIpAddress"] = remoteIp,
            ["localNetworkAddressSpace"] = new JsonObject { ["addressPrefixes"] = new JsonArray(prefixes) },
        }), ct);
    }

    /// <summary>Creates the IPsec connection when missing. The shared key is sent to Azure and never logged.</summary>
    public Task<JsonNode> EnsureConnectionAsync(string name, string location, string gatewayId, string localGatewayId, string sharedKey,
        IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharedKey);
        return scope.EnsureAsync(ConnectionPath(name), ApiVersions.Network, () => ArmScope.Resource(location, tags, new JsonObject
        {
            ["connectionType"] = "IPsec",
            ["virtualNetworkGateway1"] = new JsonObject { ["id"] = gatewayId, ["properties"] = new JsonObject() },
            ["localNetworkGateway2"] = new JsonObject { ["id"] = localGatewayId, ["properties"] = new JsonObject() },
            ["sharedKey"] = sharedKey,
        }), ct);
    }

    /// <summary>Deletes the connection. False when it did not exist.</summary>
    public Task<bool> DeleteConnectionAsync(string name, CancellationToken ct = default) => arm.DeleteAsync(ConnectionPath(name), ApiVersions.Network, ct);

    /// <summary>Deletes the description of the remote gateway.</summary>
    public Task<bool> DeleteLocalGatewayAsync(string name, CancellationToken ct = default) => arm.DeleteAsync(LocalPath(name), ApiVersions.Network, ct);

    /// <summary>Deletes the VPN gateway and waits (several minutes).</summary>
    public Task<bool> DeleteAsync(string name, CancellationToken ct = default) => arm.DeleteAsync(GatewayPath(name), ApiVersions.Network, ct);
}
