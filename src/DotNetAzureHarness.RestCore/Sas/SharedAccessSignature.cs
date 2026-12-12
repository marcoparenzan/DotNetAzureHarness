using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace DotNetAzureHarness.RestCore.Sas;

/// <summary>
/// Shared access signatures for IoT Hub and DPS: the string to sign is the URL-encoded resource URI, a newline and the
/// expiry in Unix seconds; the signature is HMAC-SHA256 with the base64-decoded key.
/// </summary>
public static class SharedAccessSignature
{
    /// <summary>Creates a token <c>SharedAccessSignature sr=…&amp;sig=…&amp;se=…[&amp;skn=…]</c>.</summary>
    /// <param name="resourceUri">For example <c>myhub.azure-devices.net</c> (service) or <c>myhub.azure-devices.net/devices/d1</c> (device).</param>
    /// <param name="base64Key">The shared access key, base64.</param>
    /// <param name="expiresOn">When the token expires.</param>
    /// <param name="keyName">The policy name (<c>skn</c>) for service policies; null for device keys.</param>
    public static string Create(string resourceUri, string base64Key, DateTimeOffset expiresOn, string? keyName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(base64Key);
        var expiry = expiresOn.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var encodedUri = WebUtility.UrlEncode(resourceUri);
        var signature = Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(base64Key), Encoding.UTF8.GetBytes(encodedUri + "\n" + expiry)));
        var token = $"SharedAccessSignature sr={encodedUri}&sig={WebUtility.UrlEncode(signature)}&se={expiry}";
        return string.IsNullOrEmpty(keyName) ? token : token + "&skn=" + WebUtility.UrlEncode(keyName);
    }

    /// <summary>
    /// The device key of a symmetric-key enrollment group: HMAC-SHA256 of the registration id with the group key.
    /// </summary>
    public static string DeriveDeviceKey(string base64GroupKey, string registrationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(base64GroupKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(registrationId);
        return Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(base64GroupKey), Encoding.UTF8.GetBytes(registrationId)));
    }
}
