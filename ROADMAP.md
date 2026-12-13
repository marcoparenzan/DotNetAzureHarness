# Roadmap

- 0.1.0-net11-preview.1: `RestCore`, moved from AzureIoTShipyard on 2026-12-12.
- 2026-12-12: `Rest` (resource groups, role assignments) and `Pki`, moved from AzureIoTShipyard.
- 2026-12-12: networks, VPN, Bastion and virtual machines, replacing the AzureIoTShipyard PowerShell procedures.
- 2026-12-12: `Operations`, `UI`, `Modules.Network` and the `AzureHarness` desktop application.
- 2026-12-12: IoT module and application in AzureIoTShipyard (`Shipyard.App`), on the packages of this repository.
- 2026-12-13: `RestCore` `preview.2` and `Rest` `preview.3`: long-running-operation errors no longer show the subscription id.
- 2026-12-13: `RestCore` and `UI` `preview.3`: the device code sign-in survives a network error; a sign-in with no subscription points to the tenant.
- 2026-12-13: sign-in again on a claims challenge (MFA): `RestCore` and `UI` `preview.4`, `Operations` `preview.2`.
- 2026-12-13: pluggable naming convention for every module, proposed by the shell: `Operations` `preview.3`, `UI` `preview.5`, `Modules.Network` `preview.2`.
- 2026-12-13: `Rest` `preview.4` (depends on `RestCore` `preview.4`) and `Modules.Network` `preview.3`.
- 2026-12-13: guidance of the operations, shown by the shell: `Operations` `preview.4`, `UI` `preview.6`.
- Next for the application: k3s (commands through `wsl.exe`, cluster calls with the `KubernetesClient` library), Azure Arc and IoT Operations (`az` only for connect, init and create).
- Then: retire the AzureIoTShipyard desktop application and its PowerShell procedures.
- To try: k3s in a WSL container (WSLC) instead of a distribution.
- Next in `Rest`: network security groups; Basic and Standard Bastion to be tried.
- Next: client configuration, telemetry, dependency injection (not started).
