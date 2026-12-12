namespace DotNetAzureHarness.Rest;

/// <summary>The api-version of every area of this library, in one place.</summary>
public static class ApiVersions
{
    /// <summary>Resource groups (<c>Microsoft.Resources</c>). Standard ARM.</summary>
    public const string ResourceGroups = "2021-04-01";

    /// <summary>Resource providers (<c>Microsoft.Resources</c>). Standard ARM.</summary>
    public const string Providers = "2021-04-01";

    /// <summary>Role assignments (<c>Microsoft.Authorization</c>). Standard ARM.</summary>
    public const string RoleAssignments = "2022-04-01";

    /// <summary>Virtual networks, public IPs, gateways, Bastion, interfaces (<c>Microsoft.Network</c>). Standard ARM.</summary>
    public const string Network = "2024-05-01";

    /// <summary>Virtual machines (<c>Microsoft.Compute</c>). Standard ARM.</summary>
    public const string Compute = "2024-07-01";
}
