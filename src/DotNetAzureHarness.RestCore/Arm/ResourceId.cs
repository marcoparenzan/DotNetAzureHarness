using System.Text;

namespace DotNetAzureHarness.RestCore.Arm;

/// <summary>
/// An ARM resource id: <c>/subscriptions/{s}[/resourceGroups/{rg}][/providers/{namespace}/{type}/{name}[/{childType}/{childName}]*]</c>.
/// Keywords are matched case-insensitively; names keep their case.
/// </summary>
public sealed class ResourceId : IEquatable<ResourceId>
{
    private readonly (string Type, string Name)[] segments;

    private ResourceId(string subscriptionId, string? resourceGroup, string? providerNamespace, (string Type, string Name)[] segments)
    {
        SubscriptionId = subscriptionId;
        ResourceGroup = resourceGroup;
        ProviderNamespace = providerNamespace;
        this.segments = segments;
    }

    /// <summary>The subscription id.</summary>
    public string SubscriptionId { get; }

    /// <summary>The resource group, or null for a subscription-level id.</summary>
    public string? ResourceGroup { get; }

    /// <summary>The provider namespace, for example <c>Microsoft.Devices</c>; null for a subscription or resource group id.</summary>
    public string? ProviderNamespace { get; }

    /// <summary>The full type, for example <c>Microsoft.DeviceRegistry/namespaces/registryDevices</c>.</summary>
    public string? ResourceType => ProviderNamespace is null ? null : ProviderNamespace + "/" + string.Join('/', segments.Select(s => s.Type));

    /// <summary>The last name, for example the device name; the resource group or subscription for those ids.</summary>
    public string Name => segments.Length > 0 ? segments[^1].Name : ResourceGroup ?? SubscriptionId;

    /// <summary>The type/name pairs after the provider namespace.</summary>
    public IReadOnlyList<(string Type, string Name)> Segments => segments;

    /// <summary>The parent resource (or the resource group, or the subscription); null for a subscription id.</summary>
    public ResourceId? Parent => segments.Length > 1
        ? new ResourceId(SubscriptionId, ResourceGroup, ProviderNamespace, segments[..^1])
        : segments.Length == 1
            ? new ResourceId(SubscriptionId, ResourceGroup, null, [])
            : ResourceGroup is not null ? new ResourceId(SubscriptionId, null, null, []) : null;

    /// <summary>A subscription id.</summary>
    public static ResourceId Subscription(string subscriptionId) => new(Check(subscriptionId, nameof(subscriptionId)), null, null, []);

    /// <summary>A resource group id.</summary>
    public static ResourceId Group(string subscriptionId, string resourceGroup) =>
        new(Check(subscriptionId, nameof(subscriptionId)), Check(resourceGroup, nameof(resourceGroup)), null, []);

    /// <summary>A top-level resource in a resource group, for example <c>Create(sub, rg, "Microsoft.Devices", "IotHubs", "hub1")</c>.</summary>
    public static ResourceId Create(string subscriptionId, string resourceGroup, string providerNamespace, string type, string name) =>
        new(Check(subscriptionId, nameof(subscriptionId)), Check(resourceGroup, nameof(resourceGroup)), Check(providerNamespace, nameof(providerNamespace)),
            [(Check(type, nameof(type)), Check(name, nameof(name)))]);

    /// <summary>A child of this resource, for example <c>ns.Child("registryDevices", "robot-01")</c>.</summary>
    public ResourceId Child(string type, string name)
    {
        if (ProviderNamespace is null)
            throw new InvalidOperationException("Only a provider resource can have children; use Create for a top-level resource.");
        return new ResourceId(SubscriptionId, ResourceGroup, ProviderNamespace, [.. segments, (Check(type, nameof(type)), Check(name, nameof(name)))]);
    }

    /// <summary>Parses an id; throws <see cref="FormatException"/> when it is not one.</summary>
    public static ResourceId Parse(string id) =>
        TryParse(id, out var result) ? result : throw new FormatException($"'{id}' is not an ARM resource id.");

    /// <summary>Parses an id.</summary>
    public static bool TryParse(string? id, out ResourceId result)
    {
        result = null!;
        if (string.IsNullOrWhiteSpace(id))
            return false;
        var parts = id.Trim().Trim('/').Split('/');
        if (parts.Length < 2 || !parts[0].Equals("subscriptions", StringComparison.OrdinalIgnoreCase) || parts.Any(string.IsNullOrEmpty))
            return false;
        var subscription = parts[1];
        var i = 2;
        string? group = null;
        if (i + 1 < parts.Length && parts[i].Equals("resourceGroups", StringComparison.OrdinalIgnoreCase))
        {
            group = parts[i + 1];
            i += 2;
        }

        if (i == parts.Length)
        {
            result = new ResourceId(subscription, group, null, []);
            return true;
        }

        if (!parts[i].Equals("providers", StringComparison.OrdinalIgnoreCase) || i + 1 >= parts.Length)
            return false;
        var ns = parts[i + 1];
        i += 2;
        var rest = parts.Length - i;
        if (rest == 0 || rest % 2 != 0)
            return false;
        var segs = new (string, string)[rest / 2];
        for (var s = 0; s < segs.Length; s++)
            segs[s] = (parts[i + (2 * s)], parts[i + (2 * s) + 1]);
        result = new ResourceId(subscription, group, ns, segs);
        return true;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var sb = new StringBuilder("/subscriptions/").Append(SubscriptionId);
        if (ResourceGroup is not null)
            sb.Append("/resourceGroups/").Append(ResourceGroup);
        if (ProviderNamespace is not null)
        {
            sb.Append("/providers/").Append(ProviderNamespace);
            foreach (var (type, name) in segments)
                sb.Append('/').Append(type).Append('/').Append(Uri.EscapeDataString(name));
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    public bool Equals(ResourceId? other) => other is not null && string.Equals(ToString(), other.ToString(), StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ResourceId);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(ToString());

    private static string Check(string value, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        if (value.Contains('/'))
            throw new ArgumentException($"'{value}' must not contain '/'.", name);
        return value;
    }
}
