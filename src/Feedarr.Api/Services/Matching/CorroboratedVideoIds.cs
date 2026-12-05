using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Feedarr.Api.Services.Matching;

public sealed record CorroboratedVideoIds(string? Imdb = null, int? Tvdb = null, bool Conflict = false)
{
    internal static readonly CorroboratedVideoIds Empty = new();

    internal static CorroboratedVideoIds From(string? imdb, int? tvdb) =>
        new(IsImdb(imdb) ? imdb : null, tvdb is > 0 ? tvdb : null);

    internal static bool IsImdb(string? id) =>
        id is not null && Regex.IsMatch(id, @"\Att[0-9]{7,10}\z") && id[2..].Any(c => c != '0');

    internal static CorroboratedVideoIds FromExternal(JsonElement value, bool tmdb) => From(
        TelevisionCandidates.Text(value, tmdb ? "imdb_id" : "imdb"),
        TelevisionCandidates.Number(value, tmdb ? "tvdb_id" : "thetvdb"));

    internal static CorroboratedVideoIds FromAccepted(IEnumerable<SearchIdentity>? identities) =>
        (identities ?? []).Aggregate(Empty, (result, value) => value.Provider switch
        {
            "imdb" => result.Merge(From(value.Id, null)),
            "tvdb" when int.TryParse(value.Id, NumberStyles.None, CultureInfo.InvariantCulture, out var id) =>
                result.Merge(From(null, id)),
            _ => result
        });

    internal CorroboratedVideoIds Merge(CorroboratedVideoIds? other) => other is null ? this :
        Conflict || other.Conflict || (Imdb is not null && other.Imdb is not null && Imdb != other.Imdb) ||
        (Tvdb.HasValue && other.Tvdb.HasValue && Tvdb != other.Tvdb)
            ? new(Conflict: true) : new(Imdb ?? other.Imdb, Tvdb ?? other.Tvdb);

    internal bool HasProof => !Conflict && (Imdb is not null || Tvdb.HasValue);
}
