# Open points

- The library does not sign in again by itself on a claims challenge (MFA): it only exposes `AzureRestException.Claims`.
- Error texts from Azure are shown as received, apart from secrets and subscription ids in paths: an `AuthorizationFailed` message can name the signed-in account and its object id.
- `AzureCliTokenProvider` depends on the `az` configuration of the machine (auto-upgrade prompts, MFA).
- Not verified live: client secret, client certificate and managed identity providers. Verified live: Azure CLI token, device code (2026-12-13, read only), ARM reads and writes, long-running operations.
- Device code: one network error while waiting for the user (for example after standby) ends the sign-in; `DeviceCodeTokenProvider` should keep polling until the code expires.
- Device code without a tenant signs in to the home tenant of the account: it can end with "0 subscriptions", and the application gives no hint to fill in the tenant.
- Refresh tokens are kept in memory only.
- **Intermittent test failure, not identified** (seen in AzureIoTShipyard before the PKI moved here): on 2026-12-12 one of the 27 PKI tests failed once, right after a build; 86 further runs passed. Run with `--logger trx --results-directory D:\Dev\BuildArtifacts\logs` to keep the name.
- `Rest`: no network security groups, so a public IP cannot be opened from code yet. Basic and Standard Bastion were not run.
- Application, tried on 2026-12-12 with the Azure CLI session: sign-in, suggestions, list resources, create and delete a virtual network and a subnet, refused overlap, confirmation.
- Application, not tried: the virtual machine, public IP, Bastion and VPN operations from the UI, Cancel of an operation (cancel of the sign-in has a test), closing while an operation runs.
- `Operations` is `0.1.0-net11-preview.1` in the local feed, `UI` is `preview.2`; a content change needs a new version.
- When Azure asks for a stronger sign-in (claims challenge, for example MFA) the application only shows the error.
- The application is in English; the AzureIoTShipyard one is in Italian.
