using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DotNetAzureHarness.Pki;

/// <summary>What a user interface shows about a certificate.</summary>
/// <param name="Subject">Subject distinguished name.</param>
/// <param name="Issuer">Issuer distinguished name.</param>
/// <param name="NotBefore">Start of validity, UTC.</param>
/// <param name="NotAfter">End of validity, UTC.</param>
/// <param name="DaysLeft">Whole days left (floor); negative once expired.</param>
/// <param name="Sha1Thumbprint">SHA-1 thumbprint, uppercase hex (what IoT Hub shows for a self-signed certificate).</param>
/// <param name="Sha256Thumbprint">SHA-256 thumbprint, uppercase hex.</param>
/// <param name="IsCa">BasicConstraints CA=true.</param>
/// <param name="IsSelfSigned">Subject equals issuer.</param>
public sealed record CertificateSummary(
    string Subject,
    string Issuer,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    int DaysLeft,
    string Sha1Thumbprint,
    string Sha256Thumbprint,
    bool IsCa,
    bool IsSelfSigned)
{
    /// <summary>Summarises a certificate.</summary>
    public static CertificateSummary Of(X509Certificate2 certificate, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var at = now ?? DateTimeOffset.UtcNow;
        var notAfter = new DateTimeOffset(certificate.NotAfter.ToUniversalTime());
        return new CertificateSummary(
            certificate.Subject,
            certificate.Issuer,
            new DateTimeOffset(certificate.NotBefore.ToUniversalTime()),
            notAfter,
            (int)Math.Floor((notAfter - at).TotalDays),
            certificate.GetCertHashString(HashAlgorithmName.SHA1),
            certificate.GetCertHashString(HashAlgorithmName.SHA256),
            certificate.BasicConstraints() is { CertificateAuthority: true },
            certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData));
    }

    /// <summary>Summarises the first certificate in a PEM text (keys in the same text are ignored).</summary>
    public static CertificateSummary OfFirstIn(string pemText, DateTimeOffset? now = null)
    {
        var certs = Pem.ReadCertificates(pemText);
        if (certs.Count == 0)
            throw new FormatException("No certificate in the PEM text.");
        try
        {
            return Of(certs[0], now);
        }
        finally
        {
            foreach (var c in certs)
                c.Dispose();
        }
    }
}

/// <summary>The outcome of a chain validation.</summary>
/// <param name="IsValid">True when a chain to one of the trust anchors was built with no problem.</param>
/// <param name="Problems">The chain status messages, empty when valid.</param>
/// <param name="Subjects">The subjects of the built chain, leaf first.</param>
public sealed record ChainValidation(bool IsValid, IReadOnlyList<string> Problems, IReadOnlyList<string> Subjects);

/// <summary>How <see cref="ChainValidator"/> checks a chain.</summary>
public sealed record ChainValidationOptions
{
    /// <summary>The moment of the check. Default: now.</summary>
    public DateTimeOffset? At { get; init; }

    /// <summary>Require the clientAuth extended key usage on the leaf. Default: true.</summary>
    public bool RequireClientAuth { get; init; } = true;

    /// <summary>
    /// OIDs of non-standard critical extensions to accept, on the <b>leaf only</b>: any other unknown critical extension is
    /// still refused, and the CAs must be clean. Some services put their own extension in the certificates they issue.
    /// </summary>
    public IReadOnlyCollection<string> ToleratedLeafExtensions { get; init; } = [];

    /// <summary>Check revocation online (the CRL address is in the certificate). An unreachable CRL is a failure (fail closed).</summary>
    public bool CheckRevocationOnline { get; init; }

    /// <summary>Timeout for CRL retrieval. Default 10 s.</summary>
    public TimeSpan UrlRetrievalTimeout { get; init; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Validates a leaf against explicit trust anchors only (never the machine store): the same question a service
/// answers before looking at its own registrations. No revocation check unless asked.
/// </summary>
public static class ChainValidator
{
    private const string BasicConstraintsOid = "2.5.29.19";
    private const string KeyUsageOid = "2.5.29.15";
    private const X509ChainStatusFlags ToleratedOnLeaf = X509ChainStatusFlags.HasNotSupportedCriticalExtension | X509ChainStatusFlags.InvalidExtension;

    /// <summary>Validates <paramref name="leaf"/>.</summary>
    /// <param name="leaf">The certificate to check.</param>
    /// <param name="trustAnchors">The CAs to trust (for example a root CA).</param>
    /// <param name="intermediates">Extra certificates that may be needed to build the path (for example an issuing CA).</param>
    /// <param name="at">The moment of the check. Default: now.</param>
    /// <param name="requireClientAuth">Also require the clientAuth extended key usage.</param>
    public static ChainValidation Validate(X509Certificate2 leaf, IEnumerable<X509Certificate2> trustAnchors, IEnumerable<X509Certificate2>? intermediates = null,
        DateTimeOffset? at = null, bool requireClientAuth = true) =>
        Validate(leaf, trustAnchors, intermediates, new ChainValidationOptions { At = at, RequireClientAuth = requireClientAuth });

    /// <summary>Validates <paramref name="leaf"/> with explicit options.</summary>
    public static ChainValidation Validate(X509Certificate2 leaf, IEnumerable<X509Certificate2> trustAnchors, IEnumerable<X509Certificate2>? intermediates, ChainValidationOptions options)
    {
        ArgumentNullException.ThrowIfNull(leaf);
        ArgumentNullException.ThrowIfNull(trustAnchors);
        ArgumentNullException.ThrowIfNull(options);
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.RevocationMode = options.CheckRevocationOnline ? X509RevocationMode.Online : X509RevocationMode.NoCheck;
        chain.ChainPolicy.RevocationFlag = X509RevocationFlag.EntireChain;
        chain.ChainPolicy.UrlRetrievalTimeout = options.UrlRetrievalTimeout;
        chain.ChainPolicy.DisableCertificateDownloads = !options.CheckRevocationOnline;
        chain.ChainPolicy.VerificationTime = (options.At ?? DateTimeOffset.UtcNow).UtcDateTime;
        chain.ChainPolicy.CustomTrustStore.AddRange(trustAnchors.ToArray());
        if (intermediates is not null)
            chain.ChainPolicy.ExtraStore.AddRange(intermediates.ToArray());
        if (options.RequireClientAuth)
            chain.ChainPolicy.ApplicationPolicy.Add(new Oid(PkiDefaults.ClientAuthOid));

        chain.Build(leaf);
        var problems = new List<string>();
        for (var i = 0; i < chain.ChainElements.Count; i++)
        {
            var element = chain.ChainElements[i];
            var status = element.ChainElementStatus.Aggregate(X509ChainStatusFlags.NoError, (all, s) => all | s.Status);
            if (i == 0 && options.ToleratedLeafExtensions.Count > 0)
                status &= ~ToleratedOnLeaf;
            if (status != X509ChainStatusFlags.NoError)
                problems.Add($"{element.Certificate.Subject}: {status}");
        }

        // Errors that are not tied to one element (for example a chain that does not reach a trusted root).
        foreach (var s in chain.ChainStatus)
        {
            var flag = options.ToleratedLeafExtensions.Count > 0 ? s.Status & ~ToleratedOnLeaf : s.Status;
            if (flag != X509ChainStatusFlags.NoError && !problems.Any(p => p.Contains(flag.ToString(), StringComparison.Ordinal)))
                problems.Add($"chain: {flag}");
        }

        if (options.ToleratedLeafExtensions.Count > 0)
        {
            // The tolerance is by name: any other critical extension that is not a standard one is refused.
            foreach (var e in leaf.Extensions.Where(e => e.Critical && e.Oid?.Value is not (BasicConstraintsOid or KeyUsageOid)
                                                          && !options.ToleratedLeafExtensions.Contains(e.Oid?.Value ?? "")
                                                          && e is not X509EnhancedKeyUsageExtension))
                problems.Add($"unknown critical extension {e.Oid?.Value}");
        }

        var subjects = chain.ChainElements.Select(e => e.Certificate.Subject).ToList();
        return new ChainValidation(problems.Count == 0 && chain.ChainElements.Count > 0, problems, subjects);
    }
}
