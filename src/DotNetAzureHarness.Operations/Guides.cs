namespace DotNetAzureHarness.Operations;

/// <summary>What to tell whoever runs an operation, beyond its description.</summary>
/// <param name="Expected">What is true when it worked.</param>
/// <param name="Notes">Things to know or to explain.</param>
public sealed record OperationGuide(string? Expected, IReadOnlyList<string> Notes);

/// <summary>The guidance of the operations: the application registers one, the shell shows it.</summary>
public interface IOperationGuides
{
    /// <summary>The guidance of an operation, or null when there is none.</summary>
    OperationGuide? For(string operationId);
}

/// <summary>
/// Guidance written in Markdown, so that it can be edited and read without the application:
/// <code>
/// ## operation.id, other.id
/// **Expected:** what is true at the end.
/// - a note
/// </code>
/// Other lines are ignored. Back quotes are removed, the text is shown as it is.
/// </summary>
public sealed class MarkdownGuides : IOperationGuides
{
    private const string ExpectedMark = "**Expected:**";

    private readonly Dictionary<string, OperationGuide> guides = new(StringComparer.Ordinal);

    /// <param name="markdown">The text.</param>
    /// <exception cref="FormatException">An operation has two sections.</exception>
    public MarkdownGuides(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        string[] ids = [];
        string? expected = null;
        List<string> notes = [];

        void Close()
        {
            if (expected is null && notes.Count == 0)
                return;
            var guide = new OperationGuide(expected, [.. notes]);
            foreach (var id in ids)
            {
                if (!guides.TryAdd(id, guide))
                    throw new FormatException($"The operation '{id}' has two guides.");
            }
        }

        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim().Replace("`", "", StringComparison.Ordinal);
            if (line.StartsWith('#'))
            {
                Close();
                ids = line.StartsWith("## ", StringComparison.Ordinal) ? line[3..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
                (expected, notes) = (null, []);
            }
            else if (line.StartsWith(ExpectedMark, StringComparison.Ordinal))
            {
                expected = line[ExpectedMark.Length..].Trim();
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                notes.Add(line[2..].Trim());
            }
        }

        Close();
    }

    /// <summary>The operations that have a guide.</summary>
    public IReadOnlyCollection<string> Ids => guides.Keys;

    /// <inheritdoc />
    public OperationGuide? For(string operationId) => guides.GetValueOrDefault(operationId);
}
