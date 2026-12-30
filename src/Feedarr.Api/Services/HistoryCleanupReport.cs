using Feedarr.Api.Models.Settings;

namespace Feedarr.Api.Services;

public sealed record HistoryCleanupRequest(
    bool DryRun = true, int Limit = 100, int ScanLimit = 1000,
    string? AfterPoster = null, string? AfterStore = null, string? Confirmation = null, int? TechnicalLogRetentionDays = null);

// Counts are disjoint across the complete tuple; dependency flags can overlap.
// PosterFileDeclared describes a DB dependency, not physical file existence.
public sealed class HistoryCacheCohort
{
    public string Provenance { get; set; } = "unknown";
    public bool PosterFileDeclared { get; set; }
    public bool PersistentPosterOwner { get; set; }
    public bool EntityIdentityEvidence { get; set; }
    public long Count { get; set; }
}

public sealed class HistoryCleanupReport
{
    public bool DryRun { get; init; }
    public int HistoricalEntityRetentionDays { get; init; } = MaintenanceSettings.DefaultHistoryRetentionDays;
    public int OrphanPosterRetentionDays { get; init; } = MaintenanceSettings.DefaultHistoryRetentionDays;
    public int GraceDays => HistoricalEntityRetentionDays;
    public TechnicalLogPreview? TechnicalLogsPreview { get; set; }
    public long EntitiesBefore { get; set; }
    public long EntitiesAfter { get; set; }
    public long EntityCandidates { get; set; }
    public int EntityBatchCandidates { get; set; }
    public int EntitiesDeleted { get; set; }
    public int PostersScanned { get; set; }
    public int PosterCandidates { get; set; }
    public int PosterDeleteFailures { get; set; }
    public int StoreDeleteFailures { get; set; }
    public int PosterAttemptLimitDeferrals { get; set; }
    public int PosterDeleteAttempts { get; set; }
    public string? WindowAfterPoster { get; init; }
    public string? WindowAfterStore { get; init; }
    public int PostersDeleted { get; set; }
    public long EstimatedRecoverableBytes { get; set; }
    public long ReclaimedBytes { get; set; }
    public long ProtectedEntities { get; set; }
    public int ProtectedPosters { get; set; }
    public Dictionary<string, long> ProtectionReasons { get; set; } = new();
    public Dictionary<string, long> EntityClassification { get; set; } = new();
    public List<HistoryCacheCohort> CacheCohorts { get; set; } = new();
    public Dictionary<string, long> DerivedStoreClassification { get; set; } = new();
    public int DerivedStoresDetached { get; set; }
    public int DerivedStoresReconstructible { get; set; }
    public string ResourcePolicy => "Only proven derived stores can be detached. Original images, metadata, identities and snapshots are preserved.";
    public string CachePolicy => "Observation only; all cache rows and poster references are preserved. LastSeenTs is not inactivity evidence.";
    public long DeclaredStoreReferences { get; set; }
    public int StoresScanned { get; set; }
    public int MissingStoreDirectories { get; set; }
    public long MissingStoreReferenceRows { get; set; }
    public int MissingPosterFiles { get; set; }
    public int Errors { get; set; }
    public bool RestoreProtected { get; set; }
    public bool PublicationBusy { get; set; }
    public string? NextPoster { get; set; }
    public string? NextStore { get; set; }
    public bool MoreEntities => EntityCandidates > EntityBatchCandidates;
    public string ByteAccounting => "Logical file lengths only; actual disk recovery depends on compression, hard links and snapshots. No VACUUM is performed.";
    public string Scope { get; set; } = "Entity counts are global; file/store counts and byte estimates cover this bounded scan window only.";
    public string ProvenancePolicy => "Legacy entities with unknown provenance, manual data, Arr/request identities and all poster-match cache references are protected.";
}

public sealed record TechnicalLogPreview(int RetentionDays, int Examined, int Eligible, Dictionary<string, long> Reasons);
