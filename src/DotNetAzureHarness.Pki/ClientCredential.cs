using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DotNetAzureHarness.Pki;

/// <summary>A client key and its certificate (and the issuing CA certificate, when there is one).</summary>
public sealed class ClientCredential : IDisposable
{
    /// <summary>Creates the credential. It takes ownership of <paramref name="key"/> and <paramref name="certificate"/>.</summary>
    public ClientCredential(ECDsa key, X509Certificate2 certificate, X509Certificate2? issuer = null)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        Certificate = certificate ?? throw new ArgumentNullException(nameof(certificate));
        Issuer = issuer;
    }

    /// <summary>The private key.</summary>
    public ECDsa Key { get; }

    /// <summary>The certificate (public part only).</summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>The certificate of the CA that signed it; null for a self-signed certificate.</summary>
    public X509Certificate2? Issuer { get; }

    /// <summary>The private key, PKCS#8 PEM.</summary>
    public string KeyPem => EcKeys.ExportPrivateKeyPem(Key);

    /// <summary>The certificate, PEM.</summary>
    public string CertificatePem => Pem.Certificate(Certificate);

    /// <summary>Leaf then issuer: what a client presents so that the server finds the CA it trusts.</summary>
    public string ChainPem => Issuer is null ? CertificatePem : Pem.Chain([Certificate, Issuer]);

    /// <summary>A certificate bound to the private key, for TLS client authentication (dispose it after use).</summary>
    public X509Certificate2 WithPrivateKey() => Certificate.CopyWithPrivateKey(Key);

    /// <summary>Writes the key, the certificate and, when asked, the chain.</summary>
    public void Save(string keyPath, string certificatePath, string? chainPath = null)
    {
        Pem.WriteFile(keyPath, KeyPem);
        Pem.WriteFile(certificatePath, CertificatePem);
        if (chainPath is not null)
            Pem.WriteFile(chainPath, ChainPem);
    }

    /// <summary>Loads a key and a certificate (or chain: the first certificate is the leaf, the second the issuer).</summary>
    public static ClientCredential FromPem(string certificateOrChainPem, string keyPem)
    {
        var certs = Pem.ReadCertificates(certificateOrChainPem);
        if (certs.Count == 0)
            throw new FormatException("No certificate in the PEM text.");
        return new ClientCredential(EcKeys.ImportPem(keyPem), certs[0], certs.Count > 1 ? certs[1] : null);
    }

    /// <summary>
    /// A self-signed client certificate, for services that store only its thumbprint. No extensions.
    /// </summary>
    public static ClientCredential CreateSelfSigned(string commonName, DateTimeOffset? now = null, TimeSpan? validity = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        var key = EcKeys.CreateP384();
        try
        {
            var cert = PkiDefaults.Request(commonName, key).CreateSelfSigned(at - PkiDefaults.LeafBackdate, at + (validity ?? PkiDefaults.SelfSignedValidity));
            using (cert)
                return new ClientCredential(key, X509CertificateLoader.LoadCertificate(cert.RawData));
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Key.Dispose();
        Certificate.Dispose();
        Issuer?.Dispose();
    }
}
