using DotNetAzureHarness.Operations;

namespace DotNetAzureHarness.UI.Tests;

public sealed class NamingTests : IDisposable
{
    private readonly string file = Path.Combine(Path.GetTempPath(), "azure-harness-naming-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly NameRule hub = new("hubName", "{project}hub{env}{region}") { MaxLength = 50 };

    public void Dispose() => File.Delete(file);

    [Fact]
    public void ComposesTheTokensAndKeepsTheLimitOfTheType()
    {
        var naming = new TemplateNaming();

        Assert.Equal("thing26hubdevuks", naming.Suggest(hub, new NameParts("Thing 26", "dev", "uksouth")));
        Assert.Equal(50, naming.Suggest(hub, new NameParts(new string('a', 80), "dev", "uksouth")).Length);
        Assert.Throws<ArgumentException>(() => naming.Suggest(hub, new NameParts(" ")));
    }

    [Fact]
    public void FollowsTheRestrictionsOfTheType()
    {
        var naming = new TemplateNaming();
        var parts = new NameParts("26 lab", "dev", "westeurope");

        Assert.Equal("26labstdevweu", naming.Suggest(new NameRule("storageAccount", "{project}-st-{env}-{region}") { Compact = true, MaxLength = 24 }, parts));
        Assert.Equal("p26labkvdevweu", naming.Suggest(new NameRule("keyVault", "{project}kv{env}{region}") { StartsWithLetter = true, MaxLength = 24 }, parts));
        Assert.Equal("26lab-dev", naming.Suggest(new NameRule("x", "{project}--{env}-"), parts));
    }

    [Fact]
    public void AFileReplacesTheTemplatesItNames()
    {
        File.WriteAllText(file, """{ "hubName": "iot-{project}-{env}-{region}", "dpsName": "{oops}" }""");
        var naming = new TemplateNaming(file);

        Assert.Equal("iot-iot26-uks", naming.Suggest(hub, new NameParts("iot26", "", "uksouth")));
        Assert.Equal("iot26x", naming.Suggest(new NameRule("other", "{project}x"), new NameParts("iot26")));
        Assert.Throws<InvalidOperationException>(() => naming.Suggest(new NameRule("dpsName", "{project}"), new NameParts("iot26")));

        File.WriteAllText(file, "not json");
        Assert.Contains("cannot be read", Assert.Throws<InvalidOperationException>(() => naming.Suggest(hub, new NameParts("iot26"))).Message);
    }
}
