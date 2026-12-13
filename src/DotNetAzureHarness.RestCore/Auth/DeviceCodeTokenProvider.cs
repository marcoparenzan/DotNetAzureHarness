using System.Text.Json;

namespace DotNetAzureHarness.RestCore.Auth;

/// <summary>What the user needs to complete a device code sign-in.</summary>
/// <param name="UserCode">The code to type.</param>
/// <param name="VerificationUri">The page where to type it.</param>
/// <param name="Message">The full instruction composed by Entra ID.</param>
/// <param name="ExpiresOn">When the code stops being valid.</param>
public sealed record DeviceCodeInfo(string UserCode, string VerificationUri, string Message, DateTimeOffset ExpiresOn);

/// <summary>
/// Interactive sign-in with the OAuth2 device authorization grant, implemented on the two Entra ID endpoints
/// (<c>/devicecode</c>, <c>/token</c>) without MSAL. After the first sign-in the refresh token is reused to get tokens
/// for other audiences without asking again. The refresh token lives in memory only.
/// </summary>
/// <remarks>Wrap it with <see cref="TokenProviderExtensions.WithCache"/> so access tokens are reused until they expire.</remarks>
public sealed class DeviceCodeTokenProvider : ITokenProvider
{
    private const string DeviceCodeGrant = "urn:ietf:params:oauth:grant-type:device_code";
    private readonly EntraTokenEndpoint endpoint;
    private readonly Func<DeviceCodeInfo, CancellationToken, Task> prompt;
    private readonly TokenProviderOptions options;
    private readonly string clientId;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string? claims;
    private string? refreshToken;

    /// <summary>Creates the provider.</summary>
    /// <param name="tenantId">Tenant id or domain (<c>organizations</c> also works for work accounts).</param>
    /// <param name="prompt">Shows <see cref="DeviceCodeInfo.Message"/> to the user.</param>
    /// <param name="clientId">Public client id. Default: <see cref="EntraDefaults.AzureCliClientId"/>.</param>
    /// <param name="options">Authority, clock, delay, HTTP client.</param>
    /// <param name="claims">A claims challenge (base64) to satisfy at sign-in, for example MFA.</param>
    public DeviceCodeTokenProvider(string tenantId, Func<DeviceCodeInfo, CancellationToken, Task> prompt, string? clientId = null, TokenProviderOptions? options = null, string? claims = null)
    {
        this.options = options ?? new TokenProviderOptions();
        this.claims = claims is null ? null : EntraTokenEndpoint.DecodeClaims(claims);
        endpoint = new EntraTokenEndpoint(this.options, tenantId);
        this.prompt = prompt ?? throw new ArgumentNullException(nameof(prompt));
        this.clientId = string.IsNullOrWhiteSpace(clientId) ? EntraDefaults.AzureCliClientId : clientId;
    }

    /// <summary>True after a successful sign-in, while a refresh token is available.</summary>
    public bool IsSignedIn => refreshToken is not null;

    /// <inheritdoc />
    public async ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default)
    {
        var scope = Audiences.ToScope(resource) + " offline_access";
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (refreshToken is not null)
            {
                try
                {
                    var refreshed = endpoint.ReadToken(await endpoint.PostAsync(endpoint.TokenUri,
                    [
                        new("grant_type", "refresh_token"),
                        new("client_id", clientId),
                        new("refresh_token", refreshToken),
                        new("scope", scope),
                    ], cancellationToken).ConfigureAwait(false));
                    refreshToken = refreshed.RefreshToken ?? refreshToken;
                    return refreshed.Token;
                }
                catch (TokenAcquisitionException ex) when (ex.Error is "invalid_grant" or "interaction_required")
                {
                    refreshToken = null; // expired or revoked: sign in again
                }
            }

            var result = await SignInAsync(scope, cancellationToken).ConfigureAwait(false);
            refreshToken = result.RefreshToken;
            return result.Token;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<TokenResult> SignInAsync(string scope, CancellationToken ct)
    {
        List<KeyValuePair<string, string>> form = [new("client_id", clientId), new("scope", scope)];
        if (claims is not null)
            form.Add(new("claims", claims));
        var code = await endpoint.PostAsync(endpoint.DeviceCodeUri, form, ct).ConfigureAwait(false);
        var deviceCode = RequiredString(code, "device_code");
        var started = endpoint.Now;
        var expiresOn = started.AddSeconds(EntraTokenEndpoint.TryReadSeconds(code, "expires_in", out var e) ? e : 900);
        var interval = TimeSpan.FromSeconds(EntraTokenEndpoint.TryReadSeconds(code, "interval", out var i) && i > 0 ? i : 5);
        var info = new DeviceCodeInfo(
            RequiredString(code, "user_code"),
            RequiredString(code, "verification_uri"),
            code.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : $"Open {RequiredString(code, "verification_uri")} and enter {RequiredString(code, "user_code")}",
            expiresOn);
        await prompt(info, ct).ConfigureAwait(false);

        string? networkError = null;
        while (true)
        {
            await options.Delay(interval, ct).ConfigureAwait(false);
            if (endpoint.Now >= expiresOn)
                throw new TokenAcquisitionException("expired_token", "the device code expired before the sign-in was completed"
                    + (networkError is null ? "" : $" (last network error: {networkError})"));
            try
            {
                return endpoint.ReadToken(await endpoint.PostAsync(endpoint.TokenUri,
                [
                    new("grant_type", DeviceCodeGrant),
                    new("client_id", clientId),
                    new("device_code", deviceCode),
                ], ct).ConfigureAwait(false));
            }
            catch (TokenAcquisitionException ex) when (ex.Error == "authorization_pending")
            {
            }
            catch (TokenAcquisitionException ex) when (ex.Error == "slow_down")
            {
                interval += TimeSpan.FromSeconds(5); // RFC 8628 section 3.5
            }
            catch (HttpRequestException ex)
            {
                networkError = ex.Message; // for example after standby: the code is still valid, so ask again
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                networkError = ex.Message; // HttpClient timeout
            }
        }
    }

    private static string RequiredString(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(p.GetString())
            ? p.GetString()!
            : throw new TokenAcquisitionException("invalid_response", $"no {name} in the device code response");
}
