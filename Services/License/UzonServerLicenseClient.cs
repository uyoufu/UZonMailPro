using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using UzonMail.Utils.Web.Service;

namespace UzonMail.ProPlugin.Services.License;

public sealed class UzonServerLicenseClient(
    IHttpClientFactory factory,
    ILogger<UzonServerLicenseClient> logger
) : IScopedService
{
    internal const string ClientName = "UzonServerLicensing";
    internal static readonly Uri BaseUri =
        new("https://api.uzoncloud.com/api/v1/licensing/");

    internal Task<LicenseResponse> Activate(
        string code,
        string deviceId,
        CancellationToken cancellationToken
    ) => Send("activate", code, deviceId, cancellationToken);

    internal Task<LicenseResponse> Deactivate(
        string code,
        string deviceId,
        CancellationToken cancellationToken
    ) => Send("deactivate", code, deviceId, cancellationToken);

    private async Task<LicenseResponse> Send(
        string operation,
        string code,
        string deviceId,
        CancellationToken cancellationToken
    )
    {
        using var client = factory.CreateClient(ClientName);
        try
        {
            using var response = await client.PostAsJsonAsync(
                operation,
                new { product = "uzonmail", code, deviceId },
                cancellationToken
            );
            return await ReadResponse(operation, response, cancellationToken);
        }
        catch (Exception error)
            when (error is HttpRequestException or JsonException or IOException
                || error is OperationCanceledException && !cancellationToken.IsCancellationRequested
            )
        {
            logger.LogWarning(
                "UzonServer license {Operation} failed ({ErrorType})",
                operation,
                error.GetType().Name
            );
            return new LicenseResponse(LicenseResponseStatus.Unavailable);
        }
    }

    private static async Task<LicenseResponse> ReadResponse(
        string operation,
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        if (operation == "deactivate" && response.StatusCode == HttpStatusCode.NoContent)
            return new LicenseResponse(LicenseResponseStatus.Success);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Conflict)
        {
            var failure = await response.Content.ReadFromJsonAsync<ServerError>(cancellationToken);
            if (
                response.StatusCode == HttpStatusCode.Forbidden
                && failure?.Error == "invalid_activation"
            )
                return new LicenseResponse(LicenseResponseStatus.InvalidActivation);
            if (
                response.StatusCode == HttpStatusCode.Conflict
                && failure?.Error == "device_limit_reached"
            )
                return new LicenseResponse(LicenseResponseStatus.DeviceLimitReached);
        }
        if (operation == "activate" && response.StatusCode == HttpStatusCode.OK)
        {
            var activation = await response.Content.ReadFromJsonAsync<Activation>(
                cancellationToken
            );
            return new LicenseResponse(LicenseResponseStatus.Success, activation?.LicenseToken);
        }
        return new LicenseResponse(LicenseResponseStatus.Unavailable);
    }

    private sealed record Activation(string? LicenseToken);

    private sealed record ServerError(string? Error);
}

internal enum LicenseResponseStatus
{
    Success,
    InvalidActivation,
    DeviceLimitReached,
    Unavailable
}

internal sealed record LicenseResponse(LicenseResponseStatus Status, string? Token = null);
