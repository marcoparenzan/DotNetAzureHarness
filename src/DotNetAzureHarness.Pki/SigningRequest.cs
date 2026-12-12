using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DotNetAzureHarness.Pki;

/// <summary>
/// A client key and its PKCS#10 request. Only the request is sent to the service that signs it; the private key stays here.
/// </summary>
public sealed class SigningRequest : IDisposable
{
    private SigningRequest(string commonName, ECDsa key, byte[] der)
    {
        CommonName = commonName;
        Key = key;
        Der = der;
    }

    /// <summary>The common name.</summary>
    public string CommonName { get; }

    /// <summary>The private key (P-384).</summary>
    public ECDsa Key { get; }

    /// <summary>The request, DER.</summary>
    public byte[] Der { get; }

    /// <summary>The request, PEM (<c>CERTIFICATE REQUEST</c>).</summary>
    public string Pem => DotNetAzureHarness.Pki.Pem.Encode(DotNetAzureHarness.Pki.Pem.CsrLabel, Der);

    /// <summary>Base64 DER without PEM armor (the form REST APIs such as DPS expect).</summary>
    public string Base64Der => Convert.ToBase64String(Der);

    /// <summary>The private key, PKCS#8 PEM.</summary>
    public string KeyPem => EcKeys.ExportPrivateKeyPem(Key);

    /// <summary>Creates a new P-384 key and its request.</summary>
    public static SigningRequest Create(string commonName)
    {
        var key = EcKeys.CreateP384();
        try
        {
            return new SigningRequest(commonName, key, PkiDefaults.Request(commonName, key).CreateSigningRequest());
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    /// <summary>Writes the private key and the request.</summary>
    public void Save(string keyPath, string csrPath)
    {
        DotNetAzureHarness.Pki.Pem.WriteFile(keyPath, KeyPem);
        DotNetAzureHarness.Pki.Pem.WriteFile(csrPath, Pem);
    }

    /// <summary>
    /// Checks a request the way the Azure CLI does before sending it: valid signature and exactly one CN equal to the expected one.
    /// </summary>
    public static bool IsValidFor(byte[] der, string commonName)
    {
        try
        {
            var request = CertificateRequest.LoadSigningRequest(der, HashAlgorithmName.SHA384, CertificateRequestLoadOptions.Default);
            var cns = request.SubjectName.EnumerateRelativeDistinguishedNames()
                .Where(r => r.GetSingleElementType().Value == "2.5.4.3")
                .Select(r => r.GetSingleElementValue())
                .ToList();
            return cns.Count == 1 && cns[0] == commonName;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Binds the issued certificate to this key, for TLS client authentication.</summary>
    public X509Certificate2 Bind(X509Certificate2 issuedLeaf) => issuedLeaf.CopyWithPrivateKey(Key);

    /// <inheritdoc />
    public void Dispose() => Key.Dispose();
}
