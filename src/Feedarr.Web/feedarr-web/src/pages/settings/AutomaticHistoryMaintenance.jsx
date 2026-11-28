import React, { useCallback, useEffect, useState } from "react";
import { apiGet } from "../../api/client.js";
import Modal from "../../ui/Modal.jsx";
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
function dateLabel(value) {
  if (!value) return "Aucun";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? "Indisponible" : date.toLocaleString();
}
function bytesLabel(value) { return value == null ? "Indisponible" : fmtBytes(value); }

function CycleDetails({ report }) {
  if (!report) return <p>Aucun passage enregistré.</p>;

  const cleanup = report.cleanup || {};
  const groups = [
    ["Entités", [["Examinées", report.entitiesExamined], ["Éligibles", cleanup.entityCandidates], ["Supprimées", cleanup.entitiesDeleted]]],
    ["Posters", [["Examinés", cleanup.postersScanned], ["Candidats", cleanup.posterCandidates], ["Supprimés", cleanup.postersDeleted]]],
    ["Stores", [["Examinés", cleanup.storesScanned], ["Éligibles", report.storesEligible], ["Supprimés", report.storesDeleted],
      ["Copies reconstructibles", cleanup.derivedStoresReconstructible], ["Références évincées", cleanup.derivedStoresDetached]]],
    ["Logs techniques", [["Examinés", report.logsExamined], ["Éligibles", report.logsEligible], ["Supprimés", report.logsDeleted]]],
    ["Statuts Arr", [["Examinés", report.arrStatusesExamined], ["Négatifs éligibles", report.arrNegativesEligible], ["Négatifs supprimés", report.arrNegativesDeleted]]],
    ["Bilan", [["Erreurs", cleanup.errors], ["Volume logique libéré", cleanup.reclaimedBytes == null ? null : bytesLabel(cleanup.reclaimedBytes)]]],
  ];
  const protections = [
    ...Object.entries(cleanup.protectionReasons || {}).map(([reason, count]) =>
      [reason, reasons[reason] || "Donnée ou ressource à préserver", count]),
    ...Object.entries(report.technicalLogClassification || {}).filter(([reason]) => reason !== "eligible").map(([reason, count]) =>
      [`log:${reason}`, logReasons[reason] || "Log à préserver", count]),
  ];

  return <>
    {groups.map(([title, metrics]) => {
      const available = metrics.filter(([, value]) => value != null);
      if (!available.length) return null;
      return <section className="maintenance-cycle__group" key={title}>
        <h3>{title}</h3>
        <dl className="maintenance-status__metrics maintenance-status__tiles maintenance-status__timing">
          {available.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
        </dl>
      </section>;
    })}
    <details className="maintenance-cycle__technical">
      <summary>Détails techniques et protections</summary>
      <dl className="maintenance-cycle__facts">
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
  const pending = settings && initialSettings && ["automaticHistoryPurgeEnabled", "automaticDerivedStoreEvictionEnabled", "technicalLogRetentionDays"]
    .some(key => key === "technicalLogRetentionDays" ? Number(settings[key]) !== Number(initialSettings[key]) : settings[key] !== initialSettings[key]);
  return (
    <>
      {panel === "general" && <>
        <section className="settings-card maintenance-status" aria-labelledby="maintenance-state-title">
          <div className="settings-card__title" id="maintenance-state-title">État de la maintenance</div>
          <div className="indexer-list">
            <div className="indexer-card">
              <p className="settings-help">Premier passage après 5 minutes, puis toutes les heures. Simulation par défaut, budget de 30 secondes par cycle.</p>
              {loading && <p role="status">Chargement de la maintenance…</p>}
              {error && <p role="alert" className="onboarding__error">{error}</p>}
              {status && <>
                <p role="status" className="maintenance-status__mode">Mode enregistré : {status.automaticHistoryPurgeEnabled ? "purge automatique active" : "simulation, aucune suppression"}.
                  {status.automaticHistoryPurgeEnabled && status.automaticDerivedStoreEvictionEnabled ? " Éviction des copies dérivées active." : " Copies dérivées en simulation."}</p>
                <dl className="maintenance-status__metrics maintenance-status__tiles maintenance-status__timing">
                  <div><dt>Dernier passage</dt><dd>{dateLabel(report?.startedAt)}</dd></div>
                  <div><dt>Prochain passage</dt><dd>{dateLabel(status.nextRunAt || report?.nextRunAt)}</dd></div>
                  <div><dt>Durée du dernier passage</dt><dd>{report ? `${(Number(report.durationMs || 0) / 1000).toFixed(1)} s` : "Aucune"}</dd></div>
                </dl>
                {!report && <p>Aucun passage enregistré. La maintenance attend son premier cycle.</p>}
                {report && <>
                  <p className="muted">Dernier cycle : {report.dryRun ? "simulation" : "purge autorisée"}. Compteurs limités à la fenêtre examinée.</p>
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
          {detailsOpen && <Modal open title="Détails du dernier cycle" onClose={closeDetails} width={680}>
            <CycleDetails report={report} />
            <div className="formactions">
              <button type="button" className="btn" onClick={closeDetails}>Fermer</button>
            </div>
          </Modal>}
        </section>
        <section className="settings-card maintenance-status" aria-labelledby="maintenance-automation-title">
          <div className="settings-card__title" id="maintenance-automation-title">Automatisation</div>
          <div className="indexer-list maintenance-status__options">
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <label className="indexer-title" id="maintenance-purge-label">Autoriser la purge automatique bornée</label>
                <div className="indexer-actions">
                  <ToggleSwitch aria-labelledby="maintenance-purge-label" aria-describedby="maintenance-purge-help"
                    checked={settings?.automaticHistoryPurgeEnabled === true} disabled={controlsDisabled}
                    onChange={event => changeOptIn("automaticHistoryPurgeEnabled", event.target.checked)} />
                </div>
              </div>
              <div className="settings-help" id="maintenance-purge-help">Supprime les données éligibles. Corrections manuelles et provenances inconnues protégées.</div>
            </div>
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <label className="indexer-title" id="maintenance-eviction-label">Autoriser l’éviction des copies dérivées reconstructibles</label>
                <div className="indexer-actions">
                  <ToggleSwitch aria-labelledby="maintenance-eviction-label" aria-describedby="maintenance-eviction-help"
                    checked={settings?.automaticDerivedStoreEvictionEnabled === true} disabled={controlsDisabled}
                    onChange={event => changeOptIn("automaticDerivedStoreEvictionEnabled", event.target.checked)} />
                </div>
              </div>
              <div className="settings-help" id="maintenance-eviction-help">Supprime les copies dérivées. Images originales conservées.</div>
            </div>
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <label className="indexer-title" htmlFor="maintenance-log-days">Conserver les logs techniques pendant (jours)</label>
                <div className="indexer-actions">
                  <div className="fieldWrap">
                    <input id="maintenance-log-days" aria-describedby="maintenance-log-help" aria-invalid={!!fieldErrors?.technicalLogRetentionDays}
                      type="number" min="1" max="3650" step="1" value={settings?.technicalLogRetentionDays ?? 90} disabled={controlsDisabled}
                      onChange={event => setSettings?.(current => ({ ...current, technicalLogRetentionDays: event.target.value }))} />
                  </div>
                </div>
              </div>
              <div className="settings-help" id="maintenance-log-help">Durée de conservation des logs techniques reconnus.</div>
            </div>
            <p className="settings-help">Une restauration désactive ces autorisations.</p>
          </div>
          {pending && <p role="status">Modifications à enregistrer avec le bouton « Enregistrer ».</p>}
          {fieldErrors?.technicalLogRetentionDays && <p role="alert" className="onboarding__error">{fieldErrors.technicalLogRetentionDays}</p>}
          {saveError && <p role="alert" className="onboarding__error">{saveError}</p>}
        </section>
      </>}
      {panel === "database" && <section className="settings-card maintenance-status" aria-labelledby="maintenance-sqlite-title">
        <div className="settings-card__title" id="maintenance-sqlite-title">Stockage SQLite</div>
        <div className="indexer-list">
          <div className="indexer-card">
            {sqlite ? <>
              <dl className="maintenance-status__metrics maintenance-status__tiles">
                <div><dt>Fichier de base</dt><dd>{bytesLabel(sqlite.databaseBytes)}</dd></div>
                <div><dt>Journal WAL</dt><dd>{bytesLabel(sqlite.walBytes)}</dd></div>
                <div><dt>Espace interne réutilisable estimé</dt><dd>{bytesLabel(sqlite.reusableBytes)}</dd></div>
                <div><dt>Pages / taille d’une page</dt><dd>{sqlite.pageCount} / {bytesLabel(sqlite.pageSize)}</dd></div>
                <div><dt>Pages libres</dt><dd>{sqlite.freelistCount}</dd></div>
              </dl>
              <p className="muted">L’espace interne libre peut être réutilisé par SQLite. Aucun VACUUM automatique.</p>
            </> : <p className="settings-help">{databaseSize == null
              ? "Informations SQLite indisponibles."
              : `Taille de la base : ${databaseSize} MB. Détails SQLite indisponibles.`}</p>}
          </div>
        </div>
      </section>}
    </>
  );
}
