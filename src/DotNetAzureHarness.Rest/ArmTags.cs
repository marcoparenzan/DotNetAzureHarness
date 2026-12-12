using System.Text.Json.Nodes;

namespace DotNetAzureHarness.Rest;

/// <summary>The <c>tags</c> object of an ARM resource.</summary>
public static class ArmTags
{
    /// <summary>The tags as the JSON object ARM expects.</summary>
    public static JsonObject ToJson(IReadOnlyDictionary<string, string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var o = new JsonObject();
        foreach (var (k, v) in tags)
            o[k] = v;
        return o;
    }
}
