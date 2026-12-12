# Samples

[JupyterSharp](https://github.com/marcoparenzan) notebooks. They create real resources in your subscription and **cost money**.

| Notebook | What it does |
|---|---|
| `01-network-vm.ipynb` | Virtual network and subnets, private Windows VM, public IP, Developer Bastion |
| `02-vpn.ipynb` | VPN gateway (30 to 45 minutes, billed by the hour), remote gateway description, IPsec connection |
| `99-teardown.ipynb` | Deletes, by name, everything the two notebooks create |

The packages come from the local feed (`dotnet pack`, see [USAGE.md](../USAGE.md)).

```powershell
az login
$env:AZURE_SUBSCRIPTION_ID = (az account show --query id -o tsv)
$env:AZURE_RESOURCE_GROUP  = "<an existing resource group>"
jupytersharp run samples/01-network-vm.ipynb --fail-fast
jupytersharp run samples/99-teardown.ipynb   --fail-fast
```

Optional: `AZURE_LOCATION` (default `uksouth`), `SAMPLE_PREFIX` (default `shy-net`, the start of every resource name).
