# DotNetAzureHarness.Rest

General Azure Resource Manager operations over `DotNetAzureHarness.RestCore`: no SDK, no CLI. Every class takes an `ArmClient`,
the subscription id and (except `ResourceGroups` and `RoleAssignments`) a resource group. Bodies and results are `JsonNode`.

`Ensure*` reads first and creates only when missing: an existing resource is returned unchanged, never overwritten.

```csharp
var arm = new ArmClient(new RestClient(), new AzureCliTokenProvider().WithCache());
var networks = new VirtualNetworks(arm, subscriptionId, "rg-lab");
var plan = VNetAddressPlan.For(VNetAddressPlan.PrefixFor("dev"));          // 10.15.0.0/21
await networks.EnsureAsync("lab-vnet", "uksouth", plan.VNet.ToString());
var subnet = await networks.EnsureSubnetAsync("lab-vnet", "services", plan.Services.ToString());
```

Full examples: [samples](../samples/README.md).

## Operations

| Class | Operations | REST (under the resource group, unless shown) | api-version |
|---|---|---|---|
| `ResourceGroups` | Get, Ensure, Delete, ListResources, ProviderState, RegisterProvider | `/subscriptions/{sub}/resourcegroups/{rg}`, `/providers/{ns}` | `2021-04-01` |
| `RoleAssignments` | Ensure (a rerun gets the same assignment name, so nothing is added) | `{scope}/providers/Microsoft.Authorization/roleAssignments/{guid}` | `2022-04-01` |
| `VirtualNetworks` | Get, Ensure, Delete, ListSubnets, EnsureSubnet (reuse by name or addresses, overlap refused), DeleteUnusedSubnets | `…/Microsoft.Network/virtualNetworks/{v}[/subnets/{s}]` | `2024-05-01` |
| `PublicIpAddresses` | Get, Ensure (Standard, static, optional zones), Delete | `…/publicIPAddresses/{n}` | `2024-05-01` |
| `NetworkInterfaces` | Get, Ensure, AttachPublicIp, Delete | `…/networkInterfaces/{n}` | `2024-05-01` |
| `Bastions` | Get, EnsureDeveloper, Ensure (Basic, Standard), Delete | `…/bastionHosts/{n}` | `2024-05-01` |
| `VpnGateways` | Get, Ensure, EnsureLocalGateway, EnsureConnection, and their deletes | `…/virtualNetworkGateways`, `…/localNetworkGateways`, `…/connections` | `2024-05-01` |
| `VirtualMachines` | Get, Ensure, PowerState, Delete (the OS disk goes with the VM) | `…/Microsoft.Compute/virtualMachines/{n}` | `2024-07-01` |

`Ipv4Cidr` and `VNetAddressPlan` are local helpers: the plan splits a /21 into `aks`, `services`, `dns`, Bastion, gateway and
spare blocks. It is a convention, not an Azure rule.

## Things to know

- A VPN gateway takes 30 to 45 minutes: set `new LroOptions { Timeout = TimeSpan.FromMinutes(60) }` on the `ArmClient`.
- Azure Bastion Basic and Standard need a /26 or larger; the plan's own Bastion block is a /27. Give them a spare /26.
- A Standard public IP is closed until a network security group opens a port. This library does not manage security groups yet.
- Passwords and shared keys are sent in the request body; the RestCore redactor masks them in logs and recordings.

## Verified

| What | Result |
|---|---|
| Offline tests (address plan, subnet reuse and overlap, unused subnet removal, public IP attach, VM body, role assignments, resource groups) | 32 passed |
| Live, 2026-12-12: network, subnets, private Windows Server 2025 VM, public IP, Developer Bastion, unused subnet removal (`samples/01-network-vm.ipynb`) | passed |
| Live, 2026-12-12: VPN gateway `VpnGw1AZ`, local gateway, IPsec connection (`samples/02-vpn.ipynb`). No real peer, so the connection never reached `Connected` | created |
| Basic and Standard Bastion | **not run** |
