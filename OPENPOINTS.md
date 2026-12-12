# Open points

- The library does not sign in again by itself on a claims challenge (MFA): it only exposes `AzureRestException.Claims`.
- `AzureCliTokenProvider` depends on the `az` configuration of the machine (auto-upgrade prompts, MFA).
- Not verified live: device code, client secret, client certificate and managed identity providers. Verified live: Azure CLI token, ARM reads and writes, long-running operations.
- Refresh tokens are kept in memory only.
