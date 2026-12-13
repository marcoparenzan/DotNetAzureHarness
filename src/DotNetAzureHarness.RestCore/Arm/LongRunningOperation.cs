using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.RestCore.Arm;

/// <summary>Settings for waiting on a long-running operation.</summary>
public sealed class LroOptions
{
    /// <summary>Wait between polls when the service gives no Retry-After. Default 5 s.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Give up after this long. Default 30 minutes (an IoT Hub or an ADR namespace takes minutes).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(30);
}

/// <summary>The long-running operation ended in Failed or Canceled.</summary>
public sealed class LongRunningOperationException(string status, string? code, string? message, string uri)
    : Exception($"Operation on {uri} ended {status}" + (code is null ? "" : $" {code}") + (message is null ? "" : $": {message}"))
{
    /// <summary><c>Failed</c> or <c>Canceled</c>.</summary>
    public string Status { get; } = status;

    /// <summary>The error code reported by the operation.</summary>
    public string? ErrorCode { get; } = code;

    /// <summary>The error message reported by the operation.</summary>
    public string? ErrorMessage { get; } = message;
}

/// <summary>
/// ARM long-running operations. In order of precedence: the <c>Azure-AsyncOperation</c> header (poll until <c>status</c> is terminal),
/// the <c>Location</c> header (poll until it stops answering 202), the resource itself (poll until <c>provisioningState</c> is terminal).
/// </summary>
public static class LongRunningOperation
{
    private static readonly string[] Terminal = ["Succeeded", "Failed", "Canceled", "Cancelled"];

    /// <summary>Waits for the operation started by <paramref name="original"/> and returns the final resource or result (null for DELETE).</summary>
    public static async Task<JsonNode?> WaitAsync(RestClient client, RestRequest original, RestResponse initial, LroOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(initial);
        options ??= new LroOptions();
        if (initial.IsDryRun)
            return null;

        var method = original.Method;
        var isPutOrPatch = method == HttpMethod.Put || method == HttpMethod.Patch;
        var deadline = client.Options.Time.GetUtcNow() + options.Timeout;
        var asyncHeader = initial.Header("Azure-AsyncOperation");
        var locationHeader = initial.Header("Location");

        if (initial.StatusCode is 201 or 202 && asyncHeader is not null)
        {
            var statusUri = UriGuard.SameHost(new Uri(asyncHeader, UriKind.Absolute), original.Uri);
            var last = initial;
            while (true)
            {
                await WaitAsync(client, last, options, deadline, original.Uri, cancellationToken).ConfigureAwait(false);
                last = await client.SendAsync(original.Follow(statusUri), cancellationToken).ConfigureAwait(false);
                var body = last.Json();
                var status = body?["status"]?.GetValue<string>();
                if (status is null || !IsTerminal(status))
                    continue;
                ThrowIfFailed(status, body?["error"], original);
                break;
            }

            if (isPutOrPatch)
                return await GetAsync(client, original, original.Uri, cancellationToken).ConfigureAwait(false);
            if (method == HttpMethod.Delete)
                return null;
            return locationHeader is not null
                ? await GetAsync(client, original, UriGuard.SameHost(new Uri(locationHeader, UriKind.Absolute), original.Uri), cancellationToken).ConfigureAwait(false)
                : last.Json()?["properties"]?.DeepClone();
        }

        if (initial.StatusCode == 202 && locationHeader is not null)
        {
            var locationUri = UriGuard.SameHost(new Uri(locationHeader, UriKind.Absolute), original.Uri);
            var last = initial;
            while (true)
            {
                await WaitAsync(client, last, options, deadline, original.Uri, cancellationToken).ConfigureAwait(false);
                last = await client.SendAsync(original.Follow(locationUri), cancellationToken).ConfigureAwait(false);
                if (last.StatusCode != 202)
                    break;
            }

            if (isPutOrPatch)
                return await GetAsync(client, original, original.Uri, cancellationToken).ConfigureAwait(false);
            return last.StatusCode == 204 ? null : last.Json();
        }

        if (method == HttpMethod.Delete || method == HttpMethod.Post)
            return initial.Json();

        // PUT/PATCH without headers: the resource tells its state.
        var resource = initial.Json();
        var state = ProvisioningState(resource);
        var poll = initial;
        while (state is not null && !IsTerminal(state))
        {
            await WaitAsync(client, poll, options, deadline, original.Uri, cancellationToken).ConfigureAwait(false);
            poll = await client.SendAsync(original.Follow(original.Uri), cancellationToken).ConfigureAwait(false);
            resource = poll.Json();
            state = ProvisioningState(resource);
        }

        if (state is not null)
            ThrowIfFailed(state, resource?["properties"]?["error"] ?? resource?["error"], original);
        return resource;
    }

    /// <summary>Reads <c>properties.provisioningState</c> (or a top-level <c>provisioningState</c>).</summary>
    public static string? ProvisioningState(JsonNode? resource) =>
        (resource?["properties"]?["provisioningState"] ?? resource?["provisioningState"]) is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    internal static bool IsTerminal(string status) => Terminal.Contains(status, StringComparer.OrdinalIgnoreCase);

    private static void ThrowIfFailed(string status, JsonNode? error, RestRequest original)
    {
        if (status.Equals("Succeeded", StringComparison.OrdinalIgnoreCase))
            return;
        var message = error?["message"]?.GetValue<string>();
        throw new LongRunningOperationException(status, error?["code"]?.GetValue<string>(),
            message is null ? null : Redactor.ForRecording.Text(message), Redactor.ForRecording.Uri(original.Uri));
    }

    private static async Task<JsonNode?> GetAsync(RestClient client, RestRequest original, Uri uri, CancellationToken ct) =>
        (await client.SendAsync(original.Follow(uri), ct).ConfigureAwait(false)).Json();

    private static async Task WaitAsync(RestClient client, RestResponse last, LroOptions options, DateTimeOffset deadline, Uri uri, CancellationToken ct)
    {
        var now = client.Options.Time.GetUtcNow();
        if (now >= deadline)
            throw new TimeoutException($"The operation on {Redactor.ForRecording.Uri(uri)} did not finish within {options.Timeout}.");
        var delay = RestClient.RetryAfter(last, now) ?? options.PollInterval;
        await client.Options.Delay(delay, ct).ConfigureAwait(false);
    }
}
