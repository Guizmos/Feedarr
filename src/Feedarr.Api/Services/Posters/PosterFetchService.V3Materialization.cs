using System.Globalization;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

public sealed partial class PosterFetchService
{
    private async Task<V3PosterMaterial?> MaterializeIsolatedV3Async(SearchIdentity identity, SelectedArtwork? selected,
        AttemptBudget budget, CancellationToken ct)
    {
        if (identity.Provider == "tmdb")
        {
            var id = int.Parse(identity.Id, CultureInfo.InvariantCulture);
            var details = await budget.Artwork(() => RunTmdbAsync(t => identity.MediaType == SearchMediaType.Series
                ? _tmdb.GetTvPublicationDetailsAsync(id, t) : _tmdb.GetMoviePublicationDetailsAsync(id, t), ct)).ConfigureAwait(false);
            if (details is null) return null;
            var poster = details.PosterPath;
            if (string.IsNullOrWhiteSpace(poster))
            {
                var preferred = await budget.Artwork(() => RunTmdbAsync(t => _tmdb.GetPreferredPosterAsync(id,
                    identity.MediaType == SearchMediaType.Series ? "series" : "movie", t, verifyIdentity: true), ct)).ConfigureAwait(false);
                poster = preferred.Path;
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
        var path = selected.Path;
        if (string.IsNullOrWhiteSpace(path) && identity.Provider == "musicbrainz")
            path = await budget.Artwork(() => RunOthersAsync(t => _musicBrainz.GetMatchingCoverAsync(identity.Id, t), ct)).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(path)) return null;

        var bytes = await budget.Artwork(() => identity.Provider switch
        {
            "tmdb" => RunTmdbAsync(t => _tmdb.DownloadPosterW500Async(path, t), ct),
            "tvmaze" => RunTvMazeAsync(t => _tvmaze.DownloadImageAsync(path, t), ct),
            "igdb" => RunIgdbAsync(t => _igdb.DownloadCoverAsync(path, t), ct),
            "jikan" => RunOthersAsync(t => _jikan.DownloadImageAsync(path, t), ct),
            "theaudiodb" => RunOthersAsync(t => _theAudioDb.DownloadImageAsync(path, t), ct),
            "musicbrainz" => RunOthersAsync(t => _musicBrainz.DownloadImageAsync(path, t), ct),
            "googlebooks" => RunOthersAsync(t => _googleBooks.DownloadImageAsync(path, t), ct),
            "openlibrary" => RunOthersAsync(t => _openLibrary.DownloadImageAsync(path, t), ct),
            "comicvine" => RunOthersAsync(t => _comicVine.DownloadImageAsync(path, t), ct),
            _ => Task.FromResult<byte[]?>(null)
        }).ConfigureAwait(false);
        return bytes is { Length: > 0 } ? new(identity, selected.Details, path, bytes, selected.Anime) : null;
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
