namespace Feedarr.Api.Models.Settings;

public sealed class MaintenanceSettings
{
    internal const int DefaultHistoryRetentionDays = 30;
    internal const int MaxHistoryRetentionDays = 365;

    // Opt-in only. Scheduling otherwise observes candidates without deleting them.
    public bool AutomaticHistoryPurgeEnabled { get; set; } = false;
    public bool AutomaticReleaseExpirationEnabled { get; set; }
    public int ReleaseRetentionDays { get; set; } = MaintenanceSettings.DefaultHistoryRetentionDays;
    public bool AutomaticDerivedStoreEvictionEnabled { get; set; } = false;
    public int TechnicalLogRetentionDays { get; set; } = 90;
    public int HistoricalEntityRetentionDays { get; set; } = MaintenanceSettings.DefaultHistoryRetentionDays;
    public int OrphanPosterRetentionDays { get; set; } = MaintenanceSettings.DefaultHistoryRetentionDays;
    public bool MaintenanceAdvancedOptionsEnabled { get; set; } = false;
    public int SyncSourcesMaxConcurrency { get; set; } = 2;
    public int PosterWorkers { get; set; } = 1;
    public string ProviderRateLimitMode { get; set; } = "auto";
    public ProviderConcurrencyManualSettings ProviderConcurrencyManual { get; set; } = new();
    public int SyncRunTimeoutMinutes { get; set; } = 10;
}

public sealed class MaintenanceSettingsResponse
{
    // Opt-in only. Scheduling otherwise observes candidates without deleting them.
    public bool AutomaticHistoryPurgeEnabled { get; set; } = false;
    public bool AutomaticReleaseExpirationEnabled { get; set; }
    public int ReleaseRetentionDays { get; set; } = MaintenanceSettings.DefaultHistoryRetentionDays;
    public bool AutomaticDerivedStoreEvictionEnabled { get; set; } = false;
    public int TechnicalLogRetentionDays { get; set; } = 90;
    public int HistoricalEntityRetentionDays { get; set; } = MaintenanceSettings.DefaultHistoryRetentionDays;
    public int OrphanPosterRetentionDays { get; set; } = MaintenanceSettings.DefaultHistoryRetentionDays;
    public bool MaintenanceAdvancedOptionsEnabled { get; set; } = false;
    public int SyncSourcesMaxConcurrency { get; set; } = 2;
    public int PosterWorkers { get; set; } = 1;
    public string ProviderRateLimitMode { get; set; } = "auto";
    public ProviderConcurrencyManualSettings ProviderConcurrencyManual { get; set; } = new();
    public int SyncRunTimeoutMinutes { get; set; } = 10;
    public IReadOnlyList<string> ConfiguredProviders { get; set; } = [];
}

public sealed class ProviderConcurrencyManualSettings
{
    public int Tmdb { get; set; } = 2;
    public int Igdb { get; set; } = 1;
    public int Fanart { get; set; } = 1;
    public int Tvmaze { get; set; } = 1;
    public int Others { get; set; } = 1;
}
