# Usage

## Install

Requirements: .NET 11 SDK. The desktop application also needs Windows with the WebView2 runtime.

```powershell
dotnet build DotNetAzureHarness.slnx
dotnet test  DotNetAzureHarness.slnx
dotnet run   --project src/DotNetAzureHarness.Desktop      # the application, see docs/UI.md
dotnet pack  src/DotNetAzureHarness.RestCore -c Release     # to D:\Dev\NuGetLocalFeed
dotnet pack  src/DotNetAzureHarness.Operations -c Release
dotnet pack  src/DotNetAzureHarness.UI       -c Release
dotnet pack  src/DotNetAzureHarness.Modules.Network -c Release
dotnet pack  src/DotNetAzureHarness.Rest     -c Release
dotnet pack  src/DotNetAzureHarness.Pki      -c Release
dotnet add package DotNetAzureHarness.RestCore --prerelease # in the consuming project
```

A content change needs a new `Version` in `Directory.Build.props` (`x.y.z-net11-preview.n`), or NuGet keeps the cached copy.

To use the packages without building them: they are on the public feed `https://nuget.marcoparenzan.com/v3/index.json`
(see `nuget.config`). A version there can be older than this source.

Use of the libraries: [docs/RESTCORE.md](docs/RESTCORE.md), [docs/REST.md](docs/REST.md), [docs/PKI.md](docs/PKI.md). Sample notebooks: [samples](samples/README.md).
