using System.Security.Cryptography;

namespace DotNetAzureHarness.Pki.Payload;

/// <summary>What happened to an install.</summary>
public enum InstallOutcome
{
    /// <summary>The check failed; the current payload did not change.</summary>
    Rejected,

    /// <summary>Signature ok, trial passed: the new payload is current.</summary>
    Activated,

    /// <summary>Signature ok but the trial failed: the last known good payload is current again (or none, on a first install).</summary>
    RolledBack,
}

/// <summary>The result of <see cref="PayloadStore.Install"/>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Version">The version that was offered.</param>
/// <param name="Check">The result of the signature check.</param>
/// <param name="Reason">Why the trial failed, when it did.</param>
public sealed record InstallResult(InstallOutcome Outcome, string Version, PayloadCheck Check, string? Reason)
{
    /// <inheritdoc />
    public override string ToString() => Outcome switch
    {
        InstallOutcome.Rejected => $"[{Version}] rejected: {Check}; the current payload does not change.",
        InstallOutcome.Activated => $"[{Version}] signature ok, trial passed: active.",
        _ => $"[{Version}] signature ok but the trial failed ({Reason}): back to the previous version.",
    };
}

/// <summary>
/// The device side of a signed payload: verify before touching anything, keep the running version as last-known-good, promote,
/// run a trial, and roll back if the trial fails. A valid signature proves who wrote the payload, not that it works.
/// </summary>
public sealed class PayloadStore
{
    /// <summary>Creates the store in <paramref name="directory"/>.</summary>
    /// <param name="directory">The device payload folder.</param>
    /// <param name="extension">Extension of the payload files (WPC: <c>.ps1</c>).</param>
    public PayloadStore(string directory, string extension = ".ps1")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);
        CurrentPath = Path.Combine(directory, "current" + extension);
        LastKnownGoodPath = Path.Combine(directory, "last-known-good" + extension);
    }

    /// <summary>The payload in use.</summary>
    public string CurrentPath { get; }

    /// <summary>The previous payload, the way back.</summary>
    public string LastKnownGoodPath { get; }

    /// <summary>Installs <paramref name="content"/>.</summary>
    /// <param name="content">The payload bytes.</param>
    /// <param name="manifest">Its manifest.</param>
    /// <param name="publicKey">The server's public key, the only key the device holds.</param>
    /// <param name="trial">Runs the installed file once; returns false or throws when it does not work.</param>
    public InstallResult Install(byte[] content, PayloadManifest manifest, ECDsa publicKey, Func<string, bool> trial)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(trial);
        var check = SignedPayload.Verify(content, manifest, publicKey);
        if (check != PayloadCheck.Ok)
            return new InstallResult(InstallOutcome.Rejected, manifest.Version, check, null);

        var hadCurrent = File.Exists(CurrentPath);
        if (hadCurrent)
            File.Copy(CurrentPath, LastKnownGoodPath, overwrite: true);
        File.WriteAllBytes(CurrentPath, content);

        string? reason = null;
        try
        {
            if (trial(CurrentPath))
                return new InstallResult(InstallOutcome.Activated, manifest.Version, check, null);
            reason = "the trial returned false";
        }
        catch (Exception ex)
        {
            reason = ex.Message;
        }

        if (hadCurrent)
            File.Copy(LastKnownGoodPath, CurrentPath, overwrite: true);
        else
            File.Delete(CurrentPath); // first install: nothing to go back to
        return new InstallResult(InstallOutcome.RolledBack, manifest.Version, check, reason);
    }
}
