using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;

namespace DotNetAzureHarness.Pki.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pki-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(Path))
            Directory.Delete(Path, recursive: true);
    }
}

public class PkiTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Pem_is_lf_only_64_columns_and_ends_with_newline()
    {
        var pem = Pem.Encode("CERTIFICATE", new byte[100]);
        Assert.DoesNotContain("\r", pem);
        Assert.StartsWith("-----BEGIN CERTIFICATE-----\n", pem);
        Assert.EndsWith("-----END CERTIFICATE-----\n", pem);
        Assert.All(pem.Split('\n').Where(l => !l.StartsWith("-----") && l.Length > 0), l => Assert.True(l.Length <= 64));
    }

    [Fact]
    public void Pem_files_have_no_bom()
    {
        using var dir = new TempDir();
        var path = System.IO.Path.Combine(dir.Path, "x.pem");
        Pem.WriteFile(path, Pem.Encode("CERTIFICATE", new byte[3]));
        Assert.Equal((byte)'-', File.ReadAllBytes(path)[0]);
    }

    [Fact]
    public void Ca_has_the_wpc_extensions_and_backdated_validity()
    {
        using var ca = CertificateAuthority.Create("Shipyard Test CA", T0);
        var c = ca.Certificate;

        Assert.Equal("CN=Shipyard Test CA", c.Subject);
        var bc = c.Extensions.OfType<X509BasicConstraintsExtension>().Single();
        Assert.True(bc.CertificateAuthority && bc.Critical && !bc.HasPathLengthConstraint);
        var ku = c.Extensions.OfType<X509KeyUsageExtension>().Single();
        Assert.Equal(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, ku.KeyUsages);
        Assert.True(ku.Critical);
        Assert.Single(c.Extensions.OfType<X509SubjectKeyIdentifierExtension>());
        Assert.Equal(T0.AddDays(-1), new DateTimeOffset(c.NotBefore.ToUniversalTime()));
        Assert.Equal(T0.AddDays(1825), new DateTimeOffset(c.NotAfter.ToUniversalTime()));
        Assert.Equal("1.2.840.10045.2.1", c.PublicKey.Oid.Value); // EC
        Assert.Equal(384, c.GetECDsaPublicKey()!.KeySize);
        Assert.Equal("1.2.840.10045.4.3.3", c.SignatureAlgorithm.Value); // ecdsa-with-SHA384
    }

    [Fact]
    public void Issued_credential_is_a_client_leaf_that_chains_to_the_ca()
    {
        using var ca = CertificateAuthority.Create("Fleet CA", T0);
        using var cred = ca.IssueCredential("robot-01", T0.AddHours(1));
        var leaf = cred.Certificate;

        Assert.Equal("CN=robot-01", leaf.Subject);
        Assert.Equal(ca.Certificate.Subject, leaf.Issuer);
        var bc = leaf.Extensions.OfType<X509BasicConstraintsExtension>().Single();
        Assert.False(bc.CertificateAuthority);
        Assert.True(bc.Critical);
        Assert.Equal(X509KeyUsageFlags.DigitalSignature, leaf.Extensions.OfType<X509KeyUsageExtension>().Single().KeyUsages);
        Assert.Equal(PkiDefaults.ClientAuthOid, leaf.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages[0].Value);
        Assert.Equal(T0.AddHours(1).AddMinutes(-5), new DateTimeOffset(leaf.NotBefore.ToUniversalTime()));
        Assert.Equal(T0.AddHours(1).AddDays(30), new DateTimeOffset(leaf.NotAfter.ToUniversalTime()));
        Assert.Equal(16, leaf.SerialNumberBytes.Length);
        Assert.True((leaf.SerialNumberBytes.Span[0] & 0x80) == 0, "serial must be positive"); // big-endian, as written

        var result = ChainValidator.Validate(leaf, [ca.Certificate], at: T0.AddDays(1));
        Assert.True(result.IsValid, string.Join("; ", result.Problems));
        Assert.Equal(["CN=robot-01", "CN=Fleet CA"], result.Subjects);

        var chain = Pem.ReadCertificates(cred.ChainPem);
        Assert.Equal(2, chain.Count);
        Assert.Equal(leaf.Thumbprint, chain[0].Thumbprint);
        Assert.Equal(ca.Certificate.Thumbprint, chain[1].Thumbprint);
    }

    [Fact]
    public void Leaf_never_starts_before_its_ca()
    {
        using var ca = CertificateAuthority.Create("CA", T0);
        using var cred = ca.IssueCredential("d1", T0.AddDays(-1)); // the "simulated clock" case of WPC
        Assert.Equal(ca.Certificate.NotBefore, cred.Certificate.NotBefore);
    }

    [Fact]
    public void Leaf_from_another_ca_does_not_validate()
    {
        using var ca = CertificateAuthority.Create("CA one", T0);
        using var other = CertificateAuthority.Create("CA two", T0);
        using var cred = other.IssueCredential("d1", T0);
        Assert.False(ChainValidator.Validate(cred.Certificate, [ca.Certificate], at: T0.AddHours(1)).IsValid);
    }

    [Fact]
    public void Expired_leaf_does_not_validate()
    {
        using var ca = CertificateAuthority.Create("CA", T0);
        using var cred = ca.IssueCredential("d1", T0);
        var r = ChainValidator.Validate(cred.Certificate, [ca.Certificate], at: T0.AddDays(31));
        Assert.False(r.IsValid);
        Assert.Contains(r.Problems, p => p.Contains("NotTimeValid", StringComparison.Ordinal));
    }

    [Fact]
    public void Common_name_cannot_inject_attributes()
    {
        using var ca = CertificateAuthority.Create("CA", T0);
        using var cred = ca.IssueCredential("evil, O=Contoso", T0);
        var rdns = cred.Certificate.SubjectName.EnumerateRelativeDistinguishedNames().ToList();
        Assert.Single(rdns);
        Assert.Equal("evil, O=Contoso", rdns[0].GetSingleElementValue());
    }

    [Fact]
    public void FromPem_refuses_a_non_ca_certificate()
    {
        using var self = ClientCredential.CreateSelfSigned("d1", T0);
        Assert.Throws<ArgumentException>(() => CertificateAuthority.FromPem(self.CertificatePem, self.KeyPem));
    }

    [Fact]
    public void Verification_certificate_has_the_code_as_cn_and_is_signed_by_the_ca()
    {
        using var ca = CertificateAuthority.Create("CA", T0);
        using var v = ca.IssueVerificationCertificate("7F3A9C", T0);
        Assert.Equal("CN=7F3A9C", v.Subject);
        Assert.Equal(T0.AddDays(2), new DateTimeOffset(v.NotAfter.ToUniversalTime()));
        Assert.False(v.HasPrivateKey);
        Assert.True(ChainValidator.Validate(v, [ca.Certificate], at: T0.AddHours(1), requireClientAuth: false).IsValid);
    }

    [Fact]
    public void Csr_has_the_registration_id_and_base64_der_for_dps()
    {
        using var csr = SigningRequest.Create("robot-01");
        Assert.True(SigningRequest.IsValidFor(csr.Der, "robot-01"));
        Assert.False(SigningRequest.IsValidFor(csr.Der, "robot-02"));
        Assert.Equal(csr.Der, Convert.FromBase64String(csr.Base64Der));
        Assert.DoesNotContain("-----", csr.Base64Der);
        Assert.StartsWith("-----BEGIN CERTIFICATE REQUEST-----\n", csr.Pem);
        var tampered = (byte[])csr.Der.Clone();
        tampered[^1] ^= 0xFF;
        Assert.False(SigningRequest.IsValidFor(tampered, "robot-01"));
    }

    [Fact]
    public void Csr_key_binds_to_the_certificate_issued_for_it()
    {
        using var csr = SigningRequest.Create("robot-01");
        using var ca = CertificateAuthority.Create("Issuing CA stand-in", T0);
        using var issued = ca.IssueClientCertificate("robot-01", csr.Key, T0);
        using var bound = csr.Bind(issued);
        Assert.True(bound.HasPrivateKey);
    }

    [Fact]
    public void Self_signed_certificate_lasts_a_year()
    {
        using var cred = ClientCredential.CreateSelfSigned("robot-01", T0);
        var s = CertificateSummary.Of(cred.Certificate, T0);
        Assert.True(s.IsSelfSigned);
        Assert.False(s.IsCa);
        Assert.Equal(365, s.DaysLeft); // NotAfter = T0 + 365 days; the 5-minute backdate moves only NotBefore
        Assert.Equal(40, s.Sha1Thumbprint.Length);
        Assert.Equal(cred.Certificate.Thumbprint, s.Sha1Thumbprint);
    }

    [Fact]
    public void Summary_of_first_certificate_ignores_keys_in_the_same_file()
    {
        using var ca = CertificateAuthority.Create("CA", T0);
        using var cred = ca.IssueCredential("d1", T0);
        var s = CertificateSummary.OfFirstIn(cred.KeyPem + cred.ChainPem, T0);
        Assert.Equal("CN=d1", s.Subject);
        Assert.Equal("CN=CA", s.Issuer);
        Assert.Equal(30, s.DaysLeft);
    }

    [Fact]
    public void Only_the_named_extension_is_tolerated_and_only_on_the_leaf()
    {
        const string oid = "1.2.3.4.5";
        using var ca = CertificateAuthority.Create("CA", T0);
        using var key = EcKeys.CreateP384();
        var request = new CertificateRequest("CN=c1", key, HashAlgorithmName.SHA384);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(PkiDefaults.ClientAuthOid)], false));
        request.CertificateExtensions.Add(new X509Extension(new Oid(oid), [0x04, 0x01, 0x00], critical: true));
        using var leaf = request.Create(ca.Certificate, T0.AddMinutes(-5), T0.AddDays(7), PkiDefaults.NewSerialNumber());

        var at = T0.AddHours(1);
        Assert.False(ChainValidator.Validate(leaf, [ca.Certificate], at: at).IsValid);
        var named = ChainValidator.Validate(leaf, [ca.Certificate], null, new ChainValidationOptions { At = at, ToleratedLeafExtensions = [oid] });
        Assert.True(named.IsValid, string.Join("; ", named.Problems));
        var other = ChainValidator.Validate(leaf, [ca.Certificate], null, new ChainValidationOptions { At = at, ToleratedLeafExtensions = ["9.9.9"] });
        Assert.False(other.IsValid);
    }
}
