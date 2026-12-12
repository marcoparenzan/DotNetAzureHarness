# Usage

## Install

Requirements: .NET 11 SDK.

```powershell
dotnet build DotNetAzureHarness.slnx
dotnet test  DotNetAzureHarness.slnx
dotnet pack  src/DotNetAzureHarness.RestCore -c Release     # to D:\Dev\NuGetLocalFeed
dotnet add package DotNetAzureHarness.RestCore --prerelease # in the consuming project
```

A content change needs a new `Version` in `Directory.Build.props` (`x.y.z-net11-preview.n`), or NuGet keeps the cached copy.

Use of the library: [docs/RESTCORE.md](docs/RESTCORE.md).
