import { tr } from "../../app/uiText.js";
import InfoTooltip from "../../ui/InfoTooltip.jsx";
import React, { useCallback, useEffect, useState } from "react";
import { apiGet } from "../../api/client.js";
import Modal from "../../ui/Modal.jsx";
import AppIcon from "../../ui/AppIcon.jsx";
import { getActiveUiLanguage } from "../../app/locale.js";
import "./AutomaticHistoryMaintenance.css";
import "../../ui/MetricTiles.css";
import ToggleSwitch from "../../ui/ToggleSwitch.jsx";
import { fmtBytes } from "./settingsUtils.js";

const deferredLabels = {
  maintenance_busy: "Une autre maintenance est en cours.",
  backup_or_restore_busy: "Une sauvegarde ou restauration est en cours.",
  time_budget: "Budget de 30 secondes atteint ; reprise au prochain passage.",
  interrupted: "Passage interrompu ; progression conservée.",
  cycle_error: "Une erreur a interrompu le passage ; progression conservée.",
};
const reasons = {
  "entity:release": "Entités utilisées, y compris sur sources désactivées",
  "entity:manual_correction": "Corrections manuelles", "entity:manual_match": "Verrous manuels",
  "entity:unknown_provenance": "Provenance historique inconnue", "entity:p4_provenance": "Preuves de réutilisation conservées",
  "entity:arr_association": "Associations Arr", "entity:request_identity": "Identités de requête",
  "entity:other_dependency": "Dépendances métier", "entity:unknown_data": "Données inconnues",
  "entity:manual_metadata": "Traces manuelles", "entity:grace_period": "Entités récentes",
  "entity:active_publication": "Publication d’image en cours", "entity:changed_before_delete": "Entités modifiées pendant l’analyse",
  "poster:database_reference": "Images encore référencées", "poster:unknown_or_manual_file": "Images manuelles ou inconnues",
  "poster:file_grace_period": "Images récentes", "poster:active_publication": "Publication d’image en cours",
  "poster:symlink": "Liens symboliques", "poster:attempt_limit": "Limite de tentatives atteinte",
  "store:database_reference": "Stores encore référencés", "store:store_busy": "Stores occupés",
  "store:active_publication": "Publication de store en cours", "store:symlink": "Liens symboliques",
  "resource:reconstructible_store": "Copies dérivées reconstructibles", "resource:active_publication": "Publication protégée",
  "resource:store_busy": "Ressource occupée", "resource:physical_candidate_limit": "Budget de candidats atteint",
  "resource:changed_before_detach": "Ressource modifiée pendant l’analyse", "resource:unknown_store_content": "Contenu de store inconnu",
  "resource:original_not_corroborated": "Copie originale non corroborée", "resource:source_grace_period": "Source récente",
  "resource:store_grace_period": "Copie dérivée récente", "resource:symlink": "Lien symbolique protégé",
};
const logReasons = {
  unknown_data: "Logs avec données inconnues", business_dependency: "Logs liés à une dépendance métier",
  manual_or_durable_trace: "Traces manuelles ou durables", unknown_provenance: "Logs historiques ou non reconnus",
  grace_period: "Logs dans leur délai de conservation",
};
const retentionFields = [
  {
    key: "releaseRetentionDays", id: "maintenance-release-days", maximum: 365, fallback: 30,
    label: "Conservation des releases (jours)", labelEn: "Release retention (days)",
    tooltip: "Âge des releases", tooltipEn: "Release age",
    help: "Le délai court depuis la publication ou la première observation locale. L’expiration exige sa propre autorisation.",
    helpEn: "The interval starts at publication or first local observation. Expiration requires separate authorization.",
  },
  {
    key: "technicalLogRetentionDays", id: "maintenance-log-days", maximum: 3650, fallback: 90,
    label: "Conserver les logs techniques pendant (jours)", labelEn: "Keep technical logs for (days)",
    tooltip: "Logs techniques", tooltipEn: "Technical logs",
    help: "Durée de conservation des logs techniques reconnus. Les diagnostics ILogger ont leurs propres limites dans Journalisation.",
    helpEn: "Retention of recognized technical logs. ILogger diagnostics have separate limits under Logging.",
  },
  {
    key: "historicalEntityRetentionDays", id: "maintenance-entity-days", maximum: 365, fallback: 30,
    label: "Conservation des entités historiques (jours)", labelEn: "Historical entity retention (days)",
    tooltip: "Entités historiques", tooltipEn: "Historical entities",
    help: "Le délai court depuis la dernière utilisation ou modification prise en compte. Seules les entités de provenance automatique, orphelines et sans dépendance sont éligibles. Les associations manuelles, les provenances inconnues et les entités référencées, y compris par des sources désactivées, restent protégées. Un délai plus court rend les entités éligibles plus tôt lors des prochains nettoyages autorisés.",
    helpEn: "The interval starts at the last relevant use or change. Only unreferenced entities of automatic origin with no dependencies are eligible. Manual associations, unknown provenance and referenced entities, including those from disabled sources, remain protected. A shorter interval makes entities eligible sooner during subsequent authorized cleanups.",
  },
  {
    key: "orphanPosterRetentionDays", id: "maintenance-poster-days", maximum: 365, fallback: 30,
    label: "Conservation des posters orphelins (jours)", labelEn: "Orphan poster retention (days)",
    tooltip: "Posters orphelins", tooltipEn: "Orphan posters",
    help: "Le délai est calculé d’après la date de modification du fichier. Seuls les fichiers reconnus et sans référence sont éligibles. Les posters manuels, inconnus, référencés ou en cours de publication restent protégés. Un délai plus court rend les fichiers éligibles plus tôt, sans déclencher ni autoriser de suppression.",
    helpEn: "The interval is based on the file modification date. Only recognized, unreferenced files are eligible. Manual, unknown, referenced and actively published posters remain protected. A shorter interval makes files eligible sooner without triggering or authorizing deletion.",
  },
];
function dateLabel(value) {
  if (!value) return "Aucun";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "Indisponible" : date.toLocaleString();
}
function bytesLabel(value) { return value == null ? "Indisponible" : fmtBytes(value); }

function CycleDetails({ report }) {
  if (!report) return <p>Aucun passage enregistré.</p>;

  const cleanup = report.cleanup || {};
  const rows = [
    ...(report.releasesExamined == null ? [] : [{
      label: "Releases", icon: "history", examined: report.releasesExamined, eligible: report.releasesEligible,
      deleted: report.releasesDeleted, help: report.releaseExpirationDryRun ? tr("Expiration en simulation.", "Expiration in dry run.") : undefined,
    }]),
    { label: tr("Entités", "Entities"), icon: "category", examined: report.entitiesExamined, eligible: cleanup.entityCandidates, deleted: cleanup.entitiesDeleted },
    { label: "Posters", icon: "image", examined: cleanup.postersScanned, eligible: cleanup.posterCandidates, deleted: cleanup.postersDeleted,
      help: tr("Fichiers examinés dans la fenêtre bornée du cycle. Les éligibles sont les fichiers candidats au nettoyage, pas l’ensemble des posters en bibliothèque.", "Files examined within this cycle’s bounded window. Eligible means cleanup candidates, not all library posters.") },
    { label: "Stores", icon: "storage", examined: cleanup.storesScanned, eligible: report.storesEligible, deleted: report.storesDeleted },
    { label: tr("Logs techniques", "Technical logs"), icon: "history", examined: report.logsExamined, eligible: report.logsEligible, deleted: report.logsDeleted },
    { label: tr("Statuts Arr", "Arr statuses"), icon: "dns", examined: report.arrStatusesExamined, eligible: report.arrNegativesEligible, deleted: report.arrNegativesDeleted,
      help: tr("Examinés : statuts Arr parcourus. Éligibles et supprimés : uniquement les statuts négatifs obsolètes ; les présences positives restent protégées.", "Examined: Arr statuses scanned. Eligible and deleted: obsolete negative statuses only; positive presence records remain protected.") },
  ];
  // Presentation totals only. Never infer a missing counter as zero or combine
  // global eligibility with bounded-window eligibility.
  const sum = key => rows.every(row => Number.isFinite(row[key])) ? rows.reduce((total, row) => total + row[key], 0) : null;
  const examined = sum("examined"), deleted = sum("deleted");
  const totalHelp = tr("Somme des opérations comptabilisées dans les catégories affichées, pas un nombre d’objets uniques ni un volume disque. Les éligibles ne sont pas additionnés : leur portée diffère selon la catégorie.", "Sum of operations counted in the displayed categories, not unique objects or disk space. Eligible counts are not added because their scope differs by category.");
  const count = value => value == null ? "—" : value.toLocaleString(getActiveUiLanguage());
  const tone = (value, removal = false) => value === 0 || value == null ? "maintenance-cycle__muted" : removal ? "maintenance-cycle__removed" : "";
  const protections = [
    ...Object.entries(cleanup.protectionReasons || {}).map(([reason, count]) =>
      [reason, reasons[reason] || "Donnée ou ressource à préserver", count]),
    ...Object.entries(report.technicalLogClassification || {}).filter(([reason]) => reason !== "eligible").map(([reason, count]) =>
      [`log:${reason}`, logReasons[reason] || "Log à préserver", count]),
  ];

  return <>
    <div className="maintenance-cycle__mode">
      {typeof report.dryRun === "boolean" && <span className="pill">{report.dryRun ? tr("Simulation", "Dry run") : tr("Purge réelle", "Live purge")}</span>}
      {typeof report.derivedStoreEvictionDryRun === "boolean" && <span className="muted">{report.derivedStoreEvictionDryRun ? tr("Copies dérivées : simulation", "Derived copies: dry run") : tr("Copies dérivées : éviction active", "Derived copies: eviction enabled")}</span>}
    </div>
    <dl className="maintenance-cycle__overview">
      {[[tr("Total examiné", "Total examined"), examined, false], [tr("Total supprimé", "Total deleted"), deleted, true], [tr("Erreurs", "Errors"), cleanup.errors, false]].map(([label, value, removal], index) => <div key={label}>
        <dt className="settings-label-info">{label}{index < 2 && <InfoTooltip label={label}>{totalHelp}</InfoTooltip>}</dt>
        <dd className={index === 2 && value > 0 ? "maintenance-cycle__errors" : tone(value, removal)}>{count(value)}</dd>
      </div>)}
    </dl>
    <div className="maintenance-cycle__table-wrap">
      <table className="maintenance-cycle__table">
        <caption className="sr-only">{tr("Résultats du dernier cycle de maintenance", "Last maintenance cycle results")}</caption>
        <thead><tr>{[tr("Catégorie", "Category"), tr("Examinés", "Examined"), tr("Éligibles", "Eligible"), tr("Supprimés", "Deleted")].map(label => <th key={label} scope="col">{label}</th>)}</tr></thead>
        <tbody>{rows.map(row => <tr key={row.label}>
          <th scope="row"><span className="settings-label-info"><AppIcon name={row.icon} size={15} /><span>{row.label}</span>{row.help && <InfoTooltip label={row.label}>{row.help}</InfoTooltip>}</span></th>
          {[row.examined, row.eligible, row.deleted].map((value, index) => <td key={index} className={tone(value, index === 2)}>{count(value)}</td>)}
        </tr>)}</tbody>
        <tfoot><tr><th scope="row"><span className="settings-label-info">Total<InfoTooltip label={tr("Totaux", "Totals")}>{totalHelp}</InfoTooltip></span></th><td className={tone(examined)}>{count(examined)}</td><td className="maintenance-cycle__muted" aria-label={tr("Non additionné : portées différentes", "Not added: different scopes")}>—</td><td className={tone(deleted, true)}>{count(deleted)}</td></tr></tfoot>
      </table>
    </div>
    <dl className="maintenance-cycle__facts maintenance-cycle__additional">
      {[
        [tr("Copies reconstructibles", "Reconstructible copies"), count(cleanup.derivedStoresReconstructible), tr("Copies dérivées validées comme recréables depuis une source originale conservée. En simulation, elles ne sont pas évincées.", "Derived copies verified as recreatable from a retained original source. Dry runs do not evict them.")],
        [tr("Références évincées", "Evicted references"), count(cleanup.derivedStoresDetached), tr("Références aux copies dérivées retirées après validation de leur reconstruction. Ce compteur ne signifie pas que les images originales sont supprimées.", "References to derived copies detached after validating reconstruction. This does not mean original images were deleted.")],
        ...[
          [tr("Posters absents", "Missing posters"), cleanup.missingPosterFiles],
          [tr("Stores absents", "Missing stores"), cleanup.missingStoreDirectories],
          [tr("Échecs de suppression de posters", "Poster deletion failures"), cleanup.posterDeleteFailures],
          [tr("Échecs de suppression de stores", "Store deletion failures"), cleanup.storeDeleteFailures],
          [tr("Posters reportés par le plafond", "Posters deferred by the attempt limit"), cleanup.posterAttemptLimitDeferrals],
        ].filter(([, value]) => Number.isFinite(value)).map(([label, value]) => [label, count(value)]),
        [tr("Volume logique libéré", "Logical space reclaimed"), cleanup.reclaimedBytes == null ? "—" : cleanup.reclaimedBytes === 0 ? "0 B" : bytesLabel(cleanup.reclaimedBytes), tr("Somme des tailles logiques des fichiers supprimés. L’espace disque réellement récupéré peut différer avec la compression, les liens physiques ou les snapshots. Aucun VACUUM automatique.", "Sum of logical sizes of deleted files. Actual recovered disk space may differ with compression, hard links or snapshots. No automatic VACUUM.")],
      ].map(([label, value, help]) => <React.Fragment key={label}><dt className="settings-label-info">{label}{help && <InfoTooltip label={label}>{help}</InfoTooltip>}</dt><dd className={["—", "0", "0 B"].includes(value) ? "maintenance-cycle__muted" : ""}>{value}</dd></React.Fragment>)}
    </dl>
    <details className="maintenance-cycle__technical">
      <summary>Détails techniques et protections</summary>
      <dl className="maintenance-cycle__facts">
        {report.releaseRetentionDays != null && <><dt>{tr("Conservation des releases", "Release retention")}</dt><dd>{report.releaseRetentionDays} {tr("jours", "days")}</dd></>}
        {report.releaseManualCorrections != null && <><dt>{tr("Releases corrigées protégées", "Protected corrected releases")}</dt><dd>{count(report.releaseManualCorrections)}</dd></>}
        {report.releaseUnknownDates != null && <><dt>{tr("Releases sans date exploitable", "Releases without a usable date")}</dt><dd>{count(report.releaseUnknownDates)}</dd></>}
        {cleanup.historicalEntityRetentionDays != null && <><dt>Conservation des entités historiques</dt><dd>{cleanup.historicalEntityRetentionDays} jours</dd></>}
        {cleanup.orphanPosterRetentionDays != null && <><dt>Conservation des posters orphelins</dt><dd>{cleanup.orphanPosterRetentionDays} jours</dd></>}
        {report.directoryNamesEnumerated != null && <><dt>Noms parcourus</dt><dd>{report.directoryNamesEnumerated}</dd></>}
        {report.directoryEnumerationMs != null && <><dt>Durée d’énumération</dt><dd>{(report.directoryEnumerationMs / 1000).toFixed(1)} s</dd></>}
        {protections.map(([reason, label, count]) => <React.Fragment key={reason}><dt>{label}</dt><dd>{count}</dd></React.Fragment>)}
      </dl>
      {!protections.length && <p className="muted">Aucun motif de protection enregistré.</p>}
    </details>
  </>;
}

export default function AutomaticHistoryMaintenance({ settings, initialSettings, settingsLoaded = false,
  setSettings, disabled = false, saveError, fieldErrors, panel = "general", databaseSize }) {
  const [status, setStatus] = useState(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [detailsOpen, setDetailsOpen] = useState(false);
  const closeDetails = useCallback(() => setDetailsOpen(false), []);
  useEffect(() => {
    const controller = new AbortController();
    let current = true;
    apiGet("/api/maintenance/history-maintenance", { signal: controller.signal }).then(data => {
      if (!data || typeof data.automaticHistoryPurgeEnabled !== "boolean") throw new Error("État de maintenance invalide.");
      if (current) { setStatus(data); setError(""); }
    }).catch(e => { if (current) setError(e?.message || "Maintenance indisponible."); })
      .finally(() => { if (current) setLoading(false); });
    return () => { current = false; controller.abort(); };
  }, [refresh]);
  const changeOptIn = useCallback((key, checked) => {
    if (disabled || !settingsLoaded || loading || error) return;
    if (key === "automaticReleaseExpirationEnabled") {
      if (checked && !window.confirm(tr(
        "Autoriser la suppression automatique des releases expirées et le filtrage des flux RSS ? Sans date de publication valide, le délai court depuis le premier import.",
        "Allow automatic deletion of expired releases and RSS filtering? Without a valid publication date, the retention period starts at first import.",
      ))) return;
      setSettings?.(current => ({ ...current, [key]: checked, releaseExpirationConfirmed: checked }));
      return;
    }
    const message = key === "automaticHistoryPurgeEnabled"
      ? "Autoriser les suppressions automatiques bornées d’entités éligibles, fichiers orphelins et logs techniques reconnus ? Les corrections manuelles et données inconnues restent protégées."
      : "Autoriser l’éviction des seules copies dérivées démontrées reconstructibles ? Les images originales et métadonnées restent conservées. La purge automatique doit aussi être activée.";
    if (checked && !window.confirm(message)) return;
    setSettings?.(current => ({ ...current, [key]: checked,
      automaticMaintenanceConfirmed: checked ? true : current.automaticMaintenanceConfirmed }));
  }, [disabled, settingsLoaded, loading, error, setSettings]);
  const report = status?.lastReport;
  const sqlite = status?.sqlite;
  const controlsDisabled = disabled || loading || !settingsLoaded || !!error;
  const pending = settings && initialSettings && (
    (settings.automaticReleaseExpirationEnabled === true) !== (initialSettings.automaticReleaseExpirationEnabled === true) ||
    settings.automaticHistoryPurgeEnabled !== initialSettings.automaticHistoryPurgeEnabled ||
    settings.automaticDerivedStoreEvictionEnabled !== initialSettings.automaticDerivedStoreEvictionEnabled ||
    retentionFields.some(({ key, fallback }) =>
      Number(settings[key] ?? fallback) !== Number(initialSettings[key] ?? fallback))
  );
  return (
    <>
      {panel === "general" && <>
        <section className="settings-card maintenance-status" aria-labelledby="maintenance-state-title">
          <div className="settings-card__title settings-label-info" id="maintenance-state-title">État de la maintenance<InfoTooltip label={tr("Cycle de maintenance", "Maintenance cycle")}>{tr("Premier passage après 5 minutes, puis toutes les heures. Simulation par défaut, budget de 30 secondes par cycle.", "First cycle after 5 minutes, then hourly. Dry run by default, with a 30-second budget per cycle.")}</InfoTooltip></div>
          <div className="indexer-list">
            <div className="indexer-card">
              {loading && <p role="status">Chargement de la maintenance…</p>}
              {error && <p role="alert" className="onboarding__error">{error}</p>}
              {status && <>
                <p role="status" className="maintenance-status__mode">Mode enregistré : {status.automaticHistoryPurgeEnabled ? "purge automatique active" : status.automaticReleaseExpirationEnabled ? "historique en simulation" : "simulation, aucune suppression"}.
                  {status.automaticHistoryPurgeEnabled && status.automaticDerivedStoreEvictionEnabled ? " Éviction des copies dérivées active." : " Copies dérivées en simulation."}</p>
                <p>{status.automaticReleaseExpirationEnabled
                  ? tr("Expiration des releases active.", "Release expiration enabled.")
                  : tr("Expiration des releases en simulation.", "Release expiration in dry run.")}</p>
                <dl className="maintenance-status__metrics metric-tiles maintenance-status__timing">
                  <div><dt>Dernier passage</dt><dd>{dateLabel(report?.startedAt)}</dd></div>
                  <div><dt>Prochain passage</dt><dd>{dateLabel(status.nextRunAt || report?.nextRunAt)}</dd></div>
                  <div><dt>Durée du dernier passage</dt><dd>{report ? `${(Number(report.durationMs || 0) / 1000).toFixed(1)} s` : "Aucune"}</dd></div>
                </dl>
                {!report && <p>Aucun passage enregistré. La maintenance attend son premier cycle.</p>}
                {report && <>
                  <p className="muted">Dernier cycle : {report.dryRun ? "simulation" : "purge autorisée"}. <InfoTooltip label={tr("Portée des compteurs", "Counter scope")}>{tr("Compteurs limités à la fenêtre examinée.", "Counts cover only the examined window.")}</InfoTooltip></p>
                  {(report.deferredReason || report.deferredItems > 0) && <p role="status">{deferredLabels[report.deferredReason] || "Certains éléments ont été reportés."} Éléments reportés : {report.deferredItems || 0}.</p>}
                </>}
              </>}
              <div className="formactions">
                <button type="button" className="btn" disabled={!status} onClick={() => setDetailsOpen(true)}>Détails</button>
                <button type="button" className="btn" disabled={loading || disabled}
                  onClick={() => { setLoading(true); setRefresh(value => value + 1); }}>Actualiser</button>
              </div>
            </div>
          </div>
          {detailsOpen && <Modal open title="Détails du dernier cycle" onClose={closeDetails} width={760} modalClassName="maintenance-cycle-modal">
            <CycleDetails report={report} />
            <div className="formactions">
              <button type="button" className="btn" onClick={closeDetails}>Fermer</button>
            </div>
          </Modal>}
        </section>
        <section className="settings-card maintenance-status" aria-labelledby="maintenance-automation-title">
          <div className="settings-card__title settings-label-info" id="maintenance-automation-title">Automatisation<InfoTooltip label={tr("Autorisations automatiques", "Automatic permissions")}>{tr("Une restauration désactive ces autorisations. La purge et l’éviction nécessitent des autorisations distinctes et une confirmation.", "Restoring a backup disables these permissions. Purge and eviction require separate permissions and confirmation.")}</InfoTooltip></div>
          <div className="indexer-list maintenance-status__options">
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <div className="settings-label-info"><label className="indexer-title" id="maintenance-purge-label">Autoriser la purge automatique bornée</label><InfoTooltip label={tr("Purge automatique", "Automatic purge")}>{tr("Supprime les données éligibles. Corrections manuelles et provenances inconnues protégées.", "Deletes eligible data. Manual corrections and unknown provenance remain protected.")}</InfoTooltip></div>
                <div className="indexer-actions">
                  <ToggleSwitch aria-labelledby="maintenance-purge-label"
                    checked={settings?.automaticHistoryPurgeEnabled === true} disabled={controlsDisabled}
                    onChange={event => changeOptIn("automaticHistoryPurgeEnabled", event.target.checked)} />
                </div>
              </div>
            </div>
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <div className="settings-label-info"><label className="indexer-title" id="maintenance-eviction-label">Autoriser l’éviction des copies dérivées reconstructibles</label><InfoTooltip label={tr("Éviction des copies", "Copy eviction")}>{tr("Supprime les copies dérivées. Images originales conservées.", "Deletes derived copies. Original images are retained.")}</InfoTooltip></div>
                <div className="indexer-actions">
                  <ToggleSwitch aria-labelledby="maintenance-eviction-label"
                    checked={settings?.automaticDerivedStoreEvictionEnabled === true} disabled={controlsDisabled}
                    onChange={event => changeOptIn("automaticDerivedStoreEvictionEnabled", event.target.checked)} />
                </div>
              </div>
            </div>
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <label className="indexer-title" id="maintenance-release-expiration-label">{tr("Autoriser l’expiration automatique des releases", "Allow automatic release expiration")}</label>
                <div className="indexer-actions">
                  <ToggleSwitch aria-labelledby="maintenance-release-expiration-label"
                    checked={settings?.automaticReleaseExpirationEnabled === true} disabled={controlsDisabled}
                    onChange={event => changeOptIn("automaticReleaseExpirationEnabled", event.target.checked)} />
                </div>
              </div>
            </div>
            {retentionFields.map(({ key, id, label, labelEn, tooltip, tooltipEn, help, helpEn, maximum, fallback }) => (
              <div key={key} className="indexer-card">
                <div className="indexer-row indexer-row--settings">
                  <div className="settings-label-info"><label className="indexer-title" htmlFor={id}>{tr(label, labelEn)}</label><InfoTooltip label={tr(tooltip, tooltipEn)}>{tr(help, helpEn)}</InfoTooltip></div>
                  <div className="indexer-actions">
                    <div className="fieldWrap">
                      <input id={id} aria-invalid={!!fieldErrors?.[key]}
                        type="number" min="1" max={maximum} step="1" value={settings?.[key] ?? fallback} disabled={controlsDisabled}
                        onChange={event => setSettings?.(current => ({ ...current, [key]: event.target.value }))} />
                    </div>
                  </div>
                </div>
              </div>
            ))}
            <p className="settings-help">{tr("La purge réelle supprime définitivement les données éligibles.", "Live purging permanently deletes eligible data.")}</p>
          </div>
          {pending && <p role="status">Modifications à enregistrer avec le bouton « Enregistrer ».</p>}
          {retentionFields.map(({ key }) => fieldErrors?.[key] &&
            <p key={key} role="alert" className="onboarding__error">{fieldErrors[key]}</p>)}
          {saveError && <p role="alert" className="onboarding__error">{saveError}</p>}
        </section>
      </>}
      {panel === "database" && <section className="settings-card maintenance-status" aria-labelledby="maintenance-sqlite-title">
        <div className="settings-card__title settings-label-info" id="maintenance-sqlite-title">Stockage SQLite<InfoTooltip label={tr("Stockage SQLite", "Stockage SQLite")}>{tr("L’espace interne libre peut être réutilisé par SQLite. Aucun VACUUM automatique.", "SQLite can reuse internal free space. No automatic VACUUM is performed.")}</InfoTooltip></div>
        <div className="indexer-list">
          <div className="indexer-card">
            {sqlite ? <>
              <dl className="maintenance-status__metrics metric-tiles">
                <div><dt>Fichier de base</dt><dd>{bytesLabel(sqlite.databaseBytes)}</dd></div>
                <div><dt>Journal WAL</dt><dd>{bytesLabel(sqlite.walBytes)}</dd></div>
                <div><dt>Espace interne réutilisable estimé</dt><dd>{bytesLabel(sqlite.reusableBytes)}</dd></div>
                <div><dt>Pages / taille d’une page</dt><dd>{sqlite.pageCount} / {bytesLabel(sqlite.pageSize)}</dd></div>
                <div><dt>Pages libres</dt><dd>{sqlite.freelistCount}</dd></div>
              </dl>
            </> : <p className="settings-help">{databaseSize == null
              ? "Informations SQLite indisponibles."
              : `Taille de la base : ${databaseSize} MB. Détails SQLite indisponibles.`}</p>}
          </div>
        </div>
      </section>}
    </>
  );
}
