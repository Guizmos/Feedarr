namespace Feedarr.Api.Services.Security;

// A single monotonic deadline per process; requests never reset it.
public sealed class InitialAdminWindow(TimeProvider clock, long startedTimestamp)
{
    public const int DurationSeconds = 300;
    public int RemainingSeconds => (int)Math.Ceiling(Math.Clamp(
        DurationSeconds - clock.GetElapsedTime(startedTimestamp).TotalSeconds, 0, DurationSeconds));
    public bool IsOpen => clock.GetElapsedTime(startedTimestamp) < TimeSpan.FromSeconds(DurationSeconds);
}
