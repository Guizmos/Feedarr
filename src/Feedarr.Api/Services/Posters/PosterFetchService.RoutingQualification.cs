using System.Text.RegularExpressions;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Categories;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;
using Feedarr.Api.Services.Tmdb;

namespace Feedarr.Api.Services.Posters;

internal enum RoutingConfidence { Unknown, Indicative, Contextual, Established }

internal sealed record RoutingQualification(
    UnifiedCategory Category,
    string? ParsedType,
    IReadOnlyList<int> StandardFamilies,
    string CatalogueFamily,
    string? ProposedWorkType,
    string? ProviderSearchType,
    string? PreviousSearchType,
    string Decision,
    string Reason,
    RoutingConfidence Confidence,
    IReadOnlyList<string> Provenance,
    IReadOnlyList<string> Contradictions,
    string? Form = null,
    string? PlatformOrigin = null,
    string? PlatformClaim = null,
    string? Edition = null,
    string? Content = null,
    string? EstablishedSearchType = null);

public sealed partial class PosterFetchService
{
    private static readonly Regex RomCollection = new(
        @"(?i)\bROMs?[ ._-]+(?:set|collection|pack)(?=$|[ ._-])", RegexOptions.Compiled);
    private static readonly Regex ConsoleCollectionClaim = new(
        @"(?i)\b(?:Nintendo|SNES|NDS|NES|Sega|Atari|PlayStation|Game[ ._-]+Boy|Mega[ ._-]+Drive)\b",
        RegexOptions.Compiled);
    private static readonly Regex VideoEncodingClaim = new(
        @"(?i)\b(?:\d{3,4}[pi]|4k|[xh]26[45]|HEVC|AV1)\b", RegexOptions.Compiled);
    private static readonly Regex BareRecurringSeason = new(
        @"(?i)(?<=\S[ ._])S(?:0[2-9]|[1-9]\d)[ ._]+(?:MULTI\d*|VFF|VFI|VFQ|VOF|VOSTFR|FRENCH)(?=[ ._])",
        RegexOptions.Compiled);
    private static readonly Regex DocumentaryTag = new(
        @"(?i)\[(?:DOC|documentaire)\]|\b(?:19|20)\d{2}[ ._]+DOC[ ._]+(?:MULTI\d*|VFF|VOF|FRENCH)\b",
        RegexOptions.Compiled);
    private static readonly Regex WindowsClaim = new(
        @"(?i)\b(?:windows|win(?:32|64)?|pc)\b", RegexOptions.Compiled);
    private static readonly Regex ConsoleClaim = new(
        @"(?i)\b(?:ps[1-5]|xbox|switch)\b", RegexOptions.Compiled);

    internal static bool IsRomCollection(string? raw)
        => raw is not null && RomCollection.IsMatch(raw) && ConsoleCollectionClaim.IsMatch(raw) &&
            !VideoEncodingClaim.IsMatch(raw);

    private static int[] StandardRoutingParents(ReleaseForPoster snapshot)
        => (snapshot.CategoryIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.TryParse(value, out var id) ? id : 0)
            .Append(snapshot.StdCategoryId ?? 0).Append(snapshot.CategoryId ?? 0).Append(snapshot.SpecCategoryId ?? 0)
            .Where(CategorySelection.IsStandardById).Select(CategorySelection.ToStandardParentId).Distinct().Order().ToArray();

    private static string? ResolveQualifiedVideoType(ReleaseForPoster snapshot, UnifiedCategory category, TitleInterpretation title, out string reason)
    {
        if (IsRomCollection(snapshot.Title))
        {
            reason = "rom_collection_has_no_single_video_identity";
            return null;
        }

        var existing = ResolveExistingVideoType(snapshot, category, out reason, title);
        // Keep the existing branches and derive an exception only for the
        // measured Spectacle/Movies conflict and for weak structural evidence.
        if (category is not (UnifiedCategory.Film or UnifiedCategory.Animation or UnifiedCategory.Spectacle or UnifiedCategory.Autre) ||
            string.IsNullOrWhiteSpace(snapshot.Title) ||
            MatchingShadowState.From(snapshot).Protected || TmdbIdentity.NormalizeType(snapshot.TmdbMediaType) is not null)
            return existing;

        if (category == UnifiedCategory.Spectacle && existing is null &&
            reason == "movie_family_conflicts_with_tv_evidence" &&
            BareRecurringSeason.IsMatch(snapshot.Title))
        {
            var episodic = title.Read(UnifiedCategory.Serie).Parsed;
            if (episodic is { Season: >= 2 and <= 99, Episode: null, Year: null, Resolution: not null, Codec: not null,
                    Source: "WEB" or "WEBRip" or "WEB-DL" } &&
                // A qualified broadcast date is a different scope. Keep its
                // disagreement with the Movies family on the existing path.
                title.Read(UnifiedCategory.Emission)
                    .Temporal.All(o => o.Interpretations.All(i => i.Role != TemporalRole.EpisodeDate)))
            {
                reason = "recurring_spectacle_with_season_and_web_signature";
                return "tv";
            }
        }

        if (existing == "tv" && !StandardRoutingParents(snapshot).Contains(5000))
        {
            var episodic = title.Read(UnifiedCategory.Serie).Parsed;
            if (episodic is { Season: not null, Source: null, Codec: null, Resolution: null } &&
                title.Read(UnifiedCategory.Emission).Parsed.AirDate is null)
            {
                reason = "season_marker_without_independent_routing_evidence";
                return null;
            }
        }
        return existing;
    }

    // Offline description of the same selection boundary used by the worker.
    // The classification describes the input and never establishes an identity.
    internal static RoutingQualification InspectRouting(ReleaseForPoster snapshot, UnifiedCategory category,
        TitleInterpretation? interpretation = null, GameSearchScope? gameScope = null)
    {
        var title = TitleInterpretation.For(snapshot.Title, interpretation);
        var raw = title.Raw;
        var parsed = title.Read(category).Parsed;
        var parents = StandardRoutingParents(snapshot);
        var protectedIdentity = MatchingShadowState.From(snapshot).Protected;
        var family = category switch
        {
            UnifiedCategory.JeuWindows => "games",
            UnifiedCategory.Anime => "anime",
            UnifiedCategory.Audio => "audio",
            UnifiedCategory.Book or UnifiedCategory.Comic => "print",
            _ => "video"
        };
        var provenance = new List<string> { "functional_category" };
        var contradictions = new List<string>();
        if (parents.Length != 0) provenance.Add("standard_category_parent");
        if (parents.Length > 1) contradictions.Add("mixed_standard_families");
        if (family == "video" && parents.Any(parent => parent is not (2000 or 5000)))
            contradictions.Add("non_video_standard_family");
        var qualification = new RoutingQualification(category, parsed.MediaType, parents, family, null, null, null,
            "search", "specialized_category", RoutingConfidence.Indicative, provenance, contradictions);

        if (family == "games")
        {
            var scope = gameScope ?? GameSearchScope.Read(raw);
            var expected = GameCandidateAdapter.QualifiedEdition(raw, scope);
            var content = expected?.Split('|').FirstOrDefault(e => e is "dlc" or "expansion") ??
                scope.Content ?? "unspecified";
            var platformText = raw.Replace('_', ' ');
            var windows = WindowsClaim.IsMatch(platformText);
            var console = ConsoleClaim.IsMatch(platformText);
            if (windows) provenance.Add("explicit_windows_platform_text");
            if (console) provenance.Add("explicit_console_platform_text");
            if (scope.PlatformOrigin != "unspecified") provenance.Add("distribution_origin_text");
            if (expected is not null) provenance.Add("game_adapter_edition_or_scope");
            if (windows && console && scope.PlatformOrigin != "console_port") contradictions.Add("multiple_platform_claims_without_port_scope");
            return Protect(qualification with { ProposedWorkType = "game", ProviderSearchType = "game", PreviousSearchType = "game",
                PlatformClaim = windows ? console ? "windows_and_console" : "windows" : console ? "console" : null,
                PlatformOrigin = scope.PlatformOrigin, Edition = GameCandidateAdapter.EditionOf(raw) ?? scope.BareEdition, Content = content });
        }
        if (family == "anime")
        {
            var format = JikanCandidateAdapter.FormatHint(raw);
            if (format is not null) provenance.Add("anime_format_tag");
            if (format == "Movie" && parsed.Episode.HasValue) contradictions.Add("anime_movie_tag_with_episode_marker");
            return Protect(qualification with { Form = format, ProposedWorkType = format == "Movie" ? "film" : parsed.Season.HasValue ? "series" : null,
                ProviderSearchType = "anime", PreviousSearchType = "anime" });
        }
        if (family != "video")
            return Protect(qualification with { ProviderSearchType = parsed.MediaType, PreviousSearchType = parsed.MediaType });
        var previous = ResolveExistingVideoType(snapshot, category, out _, title);
        var search = ResolveQualifiedVideoType(snapshot, category, title, out var reason);
        var episodicReading = title.Read(UnifiedCategory.Serie);
        var episodic = episodicReading.Parsed;
        var temporal = episodicReading.Temporal;
        if (episodic.Season.HasValue || episodic.Episode.HasValue) provenance.Add("season_or_episode_structure");
        if (episodic.Source is not null && (episodic.Resolution is not null || episodic.Codec is not null))
            provenance.Add("video_release_signature");
        if (temporal.Any(o => o.Interpretations.Any(i => i.Role == TemporalRole.EpisodeDate)))
            provenance.Add("contextual_episode_date");
        if (temporal.Any(o => o.Uncertainty.HasFlag(TemporalUncertainty.ConflictingEvidence)))
            contradictions.Add("conflicting_temporal_scope");
        var explicitType = TmdbIdentity.NormalizeType(snapshot.TmdbMediaType);
        if (explicitType is not null)
        {
            provenance.Add("established_video_namespace");
            if (explicitType == "movie" && episodic.Episode.HasValue) contradictions.Add("episode_marker_conflicts_with_movie_namespace");
        }
        if ((search == "tv" || episodic.Season.HasValue) && parents.Contains(2000))
            contradictions.Add("episodic_scope_against_movies_category");
        if (search == "tv" && parsed.MediaType == "movie" && episodic.Season.HasValue)
            contradictions.Add("parsed_movie_against_episode_structure");
        var rom = IsRomCollection(raw);
        if (rom)
        {
            provenance.Add("rom_collection_and_console_marker");
            contradictions.Add("rom_collection_against_video_category");
        }
        var form = category == UnifiedCategory.Animation ? "animation" :
            category == UnifiedCategory.Spectacle ? "spectacle" : DocumentaryTag.IsMatch(raw) ? "documentary" : null;
        var proposed = rom ? "rom_collection" : search switch
        {
            "movie" when category == UnifiedCategory.Spectacle => "standalone_spectacle_candidate",
            "movie" => "film",
            "tv" when category is UnifiedCategory.Spectacle or UnifiedCategory.Emission => "recurring_programme",
            "tv" => "series",
            _ => null
        };
        return Protect(qualification with
        {
            CatalogueFamily = proposed == "rom_collection" ? "games" : family,
            ProposedWorkType = proposed, ProviderSearchType = search, PreviousSearchType = previous,
            Decision = search is null ? "abstain" : "search", Form = form, EstablishedSearchType = explicitType,
            Reason = search is not null && reason == "video_type_unproven" ? "existing_video_route" : reason,
            Confidence = search is null ? proposed is null ? RoutingConfidence.Unknown : RoutingConfidence.Contextual :
                provenance.Contains("video_release_signature") && (episodic.Season.HasValue || parents.Length == 1)
                    ? RoutingConfidence.Contextual : RoutingConfidence.Indicative
        });

        RoutingQualification Protect(RoutingQualification result) => protectedIdentity
            ? result with { Decision = "preserve_identity", Reason = "identity_protected",
                ProviderSearchType = null, Confidence = RoutingConfidence.Established }
            : result;
    }
}
