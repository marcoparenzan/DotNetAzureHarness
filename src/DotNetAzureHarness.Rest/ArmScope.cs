using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;

namespace DotNetAzureHarness.Rest;

/// <summary>What the operations of one resource group share: paths and "create when missing".</summary>
internal sealed class ArmScope(ArmClient arm, string subscriptionId, string resourceGroup)
{
    public string Path(string providerNamespace, string type, string name) =>
        ResourceId.Create(subscriptionId, resourceGroup, providerNamespace, type, name).ToString();

    public static string Segment(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return name.AsSpan().IndexOfAny("/\\?#") < 0 ? name : throw new ArgumentException($"'{name}' is not a resource name.", nameof(name));
    }

    /// <summary>Reads first; creates only when missing. An existing resource is returned unchanged.</summary>
    public async Task<JsonNode> EnsureAsync(string path, string apiVersion, Func<JsonObject> body, CancellationToken ct)
    {
        var existing = await arm.GetOrNullAsync(path, apiVersion, ct).ConfigureAwait(false);
        return existing ?? (await arm.PutAsync(path, apiVersion, body(), ct).ConfigureAwait(false))!;
    }

    public static JsonObject Resource(string location, IReadOnlyDictionary<string, string>? tags, JsonObject properties)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        var body = new JsonObject { ["location"] = location, ["properties"] = properties };
        if (tags is { Count: > 0 })
            body["tags"] = ArmTags.ToJson(tags);
        return body;
    }

    public static JsonObject Ref(string id) => new() { ["id"] = id };
}
