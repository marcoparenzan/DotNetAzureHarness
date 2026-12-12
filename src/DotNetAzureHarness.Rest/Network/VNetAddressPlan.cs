using System.Globalization;

namespace DotNetAzureHarness.Rest;

/// <summary>A free block of a plan, with the name it is chosen by (for example <c>spare-6.0/25</c>).</summary>
public sealed record SpareBlock(string Name, Ipv4Cidr Cidr);

/// <summary>
/// An address plan for a /21 virtual network, the same in every environment. Offsets from the start of the block:
/// <c>aks</c> /22 +0.0, <c>services</c> /24 +4.0, <c>dns</c> /27 +7.160, <c>AzureBastionSubnet</c> /27 +7.192,
/// <c>GatewaySubnet</c> /27 +7.224, and six spare blocks. It is a convention, not an Azure rule.
/// </summary>
/// <remarks>Azure Bastion (Basic and Standard) needs a /26 or larger: give it a spare /26, not <see cref="Bastion"/>.</remarks>
public sealed record VNetAddressPlan(Ipv4Cidr VNet, Ipv4Cidr Aks, Ipv4Cidr Services, Ipv4Cidr Dns, Ipv4Cidr Bastion, Ipv4Cidr Gateway, IReadOnlyList<SpareBlock> Spare)
{
    /// <summary>The plan inside a /21.</summary>
    public static VNetAddressPlan For(string vnetPrefix)
    {
        var vnet = Ipv4Cidr.Parse(vnetPrefix);
        if (vnet.Prefix != 21)
            throw new ArgumentException($"The plan is for a /21: '{vnetPrefix}' is a /{vnet.Prefix}.", nameof(vnetPrefix));
        static uint At(int third, int fourth) => (uint)(third * 256 + fourth);
        SpareBlock Free(int third, int fourth, int prefix) =>
            new(string.Create(CultureInfo.InvariantCulture, $"spare-{third}.{fourth}/{prefix}"), vnet.Slice(At(third, fourth), prefix));
        return new VNetAddressPlan(vnet, vnet.Slice(0, 22), vnet.Slice(At(4, 0), 24), vnet.Slice(At(7, 160), 27), vnet.Slice(At(7, 192), 27), vnet.Slice(At(7, 224), 27),
            [Free(5, 0, 24), Free(6, 0, 25), Free(6, 128, 25), Free(7, 0, 26), Free(7, 64, 26), Free(7, 128, 27)]);
    }

    /// <summary>The address space of the network of an environment: <c>family.second.block.0/21</c>.</summary>
    /// <param name="environment"><c>dev</c>, <c>test</c>, <c>prod</c> or <c>stage</c> when <paramref name="block"/> is <c>auto</c> (blocks 0, 8, 16, 24).</param>
    /// <param name="family"><c>10</c> (second octet 0-255, default 15), <c>172</c> (16-31, default 16) or <c>192.168</c>.</param>
    /// <param name="second">Second octet; ignored for 192.168.</param>
    /// <param name="block">0, 8, 16, 24 or <c>auto</c>.</param>
    public static string PrefixFor(string? environment, string family = "10", int? second = null, string block = "auto")
    {
        var head = family switch
        {
            "10" => second is null or (>= 0 and <= 255) ? $"10.{second ?? 15}" : throw new ArgumentOutOfRangeException(nameof(second), "10.x: the second octet is 0-255."),
            "172" => second is null or (>= 16 and <= 31) ? $"172.{second ?? 16}" : throw new ArgumentOutOfRangeException(nameof(second), "172.x: the second octet is 16-31."),
            "192.168" => "192.168",
            _ => throw new ArgumentException($"Unknown address family '{family}': 10, 172 or 192.168.", nameof(family)),
        };
        if (block == "auto")
        {
            block = environment switch
            {
                "dev" => "0",
                "test" => "8",
                "prod" => "16",
                "stage" => "24",
                _ => throw new ArgumentException($"The environment '{environment}' has no default block: choose 0, 8, 16 or 24.", nameof(environment)),
            };
        }

        return block is "0" or "8" or "16" or "24" ? $"{head}.{block}.0/21" : throw new ArgumentException($"Unknown block '{block}': auto, 0, 8, 16 or 24.", nameof(block));
    }
}
