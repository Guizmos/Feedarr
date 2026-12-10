using System.Text.Json;
using System.Text.Json.Serialization;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Posters;
using Feedarr.Api.Services.Matching;
using Feedarr.Api.Services.Titles;

if (args.Length != 1) return 2;
var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
options.Converters.Add(new JsonStringEnumConverter());
using var document = JsonDocument.Parse(File.ReadAllText(args[0]));
var inputs = document.RootElement.GetProperty("routing").Deserialize<RoutingReplayInput[]>(options);
if (inputs is null || inputs.Select(row => row.Id).Distinct().Count() != inputs.Length) return 2;
Console.WriteLine(JsonSerializer.Serialize(new
{
    rows = inputs.Select(row =>
    {
        var title = new TitleInterpretation(row.Snapshot.Title);
        var qualification = PosterFetchService.InspectRouting(row.Snapshot, row.Category, title);
        var raw = title.Raw;
        var proposals = SearchCandidateGenerator.Generate(new(raw, row.Category), title);
        var effective = qualification.ProviderSearchType switch
        {
            "tv" => TelevisionSearchInput.Queries(title),
            "movie" when row.Category == UnifiedCategory.Autre => SearchCandidateGenerator.Generate(new(raw, UnifiedCategory.Film), title),
            "game" => GameCandidateAdapter.Context(raw).Queries,
            "anime" => JikanCandidateAdapter.Context(raw).Queries,
            null => Array.Empty<SearchCandidate>(),
            _ => proposals
        };
        return new { id = row.Id, qualification, proposals, effective };
    })
}, options));
return 0;

internal sealed record RoutingReplayInput(string Id, UnifiedCategory Category, ReleaseForPoster Snapshot);
