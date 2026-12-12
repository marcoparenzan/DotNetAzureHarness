namespace DotNetAzureHarness.RestCore.Auth;

/// <summary>Settings shared by the token providers that talk to Entra ID.</summary>
public sealed class TokenProviderOptions
{
    /// <summary>The authority host. Default: the public cloud.</summary>
    public string AuthorityHost { get; init; } = EntraDefaults.AuthorityHost;

    /// <summary>The clock. Tests replace it.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>How the provider waits (device code polling). Tests replace it with an immediate delay.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = static (d, ct) => Task.Delay(d, ct);

    /// <summary>The HTTP client used for the token endpoint. Default: a shared instance.</summary>
    public HttpClient? Http { get; init; }

    internal HttpClient HttpOrShared => Http ?? SharedHttp.Instance;
}

internal static class SharedHttp
{
    public static readonly HttpClient Instance = new() { Timeout = TimeSpan.FromSeconds(100) };
}
