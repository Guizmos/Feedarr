using System.Text.Json;
using System.Threading.Channels;

namespace Feedarr.Api.Services.Diagnostics;

public sealed record DiagnosticRecord(string Level, string Message, string Data, long Timestamp);

public sealed class DiagnosticLogBuffer(TimeProvider clock)
{
    public const int Capacity = 256;
    private readonly Channel<DiagnosticRecord> queue = Channel.CreateBounded<DiagnosticRecord>(new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    private readonly object gate = new();
    private readonly Dictionary<string, long> recent = new();
    private long second;
    private int rate;
    private long dropped;
    [ThreadStatic] private static bool capturing;
    private static readonly AsyncLocal<int> suppression = new();
    public static IDisposable Suppress()
    {
        suppression.Value++;
        return new Suppression();
    }
    private sealed class Suppression : IDisposable
    {
        public void Dispose() => suppression.Value = Math.Max(0, suppression.Value - 1);
    }
    public long Dropped => Interlocked.Read(ref dropped);
    public ChannelReader<DiagnosticRecord> Reader => queue.Reader;
    public void StorageFailure(int count) => Interlocked.Add(ref dropped, count);
    private static readonly HashSet<string> numeric = new(StringComparer.Ordinal) { "Id", "ItemId", "WorkerId", "Year", "Attempt", "Count", "CategoryId", "CatId", "Entities", "Posters", "Stores", "Errors", "Deferred", "ElapsedMs", "EntitiesExamined", "LogsExamined", "Force", "DryRun", "Status" };
    private static readonly HashSet<string> text = new(StringComparer.Ordinal) { "Mode", "Status", "UnifiedKey", "Category", "Type", "ExceptionType", "CorrelationId" };
    public void Capture<TState>(string category, LogLevel level, TState state, Exception? exception, IExternalScopeProvider scopes, RuntimeLogLevel? policy = null)
    {
        if (capturing || suppression.Value > 0) return;
        capturing = true;
        try
        {
            if (state is not IReadOnlyList<KeyValuePair<string, object?>> fields || fields.Count > 32) return;
            string? template = null;
            for (var index = 0; index < fields.Count; index++)
            {
                var field = fields[index];
                if (field.Key != "{OriginalFormat}") continue;
                template = field.Value as string;
                break;
            }
            if (template is null) return;
            var entry = policy is null
                ? DiagnosticEventCatalog.Find(category, template)
                : policy.FindProjection(category, template, level);
            if (entry is null || (policy is null && !entry.NumericFields.IsDefault)) return;
            var values = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            void Take(KeyValuePair<string, object?> pair)
            {
                if (numeric.Contains(pair.Key) && pair.Value is int or long or bool or double) values[pair.Key] = pair.Value;
                else if (text.Contains(pair.Key) && pair.Value is string value && value.Length <= 128 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')) values[pair.Key] = value;
            }
            if (!entry.NumericFields.IsDefault)
            {
                foreach (var field in fields)
                    if (entry.NumericFields.Contains(field.Key) && field.Value is int or long)
                        values[field.Key] = field.Value;
            }
            else
            {
                foreach (var field in fields) Take(field);
                scopes.ForEachScope((scope, _) => { if (scope is IEnumerable<KeyValuePair<string, object?>> items) { var n = 0; foreach (var pair in items) { if (++n > 32) break; if (pair.Key == "CorrelationId") Take(pair); } } }, 0);
                if (exception is not null) values["ExceptionType"] = exception.GetType().Name;
            }
            var data = JsonSerializer.Serialize(new { family = entry.Family, category, eventTemplate = template, fields = values });
            if (data.Length > 4096) { Interlocked.Increment(ref dropped); return; }
            var now = clock.GetUtcNow().ToUnixTimeSeconds();
            var fingerprint = category + level + template + data;
            if (!Monitor.TryEnter(gate)) { Interlocked.Increment(ref dropped); return; }
            try
            {
                foreach (var key in recent.Where(x => now - x.Value >= 30).Select(x => x.Key).ToArray()) recent.Remove(key);
                if (recent.ContainsKey(fingerprint)) { Interlocked.Increment(ref dropped); return; }
                if (second != now) { second = now; rate = 0; }
                if (++rate > 20 || recent.Count >= 512 || !queue.Writer.TryWrite(new(level.ToString().ToLowerInvariant(), entry.Summary, data, now))) { Interlocked.Increment(ref dropped); return; }
                recent[fingerprint] = now;
            }
            finally { Monitor.Exit(gate); }
        }
        catch { Interlocked.Increment(ref dropped); }
        finally { capturing = false; }
    }
}

public sealed class ActivityDiagnosticLoggerProvider(DiagnosticLogBuffer buffer, RuntimeLogLevel levels) : ILoggerProvider, ISupportExternalScope
{
    private readonly DiagnosticLogBuffer buffer = buffer;
    private readonly RuntimeLogLevel levels = levels;
    private IExternalScopeProvider scopes = new LoggerExternalScopeProvider();
    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => scopes = scopeProvider;
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
    public void Dispose() { }
    private sealed class Logger(ActivityDiagnosticLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => DiagnosticEventCatalog.Categories.Contains(category) && owner.levels.IsEnabledForProjection(level);
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!DiagnosticEventCatalog.Categories.Contains(category)) return;
            owner.buffer.Capture(category, logLevel, state, exception, owner.scopes, owner.levels);
        }
    }
}
