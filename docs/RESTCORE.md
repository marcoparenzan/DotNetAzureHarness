# DotNetAzureHarness.RestCore

The REST foundation of the Shipyard library (phase 1 of the [plan](https://github.com/marcoparenzan/AzureIoTShipyard/blob/master/docs/PLAN.md)). Everything above it (IoT Hub, DPS, ADR, Event Grid, Update Service, and FabricShipyard) sends its HTTP requests through these classes.

- Project: `src/DotNetAzureHarness.RestCore` · tests: `src/DotNetAzureHarness.RestCore.Tests`
- Target: `net11.0`. **No package dependencies** (BCL only: `HttpClient`, `System.Text.Json`, `System.Security.Cryptography`).
- Version: `0.1.0-net11-preview.1` (not packed yet; it will be packed to `D:\Dev\NuGetLocalFeed` when FabricShipyard needs it).

## Build and test

```powershell
dotnet build src/DotNetAzureHarness.RestCore
dotnet test  src/DotNetAzureHarness.RestCore.Tests
```

Build output goes to `D:\Dev\BuildArtifacts\AzureIoTShipyard\<project>\` (or `BUILD_ARTIFACTS`, or `artifacts\` in the repository when neither exists), set by `src/AzureIoT/Directory.Build.props`.

## Map

```text
Auth/   ITokenProvider ── DeviceCodeTokenProvider      interactive, default, no dependency
                      ├── ClientSecretTokenProvider    service principal + secret
                      ├── ClientCertificateTokenProvider  service principal + certificate (JWT assertion, PS256)
                      ├── ManagedIdentityTokenProvider  IMDS or App Service endpoint
                      ├── AzureCliTokenProvider        optional: reuses `az login`
                      └── CachingTokenProvider (.WithCache())
Sas/    SharedAccessSignature                         IoT Hub / DPS SAS, group-enrollment device key
Http/   RestRequest ─► RestClient ─► RestResponse    retries, auth per attempt, dry run, redaction
        AzureRestException                            one error type for every service
        Paging (PageFormat.Arm / .Fabric), UriGuard
        IRestObserver: TextRestObserver, RestRecorder
Arm/    ResourceId, ArmClient, LongRunningOperation
```

## Authentication

Every provider returns an `AccessToken` for an **audience** (`Audiences.Arm`, `IotHub`, `Dps`, `Fabric`, `Graph`, `Storage`, or any URI such as a Kusto query URI). Wrap the provider with `.WithCache()` so a token is reused until 5 minutes before it expires.

| Provider | When | How (REST) |
|---|---|---|
| `DeviceCodeTokenProvider` | Interactive lab and CLI, **default** | `POST {authority}/{tenant}/oauth2/v2.0/devicecode`, then `POST …/token` with `grant_type=urn:ietf:params:oauth:grant-type:device_code` every `interval` seconds (`authorization_pending` waits, `slow_down` adds 5 s). After sign-in, the refresh token gets tokens for other audiences without asking again (`grant_type=refresh_token`). The refresh token lives in memory only. Default client id: the Azure CLI public client (`EntraDefaults.AzureCliClientId`). |
| `ClientSecretTokenProvider` | Automation | `POST …/token`, `grant_type=client_credentials`, `client_secret` |
| `ClientCertificateTokenProvider` | Automation without secrets | `client_assertion` = JWT signed with the certificate's RSA key, `alg=PS256`, header `x5t#S256`, valid 10 minutes |
| `ManagedIdentityTokenProvider` | Code running in Azure | App Service/Functions/Container Apps: `GET $IDENTITY_ENDPOINT?api-version=2019-08-01&resource=…` with `X-IDENTITY-HEADER`. Otherwise IMDS: `GET http://169.254.169.254/metadata/identity/oauth2/token?api-version=2018-02-01&resource=…` with `Metadata: true` |
| `AzureCliTokenProvider` | Convenience when `az login` is already done | Runs `az account get-access-token --resource … --output json` (the only process the library starts). Resource and tenant are validated so `cmd.exe` cannot reinterpret them. |

```csharp
var tokens = new DeviceCodeTokenProvider("contoso.onmicrosoft.com",
    (info, ct) => { Console.WriteLine(info.Message); return Task.CompletedTask; }).WithCache();
```

## Shared access signatures

```csharp
// service token (policy iothubowner), 1 hour
var sas = SharedAccessSignature.Create("myhub.azure-devices.net", policyKey, DateTimeOffset.UtcNow.AddHours(1), "iothubowner");
// device key of a symmetric-key enrollment group
var deviceKey = SharedAccessSignature.DeriveDeviceKey(groupKey, "robot-01");
```

String to sign: `UrlEncode(resourceUri) + "\n" + expiryUnixSeconds`, HMAC-SHA256 with the base64-decoded key. The tests check both functions against vectors computed independently in Python.

## HTTP pipeline

`RestClient.SendAsync(RestRequest)`:

- **Authentication per attempt**: `RestAuth.Bearer(tokens, audience)`, `RestAuth.Sas(() => token)`, or `RestAuth.None` (X.509 mutual TLS is configured on the `HttpClient` handler).
- **Headers** added on every request: `x-ms-client-request-id` (one id for all attempts of a request) and `User-Agent`.
- **Retries** (default 4): 429 for every method (the request was refused, not executed); 408/500/502/503/504 and network errors or timeouts only for idempotent methods (GET, HEAD, PUT, DELETE). The wait is `retry-after-ms`, `x-ms-retry-after-ms`, or `Retry-After` (seconds or HTTP date); without them, exponential backoff from 1 s with 20 % jitter, at most 60 s.
- **Errors**: a final status that is not 2xx and not in `AcceptStatus` throws `AzureRestException` with `StatusCode`, `ErrorCode`, `ErrorMessage`, `RequestId` and the redacted body. These error shapes are recognised: ARM/Graph/Kusto/Event Grid `{error:{code,message}}`, DPS `{errorCode,message,trackingId}`, Fabric `{errorCode,message,requestId}`, IoT Hub `{Message:"ErrorCode:X;…"}`, OAuth `{error,error_description}`, and the header `x-ms-error-code`.
- **Dry run** (`RestClientOptions.DryRun`): `Mutations` sends GET/HEAD and only shows PUT/PATCH/POST/DELETE; `All` sends nothing and does not ask for a token. The observer sees the request with `Authorization: Bearer <token for {audience}>`, which is what `--dry-run` in the CLI and the "az equivalent" teaching both need.
- **Observation**: every attempt reaches the `IRestObserver` already redacted. `TextRestObserver` writes one line per exchange; `RestRecorder` writes one JSON file per exchange to a folder (use `D:\Dev\BuildArtifacts`, never a repository).

### Redaction

`Redactor` masks the following: `Authorization` keeps only its scheme; JSON properties whose names end in `key`, `secret`, `password`, `connectionString`, `sharedAccessSignature`, `token` or `device_code`; `SharedAccessKey=`, `AccountKey=` and `Password=` in connection strings; `SharedAccessSignature sr=…` tokens; and the query parameters `sig`, `code`, `client_secret`, `token`, `access_token` and `refresh_token`. `Redactor.ForRecording`, which `RestRecorder` always uses, also replaces `/subscriptions/{guid}` and the `subscriptionId`/`tenantId` properties with `<subscription-id>` and `<tenant-id>`. This exists because of the 2026-12-11 incident, when a subscription id was published in WPC2026.

## ARM

```csharp
using var rest = new RestClient(options: new RestClientOptions { Observer = new TextRestObserver(Console.Out) });
var arm = new ArmClient(rest, tokens);

var rg = ResourceId.Group(subscriptionId, "rg-iot26");
await arm.PutAsync(rg.ToString(), "2021-04-01", new JsonObject { ["location"] = "westeurope" });
await foreach (var g in arm.ListAsync($"/subscriptions/{subscriptionId}/resourcegroups", "2021-04-01")) { … }
var existing = await arm.GetOrNullAsync(rg.ToString(), "2021-04-01"); // null on 404
```

- `ResourceId`: parses and builds `/subscriptions/…/resourceGroups/…/providers/{ns}/{type}/{name}[/{childType}/{childName}]*`. Keywords are case-insensitive. It exposes `ResourceType` (for example `Microsoft.DeviceRegistry/namespaces/registryDevices`), `Name` and `Parent`.
- Every call takes an **explicit api-version**; `BuildUri` refuses absolute URIs, so a path cannot point to another host.
- `DeleteAsync` returns `false` when the resource did not exist (404 or 204).

### Long-running operations

`LongRunningOperation.WaitAsync` (used by `PutAsync`, `PatchAsync`, `PostAsync` and `DeleteAsync`) follows these rules, in order:

1. **`Azure-AsyncOperation`** on 201/202: poll it until `status` is `Succeeded`/`Failed`/`Canceled`. `Failed` throws `LongRunningOperationException` with the operation's `error.code`/`message`. When it completes, PUT/PATCH re-read the resource, POST reads `Location` if present, and DELETE returns null.
2. **`Location`** on 202: poll it while it answers 202; the final 200 body is the result.
3. **No header**, PUT/PATCH: poll the resource while `properties.provisioningState` is not terminal.

Polls wait for `Retry-After` or `LroOptions.PollInterval` (5 s); the whole wait gives up after `LroOptions.Timeout` (30 min) with `TimeoutException`.

### Paging and the host guard

`Paging.ReadAllAsync` yields the items of every page: ARM uses `value`/`nextLink`, Fabric uses `value`/`continuationUri`. **A next link, an `Azure-AsyncOperation` or a `Location` is followed only if it is https on the same host as the original request**, because the request carries a token, and a token must never go to a host chosen by a response.

## What is verified

| What | How | Result |
|---|---|---|
| All of the above | 58 offline tests (fake HTTP handler, fake clock) | passed, 2026-12-11 |
| `AzureCliTokenProvider` + `ArmClient.ListAsync` + `GetOrNullAsync` | Live, read-only: token from the existing `az` session, list subscriptions and resource groups, GET a missing RG | passed, 2026-12-11 |
| `DeviceCodeTokenProvider` live | Needs an interactive sign-in | **not run** |
| `ClientSecretTokenProvider`, `ClientCertificateTokenProvider` live | Needs an app registration | **not run** (PS256 + `x5t#S256` follows the Entra documentation; not yet accepted by a real tenant in this project) |
| `ManagedIdentityTokenProvider` live | Needs code running in Azure | **not run** |
| PUT/PATCH/DELETE and the LRO paths live | Need a test resource group (plan decision D9) | **not run** |
