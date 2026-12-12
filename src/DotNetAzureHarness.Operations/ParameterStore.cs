using System.Text.Json;

namespace DotNetAzureHarness.Operations;

/// <summary>Keeps the values typed by the user in a JSON file outside any repository. Secrets are never written.</summary>
public sealed class ParameterStore(string path)
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary><c>%LOCALAPPDATA%\AzureHarness\settings.json</c>, or the file named by <c>AZURE_HARNESS_CONFIG_PATH</c>.</summary>
    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("AZURE_HARNESS_CONFIG_PATH") is { Length: > 0 } custom
            ? custom
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AzureHarness", "settings.json");

    /// <summary>The file.</summary>
    public string Path { get; } = path;

    /// <summary>The saved values; empty when the file is missing or unreadable.</summary>
    public Dictionary<string, string> Load()
    {
        try
        {
            return File.Exists(Path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path)) ?? [] : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Saves the values, leaving out the given secret keys.</summary>
    public void Save(IReadOnlyDictionary<string, string> values, IReadOnlySet<string> secretKeys)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(secretKeys);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
        var kept = values.Where(v => !secretKeys.Contains(v.Key) && !string.IsNullOrEmpty(v.Value)).OrderBy(v => v.Key, StringComparer.Ordinal).ToDictionary();
        File.WriteAllText(Path, JsonSerializer.Serialize(kept, Indented));
    }
}
