using System.Net;
using System.Globalization;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    private async Task<V3PosterMaterial?> MaterializeIsolatedV3Async(SearchIdentity identity, SelectedArtwork? selected,
        AttemptBudget budget, CancellationToken ct, bool allowFanart = true, CorroboratedVideoIds? verifiedLinks = null)
    {
        var diagnostics = MatchingAttemptDiagnostics.Current;
        if (identity.Provider == "tmdb")
        {
            var id = int.Parse(identity.Id, CultureInfo.InvariantCulture);
            var details = await budget.Artwork(() => RunTmdbAsync(t => identity.MediaType == SearchMediaType.Series
                ? _tmdb.GetTvPublicationDetailsAsync(id, t) : _tmdb.GetMoviePublicationDetailsAsync(id, t), ct)).ConfigureAwait(false);
            if (details is null)
            {
                diagnostics?.Response("tmdb", "artwork-record-unavailable");
                return null;
            }
            var poster = details.PosterPath;
            if (string.IsNullOrWhiteSpace(poster))
            {
                try
                {
                    var preferred = await budget.Artwork(() => RunTmdbAsync(t => _tmdb.GetPreferredPosterAsync(id,
                        identity.MediaType == SearchMediaType.Series ? "series" : "movie", t, verifyIdentity: true), ct)).ConfigureAwait(false);
                    diagnostics?.Response("tmdb", "artwork-" + preferred.Outcome.Code());
                    poster = preferred.Path;
                }
                catch (HttpRequestException e) { ReportHttp("tmdb", e); }
            }
            selected = new(identity, poster, details);
        }
        else if (identity.Provider == "tvmaze")
        {
            var raw = await budget.Artwork(() => RunTvMazeAsync(t => _tvmaze.GetMatchingEvidenceAsync($"shows/{identity.Id}", t), ct)).ConfigureAwait(false);
            if (raw is not { } show ||
                TelevisionCandidates.Number(show, "id")?.ToString(CultureInfo.InvariantCulture) != identity.Id ||
                TelevisionCandidates.Text(show, "name") is not { Length: > 0 } name) return null;
            show.TryGetProperty("image", out var image);
            show.TryGetProperty("externals", out var external);
            selected = new(identity, TelevisionCandidates.Text(image, "original") ?? TelevisionCandidates.Text(image, "medium"),
                ReadTvMazePublicationDetails(show, name) with { ExternalIds = CorroboratedVideoIds.FromExternal(external, tmdb: false) });
        }

        if (selected is null || selected.Identity != identity) return null;
        HttpRequestException? accessDenied = null;
        var path = selected.Path;
        if (string.IsNullOrWhiteSpace(path) && identity.Provider == "musicbrainz")
            path = await budget.Artwork(() => RunOthersAsync(t => _musicBrainz.GetMatchingCoverAsync(identity.Id, t), ct)).ConfigureAwait(false);
        async Task<V3PosterMaterial?> FanartFallback()
        {
            if (!allowFanart || !_fanart.PosterLookupConfigured)
            {
                diagnostics?.Response("fanart", "artwork-provider-not-applicable");
                return null;
            }
            var television = identity.MediaType == SearchMediaType.Series;
            var links = (verifiedLinks ?? CorroboratedVideoIds.Empty).Merge(selected.Details.ExternalIds);
            var fanartId = television && links is { Conflict: false, Tvdb: > 0 } ? links.Tvdb :
                identity is { Provider: "tmdb", MediaType: SearchMediaType.Movie } ? int.Parse(identity.Id, CultureInfo.InvariantCulture) : (int?)null;
            if (fanartId is not > 0 || links.Conflict)
            {
                diagnostics?.Response("fanart", "artwork-identity-unavailable");
                return null;
            }
            budget.ArtworkLimit = Math.Max(budget.ArtworkLimit, budget.ArtworkReads + 2);
            var fallback = await budget.Artwork(() => RunFanartAsync(t =>
                _fanart.LookupPosterAsync(fanartId.Value, television, t), ct)).ConfigureAwait(false);
            diagnostics?.Response("fanart", "artwork-" + fallback.Outcome.Code());
            if (string.IsNullOrWhiteSpace(fallback.Path)) return null;
            var fanart = await Download("fanart", () => RunFanartAsync(t => _fanart.DownloadAsync(fallback.Path, t), ct), validate: true).ConfigureAwait(false);
            return fanart is { Length: > 0 } ? new(identity, selected.Details with { ExternalIds = links },
                fallback.Path, fanart, FanartId: fanartId) : null;
        }
        if (string.IsNullOrWhiteSpace(path))
        {
            diagnostics?.Response(identity.Provider, "artwork-path-unavailable");
            return await FanartFallback().ConfigureAwait(false);
        }

        var bytes = await Download(identity.Provider, () => identity.Provider switch
        {
            "tmdb" => RunTmdbAsync(t => _tmdb.DownloadPosterW500Async(path, t), ct),
            "tvmaze" => RunTvMazeAsync(t => _tvmaze.DownloadImageAsync(path, t), ct),
            "igdb" => RunIgdbAsync(t => _igdb.DownloadCoverAsync(path, t), ct),
            "rawg" => RunOthersAsync(t => _rawg.DownloadCoverAsync(path, t), ct),
            "jikan" => RunOthersAsync(t => _jikan.DownloadImageAsync(path, t), ct),
            "theaudiodb" => RunOthersAsync(t => _theAudioDb.DownloadImageAsync(path, t), ct),
            "musicbrainz" => RunOthersAsync(t => _musicBrainz.DownloadImageAsync(path, t), ct),
            "googlebooks" => RunOthersAsync(t => _googleBooks.DownloadImageAsync(path, t), ct),
            "openlibrary" => RunOthersAsync(t => _openLibrary.DownloadImageAsync(path, t), ct),
            "comicvine" => RunOthersAsync(t => _comicVine.DownloadImageAsync(path, t), ct),
            _ => Task.FromResult<byte[]?>(null)
        }, validate: allowFanart && _fanart.PosterLookupConfigured &&
            identity.Provider is "tmdb" or "tvmaze").ConfigureAwait(false);
        if (bytes is { Length: > 0 })
            return new(identity, selected.Details, path, bytes, selected.Anime, GameArtworkOwner: selected.GameArtworkOwner);
        var fallback = await FanartFallback().ConfigureAwait(false);
        if (fallback is null && accessDenied is not null) throw accessDenied;
        return fallback;

        void ReportHttp(string provider, HttpRequestException error) =>
            diagnostics?.Response(provider, error.StatusCode is { } status ? $"artwork-http-{(int)status}" : "artwork-transport-error");

        async Task<byte[]?> Download(string provider, Func<Task<byte[]?>> fetch, bool validate)
        {
            byte[]? downloaded;
            try { downloaded = await budget.Artwork(fetch).ConfigureAwait(false); }
            catch (HttpRequestException e)
            {
                ReportHttp(provider, e);
                if (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                    accessDenied = e;
                return null;
            }
            if (downloaded is not { Length: > 0 })
            {
                diagnostics?.Response(provider, "artwork-download-empty");
                return null;
            }
            if (validate)
            {
                try
                {
                    if (PosterImageWriter.Validate(downloaded, ct) is not
                        (SkiaSharp.SKEncodedImageFormat.Jpeg or SkiaSharp.SKEncodedImageFormat.Png or SkiaSharp.SKEncodedImageFormat.Webp))
                        throw new InvalidDataException("Unsupported poster format.");
                }
                catch (InvalidDataException)
                {
                    diagnostics?.Response(provider, "artwork-format-rejected");
                    return null;
                }
            }
            return downloaded;
        }
    }

    private static SelectedArtwork ReadAnimeArtwork(JikanObservation selected)
    {
        var raw = selected.Details;
        string? image = null;
        if (raw.TryGetProperty("images", out var images) && images.ValueKind == System.Text.Json.JsonValueKind.Object)
            foreach (var format in new[] { "jpg", "webp" })
                if (image is null && images.TryGetProperty(format, out var paths)) image = JikanCandidateAdapter.Text(paths, "large_image_url") ?? JikanCandidateAdapter.Text(paths, "image_url");
        var englishTitle = JikanCandidateAdapter.ProviderTitle(raw, "English", "title_english");
        var title = string.IsNullOrWhiteSpace(englishTitle) ? JikanCandidateAdapter.ProviderTitle(raw, "Default", "title") : englishTitle;
        var genres = raw.TryGetProperty("genres", out var genreList) && genreList.ValueKind == System.Text.Json.JsonValueKind.Array
            ? string.Join(", ", genreList.EnumerateArray().Select(g => JikanCandidateAdapter.Text(g, "name")).Where(g => !string.IsNullOrWhiteSpace(g))) : null;
        var date = raw.TryGetProperty("aired", out var aired) ? JikanCandidateAdapter.Text(aired, "from") : null;
        var details = new TmdbClient.DetailsResult(title, JikanCandidateAdapter.Text(raw, "synopsis"), null, genres,
            date, null, raw.TryGetProperty("score", out var score) && score.ValueKind == System.Text.Json.JsonValueKind.Number && score.TryGetDouble(out var rating) && rating > 0 ? rating : null,
            null, null, null, null);
        return new(selected.Candidate.Identity, image, details, selected.Candidate.Anime);
    }
}
