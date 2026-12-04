using System.Collections.Frozen;
using Feedarr.Api.Models.Settings;

namespace Feedarr.Api.Services.Diagnostics;

internal sealed class LoggingCollectionPolicy
{
    internal sealed record EventDecision(LoggingEventMetadata Metadata, bool Enabled, int Permanent, int Temporary, bool Direct);

    private readonly record struct ProjectionDecision(DiagnosticEventCatalog.Entry Entry, int Permanent, int Temporary);

    internal static readonly FrozenDictionary<string, LoggingEventMetadata> Catalog =
        DiagnosticEventCatalog.ReadCatalog().ToFrozenDictionary(item => item.Id, StringComparer.Ordinal);

    internal static readonly FrozenSet<string> ConfigurableFamilies = Catalog.Values
        .Where(CanConfigure).Select(item => item.Family).ToFrozenSet(StringComparer.Ordinal);

    internal static bool CanConfigure(LoggingEventMetadata item) => item.CollectableInLogs && !item.Required;

    private readonly FrozenDictionary<string, EventDecision> events;
    private readonly FrozenDictionary<(string Category, string Template), ProjectionDecision> projections;
    internal long Version { get; }
    internal LogLevel Minimum { get; }
    internal LogLevel DiagnosticMinimum { get; }
    internal DateTimeOffset? ExpiresAt { get; }
    internal IEnumerable<EventDecision> Events => events.Values;

    internal LoggingCollectionPolicy(LoggingSettings settings)
    {
        Version = settings.Version;
        Minimum = RuntimeLogLevel.Parse(settings.MinimumLevel);
        DiagnosticMinimum = settings.DiagnosticLevel is "Debug" or "Trace"
            ? (LogLevel)Math.Min((int)Minimum, (int)RuntimeLogLevel.Parse(settings.DiagnosticLevel))
            : Minimum;
        ExpiresAt = settings.DiagnosticLevel is "Debug" or "Trace" ? settings.DiagnosticExpiresAt : null;
        events = Catalog.Values.Select(item => Resolve(item, settings)).ToFrozenDictionary(item => item.Metadata.Id, StringComparer.Ordinal);
        projections = DiagnosticEventCatalog.AuthorizedTemplates.ToFrozenDictionary(pair => pair, pair =>
        {
            var entry = DiagnosticEventCatalog.Find(pair.Category, pair.Template)!;
            int permanent = 0, temporary = 0;
            foreach (var id in entry.EventIds)
            {
                permanent |= events[id].Permanent;
                temporary |= events[id].Temporary;
            }
            return new ProjectionDecision(entry, permanent, temporary);
        });
    }

    private EventDecision Resolve(LoggingEventMetadata item, LoggingSettings settings)
    {
        var optIn = item.DefaultActivation == "opt-in";
        var familyEnabled = (!optIn || settings.IncludesOptInEvents) &&
            settings.Families.GetValueOrDefault(item.Family, !optIn);
        var enabled = item.CollectableInLogs && (item.Required ||
            settings.Events.GetValueOrDefault(item.Id, familyEnabled));
        int permanent = 0, temporary = 0;
        if (enabled)
        {
            foreach (var name in item.Levels)
            {
                var level = RuntimeLogLevel.Parse(name);
                if (Allows(item, level, Minimum)) permanent |= 1 << (int)level;
                if (Allows(item, level, item.TemporaryDiagnostic ? DiagnosticMinimum : Minimum)) temporary |= 1 << (int)level;
            }
        }
        return new(item, enabled, permanent, temporary, CanConfigure(item) && !item.TemporaryDiagnostic);
    }

    private static bool Allows(LoggingEventMetadata item, LogLevel level, LogLevel threshold)
        => item.Required || (level >= threshold
            && (item.DefaultActivation != "poster-diagnostic-level" || level >= LogLevel.Warning || threshold <= LogLevel.Debug));

    internal bool IsDiagnosticActive(DateTimeOffset now) => ExpiresAt > now;

    internal int RemainingSeconds(DateTimeOffset now)
        => IsDiagnosticActive(now) ? (int)Math.Min(int.MaxValue, Math.Ceiling((ExpiresAt!.Value - now).TotalSeconds)) : 0;

    internal static bool Includes(int mask, LogLevel level)
        => (uint)level < (uint)LogLevel.None && (mask & (1 << (int)level)) != 0;

    internal bool ShouldCollect(string id, LogLevel level, bool temporary)
        => events.TryGetValue(id, out var item) && Includes(temporary ? item.Temporary : item.Permanent, level);

    internal bool ShouldCollectDirect(string id, LogLevel level)
        => events.TryGetValue(id, out var item) && item.Direct && Includes(item.Permanent, level);

    internal DiagnosticEventCatalog.Entry? FindProjection(string category, string template, LogLevel level, bool temporary)
        => projections.TryGetValue((category, template), out var binding) &&
           Includes(temporary ? binding.Temporary : binding.Permanent, level) ? binding.Entry : null;
}
