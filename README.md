# DotNetAzureHarness

Shared .NET libraries for building applications on Azure, and a desktop application to use them.
Projects built to work independently and designed to work together.

| Harness | Scope |
|---|---|
| **DotNetAzureHarness** (this) | Common .NET libraries for Azure |
| AzureIoTHarness | Devices, connectivity and IoT messaging on Azure |
| AzureDataHarness | Data acquisition, processing and access on Azure |
| DotNetScienceHarness | Scientific computing, analysis and simulation in .NET (independent of Azure) |

The other harnesses use only the packages they need from here. Nothing here knows about IoT or data.

## Packages

| Package | Content |
|---|---|
| [`DotNetAzureHarness.RestCore`](docs/RESTCORE.md) | Azure over REST with no dependencies: Entra ID tokens without MSAL, SAS, HTTP pipeline with retries, dry run and redaction, ARM ids, long-running operations, paging |
| [`DotNetAzureHarness.Rest`](docs/REST.md) | ARM operations over REST: resource groups, role assignments, virtual networks, VPN, Bastion, virtual machines |
| [`DotNetAzureHarness.Pki`](docs/PKI.md) | Local X.509 PKI in pure .NET (not specific to Azure): CAs, client certificates, CSRs, chain validation, signed payloads |
| `DotNetAzureHarness.Operations` | What a module offers to a user interface: operations, parameters, connection, local settings |
| `DotNetAzureHarness.UI` | Blazor shell that shows the modules |
| `DotNetAzureHarness.Modules.Network` | Module: networks, virtual machines, Bastion, VPN |

The application `AzureHarness` (`src/DotNetAzureHarness.Desktop`) puts them together: see [docs/UI.md](docs/UI.md).

Planned here: client configuration, telemetry, .NET dependency injection integration. None exists yet.

See [USAGE.md](USAGE.md), [ARCHITECTURE.md](ARCHITECTURE.md), [ROADMAP.md](ROADMAP.md), [OPENPOINTS.md](OPENPOINTS.md).
