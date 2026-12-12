# Roadmap

- 0.1.0-net11-preview.1: `RestCore`, moved from AzureIoTShipyard on 2026-12-12.
- 2026-12-12: `Rest` (resource groups, role assignments) and `Pki`, moved from AzureIoTShipyard.
- 2026-12-12: networks, VPN, Bastion and virtual machines, replacing the AzureIoTShipyard PowerShell procedures.
- 2026-12-12: `Operations`, `UI`, `Modules.Network` and the `AzureHarness` desktop application.
- Next for the application: IoT module (from the AzureIoTShipyard scenarios), then k3s (commands through `wsl.exe`, cluster calls with the `KubernetesClient` library), Azure Arc and IoT Operations (`az` only for connect, init and create).
- Then: retire the AzureIoTShipyard desktop application and its PowerShell procedures.
- To try: k3s in a WSL container (WSLC) instead of a distribution.
- Next in `Rest`: network security groups; Basic and Standard Bastion to be tried.
- Next: client configuration, telemetry, dependency injection (not started).
