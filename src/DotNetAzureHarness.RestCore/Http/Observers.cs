using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotNetAzureHarness.RestCore.Http;

/// <summary>
/// Writes every exchange to a folder, one JSON file each, with subscription and tenant ids replaced by placeholders.
/// The files are the raw material for the documentation examples and for test fixtures.
/// Do not point it inside a repository: use <c>D:\Dev\BuildArtifacts</c>.
/// </summary>
public sealed class RestRecorder : IRestObserver
{
    private readonly string directory;
    private int sequence;

    /// <summary>Creates the recorder; the folder is created if missing.</summary>
    public RestRecorder(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        this.directory = directory;
        Directory.CreateDirectory(directory);
    }

    /// <summary>The files written so far.</summary>
    public IReadOnlyList<string> Files => files;

    private readonly List<string> files = [];

    /// <inheritdoc />
    public void OnExchange(RestExchange exchange)
    {
        var ids = Redactor.ForRecording;
        var n = Interlocked.Increment(ref sequence);
        var host = System.Uri.TryCreate(exchange.Uri, UriKind.Absolute, out var u) ? u.Host : "unknown";
        var name = string.Create(CultureInfo.InvariantCulture, $"{n:D4}-{exchange.Method}-{host}.json");
        var record = new JsonObject
        {
            ["method"] = exchange.Method,
            ["uri"] = ids.Text(exchange.Uri),
            ["dryRun"] = exchange.DryRun,
            ["attempt"] = exchange.Attempt,
            ["durationMs"] = (long)exchange.Duration.TotalMilliseconds,
            ["requestHeaders"] = ToJson(exchange.RequestHeaders, ids),
            ["requestBody"] = Parse(ids.Body(exchange.RequestBody)),
            ["status"] = exchange.StatusCode,
            ["responseHeaders"] = ToJson(exchange.ResponseHeaders, ids),
            ["responseBody"] = Parse(ids.Body(exchange.ResponseBody)),
            ["failure"] = exchange.Failure,
        };
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, record.ToJsonString(JsonOptions.Indented));
        lock (files)
            files.Add(path);
    }

    private static JsonObject ToJson(IReadOnlyDictionary<string, string> headers, Redactor r)
    {
        var o = new JsonObject();
        foreach (var (k, v) in headers.OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase))
            o[k] = r.Text(v);
        return o;
    }

    private static JsonNode? Parse(string? body)
    {
        if (string.IsNullOrEmpty(body))
            return null;
        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return JsonValue.Create(body);
        }
    }
}

/// <summary>Writes one line per exchange to a <see cref="TextWriter"/> (CLI and UI logs).</summary>
public sealed class TextRestObserver(TextWriter writer, bool includeBodies = false) : IRestObserver
{
    /// <inheritdoc />
    public void OnExchange(RestExchange e)
    {
        var status = e.DryRun ? "DRY-RUN" : e.Failure is not null ? "FAILED " + e.Failure : e.StatusCode.ToString(CultureInfo.InvariantCulture);
        var retry = e.Attempt > 0 ? $" (retry {e.Attempt})" : "";
        writer.WriteLine($"{e.Method} {e.Uri} -> {status}{retry} {e.Duration.TotalMilliseconds:F0} ms");
        if (includeBodies && e.RequestBody is not null)
            writer.WriteLine("  request:  " + e.RequestBody);
        if (includeBodies && !string.IsNullOrEmpty(e.ResponseBody))
            writer.WriteLine("  response: " + e.ResponseBody);
    }
}
