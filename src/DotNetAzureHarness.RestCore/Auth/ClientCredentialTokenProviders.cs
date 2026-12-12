using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace DotNetAzureHarness.RestCore.Auth;

/// <summary>Service principal with a client secret (OAuth2 client credentials grant).</summary>
public sealed class ClientSecretTokenProvider : ITokenProvider
{
    private readonly EntraTokenEndpoint endpoint;
    private readonly string clientId;
    private readonly string clientSecret;

    /// <summary>Creates the provider.</summary>
    public ClientSecretTokenProvider(string tenantId, string clientId, string clientSecret, TokenProviderOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientSecret);
        endpoint = new EntraTokenEndpoint(options ?? new TokenProviderOptions(), tenantId);
        this.clientId = clientId;
        this.clientSecret = clientSecret;
    }

    /// <inheritdoc />
    public async ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default)
    {
        var json = await endpoint.PostAsync(endpoint.TokenUri,
        [
            new("grant_type", "client_credentials"),
            new("client_id", clientId),
            new("client_secret", clientSecret),
            new("scope", Audiences.ToScope(resource)),
        ], cancellationToken).ConfigureAwait(false);
        return endpoint.ReadToken(json).Token;
    }
}

/// <summary>
/// Service principal with a certificate: the provider signs a client assertion (JWT, PS256, header <c>x5t#S256</c>)
/// with the certificate's RSA private key and exchanges it for a token.
/// </summary>
public sealed class ClientCertificateTokenProvider : ITokenProvider
{
    private const string AssertionType = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
    private readonly EntraTokenEndpoint endpoint;
    private readonly string clientId;
    private readonly X509Certificate2 certificate;

    /// <summary>Creates the provider. The certificate must carry an RSA private key.</summary>
    public ClientCertificateTokenProvider(string tenantId, string clientId, X509Certificate2 certificate, TokenProviderOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(certificate);
        if (!certificate.HasPrivateKey || certificate.GetRSAPrivateKey() is null)
            throw new ArgumentException("The certificate must have an RSA private key.", nameof(certificate));
        endpoint = new EntraTokenEndpoint(options ?? new TokenProviderOptions(), tenantId);
        this.clientId = clientId;
        this.certificate = certificate;
    }

    /// <inheritdoc />
    public async ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default)
    {
        var assertion = CreateAssertion(certificate, clientId, endpoint.TokenUri, endpoint.Now);
        var json = await endpoint.PostAsync(endpoint.TokenUri,
        [
            new("grant_type", "client_credentials"),
            new("client_id", clientId),
            new("client_assertion_type", AssertionType),
            new("client_assertion", assertion),
            new("scope", Audiences.ToScope(resource)),
        ], cancellationToken).ConfigureAwait(false);
        return endpoint.ReadToken(json).Token;
    }

    /// <summary>Builds the signed client assertion. Valid for 10 minutes.</summary>
    internal static string CreateAssertion(X509Certificate2 certificate, string clientId, string audience, DateTimeOffset now)
    {
        var header = new Dictionary<string, string>
        {
            ["alg"] = "PS256",
            ["typ"] = "JWT",
            ["x5t#S256"] = Base64Url(SHA256.HashData(certificate.RawData)),
        };
        var payload = new Dictionary<string, object>
        {
            ["aud"] = audience,
            ["iss"] = clientId,
            ["sub"] = clientId,
            ["jti"] = Guid.NewGuid().ToString(),
            ["nbf"] = now.ToUnixTimeSeconds(),
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(10).ToUnixTimeSeconds(),
        };
        var signingInput = Base64Url(JsonSerializer.SerializeToUtf8Bytes(header)) + "." + Base64Url(JsonSerializer.SerializeToUtf8Bytes(payload));
        using var rsa = certificate.GetRSAPrivateKey()!;
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return signingInput + "." + Base64Url(signature);
    }

    internal static string Base64Url(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
