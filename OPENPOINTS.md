# Open points

- The library does not sign in again by itself on a claims challenge (MFA): it only exposes `AzureRestException.Claims`.
- `AzureCliTokenProvider` depends on the `az` configuration of the machine (auto-upgrade prompts, MFA).
- Not verified live: device code, client secret, client certificate and managed identity providers. Verified live: Azure CLI token, ARM reads and writes, long-running operations.
- Refresh tokens are kept in memory only.
- **Intermittent test failure, not identified** (seen in AzureIoTShipyard before the PKI moved here): on 2026-12-12 one of the 27 PKI tests failed once, right after a build; 86 further runs passed. Run with `--logger trx --results-directory D:\Dev\BuildArtifacts\logs` to keep the name.
- `Rest`: no network security groups, so a public IP cannot be opened from code yet. Basic and Standard Bastion were not run.
