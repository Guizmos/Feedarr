import { tr } from "../../app/uiText.js";
import InfoTooltip from "../../ui/InfoTooltip.jsx";
import React, { useState } from "react";
import SettingsLogging from "./SettingsLogging.jsx";
import MatchingReplayPanel from "./MatchingReplayPanel.jsx";
import HistoryRetentionMaintenance from "./HistoryRetentionMaintenance.jsx";
import AutomaticHistoryMaintenance from "./AutomaticHistoryMaintenance.jsx";
import Modal from "../../ui/Modal.jsx";
import SectionNavigation from "../../ui/SectionNavigation.jsx";
import AppIcon from "../../ui/AppIcon.jsx";
import { fmtBytes } from "./settingsUtils.js";
import { getMaintenancePerformanceNotice, getVisibleMaintenanceProviderRows } from "./hooks/useMaintenanceSettings.js";

function fmtUptime(seconds) {
  if (!seconds || seconds <= 0) return "0s";
  const d = Math.floor(seconds / 86400);
  const h = Math.floor((seconds % 86400) / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  if (d > 0) return `${d}j ${h}h ${m}m`;
  if (h > 0) return `${h}h ${m}m`;
  return `${m}m`;
}

function BtnSpinner() {
  return <AppIcon name="progress_activity" className="iconbtn--spin" size={14} style={{ marginRight: 6, verticalAlign: "middle" }} />;
}

function ActionRow({ label, description, keepDescriptionVisible = false, buttonLabel, loadingLabel, loading, disabled, onClick, result }) {
  return (
    <div className="indexer-card">
      <div className="indexer-row indexer-row--settings">
        <div>
          <span className="settings-label-info"><span className="indexer-title">{label}</span>{description && !keepDescriptionVisible && <InfoTooltip label={label}>{description}</InfoTooltip>}</span>
          {result && <div className="muted" style={{ fontSize: 12, marginTop: 4, color: "var(--success, #4caf50)" }}>{result}</div>}
        </div>
        <div className="indexer-actions">
          <button className="btn" type="button" onClick={onClick} disabled={loading || disabled}>
            {loading && <BtnSpinner />}
            {loading ? (loadingLabel || "...") : (buttonLabel || "Exécuter")}
          </button>
        </div>
      </div>
      {description && keepDescriptionVisible && <p className="settings-help">{description}</p>}
    </div>
  );
}

function AdvancedSelectRow({
  title,
  hint,
  keepHintVisible = false,
  value,
  onChange,
  options,
  dirty,
  pulseClass,
  error,
  disabled,
  suffix,
}) {
  return (
    <div className={`indexer-card${pulseClass}${disabled ? " is-disabled" : ""}`}>
      <div className="indexer-row indexer-row--settings">
        <div>
          <span className="indexer-title settings-label-info">
            {title}
            {suffix && <span className="maintenance-advanced__suffix">{suffix}</span>}
            {hint && !keepHintVisible && <InfoTooltip label={title}>{hint}</InfoTooltip>}
          </span>
        </div>
        <div className="indexer-actions">
          {dirty && <span className="indexer-status">À sauvegarder</span>}
          <select value={String(value)} onChange={onChange} disabled={disabled}>
            {options.map((option) => (
              <option key={option.value} value={String(option.value)}>
                {option.label}
              </option>
            ))}
          </select>
        </div>
      </div>
      {hint && keepHintVisible && <p className="settings-help">{hint}</p>}
      {error && <div className="settings-help" style={{ color: "var(--danger, #ef4444)" }}>{error}</div>}
    </div>
  );
}

function AdvancedNotice({ notice }) {
  return (
    <div className={`maintenance-advanced__notice maintenance-advanced__notice--${notice.tone}`}>
      <div className="maintenance-advanced__noticeTitle">{notice.title}</div>
      <div className="maintenance-advanced__noticeMessage">{notice.message}</div>
    </div>
  );
}

const MANUAL_PROVIDER_ROWS = [
  { key: "tmdb", title: "TMDB", max: 3, errorKey: "providerConcurrencyManual.tmdb" },
  { key: "igdb", title: "IGDB", max: 2, errorKey: "providerConcurrencyManual.igdb" },
  { key: "fanart", title: "Fanart", max: 2, errorKey: "providerConcurrencyManual.fanart" },
  { key: "tvmaze", title: "TVMaze", max: 2, errorKey: "providerConcurrencyManual.tvmaze" },
  { key: "others", title: "Autres", max: 2, errorKey: "providerConcurrencyManual.others", alwaysVisible: true },
];

const maintenanceTabs = [
  { id: "general", label: "Général", panelId: "settings-maintenance-panel-system" },
  { id: "database", label: "Base de données", panelId: "settings-maintenance-panel-system" },
  { id: "posters", label: "Posters" },
  { id: "history", label: "Historique" },
  { id: "logging", label: "Journalisation" },
  { id: "advanced", label: "Avancés" },
];

function MaintenanceCard({ title, children }) {
  return <section className="settings-card">
    <div className="settings-card__title">{title}</div>
    <div className="indexer-list">{children}</div>
  </section>;
}

function StatisticsRows({ loading, items }) {
  if (loading) return <p className="settings-help">Chargement…</p>;
  if (!items) return <p className="settings-help">Statistiques indisponibles.</p>;
  return items.map(([label, value]) => (
    <div className="indexer-card" key={label}>
      <div className="indexer-row indexer-row--settings">
        <span className="indexer-title">{label}</span>
        <div className="indexer-actions">{value}</div>
      </div>
    </div>
  ));
}

export default function SettingsMaintenance({
  // Cache
  clearCacheOpen, clearCacheLoading, setClearCacheOpen, handleClearCache,
  // Selective purge
  purgeSelectiveOpen, setPurgeSelectiveOpen, purgeSelectiveLoading,
  purgeScope, setPurgeScope, purgeOlderThanDays, setPurgeOlderThanDays,
  purgeSelectiveResult, handlePurgeSelective,
  // Vacuum
  vacuumOpen, setVacuumOpen, vacuumLoading, vacuumResult, handleVacuum,
  // Stats
  stats, statsLoading,
  // Orphan cleanup
  cleanupPostersOpen, setCleanupPostersOpen, cleanupPostersLoading, cleanupPostersResult, handleCleanupPosters,
  // Test providers
  testProvidersLoading, testProvidersResults, handleTestProviders,
  // Reparse
  reparseOpen, setReparseOpen, reparseLoading, reparseResult, handleReparse,
  // Duplicates
  duplicatesLoading, duplicatesResult, handleDetectDuplicates,
  duplicatesPurgeOpen, setDuplicatesPurgeOpen, duplicatesPurgeLoading, handlePurgeDuplicates,
  // Advanced maintenance settings
  loggingSettings,
  maintenanceSettings,
  maintenanceSettingsLoaded,
  setMaintenanceSettings,
  initialMaintenanceSettings,
  maintenanceFieldErrors,
  maintenanceSaveError,
  maintenancePulseKinds,
  restoreRecommendedDefaults,
}) {
  const [activeTab, setActiveTab] = useState("general");
  const [loggingOpened, setLoggingOpened] = useState(false);
  const [historyBusy, setHistoryBusy] = useState(false);
  const otherLoading = clearCacheLoading || purgeSelectiveLoading || vacuumLoading
    || cleanupPostersLoading || testProvidersLoading || reparseLoading
    || duplicatesLoading || duplicatesPurgeLoading;
  const anyLoading = otherLoading || historyBusy;
  const notice = getMaintenancePerformanceNotice(maintenanceSettings);
  const advancedEnabled = !!maintenanceSettings?.maintenanceAdvancedOptionsEnabled;
  const manualRateLimits = maintenanceSettings?.providerRateLimitMode === "manual";
  const configuredProviders = Array.isArray(maintenanceSettings?.configuredProviders)
    ? maintenanceSettings.configuredProviders
    : null;
  const visibleManualProviders = getVisibleMaintenanceProviderRows(maintenanceSettings, MANUAL_PROVIDER_ROWS);
  const showEmptyConfiguredProviders = configuredProviders != null && configuredProviders.length === 0;

  const pulseClass = (key) => {
    const kind = maintenancePulseKinds?.[key];
    return kind === "err" ? " pulse-err" : kind === "ok" ? " pulse-ok" : "";
  };

  const isDirty = (key) => {
    switch (key) {
      case "maintenance.maintenanceAdvancedOptionsEnabled":
        return !!maintenanceSettings?.maintenanceAdvancedOptionsEnabled !== !!initialMaintenanceSettings?.maintenanceAdvancedOptionsEnabled;
      case "maintenance.syncSourcesMaxConcurrency":
        return Number(maintenanceSettings?.syncSourcesMaxConcurrency) !== Number(initialMaintenanceSettings?.syncSourcesMaxConcurrency);
      case "maintenance.posterWorkers":
        return Number(maintenanceSettings?.posterWorkers) !== Number(initialMaintenanceSettings?.posterWorkers);
      case "maintenance.providerRateLimitMode":
        return String(maintenanceSettings?.providerRateLimitMode || "auto") !== String(initialMaintenanceSettings?.providerRateLimitMode || "auto");
      case "maintenance.providerConcurrencyManual.tmdb":
        return Number(maintenanceSettings?.providerConcurrencyManual?.tmdb) !== Number(initialMaintenanceSettings?.providerConcurrencyManual?.tmdb);
      case "maintenance.providerConcurrencyManual.igdb":
        return Number(maintenanceSettings?.providerConcurrencyManual?.igdb) !== Number(initialMaintenanceSettings?.providerConcurrencyManual?.igdb);
      case "maintenance.providerConcurrencyManual.fanart":
        return Number(maintenanceSettings?.providerConcurrencyManual?.fanart) !== Number(initialMaintenanceSettings?.providerConcurrencyManual?.fanart);
      case "maintenance.providerConcurrencyManual.tvmaze":
        return Number(maintenanceSettings?.providerConcurrencyManual?.tvmaze) !== Number(initialMaintenanceSettings?.providerConcurrencyManual?.tvmaze);
      case "maintenance.providerConcurrencyManual.others":
        return Number(maintenanceSettings?.providerConcurrencyManual?.others) !== Number(initialMaintenanceSettings?.providerConcurrencyManual?.others);
      case "maintenance.syncRunTimeoutMinutes":
        return Number(maintenanceSettings?.syncRunTimeoutMinutes) !== Number(initialMaintenanceSettings?.syncRunTimeoutMinutes);
      default:
        return false;
    }
  };

  const setManualValue = (field, value) => {
    setMaintenanceSettings((current) => ({
      ...current,
      providerConcurrencyManual: {
        ...current.providerConcurrencyManual,
        [field]: Number(value),
      },
    }));
  };

  return (
    <section className="system-section settings-grid">
      <SectionNavigation id="settings-maintenance" label="Sections Maintenance" sections={maintenanceTabs} value={activeTab}
        onChange={value => { setActiveTab(value); if (value === "logging") setLoggingOpened(true); }} />

      <div className="settings-grid">
        <div className="section-navigation-panel" id="settings-maintenance-panel-logging" role="tabpanel" aria-labelledby="settings-maintenance-tab-logging" hidden={activeTab !== "logging"} tabIndex={0}>
          {loggingOpened && <SettingsLogging settings={loggingSettings} />}
        </div>
        <div className="section-navigation-panel settings-grid" role="tabpanel" id="settings-maintenance-panel-system" aria-labelledby={`settings-maintenance-tab-${activeTab === "database" ? "database" : "general"}`} hidden={activeTab !== "general" && activeTab !== "database"} tabIndex={0}>
        <AutomaticHistoryMaintenance
          panel={activeTab} databaseSize={stats?.dbSizeMB}
          settings={maintenanceSettings} initialSettings={initialMaintenanceSettings}
          settingsLoaded={maintenanceSettingsLoaded} setSettings={setMaintenanceSettings}
          disabled={anyLoading} saveError={maintenanceSaveError} fieldErrors={maintenanceFieldErrors}
        />
        <div hidden={activeTab !== "database"}><MaintenanceCard title="Optimisation">
          <ActionRow
            label="Optimiser la base de données"
            description={tr("Lance un VACUUM pour récupérer de l’espace.", "Runs VACUUM to reclaim disk space.")}
            loading={vacuumLoading}
            loadingLabel="Optimisation..."
            onClick={() => setVacuumOpen(true)}
            disabled={anyLoading}
            result={vacuumResult ? `${vacuumResult.dbSizeBefore} MB → ${vacuumResult.dbSizeAfter} MB (${vacuumResult.savedMB} MB récupérés)` : null}
          />
        </MaintenanceCard></div>
        </div>
        <div className="section-navigation-panel" id="settings-maintenance-panel-posters" role="tabpanel" aria-labelledby="settings-maintenance-tab-posters" hidden={activeTab !== "posters"} tabIndex={0}><MaintenanceCard title="Stockage et nettoyage des posters">
          <StatisticsRows loading={statsLoading} items={stats && [
            ["Posters en cache", `${stats.posterCount ?? 0} (${stats.posterSizeMB ?? 0} MB)`],
            ["Posters manquants", stats.missingPosterCount?.toLocaleString() ?? "0"],
            ["Posters orphelins", stats.orphanedPosterCount?.toLocaleString() ?? "0"],
          ]} />
          <ActionRow
            label="Supprimer tous les posters en cache"
            keepDescriptionVisible
            description="Supprime les posters téléchargés localement."
            loading={clearCacheLoading}
            loadingLabel="Suppression..."
            onClick={() => setClearCacheOpen(true)}
            disabled={anyLoading || (stats && stats.posterCount === 0)}
          />
          {advancedEnabled && (
            <ActionRow
              label="Nettoyer posters orphelins"
              keepDescriptionVisible
            description="Supprime les fichiers de posters non référencés en base"
              loading={cleanupPostersLoading}
              loadingLabel="Nettoyage..."
              onClick={() => setCleanupPostersOpen(true)}
              disabled={anyLoading || (stats && stats.orphanedPosterCount === 0)}
              result={cleanupPostersResult ? `${cleanupPostersResult.deleted} supprimés / ${cleanupPostersResult.scanned} scannés (${fmtBytes(cleanupPostersResult.freedBytes) || "0 B"} libérés)` : null}
            />
          )}
        </MaintenanceCard></div>
        <div className="section-navigation-panel" id="settings-maintenance-panel-history" role="tabpanel" aria-labelledby="settings-maintenance-tab-history" hidden={activeTab !== "history"} tabIndex={0}>
          <div className="settings-grid">
            <MaintenanceCard title="Historique et rétention">
              <StatisticsRows loading={statsLoading} items={stats && [
                ["Releases en base", stats.releasesCount?.toLocaleString() ?? "—"],
                ["Sources", `${stats.activeSourcesCount ?? 0} actives / ${stats.sourcesCount ?? 0} total`],
                ["Cache de matching", `${stats.matchCacheCount?.toLocaleString() ?? 0} entrées`],
                ["Entités média", stats.mediaEntityCount?.toLocaleString() ?? "0"],
                ["Logs d’activité", stats.activityCount?.toLocaleString() ?? "0"],
                ...(stats.releasesPerCategory?.length ? [["Par catégorie",
                  stats.releasesPerCategory.map(c => <span key={c.category} className="cat-bubble">{c.category}: {c.count}</span>)]] : []),
              ]} />
              <HistoryRetentionMaintenance disabled={otherLoading} onBusyChange={setHistoryBusy} />
              {advancedEnabled && (
                <ActionRow
                  label="Purger logs"
                  keepDescriptionVisible
            description="Supprime les logs d'activité (tous, historique ou logs uniquement)"
                  loading={purgeSelectiveLoading}
                  loadingLabel="Suppression..."
                  onClick={() => setPurgeSelectiveOpen(true)}
                  disabled={anyLoading || (stats && stats.activityCount === 0)}
                  result={purgeSelectiveResult?.deleted >= 0 ? `${purgeSelectiveResult.deleted} entrées supprimées` : null}
                />
              )}
            </MaintenanceCard>
          </div>
        </div>
        <div className="section-navigation-panel" id="settings-maintenance-panel-advanced" role="tabpanel" aria-labelledby="settings-maintenance-tab-advanced" hidden={activeTab !== "advanced"} tabIndex={0}>
          <div className="settings-grid">
            <MaintenanceCard title="Diagnostics et opérations techniques">
              <StatisticsRows loading={statsLoading} items={stats && [
                ["Doublons détectés", stats.duplicateCount?.toLocaleString() ?? "0"],
                ["Temps depuis le démarrage", fmtUptime(stats.uptimeSeconds)],
              ]} />
              {advancedEnabled ? <>
                <div className="indexer-card">
                  <div className="indexer-row indexer-row--settings">
                    <div>
                      <span className="settings-label-info"><span className="indexer-title">Tester connectivité providers</span><InfoTooltip label={tr("Connectivité", "Connectivity")}>{tr("Vérifie la connexion TMDB, TvMaze, Fanart, IGDB", "Checks connectivity to TMDB, TvMaze, Fanart and IGDB.")}</InfoTooltip></span>
                      {testProvidersResults && (
                        <div style={{ marginTop: 6, display: "flex", gap: 12, flexWrap: "wrap" }}>
                          {testProvidersResults.map((r) => (
                            <span key={r.provider} style={{
                              fontSize: 12,
                              padding: "2px 8px",
                              borderRadius: 4,
                              background: r.ok ? "var(--success-bg, rgba(76,175,80,0.15))" : "var(--danger-bg, rgba(244,67,54,0.15))",
                              color: r.ok ? "var(--success, #4caf50)" : "var(--danger, #f44336)",
                            }}>
                              {r.provider.toUpperCase()} {r.ok ? "OK" : "ERREUR"} ({r.elapsedMs}ms)
                            </span>
                          ))}
                        </div>
                      )}
                    </div>
                    <div className="indexer-actions">
                      <button className="btn" type="button" onClick={handleTestProviders} disabled={testProvidersLoading || anyLoading}>
                        {testProvidersLoading && <BtnSpinner />}
                        {testProvidersLoading ? "Test..." : "Tester"}
                      </button>
                    </div>
                  </div>
                </div>

                {/* 6. Re-parser les titres */}
                <ActionRow
                  label="Re-parser les titres"
                  description={tr("Recalcule les métadonnées de toutes les releases (titre, saison, résolution...)", "Recalculates metadata for all releases: title, season, resolution and more.")}
                  loading={reparseLoading}
                  loadingLabel="Re-parsing..."
                  onClick={() => setReparseOpen(true)}
                  disabled={anyLoading || (stats && stats.releasesCount === 0)}
                  result={reparseResult ? `${reparseResult.updated} / ${reparseResult.total} releases mises à jour` : null}
                />

                {/* 7. Doublons */}
                <div className="indexer-card">
                  <div className="indexer-row indexer-row--settings">
                    <div>
                      <span className="settings-label-info"><span className="indexer-title">Détecter les doublons</span><InfoTooltip label={tr("Détection des doublons", "Duplicate detection")}>{tr("Identifie les releases en double par source. La suppression nécessite le bouton Purger et une confirmation.", "Finds duplicate releases per source. Deletion requires the Purge button and confirmation.")}</InfoTooltip></span>
                      {duplicatesResult && !duplicatesResult.purged && (
                        <div className="muted" style={{ fontSize: 12, marginTop: 4, color: "var(--warning, #ff9800)" }}>
                          {duplicatesResult.groupsFound} groupes, {duplicatesResult.duplicatesCount} doublons détectés
                        </div>
                      )}
                      {duplicatesResult?.purged && (
                        <div className="muted" style={{ fontSize: 12, marginTop: 4, color: "var(--success, #4caf50)" }}>
                          {duplicatesResult.deleted} doublons supprimés
                        </div>
                      )}
                    </div>
                    <div className="indexer-actions" style={{ display: "flex", gap: 6 }}>
                      <button className="btn" type="button" onClick={handleDetectDuplicates} disabled={duplicatesLoading || anyLoading}>
                        {duplicatesLoading && <BtnSpinner />}
                        {duplicatesLoading ? "Analyse..." : "Analyser"}
                      </button>
                      {duplicatesResult && duplicatesResult.duplicatesCount > 0 && !duplicatesResult.purged && (
                        <button className="btn btn-danger" type="button" onClick={() => setDuplicatesPurgeOpen(true)} disabled={duplicatesPurgeLoading || anyLoading}>
                          Purger
                        </button>
                      )}
                    </div>
                  </div>
                </div>
              </> : <p className="settings-help">Activez « Options avancées » dans la barre d’actions pour accéder aux opérations techniques.</p>}
            </MaintenanceCard>
            {advancedEnabled && <MatchingReplayPanel />}
            {advancedEnabled && (
              <MaintenanceCard title="Performance et concurrence">
                {maintenanceSaveError && <p className="settings-help" role="alert">{maintenanceSaveError}</p>}
                <div className="indexer-card">
                  <div className="indexer-row indexer-row--settings">
                    <span className="settings-label-info"><span className="indexer-title">Valeurs recommandées</span><InfoTooltip label={tr("Valeurs recommandées", "Recommended values")}>{tr("Rétablit les valeurs recommandées de maintenance. Des valeurs élevées peuvent augmenter la charge SQLite, réseau et disque. Enregistrez pour appliquer les modifications.", "Restores recommended maintenance values. Higher values may increase SQLite, network and disk load. Save to apply changes.")}</InfoTooltip></span>
                    <div className="indexer-actions">
                      <button className="btn" type="button" onClick={restoreRecommendedDefaults}>Restaurer</button>
                    </div>
                  </div>
                </div>
                <AdvancedSelectRow
                  title="Sync sources max concurrency"
                  hint={tr("Pilote directement la sync parallèle des sources déjà active côté backend.", "Controls how many sources can synchronize in parallel.")}
                  value={maintenanceSettings.syncSourcesMaxConcurrency}
                  onChange={(e) => setMaintenanceSettings((current) => ({ ...current, syncSourcesMaxConcurrency: Number(e.target.value) }))}
                  options={[1, 2, 3, 4].map((value) => ({ value, label: String(value) }))}
                  dirty={isDirty("maintenance.syncSourcesMaxConcurrency")}
                  pulseClass={pulseClass("maintenance.syncSourcesMaxConcurrency")}
                  error={maintenanceFieldErrors?.syncSourcesMaxConcurrency}
                />

                <AdvancedSelectRow
                  title="Poster workers"
                  hint={tr("Valeur persistée pour les prochaines étapes, sans effet runtime pour l'instant.", "Saved for future steps; currently has no runtime effect.")}
                  value={maintenanceSettings.posterWorkers}
                  onChange={(e) => setMaintenanceSettings((current) => ({ ...current, posterWorkers: Number(e.target.value) }))}
                  options={[1, 2].map((value) => ({ value, label: String(value) }))}
                  dirty={isDirty("maintenance.posterWorkers")}
                  pulseClass={pulseClass("maintenance.posterWorkers")}
                  error={maintenanceFieldErrors?.posterWorkers}
                />

                <AdvancedSelectRow
                  title="Rate-limit providers"
                  hint={tr("Mode simple global pour préparer les limiteurs par provider.", "Global mode preparing provider-specific rate limits.")}
                  value={maintenanceSettings.providerRateLimitMode}
                  onChange={(e) => setMaintenanceSettings((current) => ({ ...current, providerRateLimitMode: e.target.value }))}
                  options={[
                    { value: "auto", label: "Auto" },
                    { value: "manual", label: "Manuel" },
                  ]}
                  dirty={isDirty("maintenance.providerRateLimitMode")}
                  pulseClass={pulseClass("maintenance.providerRateLimitMode")}
                  error={maintenanceFieldErrors?.providerRateLimitMode}
                />

                {manualRateLimits && (
                  <>
                    {showEmptyConfiguredProviders ? (
                      <div className="indexer-card">
                        <div className="indexer-row indexer-row--settings">
                          <div>
                            <span className="indexer-title">Providers manuels</span>
                            <div className="muted" style={{ fontSize: 12, marginTop: 2 }}>
                              Aucun provider configuré. Ajoute un provider pour afficher ces options.
                            </div>
                          </div>
                        </div>
                      </div>
                    ) : (
                      visibleManualProviders.map((provider) => (
                        <AdvancedSelectRow
                          key={provider.key}
                          title={provider.title}
                          value={maintenanceSettings.providerConcurrencyManual[provider.key]}
                          onChange={(e) => setManualValue(provider.key, e.target.value)}
                          options={Array.from({ length: provider.max }, (_, index) => ({ value: index + 1, label: String(index + 1) }))}
                          dirty={isDirty(`maintenance.providerConcurrencyManual.${provider.key}`)}
                          pulseClass={pulseClass(`maintenance.providerConcurrencyManual.${provider.key}`)}
                          error={maintenanceFieldErrors?.[provider.errorKey]}
                        />
                      ))
                    )}
                  </>
                )}

                <AdvancedSelectRow
                  title="Sync run timeout minutes"
                  hint={tr("Préparation du budget global de sync. Persisté maintenant, appliqué plus tard.", "Prepares the overall synchronization budget. Saved now, applied later.")}
                  value={maintenanceSettings.syncRunTimeoutMinutes}
                  onChange={(e) => setMaintenanceSettings((current) => ({ ...current, syncRunTimeoutMinutes: Number(e.target.value) }))}
                  options={[3, 5, 10, 15, 20, 25, 30].map((value) => ({ value, label: String(value) }))}
                  dirty={isDirty("maintenance.syncRunTimeoutMinutes")}
                  pulseClass={pulseClass("maintenance.syncRunTimeoutMinutes")}
                  error={maintenanceFieldErrors?.syncRunTimeoutMinutes}
                />
                <AdvancedNotice notice={notice} />
              </MaintenanceCard>
            )}
          </div>
        </div>
      </div>

      {/* MODAL: CLEAR CACHE */}
      <Modal open={clearCacheOpen} title="Supprimer tous les posters en cache" onClose={() => setClearCacheOpen(false)} width={520}>
        <div style={{ padding: 12 }}>
          <div style={{ fontWeight: 700, marginBottom: 8 }}>Confirmer la suppression ?</div>
          <div className="muted" style={{ marginBottom: 12 }}>
            Cette action va supprimer tous les posters téléchargés localement.
            Elle ne nettoie pas uniquement les orphelins.
            Ils seront re-téléchargés automatiquement lors du prochain affichage.
          </div>
          <div className="formactions">
            <button className="btn btn-danger" type="button" onClick={handleClearCache} disabled={clearCacheLoading}>
              {clearCacheLoading && <BtnSpinner />}{clearCacheLoading ? "Suppression..." : "Confirmer"}
            </button>
            <button className="btn" type="button" onClick={() => setClearCacheOpen(false)} disabled={clearCacheLoading}>Annuler</button>
          </div>
        </div>
      </Modal>

      {/* MODAL: SELECTIVE PURGE LOGS */}
      <Modal open={purgeSelectiveOpen} title="Purger les logs" onClose={() => setPurgeSelectiveOpen(false)} width={520}>
        <div style={{ padding: 12 }}>
          <div style={{ fontWeight: 700, marginBottom: 8 }}>Options de purge</div>
          <div className="field" style={{ marginBottom: 12 }}>
            <label className="muted" style={{ display: "block", marginBottom: 4 }}>Scope</label>
            <select value={purgeScope} onChange={(e) => setPurgeScope(e.target.value)} style={{ width: "100%" }}>
              <option value="all">Tous les logs</option>
              <option value="history">Historique (sync uniquement)</option>
              <option value="logs">Logs (hors sync)</option>
            </select>
          </div>
          <div className="field" style={{ marginBottom: 12 }}>
            <label className="muted" style={{ display: "block", marginBottom: 4 }}>Plus vieux que (jours) — laisser vide pour tout supprimer</label>
            <input
              type="number"
              min="1"
              placeholder="ex: 30"
              value={purgeOlderThanDays}
              onChange={(e) => setPurgeOlderThanDays(e.target.value)}
              style={{ width: "100%" }}
            />
          </div>
          <div className="formactions">
            <button className="btn btn-danger" type="button" onClick={handlePurgeSelective} disabled={purgeSelectiveLoading}>
              {purgeSelectiveLoading && <BtnSpinner />}{purgeSelectiveLoading ? "Suppression..." : "Purger"}
            </button>
            <button className="btn" type="button" onClick={() => setPurgeSelectiveOpen(false)} disabled={purgeSelectiveLoading}>Annuler</button>
          </div>
        </div>
      </Modal>

      {/* MODAL: VACUUM */}
      <Modal open={vacuumOpen} title="Optimiser la base de données" onClose={() => setVacuumOpen(false)} width={520}>
        <div style={{ padding: 12 }}>
          <div style={{ fontWeight: 700, marginBottom: 8 }}>Confirmer l'optimisation ?</div>
          <div className="muted" style={{ marginBottom: 12 }}>
            Cette action exécute un VACUUM SQLite pour compacter la base de données et récupérer l'espace disque.
            L'opération peut prendre quelques secondes.
          </div>
          <div className="formactions">
            <button className="btn btn-accent" type="button" onClick={handleVacuum} disabled={vacuumLoading}>
              {vacuumLoading && <BtnSpinner />}{vacuumLoading ? "Optimisation..." : "Confirmer"}
            </button>
            <button className="btn" type="button" onClick={() => setVacuumOpen(false)} disabled={vacuumLoading}>Annuler</button>
          </div>
        </div>
      </Modal>

      {/* MODAL: CLEANUP POSTERS */}
      <Modal open={cleanupPostersOpen} title="Nettoyer les posters orphelins" onClose={() => setCleanupPostersOpen(false)} width={520}>
        <div style={{ padding: 12 }}>
          <div style={{ fontWeight: 700, marginBottom: 8 }}>Confirmer le nettoyage ?</div>
          <div className="muted" style={{ marginBottom: 12 }}>
            Cette action va scanner le dossier de posters et supprimer les fichiers qui ne sont plus
            référencés par aucune release en base. Cette action est définitive.
          </div>
          <div className="formactions">
            <button className="btn btn-danger" type="button" onClick={handleCleanupPosters} disabled={cleanupPostersLoading}>
              {cleanupPostersLoading && <BtnSpinner />}{cleanupPostersLoading ? "Nettoyage..." : "Confirmer"}
            </button>
            <button className="btn" type="button" onClick={() => setCleanupPostersOpen(false)} disabled={cleanupPostersLoading}>Annuler</button>
          </div>
        </div>
      </Modal>

      {/* MODAL: REPARSE */}
      <Modal open={reparseOpen} title="Re-parser les titres" onClose={() => setReparseOpen(false)} width={520}>
        <div style={{ padding: 12 }}>
          <div style={{ fontWeight: 700, marginBottom: 8 }}>Confirmer le re-parsing ?</div>
          <div className="muted" style={{ marginBottom: 12 }}>
            Cette action va re-parser tous les titres de releases pour recalculer les métadonnées
            (titre nettoyé, saison, épisode, résolution, codec, etc.). Utile après une mise à jour du parser.
            L'opération peut prendre un moment selon le nombre de releases.
          </div>
          <div className="formactions">
            <button className="btn btn-accent" type="button" onClick={handleReparse} disabled={reparseLoading}>
              {reparseLoading && <BtnSpinner />}{reparseLoading ? "Re-parsing..." : "Confirmer"}
            </button>
            <button className="btn" type="button" onClick={() => setReparseOpen(false)} disabled={reparseLoading}>Annuler</button>
          </div>
        </div>
      </Modal>

      {/* MODAL: PURGE DUPLICATES */}
      <Modal open={duplicatesPurgeOpen} title="Purger les doublons" onClose={() => setDuplicatesPurgeOpen(false)} width={520}>
        <div style={{ padding: 12 }}>
          <div style={{ fontWeight: 700, marginBottom: 8 }}>Confirmer la suppression des doublons ?</div>
          <div className="muted" style={{ marginBottom: 12 }}>
            Cette action supprimera les doublons encore confirmés, jusqu’à {duplicatesResult?.duplicatesCount ?? 0} releases.
            La release conservée est choisie pour préserver les métadonnées et associations existantes.
            Cette action est définitive.
          </div>
          <div className="formactions">
            <button className="btn btn-danger" type="button" onClick={handlePurgeDuplicates} disabled={duplicatesPurgeLoading}>
              {duplicatesPurgeLoading && <BtnSpinner />}{duplicatesPurgeLoading ? "Suppression..." : "Purger"}
            </button>
            <button className="btn" type="button" onClick={() => setDuplicatesPurgeOpen(false)} disabled={duplicatesPurgeLoading}>Annuler</button>
          </div>
        </div>
      </Modal>
    </section>
  );
}
