using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetAzureHarness.RestCore.Auth;

/// <summary>
/// Optional convenience for the lab: reuses the session of an existing <c>az login</c> by running
/// <c>az account get-access-token</c>. It is the only place where the library starts a process; nothing else needs the CLI.
/// </summary>
public sealed partial class AzureCliTokenProvider : ITokenProvider
{
    private readonly string? tenantId;
    private readonly TimeProvider time;
    private readonly Func<ProcessStartInfo, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> run;

    /// <summary>Creates the provider.</summary>
    /// <param name="tenantId">Asks the CLI for a token of this tenant; null uses the CLI's current account.</param>
    /// <param name="time">Clock.</param>
    /// <param name="runner">Runs the process; tests replace it.</param>
    public AzureCliTokenProvider(string? tenantId = null, TimeProvider? time = null,
        Func<ProcessStartInfo, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? runner = null)
    {
        if (tenantId is not null && !SafeArgument().IsMatch(tenantId))
            throw new ArgumentException("Invalid tenant id.", nameof(tenantId));
        this.tenantId = tenantId;
        this.time = time ?? TimeProvider.System;
        run = runner ?? RunAsync;
    }

    /// <inheritdoc />
    public async ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default)
    {
        var psi = CreateStartInfo(Audiences.Normalize(resource), tenantId);
        var (exit, stdout, stderr) = await run(psi, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            var first = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(l => l.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase))
                        ?? stderr.Trim().Split('\n')[0];
            throw new TokenAcquisitionException("azure_cli", $"az exited with {exit}: {first} (run 'az login')");
        }

        return Parse(stdout, time.GetUtcNow());
    }

    internal static ProcessStartInfo CreateStartInfo(string resource, string? tenantId)
    {
        // On Windows az is a .cmd script, so it goes through cmd.exe; the arguments are validated so cmd cannot reinterpret them.
        if (!SafeArgument().IsMatch(resource))
            throw new ArgumentException($"Resource '{resource}' contains characters not allowed on a command line.", nameof(resource));
        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe") { ArgumentList = { "/d", "/c", "az" } }
            : new ProcessStartInfo("az");
        foreach (var a in new[] { "account", "get-access-token", "--resource", resource, "--output", "json" })
            psi.ArgumentList.Add(a);
        if (tenantId is not null)
        {
            psi.ArgumentList.Add("--tenant");
            psi.ArgumentList.Add(tenantId);
        }

        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        return psi;
    }

    /// <summary>Reads the CLI output: <c>accessToken</c> and <c>expires_on</c> (epoch seconds) or the older <c>expiresOn</c> (local time).</summary>
    internal static AccessToken Parse(string json, DateTimeOffset now)
    {
        // Some az versions print notices (for example the auto-upgrade prompt) on stdout before the JSON.
        var start = json.IndexOf('{');
        if (start < 0)
        {
            var seen = json.Trim().Split('\n')[0];
            throw new TokenAcquisitionException("azure_cli", $"az did not return JSON (first line: '{(seen.Length > 120 ? seen[..120] : seen)}'). " +
                "If az is asking to upgrade, run 'az upgrade' or 'az config set auto-upgrade.enable=no' once.");
        }

        using var doc = JsonDocument.Parse(json[start..]);
        var root = doc.RootElement;
        var token = root.TryGetProperty("accessToken", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        if (string.IsNullOrEmpty(token))
            throw new TokenAcquisitionException("azure_cli", "no accessToken in the az output");

        if (EntraTokenEndpoint.TryReadSeconds(root, "expires_on", out var epoch))
            return new AccessToken(token, DateTimeOffset.FromUnixTimeSeconds(epoch));
        if (root.TryGetProperty("expiresOn", out var e) && e.ValueKind == JsonValueKind.String &&
            DateTime.TryParse(e.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var local))
            return new AccessToken(token, new DateTimeOffset(local));
        return new AccessToken(token, now.AddMinutes(5));
    }

    private static async Task<(int, string, string)> RunAsync(ProcessStartInfo psi, CancellationToken ct)
    {
        using var p = Process.Start(psi) ?? throw new TokenAcquisitionException("azure_cli", "could not start az");
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        try
        {
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }

        return (p.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }

    [GeneratedRegex("^[A-Za-z0-9:/._-]+$")]
    private static partial Regex SafeArgument();
}
