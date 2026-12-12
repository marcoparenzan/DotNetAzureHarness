namespace DotNetAzureHarness.RestCore.Auth;

/// <summary>A bearer token for one audience and the moment it stops being valid.</summary>
/// <param name="Token">The raw token. Never log it.</param>
/// <param name="ExpiresOn">When the token expires.</param>
public readonly record struct AccessToken(string Token, DateTimeOffset ExpiresOn)
{
    /// <summary>Returns a description without the token itself, so the token never ends up in a log by accident.</summary>
    public override string ToString() => $"AccessToken(expires {ExpiresOn:O})";
}

/// <summary>Gets a bearer token for an audience (the Entra ID "resource").</summary>
public interface ITokenProvider
{
    /// <summary>Returns a valid token for <paramref name="resource"/>, for example <see cref="Audiences.Arm"/>.</summary>
    ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default);
}

/// <summary>The audiences used by the Azure IoT surfaces. See <c>docs/api/INVENTORY.md</c>, section "Token audiences".</summary>
public static class Audiences
{
    /// <summary>Azure Resource Manager (all control-plane operations).</summary>
    public const string Arm = "https://management.azure.com";

    /// <summary>IoT Hub data plane with Entra ID (needs a data role such as "IoT Hub Data Contributor").</summary>
    public const string IotHub = "https://iothubs.azure.net";

    /// <summary>Device Provisioning Service service API with Entra ID.</summary>
    public const string Dps = "https://azure-devices-provisioning.net";

    /// <summary>Microsoft Fabric REST API.</summary>
    public const string Fabric = "https://api.fabric.microsoft.com";

    /// <summary>Microsoft Graph (for example the signed-in user object id).</summary>
    public const string Graph = "https://graph.microsoft.com";

    /// <summary>Azure Storage data plane.</summary>
    public const string Storage = "https://storage.azure.com";

    /// <summary>Trims spaces and the trailing slash, so that <c>https://x/</c> and <c>https://x</c> are one audience.</summary>
    public static string Normalize(string resource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resource);
        return resource.Trim().TrimEnd('/');
    }

    /// <summary>The OAuth2 v2 scope for an audience: <c>{resource}/.default</c>.</summary>
    public static string ToScope(string resource) => Normalize(resource) + "/.default";
}

/// <summary>Default values for Entra ID.</summary>
public static class EntraDefaults
{
    /// <summary>The public cloud authority host.</summary>
    public const string AuthorityHost = "https://login.microsoftonline.com";

    /// <summary>
    /// The public client id of the Azure CLI. It is the default client of the Azure developer tools for interactive sign-in
    /// (it can request ARM, IoT Hub, DPS and Fabric tokens). Replace it with your own app registration when you have one.
    /// </summary>
    public const string AzureCliClientId = "04b07795-8ddb-461a-bbee-02f9e1bf7b46";
}

/// <summary>Entra ID refused to issue a token.</summary>
public sealed class TokenAcquisitionException : Exception
{
    /// <summary>Creates the exception.</summary>
    public TokenAcquisitionException(string error, string? description, Exception? inner = null)
        : base(string.IsNullOrEmpty(description) ? $"Token request failed: {error}" : $"Token request failed: {error}: {description}", inner)
    {
        Error = error;
        Description = description;
    }

    /// <summary>The OAuth2 error code, for example <c>invalid_client</c> or <c>authorization_pending</c>.</summary>
    public string Error { get; }

    /// <summary>The description sent by Entra ID, when present.</summary>
    public string? Description { get; }
}
