using DotNetAzureHarness.RestCore.Arm;
using DotNetAzureHarness.RestCore.Auth;

namespace DotNetAzureHarness.Operations;

/// <summary>A group of operations offered by one library (network, IoT, ...).</summary>
public interface IHarnessModule
{
    /// <summary>Stable identifier, also used as prefix of the operation ids.</summary>
    string Id { get; }

    /// <summary>Name shown to the user.</summary>
    string Title { get; }

    /// <summary>The operations, in the order they are shown.</summary>
    IReadOnlyList<HarnessOperation> Operations { get; }
}

/// <summary>How a parameter is edited.</summary>
public enum ParameterKind
{
    /// <summary>Free text, with optional suggestions.</summary>
    Text,

    /// <summary>A password or key: masked, never saved.</summary>
    Secret,

    /// <summary>One of <see cref="OperationParameter.Choices"/>.</summary>
    Choice,
}

/// <summary>One value an operation needs. Parameters with the same key share their value across operations.</summary>
/// <param name="Key">Name of the value.</param>
/// <param name="Label">Name shown to the user.</param>
public sealed record OperationParameter(string Key, string Label)
{
    /// <summary>How it is edited.</summary>
    public ParameterKind Kind { get; init; } = ParameterKind.Text;

    /// <summary>Whether it must have a value. Default true.</summary>
    public bool Required { get; init; } = true;

    /// <summary>Initial value.</summary>
    public string? Default { get; init; }

    /// <summary>Short explanation.</summary>
    public string? Help { get; init; }

    /// <summary>The allowed values of a <see cref="ParameterKind.Choice"/>.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Reads suggestions from Azure. The user can still type another value.</summary>
    public Func<OperationContext, CancellationToken, Task<IReadOnlyList<string>>>? Suggest { get; init; }

    /// <summary>The keys of the values <see cref="Suggest"/> reads: suggestions are read again only when one changes.</summary>
    public IReadOnlyList<string> SuggestDependsOn { get; init; } = [];

    /// <summary>When the value is the name of a resource: how to propose one.</summary>
    public NameRule? Naming { get; init; }
}

/// <summary>Something the user can run.</summary>
public sealed record HarnessOperation
{
    /// <summary>Unique identifier, for example <c>network.vnet</c>.</summary>
    public required string Id { get; init; }

    /// <summary>Heading under which it is listed.</summary>
    public required string Group { get; init; }

    /// <summary>Name shown to the user.</summary>
    public required string Title { get; init; }

    /// <summary>What it does, in a sentence.</summary>
    public required string Description { get; init; }

    /// <summary>The values it needs.</summary>
    public IReadOnlyList<OperationParameter> Parameters { get; init; } = [];

    /// <summary>When set, the user must accept this sentence before it runs (cost or data loss).</summary>
    public string? Confirmation { get; init; }

    /// <summary>Does the work and returns a sentence that says what happened.</summary>
    public required Func<OperationContext, CancellationToken, Task<string>> RunAsync { get; init; }

    /// <summary>The labels of the required parameters that have no value.</summary>
    public IReadOnlyList<string> Missing(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return [.. Parameters.Where(p => p.Required && string.IsNullOrWhiteSpace(values.GetValueOrDefault(p.Key))).Select(p => p.Label)];
    }
}

/// <summary>What a running operation receives.</summary>
public sealed class OperationContext(ArmClient arm, ITokenProvider tokens, string subscriptionId, IReadOnlyDictionary<string, string> values, Action<string>? log = null)
{
    /// <summary>Azure Resource Manager.</summary>
    public ArmClient Arm { get; } = arm;

    /// <summary>The signed-in identity, for data planes and other audiences. Send with <c>Arm.Rest</c> to keep the log.</summary>
    public ITokenProvider Tokens { get; } = tokens;

    /// <summary>The chosen subscription.</summary>
    public string SubscriptionId { get; } = subscriptionId;

    /// <summary>A required value, trimmed.</summary>
    public string this[string key] => Optional(key) ?? throw new InvalidOperationException($"The value '{key}' is missing.");

    /// <summary>A value, trimmed; null when empty.</summary>
    public string? Optional(string key) => values.GetValueOrDefault(key) is { } v && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    /// <summary>Tells the user what is happening.</summary>
    public void Log(string line) => log?.Invoke(line);
}
