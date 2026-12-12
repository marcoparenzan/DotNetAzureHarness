using System.Net;
using DotNetAzureHarness.RestCore.Http;

namespace DotNetAzureHarness.RestCore.Tests;

public class RecorderTests
{
    [Fact]
    public async Task Recorder_writes_redacted_files_without_ids_or_secrets()
    {
        var dir = Path.Combine(Path.GetTempPath(), "restcore-recorder-" + Guid.NewGuid().ToString("N"));
        try
        {
            var recorder = new RestRecorder(dir);
            var handler = new QueueHandler().Enqueue(HttpStatusCode.OK, """{"id":"/subscriptions/11111111-2222-3333-4444-555555555555/resourceGroups/rg","properties":{"primaryKey":"PK=="}}""");
            using var client = new RestClient(new HttpClient(handler), new RestClientOptions { Observer = recorder });

            await client.SendAsync(new RestRequest(HttpMethod.Get, new Uri("https://management.azure.com/subscriptions/11111111-2222-3333-4444-555555555555/resourcegroups/rg?api-version=2021-04-01"))
            {
                Auth = RestAuth.Bearer(new StaticTokens("secret-token"), "https://management.azure.com"),
            });

            var file = Assert.Single(recorder.Files);
            var text = await File.ReadAllTextAsync(file);
            Assert.DoesNotContain("50a6222f", text);
            Assert.DoesNotContain("secret-token", text);
            Assert.DoesNotContain("PK==", text);
            Assert.Contains("<subscription-id>", text);
            Assert.EndsWith("0001-GET-management.azure.com.json", file);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }
}
