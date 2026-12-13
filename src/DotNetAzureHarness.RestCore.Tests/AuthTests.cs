using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DotNetAzureHarness.RestCore.Auth;

namespace DotNetAzureHarness.RestCore.Tests;

public class AuthTests
{
    private static string Form(string? body, string name) =>
        body!.Split('&').Select(p => p.Split('=', 2)).Where(p => p[0] == name).Select(p => Uri.UnescapeDataString(p[1].Replace('+', ' '))).Single();

    [Fact]
    public void Scope_is_resource_without_trailing_slash_plus_default()
    {
        Assert.Equal("https://management.azure.com/.default", Audiences.ToScope("https://management.azure.com/"));
        Assert.Equal("https://iothubs.azure.net/.default", Audiences.ToScope(Audiences.IotHub));
    }

    [Fact]
    public void Access_token_ToString_never_shows_the_token()
    {
        var t = new AccessToken("secret-token-value", Make.T0);
        Assert.DoesNotContain("secret-token-value", t.ToString());
    }

    [Fact]
    public async Task Device_code_polls_until_authorized_then_reuses_refresh_token_for_another_audience()
    {
        var time = new FakeTime(Make.T0);
        var delays = new List<TimeSpan>();
        var h = new QueueHandler()
            .Enqueue(HttpStatusCode.OK, """{"device_code":"DC","user_code":"ABCD-EFGH","verification_uri":"https://microsoft.com/devicelogin","expires_in":900,"interval":5,"message":"Go and type ABCD-EFGH"}""")
            .Enqueue(HttpStatusCode.BadRequest, """{"error":"authorization_pending","error_description":"pending"}""")
            .Enqueue(HttpStatusCode.BadRequest, """{"error":"slow_down"}""")
            .Enqueue(HttpStatusCode.OK, """{"access_token":"arm-token","expires_in":3600,"refresh_token":"RT1"}""")
            .Enqueue(HttpStatusCode.OK, """{"access_token":"hub-token","expires_in":"3600","refresh_token":"RT2"}""");
        DeviceCodeInfo? shown = null;
        var p = new DeviceCodeTokenProvider("contoso.onmicrosoft.com", (i, _) => { shown = i; return Task.CompletedTask; }, options: Make.TokenOptions(h, time, delays));

        var arm = await p.GetTokenAsync(Audiences.Arm);
        var hub = await p.GetTokenAsync(Audiences.IotHub);

        Assert.Equal("ABCD-EFGH", shown!.UserCode);
        Assert.Equal("arm-token", arm.Token);
        Assert.Equal("hub-token", hub.Token);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)], delays);
        Assert.Equal("https://login.microsoftonline.com/contoso.onmicrosoft.com/oauth2/v2.0/devicecode", h.Requests[0].Uri.ToString());
        Assert.Equal(EntraDefaults.AzureCliClientId, Form(h.Requests[0].Body, "client_id"));
        Assert.Equal("https://management.azure.com/.default offline_access", Form(h.Requests[0].Body, "scope"));
        Assert.Equal("urn:ietf:params:oauth:grant-type:device_code", Form(h.Requests[1].Body, "grant_type"));
        Assert.Equal("refresh_token", Form(h.Requests[4].Body, "grant_type"));
        Assert.Equal("RT1", Form(h.Requests[4].Body, "refresh_token"));
        Assert.Equal("https://iothubs.azure.net/.default offline_access", Form(h.Requests[4].Body, "scope"));
        Assert.True(p.IsSignedIn);
    }

    [Fact]
    public async Task Device_code_fails_when_the_code_expires()
    {
        var time = new FakeTime(Make.T0);
        var h = new QueueHandler()
            .Enqueue(HttpStatusCode.OK, """{"device_code":"DC","user_code":"U","verification_uri":"https://x","expires_in":8,"interval":5}""")
            .Enqueue(HttpStatusCode.BadRequest, """{"error":"authorization_pending"}""");
        var p = new DeviceCodeTokenProvider("organizations", (_, _) => Task.CompletedTask, options: Make.TokenOptions(h, time));

        var ex = await Assert.ThrowsAsync<TokenAcquisitionException>(() => p.GetTokenAsync(Audiences.Arm).AsTask());
        Assert.Equal("expired_token", ex.Error);
    }

    [Fact]
    public async Task Device_code_keeps_polling_after_a_network_error()
    {
        var time = new FakeTime(Make.T0);
        var h = new QueueHandler()
            .Enqueue(HttpStatusCode.OK, """{"device_code":"DC","user_code":"U","verification_uri":"https://x","expires_in":900,"interval":5}""")
            .Throw(new HttpRequestException("No such host is known."))
            .Throw(new TaskCanceledException("timeout"))
            .Enqueue(HttpStatusCode.OK, """{"access_token":"a","expires_in":3600}""");
        var p = new DeviceCodeTokenProvider("organizations", (_, _) => Task.CompletedTask, options: Make.TokenOptions(h, time));

        Assert.Equal("a", (await p.GetTokenAsync(Audiences.Arm)).Token);
    }

    [Fact]
    public async Task Device_code_sends_the_decoded_claims_challenge()
    {
        const string claims = """{"access_token":{"acrs":{"essential":true,"values":["p1"]}}}""";
        var time = new FakeTime(Make.T0);
        var h = new QueueHandler()
            .Enqueue(HttpStatusCode.OK, """{"device_code":"DC","user_code":"U","verification_uri":"https://x","expires_in":900,"interval":1}""")
            .Enqueue(HttpStatusCode.OK, """{"access_token":"a","expires_in":3600}""");
        var p = new DeviceCodeTokenProvider("organizations", (_, _) => Task.CompletedTask, options: Make.TokenOptions(h, time),
            claims: Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(claims)).TrimEnd('='));

        await p.GetTokenAsync(Audiences.Arm);

        Assert.Equal(claims, Form(h.Requests[0].Body, "claims"));
    }

    [Fact]
    public async Task Cli_login_passes_the_claims_to_the_tenant_of_the_session()
    {
        var commands = new List<string>();
        var p = new AzureCliTokenProvider(runner: (psi, _) =>
        {
            commands.Add(string.Join(' ', psi.ArgumentList.SkipWhile(a => a is "/d" or "/c" or "az")));
            return Task.FromResult((0, "contoso.onmicrosoft.com\n", ""));
        });

        await p.LoginAsync("eyJhIjoxfQ==");

        Assert.Equal(2, commands.Count);
        Assert.StartsWith("account show", commands[0]);
        Assert.Contains("login --tenant contoso.onmicrosoft.com", commands[1]);
        Assert.Contains("--claims-challenge eyJhIjoxfQ==", commands[1]);
        await Assert.ThrowsAsync<ArgumentException>(() => p.LoginAsync("x & calc"));
    }

    [Fact]
    public async Task Device_code_signs_in_again_when_the_refresh_token_is_rejected()
    {
        var time = new FakeTime(Make.T0);
        var h = new QueueHandler()
            .Enqueue(HttpStatusCode.OK, """{"device_code":"DC","user_code":"U","verification_uri":"https://x","expires_in":900,"interval":1}""")
            .Enqueue(HttpStatusCode.OK, """{"access_token":"a","expires_in":3600,"refresh_token":"RT"}""")
            .Enqueue(HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"AADSTS700082: expired\r\nTrace ID: x"}""")
            .Enqueue(HttpStatusCode.OK, """{"device_code":"DC2","user_code":"U2","verification_uri":"https://x","expires_in":900,"interval":1}""")
            .Enqueue(HttpStatusCode.OK, """{"access_token":"b","expires_in":3600,"refresh_token":"RT3"}""");
        var prompts = 0;
        var p = new DeviceCodeTokenProvider("organizations", (_, _) => { prompts++; return Task.CompletedTask; }, options: Make.TokenOptions(h, time));

        await p.GetTokenAsync(Audiences.Arm);
        var second = await p.GetTokenAsync(Audiences.Fabric);

        Assert.Equal("b", second.Token);
        Assert.Equal(2, prompts);
    }

    [Fact]
    public async Task Entra_error_description_keeps_only_the_first_line()
    {
        var time = new FakeTime(Make.T0);
        var h = new QueueHandler().Enqueue(HttpStatusCode.Unauthorized, """{"error":"invalid_client","error_description":"AADSTS7000215: Invalid client secret.\r\nTrace ID: abc\r\nCorrelation ID: def"}""");
        var p = new ClientSecretTokenProvider("tenant1", "app", "s3cret", Make.TokenOptions(h, time));

        var ex = await Assert.ThrowsAsync<TokenAcquisitionException>(() => p.GetTokenAsync(Audiences.Arm).AsTask());
        Assert.Equal("invalid_client", ex.Error);
        Assert.Equal("AADSTS7000215: Invalid client secret.", ex.Description);
    }

    [Fact]
    public async Task Client_secret_posts_client_credentials()
    {
        var time = new FakeTime(Make.T0);
        var h = new QueueHandler().Enqueue(HttpStatusCode.OK, """{"access_token":"t","expires_in":600}""");
        var p = new ClientSecretTokenProvider("tenant1", "app", "s3cret", Make.TokenOptions(h, time));

        var t = await p.GetTokenAsync(Audiences.Fabric);

        Assert.Equal(Make.T0.AddSeconds(600), t.ExpiresOn);
        Assert.Equal("client_credentials", Form(h.Requests[0].Body, "grant_type"));
        Assert.Equal("s3cret", Form(h.Requests[0].Body, "client_secret"));
        Assert.Equal("https://api.fabric.microsoft.com/.default", Form(h.Requests[0].Body, "scope"));
    }

    [Fact]
    public void Client_assertion_is_a_PS256_JWT_signed_by_the_certificate()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=shipyard-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(Make.T0.AddDays(-1), Make.T0.AddDays(1));

        var jwt = ClientCertificateTokenProvider.CreateAssertion(cert, "app-id", "https://login.microsoftonline.com/t/oauth2/v2.0/token", Make.T0);

        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        using var header = JsonDocument.Parse(FromBase64Url(parts[0]));
        using var payload = JsonDocument.Parse(FromBase64Url(parts[1]));
        Assert.Equal("PS256", header.RootElement.GetProperty("alg").GetString());
        Assert.Equal(ClientCertificateTokenProvider.Base64Url(SHA256.HashData(cert.RawData)), header.RootElement.GetProperty("x5t#S256").GetString());
        Assert.Equal("app-id", payload.RootElement.GetProperty("iss").GetString());
        Assert.Equal("app-id", payload.RootElement.GetProperty("sub").GetString());
        Assert.Equal("https://login.microsoftonline.com/t/oauth2/v2.0/token", payload.RootElement.GetProperty("aud").GetString());
        Assert.Equal(Make.T0.AddMinutes(10).ToUnixTimeSeconds(), payload.RootElement.GetProperty("exp").GetInt64());
        Assert.True(rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), FromBase64Url(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
    }

    [Fact]
    public async Task Managed_identity_uses_imds_with_metadata_header()
    {
        var time = new FakeTime(Make.T0);
        var h = new QueueHandler().Enqueue(HttpStatusCode.OK, """{"access_token":"mi","expires_on":"1781172000","resource":"https://management.azure.com"}""");
        var p = new ManagedIdentityTokenProvider("client-1", Make.TokenOptions(h, time), _ => null);

        var t = await p.GetTokenAsync(Audiences.Arm);

        Assert.Equal("mi", t.Token);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1781172000), t.ExpiresOn);
        Assert.StartsWith(ManagedIdentityTokenProvider.ImdsUri + "?api-version=2018-02-01&resource=https%3A%2F%2Fmanagement.azure.com&client_id=client-1", h.Requests[0].Uri.ToString());
    }

    [Fact]
    public async Task Managed_identity_prefers_the_app_service_endpoint()
    {
        var time = new FakeTime(Make.T0);
        var h = new QueueHandler().Enqueue(HttpStatusCode.OK, """{"access_token":"as","expires_on":1781172000}""");
        var env = new Dictionary<string, string> { ["IDENTITY_ENDPOINT"] = "http://localhost:42356/msi/token", ["IDENTITY_HEADER"] = "hdr" };
        var p = new ManagedIdentityTokenProvider(options: Make.TokenOptions(h, time), environment: n => env.GetValueOrDefault(n));

        await p.GetTokenAsync(Audiences.Arm);

        Assert.StartsWith("http://localhost:42356/msi/token?api-version=2019-08-01&resource=", h.Requests[0].Uri.ToString());
    }

    [Fact]
    public async Task Azure_cli_runs_get_access_token_and_parses_epoch_expiry()
    {
        ProcessStartInfo? started = null;
        var p = new AzureCliTokenProvider("tenant1", new FakeTime(Make.T0), (psi, _) =>
        {
            started = psi;
            return Task.FromResult((0, """{"accessToken":"cli","expiresOn":"2026-12-11 11:00:00.000000","expires_on":1781175600,"tenant":"t","tokenType":"Bearer"}""", ""));
        });

        var t = await p.GetTokenAsync("https://management.azure.com/");

        Assert.Equal("cli", t.Token);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1781175600), t.ExpiresOn);
        var args = started!.ArgumentList.ToList();
        Assert.Contains("get-access-token", args);
        Assert.Equal("https://management.azure.com", args[args.IndexOf("--resource") + 1]);
        Assert.Equal("tenant1", args[args.IndexOf("--tenant") + 1]);
    }

    [Fact]
    public async Task Azure_cli_failure_says_to_log_in()
    {
        var p = new AzureCliTokenProvider(runner: (_, _) => Task.FromResult((1, "", "WARNING: x\nERROR: Please run 'az login' to setup account.\n")));
        var ex = await Assert.ThrowsAsync<TokenAcquisitionException>(() => p.GetTokenAsync(Audiences.Arm).AsTask());
        Assert.Contains("ERROR: Please run 'az login'", ex.Description);
    }

    [Theory]
    [InlineData("https://x & calc")]
    [InlineData("https://x\"y")]
    [InlineData("https://x|y")]
    public void Azure_cli_refuses_resources_that_cmd_could_reinterpret(string resource) =>
        Assert.Throws<ArgumentException>(() => AzureCliTokenProvider.CreateStartInfo(resource, null));

    [Fact]
    public async Task Cache_reuses_a_token_until_the_refresh_margin()
    {
        var time = new FakeTime(Make.T0);
        var calls = 0;
        var inner = new LambdaTokens(_ => new AccessToken("t" + ++calls, time.Now.AddMinutes(60)));
        var cache = inner.WithCache(TimeSpan.FromMinutes(5), time);

        var a = await cache.GetTokenAsync(Audiences.Arm);
        var b = await cache.GetTokenAsync("https://management.azure.com/");
        time.Now += TimeSpan.FromMinutes(56);
        var c = await cache.GetTokenAsync(Audiences.Arm);
        var d = await cache.GetTokenAsync(Audiences.IotHub);

        Assert.Equal("t1", a.Token);
        Assert.Equal("t1", b.Token);
        Assert.Equal("t2", c.Token);
        Assert.Equal("t3", d.Token);
    }

    private static byte[] FromBase64Url(string s)
    {
        var b = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(b.PadRight(b.Length + ((4 - (b.Length % 4)) % 4), '='));
    }

    private sealed class LambdaTokens(Func<string, AccessToken> f) : ITokenProvider
    {
        public ValueTask<AccessToken> GetTokenAsync(string resource, CancellationToken cancellationToken = default) => ValueTask.FromResult(f(resource));
    }
}

public class AzureCliOutputTests
{
    [Fact]
    public void Notice_before_the_json_is_skipped()
    {
        var t = AzureCliTokenProvider.Parse("WARNING: something\n{\"accessToken\":\"abc\",\"expires_on\":1900000000}", DateTimeOffset.UtcNow);
        Assert.Equal("abc", t.Token);
    }

    [Fact]
    public void Output_without_json_gives_a_clear_error()
    {
        var ex = Assert.Throws<TokenAcquisitionException>(() => AzureCliTokenProvider.Parse("Do you want to continue? (Y/n): ", DateTimeOffset.UtcNow));
        Assert.Contains("did not return JSON", ex.Message);
        Assert.Contains("auto-upgrade", ex.Message);
    }
}
