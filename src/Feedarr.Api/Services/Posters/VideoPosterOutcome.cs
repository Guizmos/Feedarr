using System.Net;
using System.Text.Json;

namespace Feedarr.Api.Services.Posters;

internal enum VideoPosterOutcome
{
    Available,
    Absent,
    NotApplicable,
    Quota,
    Timeout,
    NetworkError,
    InvalidResponse,
    HttpError,
    Authentication,
    DownloadError,
    LocalAvailable
}

internal static class VideoPosterOutcomes
{
    internal static string Code(this VideoPosterOutcome outcome) =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(outcome.ToString());

    internal static VideoPosterOutcome FromHttpStatus(HttpStatusCode? status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => VideoPosterOutcome.Authentication,
        HttpStatusCode.TooManyRequests => VideoPosterOutcome.Quota,
        HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => VideoPosterOutcome.Timeout,
        null => VideoPosterOutcome.NetworkError,
        _ => VideoPosterOutcome.HttpError
    };
}
