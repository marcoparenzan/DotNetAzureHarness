# Architecture

- `src/DotNetAzureHarness.RestCore`: `Auth/` (token providers), `Http/` (pipeline, redaction, errors, paging), `Arm/` (resource ids, long-running operations), `Sas/`.
- `src/DotNetAzureHarness.RestCore.Tests`: offline tests with a fake HTTP handler and clock.
- `src/DotNetAzureHarness.Rest` (+ `.Tests`): ARM operations on RestCore.
- `src/DotNetAzureHarness.Pki` (+ `.Tests`): X.509 in pure .NET; depends on nothing, not even RestCore.
- `src/DotNetAzureHarness.Operations`: the module contracts, `AzureConnector`, `ParameterStore`, the naming convention (`NameRule`, `INamingConvention`, `TemplateNaming`), the guidance of the operations (`IOperationGuides`, `MarkdownGuides`). No UI dependency. `Rest` does not compose names.
- `src/DotNetAzureHarness.Modules.Network`: declares operations over `Rest`. No UI code.
- `src/DotNetAzureHarness.UI` (+ `.Tests`): Razor class library with `HarnessShell` and its style sheet; forms are generated from the declarations.
- `src/DotNetAzureHarness.Desktop`: Windows host (WinForms + BlazorWebView), assembly `AzureHarness`. Modules are referenced at compile time.

The call chain is UI -> module -> `Rest` -> `RestCore` -> Azure.

Rule: no dependency on any other harness. The libraries have no package dependencies; only the UI and the host use the Blazor packages.

Consumers: AzureIoTShipyard (`AzureIoT.Rest`, `AzureIoT.Device`, `Shipyard.Scenarios`), FabricShipyard.
