using System.Text.Json.Nodes;
using DotNetAzureHarness.Operations;
using DotNetAzureHarness.RestCore.Arm;
using DotNetAzureHarness.Rest;

namespace DotNetAzureHarness.Modules.Network;

/// <summary>Resource groups, virtual networks, virtual machines, Bastion and site-to-site VPN.</summary>
public sealed class NetworkModule : IHarnessModule
{
    private const string Networking = "Network";
    private const string Machines = "Virtual machine";
    private const string Access = "Access";
    private const string Vpn = "Site-to-site VPN";
    private const string Removal = "Remove";

    private static NameRule Rule(string kind, string template, int maxLength) => new(kind, template) { MaxLength = maxLength, RegionKey = "location" };

    private static readonly OperationParameter Group = new("resourceGroup", "Resource group") { Suggest = GroupsAsync, Naming = Rule("resourceGroup", "{project}{env}{region}", 90) };
    private static readonly OperationParameter Location = new("location", "Region") { Default = "westeurope", Suggest = LocationsAsync };
    private static readonly OperationParameter VNet = new("vnet", "Virtual network") { Suggest = (c, ct) => NamesAsync(c, "virtualNetworks", ct), SuggestDependsOn = ["resourceGroup"], Naming = Rule("virtualNetwork", "{project}vnet{env}{region}", 64) };
    private static readonly OperationParameter Subnet = new("subnet", "Subnet") { Suggest = SubnetsAsync, SuggestDependsOn = ["resourceGroup", "vnet"], Naming = Rule("subnet", "{project}snet{env}{region}", 80) };
    private static readonly OperationParameter Nic = new("nic", "Network interface") { Suggest = (c, ct) => NamesAsync(c, "networkInterfaces", ct), SuggestDependsOn = ["resourceGroup"], Naming = Rule("networkInterface", "{project}nic{env}{region}", 80) };
    private static readonly OperationParameter PublicIp = new("publicIp", "Public IP") { Suggest = (c, ct) => NamesAsync(c, "publicIPAddresses", ct), SuggestDependsOn = ["resourceGroup"], Naming = Rule("publicIp", "{project}pip{env}{region}", 80) };
    private static readonly OperationParameter Vm = new("vm", "Virtual machine") { Naming = Rule("virtualMachine", "{project}vm{env}{region}", 64) };
    private static readonly OperationParameter Bastion = new("bastion", "Bastion") { Naming = Rule("bastion", "{project}bas{env}{region}", 80) };
    private static readonly OperationParameter Gateway = new("gateway", "VPN gateway") { Suggest = (c, ct) => NamesAsync(c, "virtualNetworkGateways", ct), SuggestDependsOn = ["resourceGroup"], Naming = Rule("vpnGateway", "{project}vgw{env}{region}", 80) };
    private static readonly OperationParameter LocalGateway = new("localGateway", "Local network gateway") { Naming = Rule("localNetworkGateway", "{project}lgw{env}{region}", 80) };
    private static readonly OperationParameter Connection = new("connection", "Connection") { Naming = Rule("vpnConnection", "{project}cn{env}{region}", 80) };

    /// <inheritdoc />
    public string Id => "network";

    /// <inheritdoc />
    public string Title => "Network and virtual machines";

    /// <inheritdoc />
    public IReadOnlyList<HarnessOperation> Operations { get; } =
    [
        new()
        {
            Id = "network.group", Group = Networking, Title = "Resource group",
            Description = "Creates the resource group when it is missing.",
            Parameters = [Group, Location],
            RunAsync = async (c, ct) =>
            {
                var group = await new ResourceGroups(c.Arm, c.SubscriptionId).EnsureAsync(c["resourceGroup"], c["location"], ct: ct);
                return $"Resource group {c["resourceGroup"]} is in {group["location"]}.";
            },
        },
        new()
        {
            Id = "network.resources", Group = Networking, Title = "List resources",
            Description = "Shows what the resource group contains.",
            Parameters = [Group],
            RunAsync = async (c, ct) =>
            {
                var count = 0;
                await foreach (var r in new ResourceGroups(c.Arm, c.SubscriptionId).ListResourcesAsync(c["resourceGroup"], ct))
                {
                    c.Log($"{r["name"]}  ({r["type"]}, {r["location"]})");
                    count++;
                }

                return $"{count} resources.";
            },
        },
        new()
        {
            Id = "network.vnet", Group = Networking, Title = "Virtual network",
            Description = "Creates the virtual network when it is missing. An existing one is not changed.",
            Parameters = [Group, Location, VNet, new("vnetPrefix", "Address space") { Default = "10.15.0.0/21" }],
            RunAsync = async (c, ct) =>
            {
                await VirtualNetworks(c).EnsureAsync(c["vnet"], c["location"], c["vnetPrefix"], ct: ct);
                return $"Virtual network {c["vnet"]} is ready.";
            },
        },
        new()
        {
            Id = "network.subnet", Group = Networking, Title = "Subnet",
            Description = "Creates the subnet when needed. One with the same name or addresses is reused; overlapping addresses are refused.",
            Parameters = [Group, VNet, Subnet, new("subnetPrefix", "Subnet addresses") { Default = "10.15.4.0/24" }],
            RunAsync = async (c, ct) =>
            {
                var id = await VirtualNetworks(c).EnsureSubnetAsync(c["vnet"], c["subnet"], c["subnetPrefix"], ct);
                return $"Subnet {ResourceId.Parse(id).Name} is ready.";
            },
        },
        new()
        {
            Id = "network.vm", Group = Machines, Title = "Create virtual machine",
            Description = "Creates the network interface and the virtual machine when they are missing.",
            Confirmation = "A virtual machine is billed while it runs.",
            Parameters =
            [
                Group, Location, VNet, Subnet, Nic, Vm,
                new("adminUser", "Administrator name") { Default = "azureuser" },
                new("adminPassword", "Administrator password") { Kind = ParameterKind.Secret },
                new("image", "Image") { Default = "MicrosoftWindowsServer:WindowsServer:2025-datacenter-azure-edition:latest", Help = "publisher:offer:sku:version" },
                new("size", "Size") { Default = "Standard_B2ats_v2" },
                new("computerName", "Computer name") { Required = false, Help = "Windows allows 15 characters; empty uses the machine name." },
            ],
            RunAsync = async (c, ct) =>
            {
                var subnet = await SubnetIdAsync(c, c["subnet"], ct);
                var nic = await Interfaces(c).EnsureAsync(c["nic"], c["location"], subnet, ct: ct);
                c.Log($"Network interface {c["nic"]}: {NetworkInterfaces.PrivateAddress(nic)}");
                await Machine(c).EnsureAsync(new VirtualMachineSpec
                {
                    Name = c["vm"], Location = c["location"], NetworkInterfaceId = nic["id"]!.GetValue<string>(),
                    AdminUsername = c["adminUser"], AdminPassword = c["adminPassword"], Image = c["image"], Size = c["size"],
                    ComputerName = c.Optional("computerName"),
                }, ct);
                return $"Virtual machine {c["vm"]} is ready, private address {NetworkInterfaces.PrivateAddress(nic)}.";
            },
        },
        new()
        {
            Id = "network.vm-state", Group = Machines, Title = "Power state",
            Description = "Says whether the virtual machine is running.",
            Parameters = [Group, Vm],
            RunAsync = async (c, ct) => $"{c["vm"]}: {await Machine(c).PowerStateAsync(c["vm"], ct) ?? "no power state (missing machine?)"}",
        },
        new()
        {
            Id = "network.public-ip", Group = Access, Title = "Public IP",
            Description = "Creates a static Standard public IP when it is missing.",
            Parameters = [Group, Location, PublicIp, new("zones", "Zone redundant") { Kind = ParameterKind.Choice, Choices = ["no", "yes"], Default = "no" }],
            RunAsync = async (c, ct) =>
            {
                var ip = await PublicIps(c).EnsureAsync(c["publicIp"], c["location"], c["zones"] == "yes", ct: ct);
                return $"Public IP {c["publicIp"]}: {PublicIpAddresses.Address(ip) ?? "address not assigned yet"}.";
            },
        },
        new()
        {
            Id = "network.attach-ip", Group = Access, Title = "Attach public IP",
            Description = "Attaches the public IP to the network interface. No port opens without a network security group.",
            Parameters = [Group, Nic, PublicIp],
            RunAsync = async (c, ct) =>
                await Interfaces(c).AttachPublicIpAsync(c["nic"], ResourceIdOf(c, "publicIPAddresses", c["publicIp"]), ct) ? "Attached." : "It was already attached.",
        },
        new()
        {
            Id = "network.bastion", Group = Access, Title = "Bastion (Developer)",
            Description = "Creates a Developer Bastion: no public address, used from the portal, only in some regions.",
            Parameters = [Group, Location, VNet, Bastion],
            RunAsync = async (c, ct) =>
            {
                await Bastions(c).EnsureDeveloperAsync(c["bastion"], c["location"], ResourceIdOf(c, "virtualNetworks", c["vnet"]), ct: ct);
                return $"Bastion {c["bastion"]} is ready.";
            },
        },
        new()
        {
            Id = "network.vpn-gateway", Group = Vpn, Title = "VPN gateway",
            Description = "Creates GatewaySubnet, a zone redundant public IP and the gateway. It takes 30 to 45 minutes.",
            Confirmation = "A VPN gateway is billed every hour until you delete it.",
            Parameters =
            [
                Group, Location, VNet, Gateway, PublicIp,
                new("gatewayPrefix", "GatewaySubnet addresses") { Default = "10.15.7.224/27" },
                new("vpnSku", "SKU") { Kind = ParameterKind.Choice, Choices = ["VpnGw1AZ", "VpnGw2AZ"], Default = "VpnGw1AZ" },
            ],
            RunAsync = async (c, ct) =>
            {
                var subnet = await VirtualNetworks(c).EnsureSubnetAsync(c["vnet"], "GatewaySubnet", c["gatewayPrefix"], ct);
                var ip = await PublicIps(c).EnsureAsync(c["publicIp"], c["location"], zoneRedundant: true, ct: ct);
                c.Log("Creating the gateway: this takes 30 to 45 minutes.");
                await Vpns(c).EnsureAsync(c["gateway"], c["location"], subnet, ip["id"]!.GetValue<string>(), c["vpnSku"], ct: ct);
                return $"VPN gateway {c["gateway"]} is ready.";
            },
        },
        new()
        {
            Id = "network.vpn-connection", Group = Vpn, Title = "Connect a remote site",
            Description = "Describes the remote gateway and creates the IPsec connection.",
            Parameters =
            [
                Group, Location, Gateway, LocalGateway, Connection,
                new("remoteIp", "Remote public address"),
                new("remotePrefixes", "Remote networks") { Help = "Comma separated, for example 192.168.1.0/24" },
                new("sharedKey", "Shared key") { Kind = ParameterKind.Secret },
            ],
            RunAsync = async (c, ct) =>
            {
                var vpn = Vpns(c);
                var local = await vpn.EnsureLocalGatewayAsync(c["localGateway"], c["location"], c["remoteIp"],
                    c["remotePrefixes"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), ct: ct);
                await vpn.EnsureConnectionAsync(c["connection"], c["location"], ResourceIdOf(c, "virtualNetworkGateways", c["gateway"]),
                    local["id"]!.GetValue<string>(), c["sharedKey"], ct: ct);
                return $"Connection {c["connection"]} is created. It shows Connected only when the remote side answers.";
            },
        },
        Remove("network.delete-connection", "Connection", [Group, Connection], "connection", (c, ct) => Vpns(c).DeleteConnectionAsync(c["connection"], ct)),
        Remove("network.delete-local-gateway", "Local network gateway", [Group, LocalGateway], "localGateway", (c, ct) => Vpns(c).DeleteLocalGatewayAsync(c["localGateway"], ct)),
        Remove("network.delete-vpn-gateway", "VPN gateway", [Group, Gateway], "gateway", (c, ct) => Vpns(c).DeleteAsync(c["gateway"], ct)),
        Remove("network.delete-bastion", "Bastion", [Group, Bastion], "bastion", (c, ct) => Bastions(c).DeleteAsync(c["bastion"], ct)),
        Remove("network.delete-vm", "Virtual machine", [Group, Vm], "vm", (c, ct) => Machine(c).DeleteAsync(c["vm"], ct)),
        Remove("network.delete-nic", "Network interface", [Group, Nic], "nic", (c, ct) => Interfaces(c).DeleteAsync(c["nic"], ct)),
        Remove("network.delete-public-ip", "Public IP", [Group, PublicIp], "publicIp", (c, ct) => PublicIps(c).DeleteAsync(c["publicIp"], ct)),
        Remove("network.delete-vnet", "Virtual network", [Group, VNet], "vnet", (c, ct) => VirtualNetworks(c).DeleteAsync(c["vnet"], ct)),
    ];

    private static HarnessOperation Remove(string id, string what, OperationParameter[] parameters, string key,
        Func<OperationContext, CancellationToken, Task<bool>> delete) => new()
    {
        Id = id, Group = Removal, Title = "Delete: " + what,
        Description = "Deletes the resource named below and waits.",
        Confirmation = "The resource is deleted and cannot be recovered.",
        Parameters = parameters,
        RunAsync = async (c, ct) => await delete(c, ct) ? $"{c[key]} deleted." : $"{c[key]} did not exist.",
    };

    private static VirtualNetworks VirtualNetworks(OperationContext c) => new(c.Arm, c.SubscriptionId, c["resourceGroup"]);
    private static NetworkInterfaces Interfaces(OperationContext c) => new(c.Arm, c.SubscriptionId, c["resourceGroup"]);
    private static PublicIpAddresses PublicIps(OperationContext c) => new(c.Arm, c.SubscriptionId, c["resourceGroup"]);
    private static VirtualMachines Machine(OperationContext c) => new(c.Arm, c.SubscriptionId, c["resourceGroup"]);
    private static Bastions Bastions(OperationContext c) => new(c.Arm, c.SubscriptionId, c["resourceGroup"]);
    private static VpnGateways Vpns(OperationContext c) => new(c.Arm, c.SubscriptionId, c["resourceGroup"]);

    private static string ResourceIdOf(OperationContext c, string type, string name) =>
        ResourceId.Create(c.SubscriptionId, c["resourceGroup"], "Microsoft.Network", type, name).ToString();

    private static async Task<string> SubnetIdAsync(OperationContext c, string subnet, CancellationToken ct)
    {
        await foreach (var s in VirtualNetworks(c).ListSubnetsAsync(c["vnet"], ct))
        {
            if (string.Equals(s["name"]!.GetValue<string>(), subnet, StringComparison.OrdinalIgnoreCase))
                return s["id"]!.GetValue<string>();
        }

        throw new InvalidOperationException($"The network {c["vnet"]} has no subnet '{subnet}': create it first.");
    }

    private static Task<IReadOnlyList<string>> GroupsAsync(OperationContext c, CancellationToken ct) =>
        ReadNamesAsync(c.Arm.ListAsync($"/subscriptions/{c.SubscriptionId}/resourcegroups", ApiVersions.ResourceGroups, ct));

    private static Task<IReadOnlyList<string>> LocationsAsync(OperationContext c, CancellationToken ct) =>
        ReadNamesAsync(c.Arm.ListAsync($"/subscriptions/{c.SubscriptionId}/locations", "2022-12-01", ct));

    private static Task<IReadOnlyList<string>> NamesAsync(OperationContext c, string type, CancellationToken ct) =>
        c.Optional("resourceGroup") is not { } group
            ? Task.FromResult<IReadOnlyList<string>>([])
            : ReadNamesAsync(c.Arm.ListAsync($"{ResourceId.Group(c.SubscriptionId, group)}/providers/Microsoft.Network/{type}", ApiVersions.Network, ct));

    private static Task<IReadOnlyList<string>> SubnetsAsync(OperationContext c, CancellationToken ct) =>
        c.Optional("resourceGroup") is null || c.Optional("vnet") is not { } vnet
            ? Task.FromResult<IReadOnlyList<string>>([])
            : ReadNamesAsync(VirtualNetworks(c).ListSubnetsAsync(vnet, ct));

    private static async Task<IReadOnlyList<string>> ReadNamesAsync(IAsyncEnumerable<JsonNode> items)
    {
        var names = new List<string>();
        await foreach (var item in items)
            names.Add(item["name"]!.GetValue<string>());
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }
}
