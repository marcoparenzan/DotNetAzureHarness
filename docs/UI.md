# Azure Harness user interface

A desktop application (Windows, Blazor in WebView2) that runs the operations of the harness modules. It calls Azure over REST
from .NET: no PowerShell, and no Azure CLI unless you choose it for sign-in.

```powershell
dotnet run --project src/DotNetAzureHarness.Desktop
```

## Use

1. Choose how to sign in: **Device code** (type the code shown in the browser) or **Azure CLI session** (reuses `az login`).
2. Choose the subscription.
A sign-in that is waiting can be cancelled.
3. Choose an operation, fill the fields, **Run**. Operations that cost money or delete something ask for a confirmation.

The log shows every REST call with its status, with the subscription id replaced by `{subscription}`.
Values are kept in `%LOCALAPPDATA%\AzureHarness\settings.json` (or `AZURE_HARNESS_CONFIG_PATH`). Passwords and shared keys are
never written.

## Modules

| Module | Operations |
|---|---|
| Network and virtual machines | resource group, virtual network, subnet, virtual machine, public IP, Developer Bastion, site-to-site VPN, deletions |

## Writing a module

Reference `DotNetAzureHarness.Operations`, implement `IHarnessModule` and register it in the host
(`services.AddSingleton<IHarnessModule, MyModule>()`). A module has no UI code: the shell builds the form from the declaration. An operation receives ARM (`c.Arm`), the signed-in
identity for other audiences (`c.Tokens`) and the log.

```csharp
public sealed class HelloModule : IHarnessModule
{
    public string Id => "hello";
    public string Title => "Hello";
    public IReadOnlyList<HarnessOperation> Operations { get; } =
    [
        new()
        {
            Id = "hello.group", Group = "Demo", Title = "Does the group exist?", Description = "Reads one resource group.",
            Parameters = [new("resourceGroup", "Resource group")],
            RunAsync = async (c, ct) => await new ResourceGroups(c.Arm, c.SubscriptionId).GetAsync(c["resourceGroup"], ct) is null ? "No." : "Yes.",
        },
    ];
}
```

Parameters with the same key share their value across operations and modules, so use the same key only for the same thing.
Another host (for example an IoT application) reuses `DotNetAzureHarness.UI`: render `HarnessShell` with its own `Title` and
register `AzureConnector`, `ParameterStore`, `HarnessState` and its modules.
