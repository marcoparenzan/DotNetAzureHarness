using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DotNetAzureHarness.Pki;

/// <summary>The defaults (verified live with DPS, Azure Device Registry, IoT Hub and Event Grid).</summary>
public static class PkiDefaults
{
    /// <summary>Hash paired with P-384.</summary>
    public static readonly HashAlgorithmName Hash = HashAlgorithmName.SHA384;

    /// <summary>CA validity: 1825 days.</summary>
    public static readonly TimeSpan CaValidity = TimeSpan.FromDays(1825);

    /// <summary>
    /// A CA is valid from one day ago: a certificate issued with a slightly earlier clock must not start before its issuer
    /// (.NET refuses it), and the day also covers clock skew with the services.
    /// </summary>
    public static readonly TimeSpan CaBackdate = TimeSpan.FromDays(1);

    /// <summary>Validity of a client certificate issued by a local CA: 30 days.</summary>
    public static readonly TimeSpan ClientValidity = TimeSpan.FromDays(30);

    /// <summary>Self-signed client certificate validity: 365 days.</summary>
    public static readonly TimeSpan SelfSignedValidity = TimeSpan.FromDays(365);

    /// <summary>Proof-of-possession certificate validity: 2 days (needed only for the verification).</summary>
    public static readonly TimeSpan VerificationValidity = TimeSpan.FromDays(2);

    /// <summary>Leaf certificates start 5 minutes ago, against clock skew with the service.</summary>
    public static readonly TimeSpan LeafBackdate = TimeSpan.FromMinutes(5);

    /// <summary>OID of the TLS client authentication extended key usage.</summary>
    public const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";

    /// <summary>A random positive 128-bit serial number (the top bit is cleared: a DER INTEGER is signed).</summary>
    public static byte[] NewSerialNumber()
    {
        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        return serial;
    }

    internal static CertificateRequest Request(string commonName, ECDsa key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commonName);
        ArgumentNullException.ThrowIfNull(key);
        // X500DistinguishedNameBuilder escapes commas, plus signs and quotes, so a CN cannot inject other attributes.
        var name = new X500DistinguishedNameBuilder();
        name.AddCommonName(commonName);
        return new CertificateRequest(name.Build(), key, Hash);
    }

    internal static void AddClientLeafExtensions(CertificateRequest request)
    {
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ClientAuthOid)], false));
    }
}
