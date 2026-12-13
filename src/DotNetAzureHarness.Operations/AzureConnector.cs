using DotNetAzureHarness.RestCore.Arm;
using DotNetAzureHarness.RestCore.Auth;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.Operations;

/// <summary>How the user signs in.</summary>
public enum SignInMethod
{
    /// <summary>A code typed in the browser; no other tool needed.</summary>
    DeviceCode,

    /// <summary>The session of <c>az login</c>.</summary>
    AzureCli,
}

/// <summary>A subscription the signed-in user can see.</summary>
public sealed record SubscriptionInfo(string Id, string Name);

/// <summary>A signed-in connection to Azure Resource Manager.</summary>
public sealed class AzureConnection(ArmClient arm, ITokenProvider tokens, IReadOnlyList<SubscriptionInfo> subscriptions)
{
    /// <summary>Azure Resource Manager.</summary>
    public ArmClient Arm { get; } = arm;

    /// <summary>The signed-in identity.</summary>
    public ITokenProvider Tokens { get; } = tokens;

    /// <summary>The visible subscriptions, by name.</summary>
    public IReadOnlyList<SubscriptionInfo> Subscriptions { get; } = subscriptions;
}

/// <summary>Signs in and builds the connection.</summary>
/// <param name="http">HTTP client; tests replace it.</param>
/// <param name="tokens">Replaces the built-in token providers (tests, or another identity).</param>
public sealed class AzureConnector(HttpClient? http = null, ITokenProvider? tokens = null)
{
    private const string SubscriptionsApiVersion = "2022-12-01";

    /// <summary>Signs in and reads the subscriptions.</summary>
    /// <param name="method">How to sign in.</param>
    /// <param name="tenantId">Tenant id or domain; null lets Entra ID choose.</param>
    /// <param name="prompt">Shows the device code instructions.</param>
    /// <param name="observer">Receives every REST call.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <param name="claims">A claims challenge of a refused call (<see cref="AzureRestException.Claims"/>) to satisfy, for example MFA.</param>
    public async Task<AzureConnection> ConnectAsync(SignInMethod method, string? tenantId, Action<DeviceCodeInfo> prompt,
        IRestObserver? observer = null, CancellationToken cancellationToken = default, string? claims = null)
    {
        var tenant = string.IsNullOrWhiteSpace(tenantId) ? null : tenantId.Trim();
        if (tokens is null && claims is not null && method == SignInMethod.AzureCli)
            await new AzureCliTokenProvider(tenant).LoginAsync(claims, cancellationToken).ConfigureAwait(false);
        var provider = tokens ?? (method == SignInMethod.AzureCli
            ? new AzureCliTokenProvider(tenant).WithCache()
            : new DeviceCodeTokenProvider(tenant ?? "organizations", (code, _) => { prompt(code); return Task.CompletedTask; }, claims: claims).WithCache());
        var rest = new RestClient(http, new RestClientOptions { Observer = observer });
        // A VPN gateway takes 30 to 45 minutes.
        var arm = new ArmClient(rest, provider, lro: new LroOptions { Timeout = TimeSpan.FromMinutes(60) });

        var subscriptions = new List<SubscriptionInfo>();
        await foreach (var item in arm.ListAsync("/subscriptions", SubscriptionsApiVersion, cancellationToken).ConfigureAwait(false))
            subscriptions.Add(new SubscriptionInfo(item["subscriptionId"]!.GetValue<string>(), item["displayName"]?.GetValue<string>() ?? ""));
        return new AzureConnection(arm, provider, [.. subscriptions.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)]);
    }
}
