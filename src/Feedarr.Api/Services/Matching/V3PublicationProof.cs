using System.Security.Cryptography;
using System.Text.Json;
using Feedarr.Api.Models;

namespace Feedarr.Api.Services.Matching;

// Bump when admission or interpretation changes affect transferable decisions.
internal sealed record V3PublicationProof(int Version, long RootId, long SourceId, string? Guid, long? EntityId,
    string? Revision, string Scope, string Routing, SearchIdentity Identity, string Metadata, string PosterFile, string PosterHash,
    string PosterPathHash, string? Imdb = null)
{
    internal const int CurrentVersion = 2;

    internal static V3PublicationProof? Read(string? value)
    {
        if (value is not { Length: > 0 and <= 4096 }) return null;
        try { return JsonSerializer.Deserialize<V3PublicationProof>(value) is { Version: CurrentVersion, Identity: not null } proof ? proof : null; }
        catch (JsonException) { return null; }
    }

    internal static V3PublicationProof Create(ReleaseForPoster snapshot, ReleaseForPoster published,
        SearchIdentity identity, long rootId, string posterFile, string posterHash, string? imdb = null) =>
        new(CurrentVersion, rootId, snapshot.SourceId, snapshot.ReleaseGuid, published.EntityId, published.MatchRevision,
            ScopeOf(snapshot), RoutingOf(snapshot), identity, MetadataOf(published), posterFile, posterHash, PathOf(published), published.EntityId is null ? imdb : null);

    internal static string ScopeOf(ReleaseForPoster row) => Digest(new
    {
        row.Title, row.TitleClean, row.Year, row.UnifiedCategory, row.Season, row.Episode,
        row.PublicationRawMediaType, Rss = RssMatchingEvidence.Read(row.PublicationRawJson)
    });

    internal static string RoutingOf(ReleaseForPoster row) =>
        Digest(new { row.CategoryId, row.StdCategoryId, row.SpecCategoryId, row.CategoryIds, row.IsDirectRss });

    internal static string MetadataOf(ReleaseForPoster row) => Digest(new
    {
        row.ExtTitle, row.ExtOverview, row.ExtTagline, row.ExtGenres, row.ExtReleaseDate,
        row.ExtRuntimeMinutes, row.ExtRating, row.ExtVotes, row.ExtDirectors, row.ExtWriters, row.ExtCast,
        row.PublicationEntityImdbId, row.PublicationEntityTvdbId, row.PublicationReleaseTvdbId
    });

    internal static string PathOf(ReleaseForPoster row) => Digest(row.PosterPath);

    private static string Digest<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
