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

## Guidance

An application can register an `IOperationGuides`: the shell shows **Guidance** (expected result and notes) under the description
of an operation. `MarkdownGuides` reads them from Markdown (`## operation.id`, `**Expected:**`, a list), so they can be edited
and read without the application.

## Resource names

A form with names of resources shows **Names from** (project and environment). Under each empty name field the shell offers
**Use {name}**; a value already there is never replaced, and any other name can be typed. The region comes from the region field
of the operation.

A module declares how a kind of resource is named, with the limits of its Azure type:

```csharp
new OperationParameter("keyVault", "Key Vault")
{
    Naming = new NameRule("keyVault", "{project}kv{env}{region}") { MaxLength = 24, StartsWithLetter = true, RegionKey = "location" },
}
```

The application picks the convention once, by registering an `INamingConvention`; without one the shell uses `TemplateNaming()`.
`TemplateNaming(file)` also reads a JSON file that replaces templates by kind, for example
`{ "hubName": "iot-{project}-{env}-{region}" }`. Tokens: `{project}`, `{env}`, `{region}` (three letters); a project name too long
for the type is cut.
