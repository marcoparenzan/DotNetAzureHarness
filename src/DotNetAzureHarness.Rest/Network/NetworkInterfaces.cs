using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;

namespace DotNetAzureHarness.Rest;

/// <summary>Network interfaces (<c>Microsoft.Network/networkInterfaces</c>).</summary>
public sealed class NetworkInterfaces(ArmClient arm, string subscriptionId, string resourceGroup)
{
    private readonly ArmScope scope = new(arm, subscriptionId, resourceGroup);

    private string Path(string name) => scope.Path("Microsoft.Network", "networkInterfaces", name);

    /// <summary>The interface, or null.</summary>
    public Task<JsonNode?> GetAsync(string name, CancellationToken ct = default) => arm.GetOrNullAsync(Path(name), ApiVersions.Network, ct);

    /// <summary>Creates a private interface in a subnet when missing.</summary>
    public Task<JsonNode> EnsureAsync(string name, string location, string subnetId, IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default) =>
        scope.EnsureAsync(Path(name), ApiVersions.Network, () => ArmScope.Resource(location, tags, new JsonObject
        {
            ["ipConfigurations"] = new JsonArray(new JsonObject
            {
                ["name"] = "ipconfig1",
                ["properties"] = new JsonObject { ["privateIPAllocationMethod"] = "Dynamic", ["subnet"] = ArmScope.Ref(subnetId) },
            }),
        }), ct);

    /// <summary>
    /// Attaches a public IP to the first IP configuration. False when it is already attached; an error when another one is.
    /// A Standard IP stays closed until a network security group opens a port.
    /// </summary>
    public async Task<bool> AttachPublicIpAsync(string name, string publicIpId, CancellationToken ct = default)
    {
        var nic = await arm.GetAsync(Path(name), ApiVersions.Network, ct).ConfigureAwait(false);
        var properties = nic!["properties"]!["ipConfigurations"]![0]!["properties"]!.AsObject();
        if (properties["publicIPAddress"]?["id"]?.GetValue<string>() is { } attached)
        {
            return attached.Equals(publicIpId, StringComparison.OrdinalIgnoreCase)
                ? false
                : throw new InvalidOperationException($"The interface '{name}' already has another public IP ({attached[(attached.LastIndexOf('/') + 1)..]}).");
        }

        properties["publicIPAddress"] = ArmScope.Ref(publicIpId);
        await arm.PutAsync(Path(name), ApiVersions.Network, nic, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Deletes the interface. False when it did not exist.</summary>
    public Task<bool> DeleteAsync(string name, CancellationToken ct = default) => arm.DeleteAsync(Path(name), ApiVersions.Network, ct);

    /// <summary>The private address of the first IP configuration.</summary>
    public static string? PrivateAddress(JsonNode? nic) => nic?["properties"]?["ipConfigurations"]?[0]?["properties"]?["privateIPAddress"]?.GetValue<string>();
}
