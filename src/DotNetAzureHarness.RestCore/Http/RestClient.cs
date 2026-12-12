using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace DotNetAzureHarness.RestCore.Http;

/// <summary>Which requests a dry run skips.</summary>
public enum DryRunMode
{
    /// <summary>Everything is sent.</summary>
    Off,

    /// <summary>GET and HEAD are sent (so "ensure" logic still sees the real state); PUT, PATCH, POST, DELETE are only shown.</summary>
    Mutations,

    /// <summary>Nothing is sent; no token is requested either.</summary>
    All,
}

/// <summary>One request/response pair, already redacted.</summary>
public sealed record RestExchange(
    string Method,
    string Uri,
    IReadOnlyDictionary<string, string> RequestHeaders,
    string? RequestBody,
    int StatusCode,
    IReadOnlyDictionary<string, string> ResponseHeaders,
    string? ResponseBody,
    TimeSpan Duration,
    int Attempt,
    bool DryRun,
    string? Failure);

/// <summary>Receives every exchange (logging, recording, UI output).</summary>
public interface IRestObserver
{
    /// <summary>Called after each attempt, retries included.</summary>
    void OnExchange(RestExchange exchange);
}

/// <summary>Settings of a <see cref="RestClient"/>.</summary>
public sealed class RestClientOptions
{
    /// <summary>How many times a retryable failure is retried. Default 4.</summary>
    public int MaxRetries { get; init; } = 4;

    /// <summary>First backoff delay when the service gives no Retry-After. Doubles each attempt.</summary>
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Upper bound of a single wait.</summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Dry run. Default: off.</summary>
    public DryRunMode DryRun { get; init; } = DryRunMode.Off;

    /// <summary>Receives each exchange.</summary>
    public IRestObserver? Observer { get; init; }

    /// <summary>Redaction rules for exchanges and exceptions.</summary>
    public Redactor Redactor { get; init; } = Redactor.Default;

    /// <summary>Clock.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>How the client waits between attempts. Tests replace it.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = static (d, ct) => Task.Delay(d, ct);

    /// <summary>User-Agent header.</summary>
    public string UserAgent { get; init; } = "DotNetAzureHarness/0.1";
}

/// <summary>
/// Sends <see cref="RestRequest"/>s: authentication per attempt, retries on 408/429/5xx with Retry-After, client request id,
/// redacted observation, dry run, and <see cref="AzureRestException"/> for unexpected statuses.
/// </summary>
public sealed class RestClient : IDisposable
{
    private static readonly HashSet<int> Transient = [408, 429, 500, 502, 503, 504];
    private readonly HttpClient http;
    private readonly bool ownsHttp;

    /// <summary>Creates the client.</summary>
    /// <param name="http">The HTTP client; null creates one (disposed with this client).</param>
    /// <param name="options">Settings.</param>
    public RestClient(HttpClient? http = null, RestClientOptions? options = null)
    {
        ownsHttp = http is null;
        this.http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(100) };
        Options = options ?? new RestClientOptions();
    }

    /// <summary>The settings.</summary>
    public RestClientOptions Options { get; }

    /// <summary>Sends the request. Throws <see cref="AzureRestException"/> when the final status is not 2xx and not in <see cref="RestRequest.AcceptStatus"/>.</summary>
    public async Task<RestResponse> SendAsync(RestRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var redactor = Options.Redactor;

        if (IsSkipped(request.Method))
        {
            // The Authorization line is a description (no token is requested), so it is shown as is.
            var headers = new Dictionary<string, string>(redactor.Headers(request.Headers), StringComparer.OrdinalIgnoreCase);
            var described = request.Auth.Describe();
            if (described is not null)
                headers["Authorization"] = described;
            Observe(request, headers, 0, new Dictionary<string, string>(), null, TimeSpan.Zero, 0, dryRun: true, failure: null);
            return new RestResponse(0, new Dictionary<string, string>(), "", isDryRun: true);
        }

        var clientRequestId = Guid.NewGuid().ToString();
        for (var attempt = 0; ; attempt++)
        {
            using var message = await BuildAsync(request, clientRequestId, cancellationToken).ConfigureAwait(false);
            var requestHeaders = redactor.Headers(message.Headers.Select(h => new KeyValuePair<string, string>(h.Key, string.Join(", ", h.Value))));
            var watch = Stopwatch.StartNew();
            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(message, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (attempt < Options.MaxRetries && IsIdempotent(request.Method))
            {
                Observe(request, requestHeaders, 0, new Dictionary<string, string>(), null, watch.Elapsed, attempt, false, ex.Message);
                await Options.Delay(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                continue;
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested && attempt < Options.MaxRetries && IsIdempotent(request.Method))
            {
                // HttpClient timeout
                Observe(request, requestHeaders, 0, new Dictionary<string, string>(), null, watch.Elapsed, attempt, false, "timeout: " + ex.Message);
                await Options.Delay(Backoff(attempt), cancellationToken).ConfigureAwait(false);
                continue;
            }

            RestResponse result;
            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                result = new RestResponse((int)response.StatusCode, CollectHeaders(response), body);
            }

            Observe(request, requestHeaders, result.StatusCode, redactor.Headers(result.Headers), redactor.Body(result.Body), watch.Elapsed, attempt, false, null);

            if (ShouldRetry(result.StatusCode, request.Method) && attempt < Options.MaxRetries)
            {
                await Options.Delay(RetryDelay(result, attempt), cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!result.IsSuccess && !request.AcceptStatus.Contains(result.StatusCode))
            {
                var (code, msg, requestId) = ErrorParser.Parse(result);
                // Exception messages end up in consoles and logs: always without subscription ids.
                throw new AzureRestException(request.Method.Method, Redactor.ForRecording.Uri(request.Uri), result.StatusCode,
                    code, msg is null ? null : Redactor.ForRecording.Text(msg), requestId, Redactor.ForRecording.Body(result.Body))
                {
                    Claims = ErrorParser.Claims(result.Header("WWW-Authenticate")),
                };
            }

            return result;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (ownsHttp)
            http.Dispose();
    }

    internal bool IsSkipped(HttpMethod method) => Options.DryRun switch
    {
        DryRunMode.All => true,
        DryRunMode.Mutations => method != HttpMethod.Get && method != HttpMethod.Head,
        _ => false,
    };

    internal static bool IsIdempotent(HttpMethod m) => m == HttpMethod.Get || m == HttpMethod.Head || m == HttpMethod.Put || m == HttpMethod.Delete || m == HttpMethod.Options;

    // 429 is retried for every method: the request was refused, not executed. Other transient statuses only for idempotent methods.
    internal static bool ShouldRetry(int status, HttpMethod method) => status == 429 || (Transient.Contains(status) && IsIdempotent(method));

    internal TimeSpan RetryDelay(RestResponse response, int attempt)
    {
        var hinted = RetryAfter(response, Options.Time.GetUtcNow());
        var delay = hinted ?? Backoff(attempt);
        return delay > Options.MaxDelay ? Options.MaxDelay : delay;
    }

    /// <summary>Reads <c>retry-after-ms</c>, <c>x-ms-retry-after-ms</c> and <c>Retry-After</c> (seconds or HTTP date).</summary>
    internal static TimeSpan? RetryAfter(RestResponse response, DateTimeOffset now)
    {
        foreach (var name in new[] { "retry-after-ms", "x-ms-retry-after-ms" })
        {
            if (double.TryParse(response.Header(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms >= 0)
                return TimeSpan.FromMilliseconds(ms);
        }

        var value = response.Header("Retry-After");
        if (value is null)
            return null;
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
            return TimeSpan.FromSeconds(seconds);
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            return date > now ? date - now : TimeSpan.Zero;
        return null;
    }

    private TimeSpan Backoff(int attempt)
    {
        var ms = Options.BaseDelay.TotalMilliseconds * Math.Pow(2, attempt);
        ms += ms * 0.2 * Random.Shared.NextDouble(); // jitter
        var delay = TimeSpan.FromMilliseconds(ms);
        return delay > Options.MaxDelay ? Options.MaxDelay : delay;
    }

    private async Task<HttpRequestMessage> BuildAsync(RestRequest request, string clientRequestId, CancellationToken ct)
    {
        var message = new HttpRequestMessage(request.Method, request.Uri);
        if (request.Body is not null)
        {
            message.Content = new StringContent(request.Body, Encoding.UTF8);
            message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(request.ContentType.Contains("charset", StringComparison.OrdinalIgnoreCase) ? request.ContentType : request.ContentType + "; charset=utf-8");
        }

        var authorization = await request.Auth.GetHeaderAsync(ct).ConfigureAwait(false);
        if (authorization is not null)
            message.Headers.TryAddWithoutValidation("Authorization", authorization);
        message.Headers.TryAddWithoutValidation("x-ms-client-request-id", clientRequestId);
        message.Headers.TryAddWithoutValidation("User-Agent", Options.UserAgent);
        foreach (var (name, value) in request.Headers)
        {
            if (!message.Headers.TryAddWithoutValidation(name, value))
                message.Content?.Headers.TryAddWithoutValidation(name, value);
        }

        return message;
    }

    private static Dictionary<string, string> CollectHeaders(HttpResponseMessage response)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in response.Headers)
            headers[h.Key] = string.Join(", ", h.Value);
        foreach (var h in response.Content.Headers)
            headers[h.Key] = string.Join(", ", h.Value);
        return headers;
    }

    private void Observe(RestRequest request, IReadOnlyDictionary<string, string> requestHeaders, int status,
        IReadOnlyDictionary<string, string> responseHeaders, string? responseBody, TimeSpan duration, int attempt, bool dryRun, string? failure)
    {
        if (Options.Observer is null)
            return;
        var r = Options.Redactor;
        Options.Observer.OnExchange(new RestExchange(request.Method.Method, r.Uri(request.Uri), requestHeaders, r.Body(request.Body),
            status, responseHeaders, responseBody, duration, attempt, dryRun, failure));
    }
}
