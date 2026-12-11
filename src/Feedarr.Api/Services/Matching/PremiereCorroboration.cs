using System.Globalization;
using System.Text.Json;
using Feedarr.Api.Services.Titles;

namespace Feedarr.Api.Services.Matching;

internal enum PremiereCorroborationState { NotApplicable, Unverified, Agrees, Disagrees, Conflicting }

internal static class PremiereCorroboration
{
    internal static int? ReadWitnessYear(SearchIdentity witness, JsonElement record)
    {
        if (witness is not { Provider: "tvmaze", MediaType: SearchMediaType.Series } ||
            TelevisionCandidates.Number(record, "id")?.ToString(CultureInfo.InvariantCulture) != witness.Id)
            return null;
        return DateOnly.TryParseExact(TelevisionCandidates.Text(record, "premiered"), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && date.Year is >= 1801 and <= 2099 ? date.Year : null;
    }

    // The witness must already be qualified by TelevisionEvidence. The value in
    // this input is the first-air year of the work, never an episode date.
    internal static PremiereCorroborationState Qualify(SearchIdentity identity, SearchIdentity? verifiedWitness,
        int year, IReadOnlyList<TemporalOccurrence> temporal, IReadOnlyList<ExactPremiereEvidence> premieres)
    {
        if (!temporal.Any(o => o.Value == year.ToString(CultureInfo.InvariantCulture) &&
            o.Interpretations.Any(i => i.Role == TemporalRole.WorkYearHypothesis && i.Scope == TemporalScope.Work)))
            return PremiereCorroborationState.NotApplicable;
        var years = ObservedYears(identity, verifiedWitness, premieres);
        return years.Length switch
        {
            0 => PremiereCorroborationState.Unverified,
            1 when years[0] == year => PremiereCorroborationState.Agrees,
            1 => PremiereCorroborationState.Disagrees,
            _ => PremiereCorroborationState.Conflicting
        };
    }

    internal static int[] ObservedYears(SearchIdentity identity, SearchIdentity? verifiedWitness,
        IReadOnlyList<ExactPremiereEvidence> premieres)
    {
        if (verifiedWitness is null || verifiedWitness.MediaType != identity.MediaType ||
            string.Equals(verifiedWitness.Provider, identity.Provider, StringComparison.OrdinalIgnoreCase))
            return [];
        return premieres.Where(p => p.Identity == identity && p.Witness == verifiedWitness)
            .Select(p => p.Year).Distinct().ToArray();
    }
}
