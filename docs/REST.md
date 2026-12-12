# DotNetAzureHarness.Rest

General Azure Resource Manager operations over `DotNetAzureHarness.RestCore`: no SDK, no CLI. Every class takes an `ArmClient`
and the subscription id. Bodies and results are `JsonNode`.

| Class | Operations | REST (after `https://management.azure.com`) | api-version |
|---|---|---|---|
| `ResourceGroups` | Get, Ensure, Delete, ListResources, ProviderState, RegisterProvider | `/subscriptions/{sub}/resourcegroups/{rg}`, `/providers/{ns}` | `2021-04-01` |
| `RoleAssignments` | Ensure (the same request gets the same assignment name, so a rerun adds nothing) | `{scope}/providers/Microsoft.Authorization/roleAssignments/{guid}` | `2022-04-01` |
| `ArmTags` | the `tags` object of a resource | | |
