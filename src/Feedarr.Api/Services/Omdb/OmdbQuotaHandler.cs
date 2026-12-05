namespace Feedarr.Api.Services.Omdb;

// Runs after the public URL/DNS guard and before the primary transport. Each
// explicit attempt passes here, including probes and retries.
internal sealed class OmdbQuotaHandler(OmdbQuota quota) : DelegatingHandler
{
    internal static readonly HttpRequestOptionsKey<bool> Manual = new("Feedarr.Omdb.Manual");
    internal static readonly HttpRequestOptionsKey<bool> Reserved = new("Feedarr.Omdb.Reserved");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (quota.Reserve(request.Options.TryGetValue(Manual, out var manual) && manual, ct) is { } blocked)
            throw new OmdbQuotaException(blocked);

        request.Options.Set(Reserved, true);
        return base.SendAsync(request, ct);
    }
}

internal sealed class OmdbQuotaException(OmdbStatus status) : Exception
{
    internal OmdbStatus Status { get; } = status;
}
