using System.Net;
using System.Text;
using DotNetAzureHarness.RestCore.Auth;
using DotNetAzureHarness.RestCore.Arm;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.Rest.Tests;

internal sealed class QueueHandler : HttpMessageHandler
{
    private readonly Queue<(HttpStatusCode Status, string Body, (string, string)[] Headers)> answers = new();

    public List<(HttpMethod Method, Uri Uri, string? Body)> Requests { get; } = [];

    public QueueHandler Enqueue(HttpStatusCode status, string? body = null, params (string Name, string Value)[] headers)
    {
        answers.Enqueue((status, body ?? "", headers));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add((request.Method, request.RequestUri!, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
        if (answers.Count == 0)
            throw new InvalidOperationException($"No answer queued for {request.Method} {request.RequestUri}");
        var (status, body, headers) = answers.Dequeue();
        var r = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        foreach (var (n, v) in headers)
            r.Headers.TryAddWithoutValidation(n, v);
        return r;
    }
}

internal sealed class StaticTokens : ITokenProvider
{
    public ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(new AccessToken("tok", DateTimeOffset.UtcNow.AddHours(1)));
}

internal static class Make
{
    public const string Sub = "11111111-2222-3333-4444-555555555555";
    public const string Rg = "rg-test";

    public static (ArmClient Arm, QueueHandler Handler) Arm()
    {
        var handler = new QueueHandler();
        var rest = new RestClient(new HttpClient(handler), new RestClientOptions { Delay = (_, _) => Task.CompletedTask });
        return (new ArmClient(rest, new StaticTokens(), lro: new LroOptions { PollInterval = TimeSpan.Zero }), handler);
    }
}
