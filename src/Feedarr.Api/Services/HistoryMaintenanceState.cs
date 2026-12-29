namespace Feedarr.Api.Services;

// Operational checkpoints, never business provenance or cache-expiration markers.
public sealed class HistoryMaintenanceState
{
    public long AfterRelease { get; set; }
    public long AfterEntity { get; set; }
    public long AfterArrNegative { get; set; }
    public long AfterLog { get; set; }
    public string? AfterPoster { get; set; }
    public string? AfterStore { get; set; }
    public int NextPhase { get; set; }
}

public sealed class HistoryMaintenanceReport
{
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset NextRunAt { get; set; }
    public double DurationMs { get; set; }
    public bool DryRun { get; set; } = true;
    public bool ReleaseExpirationDryRun { get; set; } = true;
    public int ReleaseRetentionDays { get; set; } = Models.Settings.MaintenanceSettings.DefaultHistoryRetentionDays;
    public int ReleasesExamined { get; set; }
    public int ReleasesEligible { get; set; }
    public int ReleasesDeleted { get; set; }
    public int ReleaseManualCorrections { get; set; }
    public int ReleaseUnknownDates { get; set; }
    public bool DerivedStoreEvictionDryRun { get; set; } = true;
    public bool BudgetExpired { get; set; }
    public bool Interrupted { get; set; }
    public string? DeferredReason { get; set; }
    public int EntitiesExamined { get; set; }
    public int TechnicalLogRetentionDays { get; set; } = 90;
    public int ArrStatusesExamined { get; set; }
    public int ArrNegativesEligible { get; set; }
    public int ArrNegativesDeleted { get; set; }
    public int LogsExamined { get; set; }
    public int LogsEligible { get; set; }
    public int LogsDeleted { get; set; }
    public Dictionary<string, long> TechnicalLogClassification { get; set; } = new();
    public long DirectoryNamesEnumerated { get; set; }
    public double DirectoryEnumerationMs { get; set; }
    public int DerivedStoreResourcesExamined { get; set; }
    public int PhysicalCandidatesExamined => Cleanup.PostersScanned + Cleanup.StoresScanned + DerivedStoreResourcesExamined;
    public int StoresEligible { get; set; }
    public int StoresDeleted { get; set; }
    public int DeferredItems { get; set; }
    public HistoryCleanupReport Cleanup { get; set; } = new();
}
