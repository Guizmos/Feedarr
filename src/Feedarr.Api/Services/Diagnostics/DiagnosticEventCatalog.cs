namespace Feedarr.Api.Services.Diagnostics;

// Exact templates, never whole namespaces. Summaries are static: no title, URL or body capture.
public static class DiagnosticEventCatalog
{
    public sealed record Entry(string Family, string Summary);
    private static readonly Dictionary<(string, string), Entry> entries = new();
    static DiagnosticEventCatalog()
    {
        void Add(string category, string family, string summary, params string[] templates)
        { foreach (var template in templates) entries.Add(("Feedarr.Api.Services." + category, template), new(family, summary)); }
        Add("Sync.SyncExecutor", "sync", "Sync category classification", "{Prefix} item title={Title} rawCategoryIds={RawIds} categoryId={CategoryId} unifiedKey={UnifiedKey}");
        Add("Torznab.TorznabClient", "rss", "Torznab request diagnostic", "Torznab fetch url={Url} mode={Mode}", "CategoryPreview url={Url} catId={CatId} q={Q}", "Torznab search url={Url} cat={Cat} q={Query}", "Torznab mode={Mode} failed exceptionType={ExceptionType}: {Error}, trying next", "Torznab category {CategoryId} returned 0 items");
        Add("ExternalProviders.ActiveExternalProviderConfigResolver", "providers", "Provider configuration diagnostic", "Unknown external provider key '{ProviderKey}'.", "Failed resolving active external provider config for key '{ProviderKey}'.");
        Add("Posters.PosterFetchJobProcessor", "matching", "Poster matching result", "Poster worker {WorkerId} job success {ItemId} status={Status}", "Poster worker {WorkerId} job skipped by TTL {ItemId}");
        Add("Posters.PosterFetchJobProcessor", "posters", "Poster processing diagnostic", "Poster worker {WorkerId} job start {ItemId} year={Year} category={Category} force={Force} attempt={Attempt}", "Poster worker {WorkerId} job skipped (release missing) {ItemId}", "Poster worker {WorkerId} job failed (no retry) {ItemId} status={Status}", "Poster worker {WorkerId} job timed out {ItemId} attempt={Attempt}", "Poster worker {WorkerId} job error {ItemId} attempt={Attempt} exceptionType={ExceptionType}", "Poster worker {WorkerId} job failed after retries {ItemId}", "Poster worker {WorkerId} job time budget exceeded {ItemId}");
        Add("Arr.ArrLibrarySyncService", "arr", "Arr library synchronization", "Starting library sync for {Count} enabled app(s)", "Library sync completed", "Error in periodic sync loop", "Failed to sync {Type} app '{Name}' (id={Id})", "App {Id} not found for sync");
        Add("HistoryMaintenanceWorker", "retention", "History maintenance diagnostic", "History maintenance completed dryRun={DryRun} entities={Entities} posters={Posters} stores={Stores} errors={Errors} deferred={Deferred} elapsedMs={ElapsedMs}", "History maintenance unavailable; retry scheduled", "History maintenance cycle failed; checkpoints retained startedAt={StartedAt} entitiesExamined={EntitiesExamined} logsExamined={LogsExamined} errors={Errors}");
        Categories = entries.Keys.Select(x => x.Item1).ToHashSet(StringComparer.Ordinal);
    }
    public static readonly HashSet<string> Categories;
    public static Entry? Find(string category, string template) => entries.GetValueOrDefault((category, template));
}
