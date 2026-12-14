using Feedarr.Api.Services.Posters;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Feedarr.Api.Data.Repositories;
using Feedarr.Api.Models.Settings;
using Feedarr.Api.Services.ExternalProviders;
using Feedarr.Api.Services;

namespace Feedarr.Api.Services.Tmdb;

public sealed partial class TmdbClient : IDisposable
{
    public sealed record SearchResult(int TmdbId, string Title, string? OriginalTitle, string? PosterPath, string MediaType, int? Year, string? OriginalLanguage, string? Overview = null);
    public sealed record DetailsResult(
        string? Title,
        string? Overview,
        string? Tagline,
        string? Genres,
        string? ReleaseDate,
        int? RuntimeMinutes,
        double? Rating,
        int? Votes,
        string? Directors,
        string? Writers,
        string? Cast,
        string? PosterPath = null)
    {
        internal Feedarr.Api.Services.Matching.CorroboratedVideoIds? ExternalIds { get; init; }
        internal string? OriginalTitle { get; init; }
    }

    private readonly Feedarr.Api.Services.Matching.ProviderResponseCache _matchingResponses = new();
    public void Dispose() => _matchingResponses.Dispose();

    private readonly HttpClient _http;
    private readonly SettingsRepository _settings;
    private readonly ProviderStatsService _stats;
    private readonly ActiveExternalProviderConfigResolver _activeConfigResolver;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public TmdbClient(
        HttpClient http,
        SettingsRepository settings,
        ProviderStatsService stats,
        ActiveExternalProviderConfigResolver activeConfigResolver)
    {
        _http = http;
        _settings = settings;
        _stats = stats;
        _activeConfigResolver = activeConfigResolver;

        _http.BaseAddress = new Uri("https://api.themoviedb.org/3/");
        _http.Timeout = TimeSpan.FromSeconds(20);
    }

    private string? TryGetApiKey()
    {
        var active = _activeConfigResolver.Resolve(ExternalProviderKeys.Tmdb);
        if (!active.Enabled) return null;
        if (!active.Auth.TryGetValue("apiKey", out var activeValue))
            return null;

        var activeKey = (activeValue ?? "").Trim();
        return string.IsNullOrWhiteSpace(activeKey) ? null : activeKey;
    }

    private string GetApiKeyOrThrow()
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException("TMDB api key missing or disabled (api/settings/external)");
        return key;
    }

    private string GetMediaInfoLanguage()
    {
        var ui = _settings.GetUi(new UiSettings());
        return UiLanguageCatalog.NormalizeMediaInfoLanguage(ui.MediaInfoLanguage);
    }

    private static string CleanQuery(string s)
    {
        s = (s ?? "").Trim();
        return s.Length > 200 ? s[..200] : s;
    }

    private async Task<T?> GetJsonAsync<T>(string relativeUrl, CancellationToken ct, bool disableRetries = false)
    {
        var recorded = false;
        var sw = Stopwatch.StartNew();

        try
        {
            using var request = disableRetries ? new HttpRequestMessage(HttpMethod.Get, relativeUrl) : null;
            if (request is not null) request.Options.Set(Feedarr.Api.Services.Resilience.TransientHttpRetryHandler.DisableRetries, true);
            using var resp = request is null
                ? await _http.GetAsync(relativeUrl, ct).ConfigureAwait(false)
                : await _http.SendAsync(request, ct).ConfigureAwait(false);
            var ok = resp.IsSuccessStatusCode;
            _stats.RecordTmdb(ok, sw.ElapsedMilliseconds);
            recorded = true;
            if (!ok) resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOpts, ct).ConfigureAwait(false);        }
        catch
        {
            if (!recorded)
                _stats.RecordTmdb(false, sw.ElapsedMilliseconds);
            throw;
        }
    }

    public async Task<bool> TestApiKeyAsync(CancellationToken ct)
    {
        var key = GetApiKeyOrThrow();
        var url = $"configuration?api_key={Uri.EscapeDataString(key)}";
        var recorded = false;
        var sw = Stopwatch.StartNew();

        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);            var ok = resp.IsSuccessStatusCode;
            _stats.RecordTmdb(ok, sw.ElapsedMilliseconds);
            recorded = true;
            return ok;
        }
        catch
        {
            if (!recorded)
                _stats.RecordTmdb(false, sw.ElapsedMilliseconds);
            throw;
        }
    }

    // --------- Search Movie ----------
    public async Task<(int tmdbId, string? posterPath)?> SearchMovieAsync(string title, int? year, CancellationToken ct, bool requirePoster = true)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        title = CleanQuery(title);
        if (string.IsNullOrWhiteSpace(title)) return null;

        var url = $"search/movie?api_key={Uri.EscapeDataString(key)}&query={Uri.EscapeDataString(title)}&include_adult=false";
        if (year is >= 1800 and <= 2100) url += $"&year={year.Value}";

        var r = await GetJsonAsync<SearchResponse>(url, ct).ConfigureAwait(false);
        // on prend le 1er qui a un poster (ou le 1er tout court si poster non requis)
        var best = requirePoster
            ? r?.Results?.FirstOrDefault(x => x.Id > 0 && !string.IsNullOrWhiteSpace(x.PosterPath))
            : r?.Results?.FirstOrDefault(x => x.Id > 0);
        if (best is not null) return (best.Id, best.PosterPath);

        // fallback : sans year (parfois year foire)
        if (year is not null)
        {
            var url2 = $"search/movie?api_key={Uri.EscapeDataString(key)}&query={Uri.EscapeDataString(title)}&include_adult=false";
            var r2 = await GetJsonAsync<SearchResponse>(url2, ct).ConfigureAwait(false);            var best2 = requirePoster
                ? r2?.Results?.FirstOrDefault(x => x.Id > 0 && !string.IsNullOrWhiteSpace(x.PosterPath))
                : r2?.Results?.FirstOrDefault(x => x.Id > 0);
            if (best2 is not null) return (best2.Id, best2.PosterPath);
        }

        return null;
    }

    public async Task<List<SearchResult>> SearchMovieListAsync(string title, int? year, CancellationToken ct, int limit = 10)
    {
        var results = new List<SearchResult>();
        var mediaInfoLanguage = GetMediaInfoLanguage();
        results.AddRange(await SearchMovieListWithLanguageAsync(title, year, null, ct, limit).ConfigureAwait(false));        results.AddRange(await SearchMovieListWithLanguageAsync(title, year, mediaInfoLanguage, ct, limit).ConfigureAwait(false));        return results;
    }

    // --------- Search TV ----------
    public async Task<(int tmdbId, string? posterPath)?> SearchTvAsync(string title, int? year, CancellationToken ct, bool requirePoster = true)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        title = CleanQuery(title);
        if (string.IsNullOrWhiteSpace(title)) return null;

        var url = $"search/tv?api_key={Uri.EscapeDataString(key)}&query={Uri.EscapeDataString(title)}&include_adult=false";
        if (year is >= 1800 and <= 2100) url += $"&first_air_date_year={year.Value}";

        var r = await GetJsonAsync<SearchResponse>(url, ct).ConfigureAwait(false);
        var best = requirePoster
            ? r?.Results?.FirstOrDefault(x => x.Id > 0 && !string.IsNullOrWhiteSpace(x.PosterPath))
            : r?.Results?.FirstOrDefault(x => x.Id > 0);
        if (best is not null) return (best.Id, best.PosterPath);

        // fallback : sans year
        if (year is not null)
        {
            var url2 = $"search/tv?api_key={Uri.EscapeDataString(key)}&query={Uri.EscapeDataString(title)}&include_adult=false";
            var r2 = await GetJsonAsync<SearchResponse>(url2, ct).ConfigureAwait(false);            var best2 = requirePoster
                ? r2?.Results?.FirstOrDefault(x => x.Id > 0 && !string.IsNullOrWhiteSpace(x.PosterPath))
                : r2?.Results?.FirstOrDefault(x => x.Id > 0);
            if (best2 is not null) return (best2.Id, best2.PosterPath);
        }

        return null;
    }

    public async Task<List<SearchResult>> SearchTvListAsync(string title, int? year, CancellationToken ct, int limit = 10)
    {
        var results = new List<SearchResult>();
        var mediaInfoLanguage = GetMediaInfoLanguage();
        results.AddRange(await SearchTvListWithLanguageAsync(title, year, null, ct, limit).ConfigureAwait(false));        results.AddRange(await SearchTvListWithLanguageAsync(title, year, mediaInfoLanguage, ct, limit).ConfigureAwait(false));        return results;
    }

    // --------- Download poster ----------
    public async Task<byte[]?> DownloadPosterW500Async(string posterPath, CancellationToken ct)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (string.IsNullOrWhiteSpace(posterPath)) return null;

        var url = $"https://image.tmdb.org/t/p/w500{posterPath}";
        var recorded = false;
        var sw = Stopwatch.StartNew();

        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);            var ok = resp.IsSuccessStatusCode;
            _stats.RecordTmdb(ok, sw.ElapsedMilliseconds);
            recorded = true;
            if (!ok) resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);        }
        catch
        {
            if (!recorded)
                _stats.RecordTmdb(false, sw.ElapsedMilliseconds);
            throw;
        }
    }

    /// <summary>
    /// Picks a poster path with language priority based on UI media-info settings,
    /// then common fallbacks, then language-agnostic posters.
    /// </summary>
    internal sealed record PreferredPoster(string? Path, string? Language,
        VideoPosterOutcome Outcome = VideoPosterOutcome.Available);
    internal string PreferredPosterLanguage => UiLanguageCatalog.GetMediaInfoIso639_1(GetMediaInfoLanguage());

    public async Task<string?> GetPreferredPosterPathAsync(int tmdbId, string mediaType, CancellationToken ct, bool verifyIdentity = false)
        => (await GetPreferredPosterAsync(tmdbId, mediaType, ct, verifyIdentity).ConfigureAwait(false)).Path;

    internal async Task<PreferredPoster> GetPreferredPosterAsync(int tmdbId, string mediaType, CancellationToken ct,
        bool verifyIdentity = true, bool forceRefresh = false)
    {
        if (forceRefresh) return await GetPreferredPosterCoreAsync(tmdbId, mediaType, ct, verifyIdentity).ConfigureAwait(false);
        var credential = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(TryGetApiKey() ?? "")));
        return await _matchingResponses.GetAsync($"preferred-image:{credential}:{mediaType}:{tmdbId}:{PreferredPosterLanguage}:{verifyIdentity}",
            async token => (PreferredPoster?)await GetPreferredPosterCoreAsync(tmdbId, mediaType, token, verifyIdentity).ConfigureAwait(false), value => value.Path is not null, ct).ConfigureAwait(false) ?? new(null, null, VideoPosterOutcome.InvalidResponse);
    }

    private async Task<PreferredPoster> GetPreferredPosterCoreAsync(int tmdbId, string mediaType, CancellationToken ct, bool verifyIdentity = false)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key) || tmdbId <= 0)
            return new(null, null, VideoPosterOutcome.NotApplicable);

        var kind = mediaType == "series" ? "tv" : "movie";
        var posterLanguagePriority = UiLanguageCatalog.BuildPosterLanguagePriority(GetMediaInfoLanguage());
        var includeImageLanguage = string.Join(",", posterLanguagePriority);
        var url = $"{kind}/{tmdbId}/images?api_key={Uri.EscapeDataString(key)}&include_image_language={Uri.EscapeDataString(includeImageLanguage)}";
        var data = await GetJsonAsync<ImagesResponse>(url, ct).ConfigureAwait(false);
        if (verifyIdentity && (data is null || !MatchesResponseIdentity(data.Id, tmdbId))) throw new InvalidDataException("tmdb_images_identity_mismatch");
        var posters = data?.Posters?
            .Where(x => x is not null && !string.IsNullOrWhiteSpace(x.FilePath))
            .OrderByDescending(x => x.VoteCount)
            .ThenByDescending(x => x.VoteAverage)
            .ThenByDescending(x => x.Width * x.Height)
            .ToList();
        if (posters is null || posters.Count == 0)
            return new(null, null, data?.Posters?.Count == 0
                ? VideoPosterOutcome.Absent
                : VideoPosterOutcome.InvalidResponse);

        static bool IsLang(ImageItem item, string lang)
            => string.Equals((item.Iso639_1 ?? "").Trim(), lang, StringComparison.OrdinalIgnoreCase);

        static bool IsNoLang(ImageItem item)
            => string.IsNullOrWhiteSpace(item.Iso639_1) || string.Equals(item.Iso639_1, "null", StringComparison.OrdinalIgnoreCase);

        foreach (var language in posterLanguagePriority)
        {
            if (string.Equals(language, "null", StringComparison.OrdinalIgnoreCase))
                continue;

            var match = posters.FirstOrDefault(x => IsLang(x, language));
            if (!string.IsNullOrWhiteSpace(match?.FilePath))
                return new(match.FilePath, match.Iso639_1);
        }

        var noLang = posters.FirstOrDefault(IsNoLang);
        if (!string.IsNullOrWhiteSpace(noLang?.FilePath)) return new(noLang.FilePath, "null");

        return new(posters.FirstOrDefault()?.FilePath, posters.FirstOrDefault()?.Iso639_1);
    }

    // --------- Backdrops (banner) ----------
    public async Task<string?> GetBackdropPathAsync(int tmdbId, string mediaType, CancellationToken ct)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (tmdbId <= 0) return null;

        var kind = mediaType == "series" ? "tv" : "movie";
        var includeImageLanguage = string.Join(",", UiLanguageCatalog.BuildPosterLanguagePriority(GetMediaInfoLanguage()));
        var url = $"{kind}/{tmdbId}/images?api_key={Uri.EscapeDataString(key)}&include_image_language={Uri.EscapeDataString(includeImageLanguage)}";
        var data = await GetJsonAsync<ImagesResponse>(url, ct).ConfigureAwait(false);        var path = data?.Backdrops?.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x.FilePath))?.FilePath;
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    public async Task<byte[]?> DownloadBackdropW780Async(string backdropPath, CancellationToken ct)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (string.IsNullOrWhiteSpace(backdropPath)) return null;

        var url = $"https://image.tmdb.org/t/p/w780{backdropPath}";
        var recorded = false;
        var sw = Stopwatch.StartNew();

        try
        {
            using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);            var ok = resp.IsSuccessStatusCode;
            _stats.RecordTmdb(ok, sw.ElapsedMilliseconds);
            recorded = true;
            if (!ok) resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);        }
        catch
        {
            if (!recorded)
                _stats.RecordTmdb(false, sw.ElapsedMilliseconds);
            throw;
        }
    }

    // --------- External IDs (TV) ----------
    public async Task<int?> GetTvdbIdAsync(int tmdbId, CancellationToken ct)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (tmdbId <= 0) return null;

        var url = $"tv/{tmdbId}/external_ids?api_key={Uri.EscapeDataString(key)}";
        try
        {
            var r = await GetJsonAsync<ExternalIdsResponse>(url, ct).ConfigureAwait(false);            return r?.TvdbId > 0 ? r.TvdbId : null;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<int?> GetTvTmdbIdByTvdbIdAsync(int tvdbId, CancellationToken ct)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (tvdbId <= 0) return null;

        var url = $"find/{tvdbId}?api_key={Uri.EscapeDataString(key)}&external_source=tvdb_id";
        try
        {
            var r = await GetJsonAsync<FindResponse>(url, ct).ConfigureAwait(false);            var tmdbId = r?.TvResults?.FirstOrDefault(x => x.Id > 0)?.Id;
            return tmdbId > 0 ? tmdbId : null;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    // --------- Details (Overview/Genres/etc) ----------
    public Task<DetailsResult?> GetMovieDetailsAsync(int tmdbId, CancellationToken ct)
        => GetMovieDetailsCoreAsync(tmdbId, ct, false);

    internal Task<DetailsResult?> GetMoviePublicationDetailsAsync(int tmdbId, CancellationToken ct, bool forceRefresh = false)
        => GetPublicationDetailsAsync(tmdbId, "movie", ct, forceRefresh);

    private async Task<DetailsResult?> GetMovieDetailsCoreAsync(int tmdbId, CancellationToken ct, bool verifyIdentity, Action? identityVerified = null)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (tmdbId <= 0) return null;

        var mediaInfoLanguage = GetMediaInfoLanguage();
        var url = $"movie/{tmdbId}?api_key={Uri.EscapeDataString(key)}&language={Uri.EscapeDataString(mediaInfoLanguage)}";
        MovieDetailsResponse? r;
        try
        {
            r = await GetJsonAsync<MovieDetailsResponse>(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
        if (r is null) return null;
        if (verifyIdentity && (!MatchesResponseIdentity(r.Id, tmdbId) ||
            (r.MediaType is { } media && (media.ValueKind != JsonValueKind.String || media.GetString() != "movie"))))
            throw new InvalidDataException("tmdb_details_identity_mismatch");
        if (verifyIdentity && !string.IsNullOrWhiteSpace(r.Title)) identityVerified?.Invoke();
        var credits = await GetMovieCreditsAsync(tmdbId, mediaInfoLanguage, ct, verifyIdentity).ConfigureAwait(false);
        if (verifyIdentity && credits is null) throw new InvalidDataException("tmdb_credits_unavailable");
        return new DetailsResult(
            r.Title?.Trim(),
            r.Overview?.Trim(),
            r.Tagline?.Trim(),
            JoinGenres(r.Genres),
            r.ReleaseDate?.Trim(),
            r.Runtime > 0 ? r.Runtime : null,
            r.VoteAverage > 0 ? r.VoteAverage : null,
            r.VoteCount > 0 ? r.VoteCount : null,
            credits?.Directors,
            credits?.Writers,
            credits?.Cast,
            r.PosterPath
        ) { ExternalIds = verifyIdentity ? Feedarr.Api.Services.Matching.CorroboratedVideoIds.From(r.ImdbId, null) : null, OriginalTitle = r.OriginalTitle };
    }

    public Task<DetailsResult?> GetTvDetailsAsync(int tmdbId, CancellationToken ct)
        => GetTvDetailsCoreAsync(tmdbId, ct, false);

    internal Task<DetailsResult?> GetTvPublicationDetailsAsync(int tmdbId, CancellationToken ct, bool forceRefresh = false)
        => GetPublicationDetailsAsync(tmdbId, "tv", ct, forceRefresh);

    // Report existence/type before credits: a later metadata failure must never
    // send an authoritative RSS identity back through textual selection.
    internal Task<DetailsResult?> GetRssPublicationDetailsAsync(int id, string type, CancellationToken ct, Action identityVerified)
        => type == "tv" ? GetTvDetailsCoreAsync(id, ct, true, identityVerified) : GetMovieDetailsCoreAsync(id, ct, true, identityVerified);

    private Task<DetailsResult?> GetPublicationDetailsAsync(int id, string type, CancellationToken ct, bool forceRefresh)
    {
        Task<DetailsResult?> Fetch(CancellationToken token) => type == "tv"
            ? GetTvDetailsCoreAsync(id, token, true, allowEvidenceReuse: !forceRefresh) : GetMovieDetailsCoreAsync(id, token, true);
        if (forceRefresh) return Fetch(ct);
        var credential = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(GetApiKeyOrThrow())));
        // Localized details + credits have already passed their identity checks. Never
        // substitute the unlocalized/incomplete TV search evidence for this snapshot.
        return _matchingResponses.GetAsync($"publication:{credential}:{type}:{id}:{GetMediaInfoLanguage()}", Fetch, details => !string.IsNullOrWhiteSpace(details.Title), ct);
    }

    private async Task<DetailsResult?> GetTvDetailsCoreAsync(int tmdbId, CancellationToken ct, bool verifyIdentity, Action? identityVerified = null, bool allowEvidenceReuse = false)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (tmdbId <= 0) return null;

        var mediaInfoLanguage = GetMediaInfoLanguage();
        var url = $"tv/{tmdbId}?api_key={Uri.EscapeDataString(key)}&language={Uri.EscapeDataString(mediaInfoLanguage)}";
        TvDetailsResponse? r;
        try
        {
            var evidence = allowEvidenceReuse ? PublicationTvEvidence(tmdbId) : null;
            r = evidence ?? await GetJsonAsync<TvDetailsResponse>(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
        if (r is null) return null;
        if (verifyIdentity && (!MatchesResponseIdentity(r.Id, tmdbId) ||
            (r.MediaType is { } media && (media.ValueKind != JsonValueKind.String || media.GetString() != "tv"))))
            throw new InvalidDataException("tmdb_details_identity_mismatch");
        if (verifyIdentity && !string.IsNullOrWhiteSpace(r.Name)) identityVerified?.Invoke();
        var credits = await GetTvCreditsAsync(tmdbId, mediaInfoLanguage, ct, verifyIdentity).ConfigureAwait(false);
        if (verifyIdentity && credits is null) throw new InvalidDataException("tmdb_credits_unavailable");
        var runtime = r.EpisodeRunTime?.FirstOrDefault(x => x > 0);
        return new DetailsResult(
            r.Name?.Trim(),
            r.Overview?.Trim(),
            r.Tagline?.Trim(),
            JoinGenres(r.Genres),
            r.FirstAirDate?.Trim(),
            runtime > 0 ? runtime : null,
            r.VoteAverage > 0 ? r.VoteAverage : null,
            r.VoteCount > 0 ? r.VoteCount : null,
            credits?.Directors,
            credits?.Writers,
            credits?.Cast,
            r.PosterPath
        ) { ExternalIds = verifyIdentity ? Feedarr.Api.Services.Matching.CorroboratedVideoIds.FromExternal(r.ExternalIds, tmdb: true) : null };
    }

    // DTOs TMDB (snake_case)
    private sealed class SearchResponse
    {
        // JsonElement avoids changing historical deserialization/error behavior for malformed metadata.
        [JsonPropertyName("page")] public JsonElement? Page { get; set; }
        [JsonPropertyName("total_pages")] public JsonElement? TotalPages { get; set; }
        [JsonPropertyName("total_results")] public JsonElement? TotalResults { get; set; }

        [JsonPropertyName("results")]
        public List<SearchItem>? Results { get; set; }
    }

    private sealed class SearchItem
    {
        [JsonPropertyName("overview")]
        public string? Overview { get; set; }
        [JsonPropertyName("media_type")]
        public JsonElement? MediaType { get; set; }
        [JsonPropertyName("id")]
        public int Id { get; set; }

        [JsonPropertyName("poster_path")]
        public string? PosterPath { get; set; }

        [JsonPropertyName("title")]
        public string? Title { get; set; } // movie

        [JsonPropertyName("original_title")]
        public string? OriginalTitle { get; set; } // movie

        [JsonPropertyName("name")]
        public string? Name { get; set; } // tv

        [JsonPropertyName("original_name")]
        public string? OriginalName { get; set; } // tv

        [JsonPropertyName("original_language")]
        public string? OriginalLanguage { get; set; }

        [JsonPropertyName("release_date")]
        public string? ReleaseDate { get; set; }

        [JsonPropertyName("first_air_date")]
        public string? FirstAirDate { get; set; }
    }

    private sealed class ExternalIdsResponse
    {
        [JsonPropertyName("tvdb_id")]
        public int? TvdbId { get; set; }
    }

    private sealed class FindResponse
    {
        [JsonPropertyName("tv_results")]
        public List<FindItem>? TvResults { get; set; }
    }

    private sealed class FindItem
    {
        [JsonPropertyName("id")]
        public int Id { get; set; }
    }

    private sealed class ImagesResponse
    {
        [JsonPropertyName("id")] public JsonElement? Id { get; set; }
        [JsonPropertyName("backdrops")]
        public List<ImageItem>? Backdrops { get; set; }

        [JsonPropertyName("posters")]
        public List<ImageItem>? Posters { get; set; }
    }

    private sealed class ImageItem
    {
        [JsonPropertyName("file_path")]
        public string? FilePath { get; set; }

        [JsonPropertyName("iso_639_1")]
        public string? Iso639_1 { get; set; }

        [JsonPropertyName("vote_average")]
        public double VoteAverage { get; set; }

        [JsonPropertyName("vote_count")]
        public int VoteCount { get; set; }

        [JsonPropertyName("width")]
        public int Width { get; set; }

        [JsonPropertyName("height")]
        public int Height { get; set; }
    }

    private sealed class MovieDetailsResponse
    {
        [JsonPropertyName("original_title")] public string? OriginalTitle { get; set; }
        [JsonPropertyName("imdb_id")] public string? ImdbId { get; set; }
        [JsonPropertyName("poster_path")] public string? PosterPath { get; set; }
        [JsonPropertyName("id")] public JsonElement? Id { get; set; }
        [JsonPropertyName("media_type")] public JsonElement? MediaType { get; set; }
        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("overview")]
        public string? Overview { get; set; }

        [JsonPropertyName("tagline")]
        public string? Tagline { get; set; }

        [JsonPropertyName("release_date")]
        public string? ReleaseDate { get; set; }

        [JsonPropertyName("runtime")]
        public int Runtime { get; set; }

        [JsonPropertyName("vote_average")]
        public double VoteAverage { get; set; }

        [JsonPropertyName("vote_count")]
        public int VoteCount { get; set; }

        [JsonPropertyName("genres")]
        public List<GenreItem>? Genres { get; set; }
    }

    private sealed class TvDetailsResponse
    {
        [JsonPropertyName("external_ids")] public JsonElement ExternalIds { get; set; }
        [JsonPropertyName("poster_path")] public string? PosterPath { get; set; }
        [JsonPropertyName("media_type")]
        public JsonElement? MediaType { get; set; }
        [JsonPropertyName("id")] public JsonElement? Id { get; set; }
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("overview")]
        public string? Overview { get; set; }

        [JsonPropertyName("tagline")]
        public string? Tagline { get; set; }

        [JsonPropertyName("first_air_date")]
        public string? FirstAirDate { get; set; }

        [JsonPropertyName("episode_run_time")]
        public List<int>? EpisodeRunTime { get; set; }

        [JsonPropertyName("vote_average")]
        public double VoteAverage { get; set; }

        [JsonPropertyName("vote_count")]
        public int VoteCount { get; set; }

        [JsonPropertyName("genres")]
        public List<GenreItem>? Genres { get; set; }
    }

    private sealed class GenreItem
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }
    }

    private sealed record CreditsResult(string? Directors, string? Writers, string? Cast);

    private sealed class CreditsResponse
    {
        [JsonPropertyName("id")] public JsonElement? Id { get; set; }
        [JsonPropertyName("cast")]
        public List<CastItem>? Cast { get; set; }

        [JsonPropertyName("crew")]
        public List<CrewItem>? Crew { get; set; }
    }

    private sealed class CastItem
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("order")]
        public int Order { get; set; }
    }

    private sealed class CrewItem
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("job")]
        public string? Job { get; set; }
    }

    private static bool MatchesResponseIdentity(JsonElement? element, int expected)
        => element is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var id) && id == expected;

    private static int? ExtractYear(string? date)
    {
        if (string.IsNullOrWhiteSpace(date)) return null;
        if (date.Length < 4) return null;
        return int.TryParse(date.AsSpan(0, 4), out var y) ? y : null;
    }

    private static string? JoinGenres(List<GenreItem>? items)
    {
        if (items is null || items.Count == 0) return null;
        var names = items
            .Select(x => x.Name?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToList();
        return names.Count == 0 ? null : string.Join(", ", names);
    }

    private async Task<CreditsResult?> GetMovieCreditsAsync(int tmdbId, string mediaInfoLanguage, CancellationToken ct, bool verifyIdentity = false)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (tmdbId <= 0) return null;

        var url = $"movie/{tmdbId}/credits?api_key={Uri.EscapeDataString(key)}&language={Uri.EscapeDataString(mediaInfoLanguage)}";
        CreditsResponse? r;
        try
        {
            r = await GetJsonAsync<CreditsResponse>(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
        if (r is null) return null;
        if (verifyIdentity && !MatchesResponseIdentity(r.Id, tmdbId)) throw new InvalidDataException("tmdb_credits_identity_mismatch");

        var directors = r.Crew?
            .Where(x => string.Equals(x.Job, "Director", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Name?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .Take(3)
            .ToList();

        var writers = r.Crew?
            .Where(x => string.Equals(x.Job, "Writer", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(x.Job, "Screenplay", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Name?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .Take(3)
            .ToList();

        var cast = r.Cast?
            .OrderBy(x => x.Order)
            .Select(x => x.Name?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .Take(4)
            .ToList();

        return new CreditsResult(
            directors is null || directors.Count == 0 ? null : string.Join(", ", directors),
            writers is null || writers.Count == 0 ? null : string.Join(", ", writers),
            cast is null || cast.Count == 0 ? null : string.Join(", ", cast)
        );
    }

    private async Task<CreditsResult?> GetTvCreditsAsync(int tmdbId, string mediaInfoLanguage, CancellationToken ct, bool verifyIdentity = false)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (tmdbId <= 0) return null;

        var url = $"tv/{tmdbId}/credits?api_key={Uri.EscapeDataString(key)}&language={Uri.EscapeDataString(mediaInfoLanguage)}";
        CreditsResponse? r;
        try
        {
            r = await GetJsonAsync<CreditsResponse>(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
        if (r is null) return null;

        if (verifyIdentity && !MatchesResponseIdentity(r.Id, tmdbId)) throw new InvalidDataException("tmdb_credits_identity_mismatch");

        var directors = r.Crew?
            .Where(x => string.Equals(x.Job, "Creator", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(x.Job, "Executive Producer", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Name?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .Take(3)
            .ToList();

        var writers = r.Crew?
            .Where(x => string.Equals(x.Job, "Writer", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.Name?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .Take(3)
            .ToList();

        var cast = r.Cast?
            .OrderBy(x => x.Order)
            .Select(x => x.Name?.Trim())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .Take(4)
            .ToList();

        return new CreditsResult(
            directors is null || directors.Count == 0 ? null : string.Join(", ", directors),
            writers is null || writers.Count == 0 ? null : string.Join(", ", writers),
            cast is null || cast.Count == 0 ? null : string.Join(", ", cast)
        );
    }

    private async Task<List<SearchResult>> SearchMovieListWithLanguageAsync(
        string title,
        int? year,
        string? language,
        CancellationToken ct,
        int limit)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return new List<SearchResult>();
        title = CleanQuery(title);
        if (string.IsNullOrWhiteSpace(title)) return new List<SearchResult>();

        var url = $"search/movie?api_key={Uri.EscapeDataString(key)}&query={Uri.EscapeDataString(title)}&include_adult=false";
        if (!string.IsNullOrWhiteSpace(language))
            url += $"&language={Uri.EscapeDataString(language)}";
        if (year is >= 1800 and <= 2100) url += $"&year={year.Value}";

        var r = await GetJsonAsync<SearchResponse>(url, ct).ConfigureAwait(false);
        if (r?.Results is null) return new List<SearchResult>();

        return r.Results
            .Where(x => x.Id > 0)
            .Select(x => new SearchResult(
                x.Id,
                (x.Title ?? x.Name ?? "").Trim(),
                (x.OriginalTitle ?? x.OriginalName ?? "").Trim(),
                x.PosterPath,
                "movie",
                ExtractYear(x.ReleaseDate),
                x.OriginalLanguage
            ))
            .Where(x => !string.IsNullOrWhiteSpace(x.Title))
            .Take(Math.Clamp(limit <= 0 ? 10 : limit, 1, 50))
            .ToList();
    }

    private async Task<List<SearchResult>> SearchTvListWithLanguageAsync(
        string title,
        int? year,
        string? language,
        CancellationToken ct,
        int limit)
    {
        var key = TryGetApiKey();
        if (string.IsNullOrWhiteSpace(key)) return new List<SearchResult>();
        title = CleanQuery(title);
        if (string.IsNullOrWhiteSpace(title)) return new List<SearchResult>();

        var url = $"search/tv?api_key={Uri.EscapeDataString(key)}&query={Uri.EscapeDataString(title)}&include_adult=false";
        if (!string.IsNullOrWhiteSpace(language))
            url += $"&language={Uri.EscapeDataString(language)}";
        if (year is >= 1800 and <= 2100) url += $"&first_air_date_year={year.Value}";

        var r = await GetJsonAsync<SearchResponse>(url, ct).ConfigureAwait(false);
        if (r?.Results is null) return new List<SearchResult>();

        return r.Results
            .Where(x => x.Id > 0)
            .Select(x => new SearchResult(
                x.Id,
                (x.Name ?? x.Title ?? "").Trim(),
                (x.OriginalName ?? x.OriginalTitle ?? "").Trim(),
                x.PosterPath,
                "series",
                ExtractYear(x.FirstAirDate),
                x.OriginalLanguage
            ))
            .Where(x => !string.IsNullOrWhiteSpace(x.Title))
            .Take(Math.Clamp(limit <= 0 ? 10 : limit, 1, 50))
            .ToList();
    }
}
