using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;

namespace DotNetAzureHarness.Rest;

/// <summary>Virtual networks and their subnets (<c>Microsoft.Network/virtualNetworks</c>).</summary>
public sealed class VirtualNetworks(ArmClient arm, string subscriptionId, string resourceGroup)
{
    private static readonly string[] Attachments = ["ipConfigurations", "privateEndpoints", "resourceNavigationLinks", "serviceAssociationLinks"];
    private readonly ArmScope scope = new(arm, subscriptionId, resourceGroup);

    private string Path(string vnet) => scope.Path("Microsoft.Network", "virtualNetworks", vnet);

    private string SubnetPath(string vnet, string subnet) => Path(vnet) + "/subnets/" + ArmScope.Segment(subnet);

    /// <summary>The network, or null.</summary>
    public Task<JsonNode?> GetAsync(string vnet, CancellationToken ct = default) => arm.GetOrNullAsync(Path(vnet), ApiVersions.Network, ct);

    /// <summary>Creates the network when missing.</summary>
    public Task<JsonNode> EnsureAsync(string vnet, string location, string addressPrefix, IReadOnlyDictionary<string, string>? tags = null, CancellationToken ct = default)
    {
        var prefix = Ipv4Cidr.Parse(addressPrefix).ToString();
        return scope.EnsureAsync(Path(vnet), ApiVersions.Network,
            () => ArmScope.Resource(location, tags, new JsonObject { ["addressSpace"] = new JsonObject { ["addressPrefixes"] = new JsonArray(prefix) } }), ct);
    }

    /// <summary>Deletes the network and waits. False when it did not exist.</summary>
    public Task<bool> DeleteAsync(string vnet, CancellationToken ct = default) => arm.DeleteAsync(Path(vnet), ApiVersions.Network, ct);

    /// <summary>The subnets.</summary>
    public IAsyncEnumerable<JsonNode> ListSubnetsAsync(string vnet, CancellationToken ct = default) =>
        arm.ListAsync(Path(vnet) + "/subnets", ApiVersions.Network, ct);

    /// <summary>
    /// A subnet, created only when needed: one with the same name, or with the same addresses, is reused; addresses that
    /// overlap another subnet are an error. Returns the resource id. A subnet cannot be renamed later.
    /// </summary>
    public async Task<string> EnsureSubnetAsync(string vnet, string subnet, string addressPrefix, CancellationToken ct = default)
    {
        var wanted = Ipv4Cidr.Parse(addressPrefix);
        string? sameAddresses = null;
        await foreach (var existing in ListSubnetsAsync(vnet, ct).ConfigureAwait(false))
        {
            var name = existing["name"]!.GetValue<string>();
            if (name.Equals(subnet, StringComparison.OrdinalIgnoreCase))
                return existing["id"]!.GetValue<string>();
            foreach (var text in Prefixes(existing))
            {
                var range = Ipv4Cidr.Parse(text);
                if (range == wanted)
                    sameAddresses = existing["id"]!.GetValue<string>();
                else if (range.Overlaps(wanted))
                    throw new InvalidOperationException($"{wanted} overlaps the subnet '{name}' ({range}).");
            }
        }

        if (sameAddresses is not null)
            return sameAddresses;
        var body = new JsonObject { ["properties"] = new JsonObject { ["addressPrefix"] = wanted.ToString() } };
        var created = await arm.PutAsync(SubnetPath(vnet, subnet), ApiVersions.Network, body, ct).ConfigureAwait(false);
        return created!["id"]!.GetValue<string>();
    }

    /// <summary>
    /// Deletes those of <paramref name="candidates"/> that exist and have nothing attached, and returns their names.
    /// A subnet in use is left alone.
    /// </summary>
    public async Task<IReadOnlyList<string>> DeleteUnusedSubnetsAsync(string vnet, IReadOnlyCollection<string> candidates, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var unused = new List<string>();
        await foreach (var subnet in ListSubnetsAsync(vnet, ct).ConfigureAwait(false))
        {
            var name = subnet["name"]!.GetValue<string>();
            if (candidates.Contains(name, StringComparer.OrdinalIgnoreCase) && !Attachments.Any(a => subnet["properties"]?[a] is JsonArray { Count: > 0 }))
                unused.Add(name);
        }

        foreach (var name in unused)
            await arm.DeleteAsync(SubnetPath(vnet, name), ApiVersions.Network, ct).ConfigureAwait(false);
        return unused;
    }

    private static IEnumerable<string> Prefixes(JsonNode subnet)
    {
        var properties = subnet["properties"];
        if (properties?["addressPrefix"] is JsonValue single)
            yield return single.GetValue<string>();
        if (properties?["addressPrefixes"] is JsonArray many)
        {
            foreach (var item in many)
                yield return item!.GetValue<string>();
        }
    }
}
