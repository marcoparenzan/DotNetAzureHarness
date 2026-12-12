using DotNetAzureHarness.Pki.Payload;

namespace DotNetAzureHarness.Pki.Tests;

public class PayloadTests
{
    private const string V1 = "function Get-Telemetry { @{ temperature = 21.5 } }";

    [Fact]
    public void Signed_payload_verifies_with_the_public_key_only()
    {
        using var server = EcKeys.CreateP384();
        using var device = EcKeys.ImportPem(EcKeys.ExportPublicKeyPem(server));
        var bytes = SignedPayload.Utf8(V1);

        var manifest = SignedPayload.Sign(bytes, "1.0.0", server);

        Assert.Equal(PayloadCheck.Ok, SignedPayload.Verify(bytes, manifest, device));
        Assert.Equal(192, manifest.Sig.Length); // P-384 P1363 = 96 bytes = 192 hex chars
        Assert.Equal(manifest.Sig.ToLowerInvariant(), manifest.Sig);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => SignedPayload.Sign(bytes, "x", device));
    }

    [Fact]
    public void Altered_file_is_a_hash_mismatch_and_forged_manifest_is_an_invalid_signature()
    {
        using var server = EcKeys.CreateP384();
        using var attacker = EcKeys.CreateP384();
        var bytes = SignedPayload.Utf8(V1);
        var manifest = SignedPayload.Sign(bytes, "1.0.0", server);
        var altered = SignedPayload.Utf8(V1.Replace("21.5", "99"));

        Assert.Equal(PayloadCheck.HashMismatch, SignedPayload.Verify(altered, manifest, server));
        var forged = SignedPayload.Sign(altered, "1.0.0", attacker);
        Assert.Equal(PayloadCheck.InvalidSignature, SignedPayload.Verify(altered, forged, server));
        Assert.Equal(PayloadCheck.InvalidSignature, SignedPayload.Verify(bytes, manifest with { Sig = "zz" }, server));
    }

    [Fact]
    public void Manifest_json_uses_the_wpc_field_names()
    {
        var m = new PayloadManifest("2.0.0", "ab", "cd");
        var json = m.ToJson();
        Assert.Contains("\"version\": \"2.0.0\"", json);
        Assert.Contains("\"sig\": \"ab\"", json);
        Assert.Contains("\"sha256\": \"cd\"", json);
        Assert.Equal(m, PayloadManifest.Parse(json));
    }

    [Fact]
    public void Publish_writes_content_and_manifest_to_the_outbox()
    {
        using var dir = new TempDir();
        using var server = EcKeys.CreateP384();
        var (content, manifest) = SignedPayload.Publish(dir.Path, "thermostat", "1.0.0", SignedPayload.Utf8(V1), server);
        Assert.EndsWith("thermostat-1.0.0.ps1", content);
        Assert.EndsWith("thermostat-1.0.0.json", manifest);
        Assert.Equal(PayloadCheck.Ok, SignedPayload.Verify(File.ReadAllBytes(content), PayloadManifest.Parse(File.ReadAllText(manifest)), server));
    }

    [Fact]
    public void Store_activates_rejects_and_rolls_back()
    {
        using var dir = new TempDir();
        using var server = EcKeys.CreateP384();
        var store = new PayloadStore(dir.Path);
        static bool Works(string path) => File.ReadAllText(path).Contains("temperature", StringComparison.Ordinal);

        var v1 = SignedPayload.Utf8(V1);
        var r1 = store.Install(v1, SignedPayload.Sign(v1, "1.0.0", server), server, Works);
        Assert.Equal(InstallOutcome.Activated, r1.Outcome);

        var tampered = SignedPayload.Utf8("function Get-Telemetry { @{ evil = 1 } }");
        var r2 = store.Install(tampered, SignedPayload.Sign(v1, "2.0.0", server), server, Works);
        Assert.Equal(InstallOutcome.Rejected, r2.Outcome);
        Assert.Equal(PayloadCheck.HashMismatch, r2.Check);
        Assert.Equal(V1, File.ReadAllText(store.CurrentPath));

        var broken = SignedPayload.Utf8("function Get-Telemetry { @{ humidity = 40 } }");
        var r3 = store.Install(broken, SignedPayload.Sign(broken, "3.0.0", server), server, Works);
        Assert.Equal(InstallOutcome.RolledBack, r3.Outcome);
        Assert.Equal(V1, File.ReadAllText(store.CurrentPath));

        var r4 = store.Install(broken, SignedPayload.Sign(broken, "3.0.1", server), server, _ => throw new InvalidOperationException("boom"));
        Assert.Equal("boom", r4.Reason);
        Assert.Contains("back to the previous version", r4.ToString());
    }

    [Fact]
    public void First_install_that_fails_leaves_no_current_payload()
    {
        using var dir = new TempDir();
        using var server = EcKeys.CreateP384();
        var store = new PayloadStore(dir.Path);
        var bytes = SignedPayload.Utf8("broken");
        var r = store.Install(bytes, SignedPayload.Sign(bytes, "1.0.0", server), server, _ => false);
        Assert.Equal(InstallOutcome.RolledBack, r.Outcome);
        Assert.False(File.Exists(store.CurrentPath));
    }
}
