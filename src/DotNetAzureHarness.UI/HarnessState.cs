namespace DotNetAzureHarness.UI;

/// <summary>What the host needs to know about the shell, for example to warn before closing.</summary>
public sealed class HarnessState
{
    /// <summary>True while an operation is running.</summary>
    public bool Busy { get; set; }
}
