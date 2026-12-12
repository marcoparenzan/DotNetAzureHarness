using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;

namespace DotNetAzureHarness.Rest;

/// <summary>What a new virtual machine is made of.</summary>
public sealed record VirtualMachineSpec
{
    /// <summary>Resource name (up to 64 characters).</summary>
    public required string Name { get; init; }

    /// <summary>Region.</summary>
    public required string Location { get; init; }

    /// <summary>The network interface.</summary>
    public required string NetworkInterfaceId { get; init; }

    /// <summary>Administrator user name.</summary>
    public required string AdminUsername { get; init; }

    /// <summary>Administrator password. Sent to Azure, never logged.</summary>
    public required string AdminPassword { get; init; }

    /// <summary>Image as <c>publisher:offer:sku:version</c>.</summary>
    public string Image { get; init; } = "MicrosoftWindowsServer:WindowsServer:2025-datacenter-azure-edition:latest";

    /// <summary>Size.</summary>
    public string Size { get; init; } = "Standard_B2ats_v2";

    /// <summary>Name inside the operating system; default <see cref="Name"/>. Windows allows 15 characters.</summary>
    public string? ComputerName { get; init; }

    /// <summary>Secure boot and vTPM; needs a generation 2 image.</summary>
    public bool TrustedLaunch { get; init; } = true;

    /// <summary>Type of the operating system disk.</summary>
    public string OsDiskType { get; init; } = "StandardSSD_LRS";

    /// <summary>Tags.</summary>
    public IReadOnlyDictionary<string, string>? Tags { get; init; }
}

/// <summary>Virtual machines (<c>Microsoft.Compute/virtualMachines</c>).</summary>
public sealed class VirtualMachines(ArmClient arm, string subscriptionId, string resourceGroup)
{
    private readonly ArmScope scope = new(arm, subscriptionId, resourceGroup);

    private string Path(string name) => scope.Path("Microsoft.Compute", "virtualMachines", name);

    /// <summary>The machine, or null.</summary>
    public Task<JsonNode?> GetAsync(string name, CancellationToken ct = default) => arm.GetOrNullAsync(Path(name), ApiVersions.Compute, ct);

    /// <summary>Creates the machine when missing and waits. The operating system disk is deleted together with the machine.</summary>
    public Task<JsonNode> EnsureAsync(VirtualMachineSpec spec, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var image = spec.Image.Split(':');
        if (image.Length != 4 || image.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException($"The image '{spec.Image}' is not publisher:offer:sku:version.", nameof(spec));
        var computerName = string.IsNullOrWhiteSpace(spec.ComputerName) ? spec.Name : spec.ComputerName;
        if (image[0].Contains("Windows", StringComparison.OrdinalIgnoreCase) && computerName.Length > 15)
            throw new ArgumentException($"The computer name '{computerName}' has {computerName.Length} characters: Windows allows 15. Set ComputerName.", nameof(spec));
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.AdminPassword);

        return scope.EnsureAsync(Path(spec.Name), ApiVersions.Compute, () =>
        {
            var properties = new JsonObject
            {
                ["hardwareProfile"] = new JsonObject { ["vmSize"] = spec.Size },
                ["storageProfile"] = new JsonObject
                {
                    ["imageReference"] = new JsonObject { ["publisher"] = image[0], ["offer"] = image[1], ["sku"] = image[2], ["version"] = image[3] },
                    ["osDisk"] = new JsonObject
                    {
                        ["createOption"] = "FromImage",
                        ["deleteOption"] = "Delete",
                        ["managedDisk"] = new JsonObject { ["storageAccountType"] = spec.OsDiskType },
                    },
                },
                ["osProfile"] = new JsonObject { ["computerName"] = computerName, ["adminUsername"] = spec.AdminUsername, ["adminPassword"] = spec.AdminPassword },
                ["networkProfile"] = new JsonObject
                {
                    ["networkInterfaces"] = new JsonArray(new JsonObject { ["id"] = spec.NetworkInterfaceId, ["properties"] = new JsonObject { ["primary"] = true } }),
                },
            };
            if (spec.TrustedLaunch)
            {
                properties["securityProfile"] = new JsonObject
                {
                    ["securityType"] = "TrustedLaunch",
                    ["uefiSettings"] = new JsonObject { ["secureBootEnabled"] = true, ["vTpmEnabled"] = true },
                };
            }

            return ArmScope.Resource(spec.Location, spec.Tags, properties);
        }, ct);
    }

    /// <summary>The power state, for example <c>running</c> or <c>deallocated</c>; null when the machine does not report one.</summary>
    public async Task<string?> PowerStateAsync(string name, CancellationToken ct = default)
    {
        var view = await arm.GetOrNullAsync(Path(name) + "/instanceView", ApiVersions.Compute, ct).ConfigureAwait(false);
        return view?["statuses"]?.AsArray().Select(s => s?["code"]?.GetValue<string>())
            .FirstOrDefault(c => c?.StartsWith("PowerState/", StringComparison.Ordinal) == true)?["PowerState/".Length..];
    }

    /// <summary>Deletes the machine and waits. False when it did not exist.</summary>
    public Task<bool> DeleteAsync(string name, CancellationToken ct = default) => arm.DeleteAsync(Path(name), ApiVersions.Compute, ct);
}
