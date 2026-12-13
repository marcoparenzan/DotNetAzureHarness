# Open points

- A claims challenge (MFA) is not answered by the library on its own: the application offers "Sign in with MFA" (device code with the claims, or `az login --claims-challenge`). Covered by offline tests only, not tried against a real challenge. A refusal printed by an `az` command run by a module is not recognised.
- Error texts from Azure are shown as received, apart from secrets and subscription ids in paths: an `AuthorizationFailed` message can name the signed-in account and its object id.
- `AzureCliTokenProvider` depends on the `az` configuration of the machine (auto-upgrade prompts, MFA).
- Not verified live: client secret, client certificate and managed identity providers. Verified live: Azure CLI token, device code (2026-12-13, read only), ARM reads and writes, long-running operations.
- Refresh tokens are kept in memory only.
- **Intermittent test failure, not identified** (seen in AzureIoTShipyard before the PKI moved here): on 2026-12-12 one of the 27 PKI tests failed once, right after a build; 86 further runs passed. Run with `--logger trx --results-directory D:\Dev\BuildArtifacts\logs` to keep the name.
- `Rest`: no network security groups, so a public IP cannot be opened from code yet. Basic and Standard Bastion were not run.
- Application, tried on 2026-12-12 with the Azure CLI session: sign-in, suggestions, list resources, create and delete a virtual network and a subnet, refused overlap, confirmation.
- Application, not tried: the virtual machine, public IP, Bastion and VPN operations from the UI, Cancel of an operation (cancel of the sign-in has a test), closing while an operation runs.
- `Operations` is `0.1.0-net11-preview.3` in the local feed, `UI` is `preview.5`, `Modules.Network` `preview.3`, `Rest` `preview.4`, `RestCore` `preview.4`; a content change needs a new version.
- Naming: the default templates and type limits of the network kinds are not verified against Azure (no resource was created with a proposed name). Names that must be unique across Azure (storage account, Key Vault, hub) get no hash suffix.
- The application is in English; the AzureIoTShipyard one is in Italian.
