using System.Text.Json;

namespace Feedarr.Api.Services.Tmdb;

public sealed partial class TmdbClient
{
    internal async Task<JsonElement> GetManualExternalIdsAsync(int id, string type, CancellationToken ct)
    {
        if (type is not ("movie" or "tv") || id <= 0) throw new ArgumentException(nameof(id));
        if (!MatchingConfigured) return default;
        var path = FormattableString.Invariant($"{type}/{id}/external_ids?api_key={Uri.EscapeDataString(GetApiKeyOrThrow())}");
        var result = await GetJsonAsync<JsonElement>(path, ct, disableRetries: true).ConfigureAwait(false);
        if (Feedarr.Api.Services.Matching.TelevisionCandidates.Number(result, "id") != id)
            throw new InvalidDataException("tmdb_external_ids_identity_mismatch");
        return result;
    }
}
