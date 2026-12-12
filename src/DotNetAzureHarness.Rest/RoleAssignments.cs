using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DotNetAzureHarness.RestCore.Arm;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.Rest;

/// <summary>Azure RBAC role assignments (<c>Microsoft.Authorization/roleAssignments</c>).</summary>
public sealed class RoleAssignments(ArmClient arm, string subscriptionId)
{
    /// <summary>Contributor.</summary>
    public const string Contributor = "b24988ac-6180-42a0-ab88-20f7382dd24c";

    /// <summary>Grants a role on a scope; false when the principal already has it.</summary>
    /// <param name="scope">Resource id the role applies to.</param>
    /// <param name="roleId">Built-in role definition GUID.</param>
    /// <param name="principalId">Object id of the identity.</param>
    /// <param name="principalType"><c>ServicePrincipal</c> (managed identities too) or <c>User</c>.</param>
    /// <param name="ct">Cancellation.</param>
    public async Task<bool> EnsureAsync(string scope, string roleId, string principalId, string principalType = "ServicePrincipal", CancellationToken ct = default)
    {
        // The same request always gets the same assignment name, so a rerun does not create a second one.
        var name = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{scope}|{roleId}|{principalId}".ToLowerInvariant())).AsSpan(0, 16));
        var path = $"{scope.TrimEnd('/')}/providers/Microsoft.Authorization/roleAssignments/{name}";
        if (await arm.GetOrNullAsync(path, ApiVersions.RoleAssignments, ct).ConfigureAwait(false) is not null)
            return false;
        var body = new JsonObject
        {
            ["properties"] = new JsonObject
            {
                ["roleDefinitionId"] = $"/subscriptions/{subscriptionId}/providers/Microsoft.Authorization/roleDefinitions/{roleId}",
                ["principalId"] = principalId,
                ["principalType"] = principalType,
            },
        };
        try
        {
            await arm.PutAsync(path, ApiVersions.RoleAssignments, body, ct).ConfigureAwait(false);
            return true;
        }
        catch (AzureRestException e) when (e.StatusCode == 409 && e.ErrorCode == "RoleAssignmentExists")
        {
            return false;
        }
    }
}
