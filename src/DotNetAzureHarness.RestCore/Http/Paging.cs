using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace DotNetAzureHarness.RestCore.Http;

/// <summary>Where a paged response keeps its items and the link to the next page.</summary>
/// <param name="ItemsProperty">The array of items.</param>
/// <param name="NextLinkProperty">The absolute URI of the next page.</param>
public sealed record PageFormat(string ItemsProperty, string NextLinkProperty)
{
    /// <summary>ARM: <c>value</c> and <c>nextLink</c>.</summary>
    public static PageFormat Arm { get; } = new("value", "nextLink");

    /// <summary>Fabric: <c>value</c> and <c>continuationUri</c>.</summary>
    public static PageFormat Fabric { get; } = new("value", "continuationUri");
}

/// <summary>Reads all pages of a list operation.</summary>
public static class Paging
{
    /// <summary>Upper bound of pages, against a service that keeps returning the same link.</summary>
    public const int MaxPages = 10_000;

    /// <summary>
    /// Yields the items of every page. A next link is followed only if it is https and on the same host as the first request:
    /// the request carries a token, and a token must never be sent to another host.
    /// </summary>
    public static async IAsyncEnumerable<JsonNode> ReadAllAsync(RestClient client, RestRequest first, PageFormat format,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(format);
        var request = first;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var page = 0; page < MaxPages; page++)
        {
            var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsDryRun)
                yield break;
            var json = response.Json();
            if (json?[format.ItemsProperty] is JsonArray items)
            {
                foreach (var item in items)
                {
                    if (item is not null)
                        yield return item.DeepClone();
                }
            }

            var next = json?[format.NextLinkProperty]?.GetValue<string>();
            if (string.IsNullOrEmpty(next) || !seen.Add(next))
                yield break;
            request = first.Follow(UriGuard.SameHost(new Uri(next, UriKind.Absolute), first.Uri));
        }
    }
}

/// <summary>Checks the URIs a service tells the client to call next (paging, polling).</summary>
public static class UriGuard
{
    /// <summary>Returns <paramref name="candidate"/> if it is https and on the host of <paramref name="expected"/>; throws otherwise.</summary>
    public static Uri SameHost(Uri candidate, Uri expected)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(expected);
        if (!candidate.IsAbsoluteUri || candidate.Scheme != Uri.UriSchemeHttps || !string.Equals(candidate.Host, expected.Host, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Refusing to follow '{candidate.GetLeftPart(UriPartial.Path)}': it is not https on {expected.Host}, and the request carries credentials.");
        return candidate;
    }
}
