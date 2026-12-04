using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Feedarr.Api.Services.Diagnostics;

public static partial class DiagnosticEventCatalog
{
    internal sealed record Entry(string Family, string Summary, ImmutableArray<string> EventIds, ImmutableArray<string> NumericFields);

    private enum Family { Sources, Rss, Arr, Posters, Matching, External, Downloads, Storage, Security, System }
    private enum Kind { Direct, DirectAndConsole, Audit, Projection, OptInProjection, History, Candidate, ProtectedConsole }
    private sealed record EventDefinition(Family Family, Kind Kind, LoggingEventMetadata Metadata);
    private sealed record ProjectionBinding(string Category, string Template, string Family, string Summary, ImmutableArray<string> EventIds, ImmutableArray<string> NumericFields = default);

    private static readonly ImmutableArray<LoggingEventFamilyMetadata> Families =
    [
        new("sources-indexers", "Sources et indexeurs", "Sources and indexers"),
        new("rss-sync", "Synchronisation RSS", "RSS synchronization"),
        new("arr-requests", "Arr et demandes", "Arr and requests"),
        new("posters", "Posters", "Posters"),
        new("matching-metadata", "Matching et métadonnées", "Matching and metadata"),
        new("external-services", "Services externes", "External services"),
        new("downloads-releases", "Téléchargements et releases", "Downloads and releases"),
        new("maintenance-storage", "Maintenance et stockage", "Maintenance and storage"),
        new("security-startup", "Sécurité et démarrage", "Security and startup"),
        new("system-notifications", "Système et notifications", "System and notifications")
    ];

    private static readonly FrozenDictionary<string, EventDefinition> Events =
        DefineEvents().ToFrozenDictionary(x => x.Metadata.Id, StringComparer.Ordinal);

    // Only the explicit category/template pairs enter this map, never candidates or entire namespaces.
    private static readonly FrozenDictionary<(string Category, string Template), Entry> Projections =
        DefineProjections().Concat(DefineOptInProjections()).ToFrozenDictionary(x => (x.Category, x.Template), CreateEntry);

    internal static IReadOnlySet<string> ConsoleDiagnosticCategories { get; } =
        DefineProjections().Select(binding => binding.Category).ToFrozenSet(StringComparer.Ordinal);

    public static IReadOnlySet<string> Categories { get; } =
        Projections.Keys.Select(key => key.Category).ToFrozenSet(StringComparer.Ordinal);

    private static readonly ImmutableArray<LoggingEventMetadata> PublicCatalog = Events.Values
        .OrderBy(x => x.Family).ThenBy(x => x.Metadata.Id, StringComparer.Ordinal)
        .Select(x => x.Metadata).ToImmutableArray();

    // Public read contract for the future settings UI. No source locations, templates or payload fields.
    public static ImmutableArray<LoggingEventMetadata> ReadCatalog() => PublicCatalog;

    public static ImmutableArray<LoggingEventFamilyMetadata> ReadFamilies() => Families;

    internal static IEnumerable<(string Category, string Template)> AuthorizedTemplates => Projections.Keys;

    internal static Entry? Find(string category, string template) => Projections.GetValueOrDefault((category, template));

    private static Entry CreateEntry(ProjectionBinding binding)
    {
        foreach (var id in binding.EventIds)
        {
            if ((Events[id].Kind == Kind.OptInProjection) != !binding.NumericFields.IsDefault ||
                Events[id].Kind is not (Kind.Projection or Kind.OptInProjection))
                throw new InvalidOperationException($"Event '{id}' is not an existing diagnostic projection.");
        }

        return new(binding.Family, binding.Summary, binding.EventIds, binding.NumericFields);
    }

    private static EventDefinition Define(string id, Family family, Kind kind, ImmutableArray<LogLevel> levels,
        LoggingEventText french, LoggingEventText english, string? consoleActivation = null)
    {
        var familyId = Families[(int)family].Id;

        ImmutableArray<string> destinations = kind switch
        {
            Kind.Direct or Kind.Audit => ["sqlite-logs"],
            Kind.DirectAndConsole or Kind.Projection or Kind.OptInProjection => ["docker-console", "sqlite-logs"],
            Kind.History => ["sqlite-history"],
            _ => ["docker-console"]
        };

        var activation = consoleActivation ?? (kind switch
        {
            Kind.Direct or Kind.DirectAndConsole => "minimum-level",
            Kind.Audit => "transactional-audit",
            Kind.Projection when family == Family.Posters && levels.Any(level => level < LogLevel.Warning) => "poster-diagnostic-level",
            Kind.Projection => "diagnostic-level",
            Kind.OptInProjection => "opt-in",
            Kind.History => "history",
            _ => "console-level"
        });

        return new(family, kind, new(id, familyId, $"logging.events.{id}.label", $"logging.events.{id}.description",
            french, english, levels.Select(level => level.ToString()).ToImmutableArray(), destinations,
            CollectableInLogs: kind is Kind.Direct or Kind.DirectAndConsole or Kind.Audit or Kind.Projection or Kind.OptInProjection,
            CandidateForCollection: kind == Kind.Candidate,
            DefaultActivation: activation,
            TemporaryDiagnostic: kind is Kind.Projection or Kind.OptInProjection,
            Required: kind is Kind.Audit or Kind.History or Kind.ProtectedConsole));
    }
}

public sealed record LoggingEventFamilyMetadata(string Id, string Fr, string En);

public sealed record LoggingEventText(string Label, string Description);

public sealed record LoggingEventMetadata(
    string Id,
    string Family,
    string LabelKey,
    string DescriptionKey,
    LoggingEventText Fr,
    LoggingEventText En,
    ImmutableArray<string> Levels,
    ImmutableArray<string> Destinations,
    bool CollectableInLogs,
    bool CandidateForCollection,
    string DefaultActivation,
    bool TemporaryDiagnostic,
    bool Required);
