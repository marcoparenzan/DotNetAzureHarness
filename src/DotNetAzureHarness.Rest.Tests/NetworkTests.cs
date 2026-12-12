using System.Net;
using System.Text.Json.Nodes;

namespace DotNetAzureHarness.Rest.Tests;

public class AddressPlanTests
{
    [Theory]
    [InlineData("10.15.0.0/21", "10.15.0.0/22", "10.15.4.0/24", "10.15.7.160/27", "10.15.7.192/27", "10.15.7.224/27", "10.15.5.0/24 10.15.6.0/25 10.15.6.128/25 10.15.7.0/26 10.15.7.64/26 10.15.7.128/27")]
    [InlineData("10.15.8.0/21", "10.15.8.0/22", "10.15.12.0/24", "10.15.15.160/27", "10.15.15.192/27", "10.15.15.224/27", "10.15.13.0/24 10.15.14.0/25 10.15.14.128/25 10.15.15.0/26 10.15.15.64/26 10.15.15.128/27")]
    [InlineData("10.15.16.0/21", "10.15.16.0/22", "10.15.20.0/24", "10.15.23.160/27", "10.15.23.192/27", "10.15.23.224/27", "10.15.21.0/24 10.15.22.0/25 10.15.22.128/25 10.15.23.0/26 10.15.23.64/26 10.15.23.128/27")]
    [InlineData("10.15.24.0/21", "10.15.24.0/22", "10.15.28.0/24", "10.15.31.160/27", "10.15.31.192/27", "10.15.31.224/27", "10.15.29.0/24 10.15.30.0/25 10.15.30.128/25 10.15.31.0/26 10.15.31.64/26 10.15.31.128/27")]
    public void Block_plan_is_the_same_in_every_environment(string vnet, string aks, string services, string dns, string bastion, string gateway, string spare)
    {
        var plan = VNetAddressPlan.For(vnet);
        Assert.Equal(aks, plan.Aks.ToString());
        Assert.Equal(services, plan.Services.ToString());
        Assert.Equal(dns, plan.Dns.ToString());
        Assert.Equal(bastion, plan.Bastion.ToString());
        Assert.Equal(gateway, plan.Gateway.ToString());
        Assert.Equal(spare, string.Join(' ', plan.Spare.Select(s => s.Cidr)));
        Assert.Equal("spare-5.0/24 spare-6.0/25 spare-6.128/25 spare-7.0/26 spare-7.64/26 spare-7.128/27", string.Join(' ', plan.Spare.Select(s => s.Name)));
    }

    [Theory]
    [InlineData("dev", "10", null, "auto", "10.15.0.0/21")]
    [InlineData("test", "10", null, "auto", "10.15.8.0/21")]
    [InlineData("prod", "10", null, "auto", "10.15.16.0/21")]
    [InlineData("stage", "10", null, "auto", "10.15.24.0/21")]
    [InlineData("none", "10", null, "24", "10.15.24.0/21")]
    [InlineData("dev", "10", 200, "8", "10.200.8.0/21")]
    [InlineData("dev", "172", null, "8", "172.16.8.0/21")]
    [InlineData("dev", "172", 20, "0", "172.20.0.0/21")]
    [InlineData("dev", "192.168", null, "16", "192.168.16.0/21")]
    public void Prefix_follows_family_second_octet_and_block(string environment, string family, int? second, string block, string expected) =>
        Assert.Equal(expected, VNetAddressPlan.PrefixFor(environment, family, second, block));

    [Theory]
    [InlineData("none", "10", null, "auto")]
    [InlineData("custom", "10", null, "auto")]
    [InlineData("dev", "10", null, "5")]
    [InlineData("dev", "172", 40, "0")]
    [InlineData("dev", "172", 10, "0")]
    [InlineData("dev", "11", null, "0")]
    public void Invalid_choices_are_rejected(string environment, string family, int? second, string block) =>
        Assert.ThrowsAny<ArgumentException>(() => VNetAddressPlan.PrefixFor(environment, family, second, block));

    [Fact]
    public void Every_family_and_block_gives_subnets_that_do_not_overlap()
    {
        foreach (var (family, second) in new (string, int?)[] { ("10", 15), ("10", 0), ("172", 16), ("172", 31), ("192.168", null) })
        foreach (var block in new[] { "0", "8", "16", "24" })
        {
            var plan = VNetAddressPlan.For(VNetAddressPlan.PrefixFor("dev", family, second, block));
            var ranges = new[] { plan.Aks, plan.Services, plan.Dns, plan.Bastion, plan.Gateway }.Concat(plan.Spare.Select(s => s.Cidr)).ToList();
            Assert.All(ranges, r => Assert.True(plan.VNet.Contains(r)));
            for (var i = 0; i < ranges.Count; i++)
            for (var j = i + 1; j < ranges.Count; j++)
                Assert.False(ranges[i].Overlaps(ranges[j]), $"{ranges[i]} / {ranges[j]}");
        }
    }

    [Theory]
    [InlineData("10.0.0.1/24")]
    [InlineData("10.0.0.0/33")]
    [InlineData("10.0/16")]
    [InlineData("10.0.0.0")]
    public void A_cidr_must_start_at_its_network_address(string text) => Assert.Throws<FormatException>(() => Ipv4Cidr.Parse(text));
}

public class NetworkOperationTests
{
    private const string Subnets = """
        {"value":[
          {"name":"dns","id":"/id/dns","properties":{"addressPrefix":"10.15.7.160/27"}},
          {"name":"services","id":"/id/services","properties":{"addressPrefix":"10.15.4.0/24","ipConfigurations":[{"id":"x"}]}},
          {"name":"aks","id":"/id/aks","properties":{"addressPrefix":"10.15.0.0/22"}}
        ]}
        """;

    [Fact]
    public async Task Subnet_is_reused_by_name_or_addresses_and_overlap_is_refused()
    {
        var (arm, h) = Make.Arm();
        var networks = new VirtualNetworks(arm, Make.Sub, Make.Rg);
        h.Enqueue(HttpStatusCode.OK, Subnets).Enqueue(HttpStatusCode.OK, Subnets).Enqueue(HttpStatusCode.OK, Subnets)
            .Enqueue(HttpStatusCode.OK, Subnets).Enqueue(HttpStatusCode.Created, """{"id":"/id/new"}""");

        Assert.Equal("/id/services", await networks.EnsureSubnetAsync("v", "services", "10.15.4.0/24"));
        Assert.Equal("/id/services", await networks.EnsureSubnetAsync("v", "other-name", "10.15.4.0/24"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => networks.EnsureSubnetAsync("v", "x", "10.15.4.128/25"));
        Assert.Equal("/id/new", await networks.EnsureSubnetAsync("v", "free", "10.15.5.0/24"));
        Assert.Equal(HttpMethod.Put, h.Requests[^1].Method);
        Assert.Contains("/virtualNetworks/v/subnets/free?api-version=2024-05-01", h.Requests[^1].Uri.ToString());
    }

    [Fact]
    public async Task Only_empty_candidate_subnets_are_deleted()
    {
        var (arm, h) = Make.Arm();
        h.Enqueue(HttpStatusCode.OK, Subnets).Enqueue(HttpStatusCode.NoContent);

        var removed = await new VirtualNetworks(arm, Make.Sub, Make.Rg).DeleteUnusedSubnetsAsync("v", ["aks", "services", "GatewaySubnet"]);

        Assert.Equal(["aks"], removed);
        Assert.Equal(2, h.Requests.Count);
        Assert.Equal(HttpMethod.Delete, h.Requests[1].Method);
    }

    [Fact]
    public async Task Public_ip_is_attached_once_and_another_one_is_refused()
    {
        var (arm, h) = Make.Arm();
        var interfaces = new NetworkInterfaces(arm, Make.Sub, Make.Rg);
        const string free = """{"location":"uksouth","properties":{"ipConfigurations":[{"name":"ipconfig1","properties":{}}]}}""";
        const string taken = """{"properties":{"ipConfigurations":[{"properties":{"publicIPAddress":{"id":"/ip/a"}}}]}}""";
        h.Enqueue(HttpStatusCode.OK, free).Enqueue(HttpStatusCode.OK, "{}").Enqueue(HttpStatusCode.OK, taken).Enqueue(HttpStatusCode.OK, taken);

        Assert.True(await interfaces.AttachPublicIpAsync("nic", "/ip/a"));
        Assert.Contains("\"publicIPAddress\":{\"id\":\"/ip/a\"}", h.Requests[1].Body);
        Assert.False(await interfaces.AttachPublicIpAsync("nic", "/ip/a"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => interfaces.AttachPublicIpAsync("nic", "/ip/b"));
    }

    [Fact]
    public async Task Vm_body_has_the_image_parts_and_its_disk_goes_with_it()
    {
        var (arm, h) = Make.Arm();
        h.Enqueue(HttpStatusCode.NotFound).Enqueue(HttpStatusCode.Created, "{}");
        var spec = new VirtualMachineSpec { Name = "vm1", Location = "uksouth", NetworkInterfaceId = "/nic", AdminUsername = "admin1", AdminPassword = "Not-a-real-1!" };

        await new VirtualMachines(arm, Make.Sub, Make.Rg).EnsureAsync(spec);

        var body = JsonNode.Parse(h.Requests[1].Body!)!["properties"]!;
        Assert.Equal("2025-datacenter-azure-edition", body["storageProfile"]!["imageReference"]!["sku"]!.GetValue<string>());
        Assert.Equal("Delete", body["storageProfile"]!["osDisk"]!["deleteOption"]!.GetValue<string>());
        Assert.Equal("vm1", body["osProfile"]!["computerName"]!.GetValue<string>());
        Assert.DoesNotContain("Not-a-real-1!", DotNetAzureHarness.RestCore.Http.Redactor.Default.Body(h.Requests[1].Body));
    }

    [Fact]
    public async Task Vm_refuses_a_long_windows_computer_name_and_a_bad_image()
    {
        var (arm, _) = Make.Arm();
        var machines = new VirtualMachines(arm, Make.Sub, Make.Rg);
        var spec = new VirtualMachineSpec { Name = "a-very-long-machine-name", Location = "uksouth", NetworkInterfaceId = "/nic", AdminUsername = "admin1", AdminPassword = "x" };

        await Assert.ThrowsAsync<ArgumentException>(() => machines.EnsureAsync(spec));
        await Assert.ThrowsAsync<ArgumentException>(() => machines.EnsureAsync(spec with { Name = "vm1", Image = "Ubuntu2204" }));
    }
}
