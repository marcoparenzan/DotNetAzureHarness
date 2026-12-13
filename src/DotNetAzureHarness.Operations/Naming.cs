using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetAzureHarness.Operations;

/// <summary>What a name is composed from. Environment and region may be empty.</summary>
/// <param name="Project">Name of the solution the resources belong to.</param>
/// <param name="Environment">For example <c>dev</c>.</param>
/// <param name="Region">Azure region name, for example <c>uksouth</c>.</param>
public sealed record NameParts(string Project, string Environment = "", string Region = "");

/// <summary>
/// How one kind of resource is named: the module that creates the resource declares it, with the limits of its
/// Azure type. The tokens of the template are <c>{project}</c>, <c>{env}</c> and <c>{region}</c> (three letters).
/// </summary>
/// <param name="Kind">Identifier of the kind, unique across modules; a naming file replaces the template by it.</param>
/// <param name="Template">The default template.</param>
public sealed record NameRule(string Kind, string Template)
{
    /// <summary>Longest name the type accepts.</summary>
    public int MaxLength { get; init; } = 63;

    /// <summary>The type accepts no hyphens (storage accounts, registries).</summary>
    public bool Compact { get; init; }

    /// <summary>The type wants a letter first (Key Vault).</summary>
    public bool StartsWithLetter { get; init; }

    /// <summary>The key of the value that holds the region of the resource.</summary>
    public string? RegionKey { get; init; }
}

/// <summary>
/// How resources are named. The application asks it for a suggestion; the user can always type another name.
/// Replace it to apply another convention in code; to change only the pattern, see <see cref="TemplateNaming"/>.
/// </summary>
public interface INamingConvention
{
    /// <summary>The name of a resource that follows the rule.</summary>
    string Suggest(NameRule rule, NameParts parts);
}

/// <summary>Keys of the values the names are composed from, shared by every operation.</summary>
public static class NamingKeys
{
    /// <summary>The project.</summary>
    public const string Project = "naming.project";

    /// <summary>The environment.</summary>
    public const string Environment = "naming.environment";
}

/// <summary>
/// Composes names from the template of the rule. A JSON file such as
/// <c>{ "hubName": "iot-{project}-{env}-{region}" }</c> replaces the templates of the kinds it names.
/// </summary>
public sealed partial class TemplateNaming : INamingConvention
{
    private static readonly Dictionary<string, string> RegionCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["westeurope"] = "weu", ["northeurope"] = "neu", ["uksouth"] = "uks", ["ukwest"] = "ukw", ["francecentral"] = "frc",
        ["germanywestcentral"] = "gwc", ["switzerlandnorth"] = "szn", ["swedencentral"] = "sdc", ["norwayeast"] = "noe",
        ["polandcentral"] = "plc", ["italynorth"] = "itn", ["spaincentral"] = "spc", ["eastus"] = "eus", ["eastus2"] = "eu2",
        ["centralus"] = "cus", ["northcentralus"] = "ncu", ["southcentralus"] = "scu", ["westcentralus"] = "wcu",
        ["westus"] = "wus", ["westus2"] = "wu2", ["westus3"] = "wu3", ["canadacentral"] = "cac", ["canadaeast"] = "cae",
        ["brazilsouth"] = "brs", ["mexicocentral"] = "mxc", ["eastasia"] = "eas", ["southeastasia"] = "sea",
        ["japaneast"] = "jpe", ["japanwest"] = "jpw", ["koreacentral"] = "krc", ["australiaeast"] = "aue",
        ["australiasoutheast"] = "aus", ["newzealandnorth"] = "nzn", ["centralindia"] = "cin", ["southindia"] = "sin",
        ["uaenorth"] = "uan", ["qatarcentral"] = "qac", ["israelcentral"] = "isc", ["southafricanorth"] = "san",
    };

    private readonly string? file;

    /// <param name="file">The JSON file with the templates to replace; read at each suggestion, ignored when missing.</param>
    public TemplateNaming(string? file = null) => this.file = file;

    /// <inheritdoc />
    /// <exception cref="ArgumentException">There is no project.</exception>
    /// <exception cref="InvalidOperationException">The template or the naming file does not give a valid name.</exception>
    public string Suggest(NameRule rule, NameParts parts)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(parts);
        var project = Token(parts.Project);
        if (project.Length == 0)
            throw new ArgumentException("A name needs a project.", nameof(parts));
        var template = Overrides().GetValueOrDefault(rule.Kind, rule.Template);
        var region = Token(parts.Region);
        region = RegionCodes.GetValueOrDefault(region, region.Length > 3 ? region[..3] : region);

        string Compose(string p)
        {
            var name = template.Replace("{project}", p).Replace("{env}", Token(parts.Environment)).Replace("{region}", region);
            name = Hyphens().Replace(name, rule.Compact ? "" : "-").Trim('-');
            return rule.StartsWithLetter && name.Length > 0 && !char.IsAsciiLetter(name[0]) ? "p" + name : name;
        }

        var composed = Compose(project);
        // The project name gives way to the type's limit.
        if (composed.Length > rule.MaxLength && template.Contains("{project}"))
            composed = Compose(project[..Math.Max(1, project.Length - (composed.Length - rule.MaxLength))]);
        if (composed.Length == 0 || composed.Contains('{') || composed.Length > rule.MaxLength)
            throw new InvalidOperationException($"The template of '{rule.Kind}' gives '{composed}': empty, unknown token or longer than {rule.MaxLength} characters.");
        return composed;
    }

    private Dictionary<string, string> Overrides()
    {
        if (file is null || !File.Exists(file))
            return [];
        try
        {
            var read = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? [];
            return new Dictionary<string, string>(read, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"The naming file {file} cannot be read: {ex.Message}", ex);
        }
    }

    private static string Token(string? value) => NotLetterOrDigit().Replace((value ?? "").Trim().ToLowerInvariant(), "");

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotLetterOrDigit();

    // With "-" as replacement this collapses runs; with "" it removes every hyphen.
    [GeneratedRegex("-+")]
    private static partial Regex Hyphens();
}
