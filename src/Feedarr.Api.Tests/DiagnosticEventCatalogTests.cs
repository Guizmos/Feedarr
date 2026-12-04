using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Feedarr.Api.Services.Diagnostics;

namespace Feedarr.Api.Tests;

public sealed class DiagnosticEventCatalogTests
{
    [Fact]
    public void PublicCatalogHasStableIdsAndCompleteBilingualMetadata()
    {
        var events = DiagnosticEventCatalog.ReadCatalog();
        var families = DiagnosticEventCatalog.ReadFamilies();
        Assert.Equal(10, families.Length);
        Assert.Equal(10, families.Select(family => family.Id).Distinct().Count());
        Assert.All(families, family =>
        {
            Assert.False(string.IsNullOrWhiteSpace(family.Fr));
            Assert.False(string.IsNullOrWhiteSpace(family.En));
        });
        Assert.Equal(118, events.Select(item => item.Id).Distinct().Count());
        Assert.Equal("A5AB48D5ABF480602314F60EF64A6A8850D1823B069AF1DC5BF18F6F849418AA",
            Fingerprint(events.Select(item => item.Id)));
        Assert.All(events, item =>
        {
            Assert.Matches(new Regex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$"), item.Id);
            Assert.Contains(families, family => family.Id == item.Family);
            Assert.Equal($"logging.events.{item.Id}.label", item.LabelKey);
            Assert.Equal($"logging.events.{item.Id}.description", item.DescriptionKey);
            Assert.All(new[] { item.Fr.Label, item.Fr.Description, item.En.Label, item.En.Description },
                text => Assert.False(string.IsNullOrWhiteSpace(text)));
            Assert.NotEmpty(item.Levels);
            Assert.NotEmpty(item.Destinations);
            Assert.Equal(item.CollectableInLogs, item.Destinations.Contains("sqlite-logs"));
            if (item.CandidateForCollection)
            {
                Assert.False(item.CollectableInLogs);
                Assert.False(item.Required);
                Assert.False(item.TemporaryDiagnostic);
            }
        });

        Assert.Equal(34, events.Count(item => item.CollectableInLogs && !item.TemporaryDiagnostic));
        Assert.Equal(34, events.Count(item => item.TemporaryDiagnostic));
        Assert.Equal(12, events.Count(item => item.DefaultActivation == "opt-in"));
        Assert.Equal(33, events.Count(item => item.CandidateForCollection));
        Assert.Equal(19, events.Count(item => item.Required));
        Assert.Equal(2, events.Count(item => item.CollectableInLogs && item.Required));

        var json = JsonSerializer.Serialize(events, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        foreach (var internalValue in new[] { "Feedarr.Api.", "Template", "WorkerId", "data_json", "src/" })
            Assert.DoesNotContain(internalValue, json);
    }

    [Fact]
    public void ProjectionPreservesEveryExactL1TemplateAndOnlyReferencesExistingDiagnostics()
    {
        var authorized = DiagnosticEventCatalog.AuthorizedTemplates.ToArray();
        var legacy = authorized.Where(pair => DiagnosticEventCatalog.Find(pair.Category, pair.Template)!.NumericFields.IsDefault).ToArray();
        Assert.Equal(25, legacy.Length);
        Assert.Equal(45, authorized.Length);
        Assert.Equal(6, DiagnosticEventCatalog.ConsoleDiagnosticCategories.Count);
        Assert.Equal("E73E46ADB6B230A2BD3CB58656434D241F57E025C15246F33A66CF5685819B11",
            Fingerprint(legacy.Select(pair => $"{pair.Category}\t{pair.Template}")));

        var projectedIds = authorized.SelectMany(pair =>
        {
            var entry = Assert.IsType<DiagnosticEventCatalog.Entry>(DiagnosticEventCatalog.Find(pair.Category, pair.Template));
            Assert.Null(DiagnosticEventCatalog.Find(pair.Category, pair.Template + " "));
            Assert.Null(DiagnosticEventCatalog.Find(pair.Category + ".Other", pair.Template));
            return entry.EventIds;
        });
        var catalogIds = DiagnosticEventCatalog.ReadCatalog().Where(item => item.TemporaryDiagnostic).Select(item => item.Id);
        Assert.Equal(catalogIds.Order(StringComparer.Ordinal), projectedIds.Distinct().Order(StringComparer.Ordinal));

        const string torznab = "Feedarr.Api.Services.Torznab.TorznabClient";
        Assert.Null(DiagnosticEventCatalog.Find(torznab, "Torznab fetch url={Url} mode={Mode}"));
        Assert.NotNull(DiagnosticEventCatalog.Find(torznab, "Torznab HTTP {StatusCode} operation={Operation} host={Host} correlationId={CorrelationId}"));

        const string posterWorker = "Feedarr.Api.Services.Posters.PosterFetchJobProcessor";
        var terminal = Assert.IsType<DiagnosticEventCatalog.Entry>(DiagnosticEventCatalog.Find(posterWorker,
            "Poster worker {WorkerId} job ended without a poster {ItemId} status={Status}"));
        Assert.Equal(new[] { "posters.job.abstained", "posters.job.unavailable", "posters.job.failed" }, terminal.EventIds.ToArray());
    }

    private static string Fingerprint(IEnumerable<string> values)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', values.Order(StringComparer.Ordinal)))));
}
