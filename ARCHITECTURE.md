# Architecture

- `src/DotNetAzureHarness.RestCore`: `Auth/` (token providers), `Http/` (pipeline, redaction, errors, paging), `Arm/` (resource ids, long-running operations), `Sas/`.
- `src/DotNetAzureHarness.RestCore.Tests`: offline tests with a fake HTTP handler and clock.

Rule: no dependency on any other harness, and no package dependencies.

Consumers: AzureIoTShipyard (`AzureIoT.Rest`, `AzureIoT.Device`, `Shipyard.Scenarios`), FabricShipyard.
