using Bunit;
using DotNetAzureHarness.Modules.Network;
using DotNetAzureHarness.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace DotNetAzureHarness.UI.Tests;

public sealed class ShellTests : TestContext
{
    private readonly FakeAzure azure = new();
    private readonly string settings = Path.Combine(Path.GetTempPath(), "azure-harness-tests", Guid.NewGuid().ToString("N") + ".json");

    public ShellTests()
    {
        Services.AddSingleton(new HarnessState());
        Services.AddSingleton(new ParameterStore(settings));
        Services.AddSingleton(new AzureConnector(new HttpClient(azure), new StaticTokens()));
        Services.AddSingleton<IHarnessModule, NetworkModule>();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (File.Exists(settings))
            File.Delete(settings);
    }

    private IRenderedComponent<HarnessShell> SignedIn()
    {
        var shell = RenderComponent<HarnessShell>();
        shell.Find("#connect").Click();
        shell.WaitForElement("#subscription").Change(FakeAzure.Sub);
        return shell;
    }

    private static void Open(IRenderedComponent<HarnessShell> shell, string operation) => shell.Find($"[data-op='{operation}']").Click();

    private static void Type(IRenderedComponent<HarnessShell> shell, string name, string value) => shell.Find($"[name='{name}']").Change(value);

    [Fact]
    public void ListsTheOperationsOfTheModule()
    {
        var shell = RenderComponent<HarnessShell>();

        Assert.Equal(new NetworkModule().Operations.Count, shell.FindAll("[data-op]").Count);
        Assert.Empty(azure.Requests);
    }

    [Fact]
    public void CannotRunBeforeSignIn()
    {
        var shell = RenderComponent<HarnessShell>();
        Open(shell, "network.group");

        Assert.True(shell.Find("#run").HasAttribute("disabled"));
    }

    [Fact]
    public void SigningInCanBeCancelled()
    {
        Services.AddSingleton(new AzureConnector(new HttpClient(azure), new WaitingTokens()));
        var shell = RenderComponent<HarnessShell>();
        shell.Find("#connect").Click();

        shell.WaitForElement("#cancel-signin").Click();

        shell.WaitForAssertion(() => Assert.Contains("Cancelled", shell.Find(".hz-outcome.failed").TextContent));
        Assert.False(shell.Find("#connect").HasAttribute("disabled"));
    }

    [Fact]
    public void SigningInWithoutSubscriptionsPointsToTheTenant()
    {
        azure.NoSubscriptions = true;
        var shell = RenderComponent<HarnessShell>();
        shell.Find("#connect").Click();

        shell.WaitForAssertion(() => Assert.Contains("fill in Tenant", shell.Find(".hz-outcome").TextContent));
    }

    [Fact]
    public void ARefusalForMfaOffersToSignInAgain()
    {
        azure.WritesNeedMfa = true;
        var shell = SignedIn();
        Open(shell, "network.group");
        Type(shell, "resourceGroup", "rg-a");
        Type(shell, "location", "westeurope");
        shell.Find("form").Submit();

        shell.WaitForElement("#step-up").Click();

        shell.WaitForAssertion(() => Assert.Empty(shell.FindAll("#step-up")));
        Assert.Contains("Signed in", shell.Find(".hz-outcome").TextContent);
    }

    [Fact]
    public void SuggestsTheResourceGroups()
    {
        var shell = SignedIn();
        Open(shell, "network.group");

        shell.WaitForAssertion(() => Assert.Equal(["rg-a", "rg-b"], shell.FindAll("#list-resourceGroup option").Select(o => o.GetAttribute("value"))));
    }

    [Fact]
    public void ReadsSuggestionsAgainOnlyWhenWhatTheyDependOnChanges()
    {
        var shell = SignedIn();
        Open(shell, "network.subnet");
        Type(shell, "resourceGroup", "rg-a");
        Type(shell, "subnet", "snet-1");
        Type(shell, "subnetPrefix", "10.0.0.0/24");

        Assert.Single(azure.Requests, r => r.Path.EndsWith("/resourcegroups", StringComparison.Ordinal));
        Assert.Single(azure.Requests, r => r.Path.EndsWith("/virtualNetworks", StringComparison.Ordinal));
    }

    [Fact]
    public void RunsAnOperationAgainstAzureAndShowsTheCalls()
    {
        var shell = SignedIn();
        Open(shell, "network.group");
        Type(shell, "resourceGroup", "rg-new");
        shell.Find("form").Submit();

        shell.WaitForAssertion(() => Assert.Contains("Resource group rg-new", shell.Find(".hz-outcome.done").TextContent));
        var write = Assert.Single(azure.Writes);
        Assert.Equal($"/subscriptions/{FakeAzure.Sub}/resourceGroups/rg-new", write.Path);
        Assert.Contains("PUT /subscriptions/{subscription}/resourceGroups/rg-new", shell.Find(".hz-log").TextContent);
        Assert.DoesNotContain(FakeAzure.Sub, shell.Find(".hz-log").TextContent);
    }

    [Fact]
    public void SaysWhatIsMissing()
    {
        var shell = SignedIn();
        Open(shell, "network.group");
        shell.Find("form").Submit();

        Assert.Contains("Resource group", shell.Find(".hz-outcome.failed").TextContent);
        Assert.Empty(azure.Writes);
    }

    [Fact]
    public void DeletingAsksFirst()
    {
        var shell = SignedIn();
        Open(shell, "network.delete-vnet");
        Type(shell, "resourceGroup", "rg-a");
        Type(shell, "vnet", "vnet-1");
        shell.Find("form").Submit();

        Assert.Empty(azure.Writes);
        shell.Find("#confirm").Click();
        shell.WaitForAssertion(() => Assert.Contains("did not exist", shell.Find(".hz-outcome").TextContent));
        Assert.Equal("DELETE", Assert.Single(azure.Writes).Method);
    }

    [Fact]
    public void SecretsAreNeverSaved()
    {
        var shell = SignedIn();
        Open(shell, "network.vm");
        Type(shell, "resourceGroup", "rg-a");
        Type(shell, "adminPassword", "Not-A-Real-Password-1");

        var saved = File.ReadAllText(settings);
        Assert.Contains("rg-a", saved);
        Assert.DoesNotContain("Not-A-Real-Password-1", saved);
        Assert.Equal("password", shell.Find("[name='adminPassword']").GetAttribute("type"));
    }

    [Fact]
    public void RemembersTheValuesAndTheSubscription()
    {
        var first = SignedIn();
        Open(first, "network.group");
        Type(first, "resourceGroup", "rg-kept");

        var second = RenderComponent<HarnessShell>();
        second.Find("#connect").Click();
        Open(second, "network.group");

        second.WaitForAssertion(() => Assert.Equal(FakeAzure.Sub, second.Find("#subscription").GetAttribute("value")));
        Assert.Equal("rg-kept", second.Find("[name='resourceGroup']").GetAttribute("value"));
    }

    [Fact]
    public void ProposesANameForAnEmptyFieldAndUsesItOnRequest()
    {
        var shell = SignedIn();
        Open(shell, "network.group");
        Assert.Empty(shell.FindAll("[data-suggest]"));

        shell.Find("#naming-project").Change("Thing 26");
        shell.Find("#naming-environment").Change("dev");

        Assert.Equal("Use thing26devweu", shell.Find("[data-suggest='resourceGroup']").TextContent.Trim());
        shell.Find("[data-suggest='resourceGroup']").Click();
        Assert.Equal("thing26devweu", shell.Find("[name='resourceGroup']").GetAttribute("value"));
        Assert.Empty(shell.FindAll("[data-suggest='resourceGroup']"));
    }

    [Fact]
    public void TheApplicationCanReplaceTheNamingConvention()
    {
        Services.AddSingleton<INamingConvention>(new KindAsName());
        var shell = SignedIn();
        Open(shell, "network.group");
        shell.Find("#naming-project").Change("lab");

        Assert.Equal("Use lab-resourceGroup", shell.Find("[data-suggest='resourceGroup']").TextContent.Trim());
    }

    private sealed class KindAsName : INamingConvention
    {
        public string Suggest(NameRule rule, NameParts parts) => $"{parts.Project}-{rule.Kind}";
    }

    [Fact]
    public void ShowsTheGuidanceOfTheOperationWhenThereIsOne()
    {
        Services.AddSingleton<IOperationGuides>(new MarkdownGuides("""
            # Title, ignored
            ## network.group, network.vnet
            **Expected:** the `group` exists.
            - first note
            """));
        var shell = RenderComponent<HarnessShell>();

        Open(shell, "network.group");
        Assert.Contains("the group exists.", shell.Find(".hz-guide").TextContent);
        Assert.Equal("first note", shell.Find(".hz-guide li").TextContent);

        Open(shell, "network.subnet");
        Assert.Empty(shell.FindAll(".hz-guide"));
    }

    [Fact]
    public void AnOperationCannotHaveTwoGuides() =>
        Assert.Throws<FormatException>(() => new MarkdownGuides("## a\n- x\n## a\n- y"));

    [Fact]
    public void EveryOperationHasAUniqueIdAndAForm()
    {
        var operations = new NetworkModule().Operations;

        Assert.Equal(operations.Count, operations.Select(o => o.Id).Distinct().Count());
        Assert.All(operations, o => Assert.StartsWith("network.", o.Id));
        Assert.All(operations, o => Assert.Contains(o.Parameters, p => p.Key == "resourceGroup"));
        Assert.All(operations.Where(o => o.Group == "Remove"), o => Assert.NotNull(o.Confirmation));
    }
}
