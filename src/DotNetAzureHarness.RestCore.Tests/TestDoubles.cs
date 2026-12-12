using System.Net;
using System.Text;
using DotNetAzureHarness.RestCore.Auth;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.RestCore.Tests;

/// <summary>Answers requests from a queue and records what was sent.</summary>
internal sealed class QueueHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> answers = new();

    public List<(HttpMethod Method, Uri Uri, string? Authorization, string? Body, string? ContentType)> Requests { get; } = [];

    public QueueHandler Enqueue(HttpStatusCode status, string? body = null, params (string Name, string Value)[] headers)
    {
        answers.Enqueue(_ =>
        {
            var r = new HttpResponseMessage(status) { Content = new StringContent(body ?? "", Encoding.UTF8, "application/json") };
            foreach (var (n, v) in headers)
            {
                if (!r.Headers.TryAddWithoutValidation(n, v))
                    r.Content.Headers.TryAddWithoutValidation(n, v);
            }

            return r;
        });
        return this;
    }

    public QueueHandler Throw(Exception ex)
    {
        answers.Enqueue(_ => throw ex);
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body, request.Content?.Headers.ContentType?.ToString()));
        if (answers.Count == 0)
            throw new InvalidOperationException($"No answer queued for {request.Method} {request.RequestUri}");
        return answers.Dequeue()(request);
    }
}

internal sealed class FakeTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

internal sealed class StaticTokens(string token = "tok") : ITokenProvider
{
    public List<string> Asked { get; } = [];

    public ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default)
    {
        Asked.Add(resource);
        return ValueTask.FromResult(new AccessToken(token, DateTimeOffset.UtcNow.AddHours(1)));
    }
}

internal sealed class ListObserver : IRestObserver
{
    public List<RestExchange> Exchanges { get; } = [];

    public void OnExchange(RestExchange exchange) => Exchanges.Add(exchange);
}

internal static class Make
{
    public static readonly DateTimeOffset T0 = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    public static (RestClient Client, QueueHandler Handler, List<TimeSpan> Delays, ListObserver Observer) Client(DryRunMode dryRun = DryRunMode.Off, FakeTime? time = null)
    {
        var handler = new QueueHandler();
        var delays = new List<TimeSpan>();
        var observer = new ListObserver();
        var client = new RestClient(new HttpClient(handler), new RestClientOptions
        {
            DryRun = dryRun,
            Observer = observer,
            Time = time ?? new FakeTime(T0),
            Delay = (d, _) =>
            {
                delays.Add(d);
                if (time is not null)
                    time.Now += d;
                return Task.CompletedTask;
            },
        });
        return (client, handler, delays, observer);
    }

    public static TokenProviderOptions TokenOptions(QueueHandler handler, FakeTime time, List<TimeSpan>? delays = null) => new()
    {
        Http = new HttpClient(handler),
        Time = time,
        Delay = (d, _) =>
        {
            delays?.Add(d);
            time.Now += d;
            return Task.CompletedTask;
        },
    };
}
