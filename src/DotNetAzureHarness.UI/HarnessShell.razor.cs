using DotNetAzureHarness.Operations;
using DotNetAzureHarness.RestCore.Auth;
using DotNetAzureHarness.RestCore.Http;
using Microsoft.AspNetCore.Components;

namespace DotNetAzureHarness.UI;

public partial class HarnessShell : IRestObserver
{
    private const int LogLines = 500;

    // Settings of the shell itself, stored next to the parameters.
    private const string MethodKey = "shell.signIn";
    private const string TenantKey = "shell.tenant";
    private const string SubscriptionKey = "shell.subscription";

    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> suggestions = new(StringComparer.Ordinal);
    private readonly List<string> log = [];
    // What each suggestion list was read with; cleared when Azure may have changed.
    private readonly Dictionary<string, string> suggested = new(StringComparer.Ordinal);
    private SignInMethod method = SignInMethod.DeviceCode;
    private string tenant = "";
    private string subscriptionId = "";
    private AzureConnection? connection;
    private HarnessOperation? selected;
    private CancellationTokenSource? cancellation;
    private bool busy;
    private bool signingIn;
    private bool confirming;
    private bool failed;
    private string? outcome;
    private string? deviceCode;
    private string? claimsChallenge;

    private INamingConvention naming = null!;
    private IOperationGuides? guides;

    [Inject]
    private IServiceProvider Services { get; set; } = default!;

    /// <summary>Name of the application.</summary>
    [Parameter]
    public string Title { get; set; } = "Azure Harness";

    private bool Ready => connection is not null && subscriptionId.Length > 0;

    protected override void OnInitialized()
    {
        foreach (var (key, value) in Store.Load())
            values[key] = value;
        if (Enum.TryParse<SignInMethod>(values.GetValueOrDefault(MethodKey), out var saved))
            method = saved;
        tenant = values.GetValueOrDefault(TenantKey, "");
        naming = Services.GetService(typeof(INamingConvention)) as INamingConvention ?? new TemplateNaming();
        guides = Services.GetService(typeof(IOperationGuides)) as IOperationGuides;
    }

    private string Value(string key) => values.GetValueOrDefault(key, "");

    // A name is proposed only for an empty field: a value of the user is never replaced.
    private (string? Name, string? Problem)? SuggestedName(OperationParameter parameter)
    {
        if (parameter.Naming is not { } rule || Value(parameter.Key).Length > 0 || Value(NamingKeys.Project).Trim().Length == 0)
            return null;
        var region = rule.RegionKey is { } key
            ? values.GetValueOrDefault(key) ?? selected?.Parameters.FirstOrDefault(p => p.Key == key)?.Default ?? ""
            : "";
        try
        {
            return (naming.Suggest(rule, new NameParts(Value(NamingKeys.Project), Value(NamingKeys.Environment), region)), null);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return (null, ex.Message);
        }
    }

    private Task ConnectAsync() => ConnectAsync(null);

    // Azure refused a call and asked for a stronger sign-in: sign in again with its challenge.
    private Task StepUpAsync() => ConnectAsync(claimsChallenge);

    private async Task ConnectAsync(string? claims)
    {
        signingIn = true;
        await WorkAsync(async ct =>
        {
            connection = null;
            ForgetSuggestions();
            connection = await Connector.ConnectAsync(method, tenant,
                code => _ = InvokeAsync(() => { deviceCode = code.Message; StateHasChanged(); }), this, ct, claims);
            var previous = values.GetValueOrDefault(SubscriptionKey);
            subscriptionId = connection.Subscriptions.FirstOrDefault(s => s.Id == previous)?.Id
                             ?? (connection.Subscriptions.Count == 1 ? connection.Subscriptions[0].Id : "");
            claimsChallenge = null;
            values[MethodKey] = method.ToString();
            values[TenantKey] = tenant.Trim();
            Save();
            return connection.Subscriptions.Count > 0
                ? $"Signed in: {connection.Subscriptions.Count} subscriptions."
                : "Signed in, but no subscription is visible. If they belong to another tenant, fill in Tenant and sign in again.";
        });
        deviceCode = null;
        signingIn = false;
        await SuggestAsync();
    }

    private async Task SubscriptionChangedAsync(ChangeEventArgs e)
    {
        subscriptionId = e.Value?.ToString() ?? "";
        values[SubscriptionKey] = subscriptionId;
        ForgetSuggestions();
        Save();
        await SuggestAsync();
    }

    private async Task SelectAsync(HarnessOperation operation)
    {
        selected = operation;
        confirming = false;
        outcome = null;
        foreach (var parameter in operation.Parameters)
        {
            if (!values.ContainsKey(parameter.Key) && parameter.Default is not null)
                values[parameter.Key] = parameter.Default;
        }

        await SuggestAsync();
    }

    private async Task SetAsync(string key, ChangeEventArgs e)
    {
        values[key] = e.Value?.ToString() ?? "";
        confirming = false;
        Save();
        if (selected?.Parameters.Any(p => p.Key == key && p.Kind != ParameterKind.Secret) == true)
            await SuggestAsync();
    }

    private Task UseAsync(string key, string name) => SetAsync(key, new ChangeEventArgs { Value = name });

    /// <summary>Reads the suggestions of the selected operation. A failure is only logged: the fields stay free text.</summary>
    private async Task SuggestAsync()
    {
        if (connection is null || subscriptionId.Length == 0 || selected is not { } operation)
            return;
        var context = Context();
        foreach (var parameter in operation.Parameters)
        {
            if (parameter.Suggest is null)
                continue;
            var readWith = string.Join('\n', parameter.SuggestDependsOn.Select(Value));
            if (suggested.GetValueOrDefault(parameter.Key) == readWith)
                continue;
            try
            {
                suggestions[parameter.Key] = await parameter.Suggest(context, CancellationToken.None);
                suggested[parameter.Key] = readWith;
            }
            catch (Exception ex) when (ex is AzureRestException or TokenAcquisitionException or HttpRequestException or TaskCanceledException)
            {
                suggestions.Remove(parameter.Key);
                Append($"No suggestions for {parameter.Label}: {ex.Message}");
            }
        }
    }

    private async Task SubmitAsync()
    {
        if (selected is null || busy || !Ready)
            return;
        var missing = selected.Missing(values);
        if (missing.Count > 0)
        {
            (failed, outcome) = (true, "Missing: " + string.Join(", ", missing) + ".");
            return;
        }

        if (selected.Confirmation is not null)
        {
            confirming = true;
            return;
        }

        await RunAsync();
    }

    private async Task RunAsync()
    {
        confirming = false;
        if (selected is not { } operation)
            return;
        Append($"--- {operation.Title}");
        await WorkAsync(ct => operation.RunAsync(Context(), ct));
        suggested.Clear();
        await SuggestAsync();
    }

    private void ForgetSuggestions()
    {
        suggestions.Clear();
        suggested.Clear();
    }

    private OperationContext Context() =>
        new(connection!.Arm, connection.Tokens, subscriptionId, new Dictionary<string, string>(values), line => Append(line));

    private async Task WorkAsync(Func<CancellationToken, Task<string>> work)
    {
        busy = State.Busy = true;
        outcome = null;
        cancellation = new CancellationTokenSource();
        StateHasChanged();
        try
        {
            (failed, outcome) = (false, await work(cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            (failed, outcome) = (true, "Cancelled. Azure may still be completing what had already started.");
        }
        catch (AzureRestException ex) when (ex.Claims is not null)
        {
            claimsChallenge = ex.Claims;
            (failed, outcome) = (true, "Azure asks for a stronger sign-in, for example MFA. Use \"Sign in with MFA\", then run the operation again.");
            Append(ex.Message);
        }
        catch (Exception ex)
        {
            // Last stop before the user: every failure is shown, none closes the application.
            (failed, outcome) = (true, ex.Message);
            Append(ex.Message);
        }
        finally
        {
            busy = State.Busy = false;
            cancellation.Dispose();
            cancellation = null;
        }
    }

    private void Cancel() => cancellation?.Cancel();

    private void Save()
    {
        var secrets = Modules.SelectMany(m => m.Operations).SelectMany(o => o.Parameters)
            .Where(p => p.Kind == ParameterKind.Secret).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        try
        {
            Store.Save(values, secrets);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Append("Settings not saved: " + ex.Message);
        }
    }

    private void Append(string line)
    {
        _ = InvokeAsync(() =>
        {
            // The subscription id is left out: the log is often on a projector or in a screenshot.
            log.Add(subscriptionId.Length > 0 ? line.Replace(subscriptionId, "{subscription}", StringComparison.OrdinalIgnoreCase) : line);
            if (log.Count > LogLines)
                log.RemoveRange(0, log.Count - LogLines);
            StateHasChanged();
        });
    }

    void IRestObserver.OnExchange(RestExchange e)
    {
        var path = Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) ? uri.Host == "management.azure.com" ? uri.AbsolutePath : uri.Host + uri.AbsolutePath : e.Uri;
        var status = e.Failure ?? e.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Append($"{e.Method} {path} -> {status} ({e.Duration.TotalMilliseconds:F0} ms)");
    }

    public void Dispose()
    {
        cancellation?.Cancel();
        GC.SuppressFinalize(this);
    }
}
