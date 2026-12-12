using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetAzureHarness.Pki.Payload;

/// <summary>The manifest that travels with a payload: version, ECDSA signature (hex) and SHA-256 (hex), as in WPC notebook 16.</summary>
/// <param name="Version">The payload version, for example 1.0.0.</param>
/// <param name="Sig">ECDSA P-384 / SHA-384 signature, IEEE P1363 (r||s), lowercase hex.</param>
/// <param name="Sha256">SHA-256 of the payload bytes, lowercase hex.</param>
public sealed record PayloadManifest(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("sig")] string Sig,
    [property: JsonPropertyName("sha256")] string Sha256)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>The manifest as JSON.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Reads a manifest.</summary>
    public static PayloadManifest Parse(string json) =>
        JsonSerializer.Deserialize<PayloadManifest>(json) ?? throw new FormatException("Empty manifest.");
}

/// <summary>The device's answer when it checks a payload.</summary>
public enum PayloadCheck
{
    /// <summary>Hash and signature match.</summary>
    Ok,

    /// <summary>The bytes differ from those the server hashed: the file was altered.</summary>
    HashMismatch,

    /// <summary>The hash matches the manifest but the signature does not: the manifest was not made with the server key.</summary>
    InvalidSignature,
}

/// <summary>
/// A signed file (like a firmware): the server signs the exact bytes with its private key; the device, which holds only the
/// public key, checks the hash first (a clearer "file altered" answer), then the signature.
/// </summary>
public static class SignedPayload
{
    /// <summary>UTF-8 without BOM: the bytes that are signed are the bytes written to disk.</summary>
    public static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text ?? throw new ArgumentNullException(nameof(text)));

    /// <summary>Server side: signs <paramref name="content"/>.</summary>
    public static PayloadManifest Sign(ReadOnlySpan<byte> content, string version, ECDsa signingKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentNullException.ThrowIfNull(signingKey);
        var sig = signingKey.SignData(content, HashAlgorithmName.SHA384, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new PayloadManifest(version, Convert.ToHexStringLower(sig), Convert.ToHexStringLower(SHA256.HashData(content)));
    }

    /// <summary>Device side: checks hash then signature with the public key.</summary>
    public static PayloadCheck Verify(ReadOnlySpan<byte> content, PayloadManifest manifest, ECDsa publicKey)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(publicKey);
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(content)), manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            return PayloadCheck.HashMismatch;
        byte[] signature;
        try
        {
            signature = Convert.FromHexString(manifest.Sig);
        }
        catch (FormatException)
        {
            return PayloadCheck.InvalidSignature;
        }

        return publicKey.VerifyData(content, signature, HashAlgorithmName.SHA384, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
            ? PayloadCheck.Ok
            : PayloadCheck.InvalidSignature;
    }

    /// <summary>
    /// Server side: writes <c>{name}-{version}{extension}</c> and <c>{name}-{version}.json</c> to the outbox
    /// (WPC used <c>thermostat-1.0.0.ps1</c>).
    /// </summary>
    public static (string Content, string Manifest) Publish(string outbox, string name, string version, ReadOnlySpan<byte> content, ECDsa signingKey, string extension = ".ps1")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outbox);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || version.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("Name and version must be valid file names.");
        Directory.CreateDirectory(outbox);
        var manifest = Sign(content, version, signingKey);
        var contentPath = Path.Combine(outbox, $"{name}-{version}{extension}");
        var manifestPath = Path.Combine(outbox, $"{name}-{version}.json");
        File.WriteAllBytes(contentPath, content.ToArray());
        Pem.WriteFile(manifestPath, manifest.ToJson());
        return (contentPath, manifestPath);
    }
}
