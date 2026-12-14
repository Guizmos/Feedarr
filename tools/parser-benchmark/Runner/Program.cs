using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Feedarr.Api.Models;
using Feedarr.Api.Services.Titles;

if ((args.Length != 3 && (args.Length != 4 || args[3] != "--temporal")) || !int.TryParse(args[1], out var iterations) || iterations is < 1 or > 100 ||
    !int.TryParse(args[2], out var warmup) || warmup is < 1 or > 20)
    return 2;

using var document = JsonDocument.Parse(File.ReadAllText(args[0]));
var entries = document.RootElement.GetProperty("entries").EnumerateArray().Select(row => new
{
    Id = row.GetProperty("id").GetString()!,
    Raw = row.GetProperty("raw").GetString()!,
    Category = Enum.Parse<UnifiedCategory>(row.GetProperty("category").GetString()!, ignoreCase: false)
}).ToList();
if (entries.Count == 0 || entries.Any(row => !Enum.IsDefined(row.Category)) ||
    entries.Select(row => row.Id).Distinct().Count() != entries.Count) return 2;

var parser = new TitleParser();
var qualifyTemporal = args.Length == 4;
// JIT, static regex initialization and cold-start costs are excluded and disclosed.
for (var i = 0; i < warmup; i++)
    foreach (var row in entries) parser.Parse(row.Raw, row.Category);

var times = new List<double>();
var results = new List<object>();
using var process = Process.GetCurrentProcess();
var loopCpu = process.TotalProcessorTime;
var total = Stopwatch.StartNew();
foreach (var row in entries)
{
    ParsedTitle? parsed = null;
    var rowTimes = new List<double>();
    long parserAllocatedBytes = 0;
    for (var i = 0; i < iterations; i++)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        var current = parser.Parse(row.Raw, row.Category);
        var elapsed = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        parserAllocatedBytes += GC.GetAllocatedBytesForCurrentThread() - before;
        rowTimes.Add(elapsed);
        // Check every structured output across repetitions, not just timing stability.
        if (parsed is not null && JsonSerializer.Serialize(parsed) != JsonSerializer.Serialize(current))
            throw new InvalidOperationException("Non-deterministic parser output");
        parsed = current;
    }
    rowTimes.Sort();
    times.AddRange(rowTimes);
    var median = rowTimes[rowTimes.Count / 2];
    if (qualifyTemporal)
    {
        // Keep optional qualification outside the legacy parser timing.
        var (projection, temporal) = parser.ParseWithTemporalEvidence(row.Raw, row.Category);
        if (JsonSerializer.Serialize(parsed) != JsonSerializer.Serialize(projection))
            throw new InvalidOperationException("Temporal qualification changed the parser projection");
        results.Add(new { id = row.Id, parsed, temporal, medianMicroseconds = median, parserAllocatedBytes });
    }
    else
        results.Add(new { id = row.Id, parsed, medianMicroseconds = median, parserAllocatedBytes });
}
total.Stop();
times.Sort();
var options = new JsonSerializerOptions();
if (qualifyTemporal) options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
Console.WriteLine(JsonSerializer.Serialize(new
{
    rows = results,
    performance = new
    {
        iterations, warmup, samples = times.Count,
        medianMicroseconds = times[times.Count / 2],
        p95Microseconds = times[Math.Max(0, (int)Math.Ceiling(times.Count * .95) - 1)],
        parseTotalMilliseconds = times.Sum() / 1000,
        loopWallMilliseconds = total.Elapsed.TotalMilliseconds,
        loopCpuMilliseconds = (process.TotalProcessorTime - loopCpu).TotalMilliseconds,
        runtime = RuntimeInformation.FrameworkDescription,
        architecture = RuntimeInformation.ProcessArchitecture.ToString()
    }
}, options));
return 0;
