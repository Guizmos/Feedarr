namespace Feedarr.Api.Services;

public static class StatsDashboardProjection
{
    public sealed record DailyReleaseCount(string Date, int Count);
    // Calendar zeros mean no currently retained releases with that creation date,
    // never proof of zero historic ingestion. Legacy rolling series stays unchanged.
    public static IReadOnlyList<DailyReleaseCount> DailyActivity(IEnumerable<(string Date, int Count)> rows, int days, DateTimeOffset now)
    {
        days = days is 7 or 90 ? days : 30;
        var totals = rows.GroupBy(row => row.Date).ToDictionary(group => group.Key, group => group.Sum(row => row.Count));
        var start = now.UtcDateTime.Date.AddDays(1 - days);
        return Enumerable.Range(0, days).Select(offset => {
            var date = start.AddDays(offset).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            return new DailyReleaseCount(date, totals.GetValueOrDefault(date));
        }).ToArray();
    }
}
