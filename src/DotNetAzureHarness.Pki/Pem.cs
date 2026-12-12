using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace DotNetAzureHarness.Pki;

/// <summary>
/// PEM text: base64 of DER wrapped at 64 characters (RFC 7468), LF line ends, files in UTF-8 without BOM
/// (a BOM before <c>-----BEGIN</c> makes some parsers reject the file).
/// </summary>
public static class Pem
{
    /// <summary>Label of a certificate.</summary>
    public const string CertificateLabel = "CERTIFICATE";

    /// <summary>Label of a PKCS#8 private key.</summary>
    public const string PrivateKeyLabel = "PRIVATE KEY";

    /// <summary>Label of a SubjectPublicKeyInfo public key.</summary>
    public const string PublicKeyLabel = "PUBLIC KEY";

    /// <summary>Label of a PKCS#10 certificate signing request.</summary>
    public const string CsrLabel = "CERTIFICATE REQUEST";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Encodes DER bytes as one PEM block ending with a line feed.</summary>
    public static string Encode(string label, ReadOnlySpan<byte> der)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        return new string(PemEncoding.Write(label, der)) + "\n";
    }

    /// <summary>The certificate as one PEM block.</summary>
    public static string Certificate(X509Certificate2 certificate) => Encode(CertificateLabel, (certificate ?? throw new ArgumentNullException(nameof(certificate))).RawData);

    /// <summary>
    /// Several certificates in order (leaf first). <paramref name="trailingNewline"/> false removes the final line feed:
    /// the Event Grid service answers 400 "must be in valid PEM format" to a CA certificate file that ends with one (WPC, 2026-11-22).
    /// </summary>
    public static string Chain(IEnumerable<X509Certificate2> certificates, bool trailingNewline = true)
    {
        var text = string.Concat(certificates.Select(Certificate));
        return trailingNewline ? text : text.TrimEnd('\n');
    }

    /// <summary>All CERTIFICATE blocks of a text, in order; other blocks (keys, CSRs) are ignored.</summary>
    public static IReadOnlyList<X509Certificate2> ReadCertificates(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new List<X509Certificate2>();
        var rest = text.AsSpan();
        while (PemEncoding.TryFind(rest, out var fields))
        {
            if (rest[fields.Label].SequenceEqual(CertificateLabel))
            {
                var der = Convert.FromBase64String(new string(rest[fields.Base64Data]));
                result.Add(X509CertificateLoader.LoadCertificate(der));
            }

            rest = rest[fields.Location.End..];
        }

        return result;
    }

    /// <summary>The DER bytes of the first block with <paramref name="label"/>; throws when there is none.</summary>
    public static byte[] ReadFirst(string text, string label)
    {
        var rest = text.AsSpan();
        while (PemEncoding.TryFind(rest, out var fields))
        {
            if (rest[fields.Label].SequenceEqual(label))
                return Convert.FromBase64String(new string(rest[fields.Base64Data]));
            rest = rest[fields.Location.End..];
        }

        throw new FormatException($"No '{label}' PEM block found.");
    }

    /// <summary>Writes text in UTF-8 without BOM, creating the folder.</summary>
    public static void WriteFile(string path, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, text, Utf8NoBom);
    }
}

/// <summary>ECC P-384 keys, the key type of every certificate made by this library.</summary>
public static class EcKeys
{
    /// <summary>A new P-384 key pair.</summary>
    public static ECDsa CreateP384() => ECDsa.Create(ECCurve.NamedCurves.nistP384);

    /// <summary>The private key as PKCS#8 PEM (<c>PRIVATE KEY</c>), the format the Azure CLI and OpenSSL read.</summary>
    public static string ExportPrivateKeyPem(ECDsa key) => Pem.Encode(Pem.PrivateKeyLabel, (key ?? throw new ArgumentNullException(nameof(key))).ExportPkcs8PrivateKey());

    /// <summary>The public key as SubjectPublicKeyInfo PEM (<c>PUBLIC KEY</c>).</summary>
    public static string ExportPublicKeyPem(ECDsa key) => Pem.Encode(Pem.PublicKeyLabel, (key ?? throw new ArgumentNullException(nameof(key))).ExportSubjectPublicKeyInfo());

    /// <summary>Imports a private or public EC key from PEM.</summary>
    public static ECDsa ImportPem(string pem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pem);
        var key = ECDsa.Create();
        key.ImportFromPem(pem);
        return key;
    }
}
