using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetAzureHarness.RestCore.Http;

/// <summary>An Azure endpoint answered with an error status. Everything in it is already redacted.</summary>
public sealed class AzureRestException : Exception
{
    /// <summary>Creates the exception.</summary>
    public AzureRestException(string method, string uri, int statusCode, string? errorCode, string? errorMessage, string? requestId, string? body)
        : base(Compose(method, uri, statusCode, errorCode, errorMessage))
    {
        Method = method;
        Uri = uri;
        StatusCode = statusCode;
        ErrorCode = errorCode;
        ErrorMessage = errorMessage;
        RequestId = requestId;
        Body = body;
    }

    /// <summary>The HTTP method of the failed request.</summary>
    public string Method { get; }

    /// <summary>The redacted URI of the failed request.</summary>
    public string Uri { get; }

    /// <summary>The HTTP status code.</summary>
    public int StatusCode { get; }

    /// <summary>The service error code (ARM <c>error.code</c>, DPS/Fabric <c>errorCode</c>, IoT Hub <c>ErrorCode:</c>, header <c>x-ms-error-code</c>).</summary>
    public string? ErrorCode { get; }

    /// <summary>The service error message.</summary>
    public string? ErrorMessage { get; }

    /// <summary>The request or tracking id to quote to Azure support.</summary>
    public string? RequestId { get; }

    /// <summary>The redacted response body.</summary>
    public string? Body { get; }

    /// <summary>
    /// The claims challenge (base64) of <c>WWW-Authenticate</c>, when the service wants a stronger sign-in, for example MFA.
    /// Sign in again with it (<c>az login --claims-challenge</c>).
    /// </summary>
    public string? Claims { get; init; }

    private static string Compose(string method, string uri, int status, string? code, string? message) =>
        $"{method} {uri} -> {status}" + (code is null ? "" : $" {code}") + (message is null ? "" : $": {message}");
}

/// <summary>Reads the error shapes of the Azure services.</summary>
internal static partial class ErrorParser
{
    public static (string? Code, string? Message, string? RequestId) Parse(RestResponse response)
    {
        string? code = response.Header("x-ms-error-code");
        string? message = null;
        string? requestId = null;

        if (!string.IsNullOrWhiteSpace(response.Body))
        {
            try
            {
                using var doc = JsonDocument.Parse(response.Body);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    // ARM, Graph, Kusto, Event Grid: { "error": { "code", "message" } }
                    if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                    {
                        code = Str(error, "code") ?? code;
                        message = Str(error, "message") ?? Str(error, "@message");
                    }
                    else if (root.TryGetProperty("error", out var oauth) && oauth.ValueKind == JsonValueKind.String)
                    {
                        code = oauth.GetString();
                        message = Str(root, "error_description");
                    }

                    // DPS { errorCode, message, trackingId }, Fabric { errorCode, message, requestId }
                    code ??= Str(root, "errorCode") ?? Str(root, "code");
                    message ??= Str(root, "message");

                    // IoT Hub { "Message": "ErrorCode:IotHubUnauthorizedAccess;...", "ExceptionMessage": "..." }
                    var hubMessage = Str(root, "Message");
                    if (hubMessage is not null)
                    {
                        var m = HubErrorCode().Match(hubMessage);
                        if (m.Success)
                        {
                            code ??= m.Groups[1].Value;
                            message ??= m.Groups[2].Value.Trim();
                        }
                        else
                        {
                            message ??= hubMessage;
                        }
                    }

                    message ??= Str(root, "ExceptionMessage");
                    requestId = Str(root, "requestId") ?? Str(root, "trackingId");
                }
            }
            catch (JsonException)
            {
                message = response.Body.Length > 300 ? response.Body[..300] + "..." : response.Body;
            }
        }

        requestId ??= response.Header("x-ms-request-id") ?? response.Header("x-ms-correlation-request-id") ?? response.Header("request-id");
        return (code, message, requestId);
    }

    /// <summary>The <c>claims="..."</c> value of a <c>WWW-Authenticate</c> header, or null.</summary>
    public static string? Claims(string? wwwAuthenticate)
    {
        if (wwwAuthenticate is null)
            return null;
        var m = ClaimsValue().Match(wwwAuthenticate);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) ? p.ValueKind switch
        {
            JsonValueKind.String => p.GetString(),
            JsonValueKind.Number => p.GetRawText(),
            _ => null,
        } : null;

    [GeneratedRegex("claims=\"([A-Za-z0-9+/=_-]+)\"")]
    private static partial Regex ClaimsValue();

    [GeneratedRegex(@"ErrorCode:([A-Za-z0-9]+);?(.*)", RegexOptions.Singleline)]
    private static partial Regex HubErrorCode();
}
