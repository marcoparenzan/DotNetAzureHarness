using System.Text.Json;

namespace DotNetAzureHarness.RestCore.Auth;

/// <summary>
/// Managed identity. Uses the App Service / Functions / Container Apps endpoint when <c>IDENTITY_ENDPOINT</c> and
/// <c>IDENTITY_HEADER</c> are set, otherwise the Azure Instance Metadata Service (VMs, AKS with pod identity off).
/// </summary>
public sealed class ManagedIdentityTokenProvider : ITokenProvider
{
    internal const string ImdsUri = "http://169.254.169.254/metadata/identity/oauth2/token";
    private readonly string? clientId;
    private readonly TokenProviderOptions options;
    private readonly Func<string, string?> environment;

    /// <summary>Creates the provider.</summary>
    /// <param name="clientId">Client id of a user-assigned identity; null for the system-assigned one.</param>
    /// <param name="options">Clock and HTTP client.</param>
    /// <param name="environment">Reads environment variables; tests replace it.</param>
    public ManagedIdentityTokenProvider(string? clientId = null, TokenProviderOptions? options = null, Func<string, string?>? environment = null)
    {
        this.clientId = string.IsNullOrWhiteSpace(clientId) ? null : clientId;
        this.options = options ?? new TokenProviderOptions();
        this.environment = environment ?? Environment.GetEnvironmentVariable;
    }

    /// <inheritdoc />
    public async ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default)
    {
        var r = Uri.EscapeDataString(Audiences.Normalize(resource));
        var id = clientId is null ? "" : "&client_id=" + Uri.EscapeDataString(clientId);
        var appServiceEndpoint = environment("IDENTITY_ENDPOINT");
        var appServiceHeader = environment("IDENTITY_HEADER");

        HttpRequestMessage request;
        if (!string.IsNullOrEmpty(appServiceEndpoint) && !string.IsNullOrEmpty(appServiceHeader))
        {
            request = new HttpRequestMessage(HttpMethod.Get, $"{appServiceEndpoint}?api-version=2019-08-01&resource={r}{id}");
            request.Headers.Add("X-IDENTITY-HEADER", appServiceHeader);
        }
        else
        {
            request = new HttpRequestMessage(HttpMethod.Get, $"{ImdsUri}?api-version=2018-02-01&resource={r}{id}");
            request.Headers.Add("Metadata", "true");
        }

        using (request)
        {
            using var response = await options.HttpOrShared.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            var root = doc.RootElement;
            if (!response.IsSuccessStatusCode)
            {
                var error = root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()! : $"http_{(int)response.StatusCode}";
                var description = root.TryGetProperty("error_description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                throw new TokenAcquisitionException(error, description);
            }

            return EntraTokenEndpoint.ReadToken(root, options.Time.GetUtcNow()).Token;
        }
    }
}
