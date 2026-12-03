import React, { useEffect, useRef, useState } from "react";
import InfoTooltip from "../../ui/InfoTooltip.jsx";
import { tr } from "../../app/uiText.js";
import {
  formatDiagnosticTime, logLevelLabel, loggingLevels, refreshLoggingSettings,
  startLoggingDiagnostic, stopLoggingDiagnostic,
} from "./hooks/useLoggingSettings.js";
import "./SettingsLogging.css";

export default function SettingsLogging({ settings, onApply }) {
  const [diagnosticLevel, setDiagnosticLevel] = useState("Debug");
  const [duration, setDuration] = useState(15);
  const [diagnosticError, setDiagnosticError] = useState("");
  const focusTarget = useRef(null);
  const inlineSave = !!onApply;
  const prefix = inlineSave ? "logs-options-" : "";
  const { data, busy, error, remaining } = settings.status;
  const diagnosticActive = remaining > 0;
  const minimumId = prefix + "minimum-log-level";
  const diagnosticId = prefix + "diagnostic-log-level";
  const durationId = prefix + "diagnostic-log-duration";

  useEffect(() => {
    if (inlineSave) focusTarget.current?.focus();
  }, [inlineSave]);

  async function toggleDiagnostic() {
    setDiagnosticError("");
    try {
      if (diagnosticActive) await stopLoggingDiagnostic();
      else await startLoggingDiagnostic(diagnosticLevel, duration);
    } catch (failure) {
      setDiagnosticError(failure.message || tr("Diagnostic indisponible.", "Diagnostics unavailable."));
    }
  }

  return <section
    className={`logging-settings${inlineSave ? "" : " settings-card"}`}
    id={inlineSave ? undefined : "logging"}
    aria-label={tr("Journalisation", "Logging")}
    ref={focusTarget}
    tabIndex={inlineSave ? -1 : undefined}
  >
    {!inlineSave && <div className="settings-card__title">{tr("Journalisation", "Logging")}</div>}
    <div className="indexer-list">
      <div className={`indexer-card${settings.pulse === "ok" ? " pulse-ok" : settings.pulse === "err" ? " pulse-err" : ""}`}>
        <div className="indexer-row indexer-row--settings logging-minimum-row">
          <div className="logging-label">
            <label className="indexer-title" htmlFor={minimumId}>{tr("Niveau minimal", "Minimum level")}</label>
            <InfoTooltip label={tr("À propos du niveau minimal", "About minimum level")}>
              {inlineSave
                ? tr("Le niveau permanent collecte les nouveaux logs Feedarr à partir du niveau choisi, niveaux supérieurs inclus. Les filtres d’affichage de la page ont leur propre réglage.", "The permanent level collects new Feedarr logs at the selected level and above. The page has separate display filters.")
                : tr("Enregistrez avec le bouton Enregistrer de l’en-tête pour appliquer le niveau aux nouveaux logs Feedarr et le conserver après redémarrage. L’historique des synchronisations et les filtres du framework restent inchangés.", "Save using the header Save button to apply the level to new Feedarr logs and persist it across restarts. Synchronization history and framework filters remain unchanged.")}
            </InfoTooltip>
          </div>
          <div className="indexer-actions logging-minimum-actions">
            {!inlineSave && settings.dirty && <span className="indexer-status">{tr("À sauvegarder", "Unsaved")}</span>}
            <select className="logging-select" id={minimumId} value={settings.level || ""} disabled={!data || busy}
              onChange={event => settings.onChange(event.target.value)}>
              {!data && <option value="">{tr("Indisponible", "Unavailable")}</option>}
              {loggingLevels.map(level => <option key={level} value={level}>{logLevelLabel(level)}</option>)}
            </select>
            {inlineSave && <button className="btn btn-accent" type="button" disabled={!settings.dirty || busy} onClick={onApply}>
              {tr("Appliquer", "Apply")}
            </button>}
          </div>
        </div>
        {(settings.error || error) && <p className="settings-help logging-error" role="alert">{settings.error || error}</p>}
        {error && <button className="btn" type="button" disabled={busy} onClick={refreshLoggingSettings}>{tr("Réessayer", "Retry")}</button>}
      </div>
      <div className="indexer-card">
        <div className="logging-label">
          <span className="indexer-title">{tr("Diagnostic temporaire", "Temporary diagnostics")}</span>
          <InfoTooltip label={tr("À propos du diagnostic temporaire", "About temporary diagnostics")}>
            {tr("Diagnostics sélectionnés uniquement, sans données sensibles. Le niveau permanent enregistré est rétabli à expiration, même après redémarrage. Une modification non enregistrée du niveau permanent n’est pas appliquée. Conservation : 7 jours et 10 000 diagnostics maximum.", "Selected diagnostics only, without sensitive data. The saved permanent level resumes at expiry, including after restart. Unsaved permanent level changes are not applied. Retention: at most 7 days and 10,000 diagnostics.")}
          </InfoTooltip>
        </div>
        <p className="settings-help">{tr("Debug et Trace peuvent produire un grand volume de logs.", "Debug and Trace can generate a large volume of logs.")}</p>
        {!diagnosticActive && <div className="logging-diagnostic-fields">
          <div className="indexer-row indexer-row--settings logging-diagnostic-field">
            <label htmlFor={diagnosticId}>{tr("Niveau", "Level")}</label>
            <div className="indexer-actions">
              <select id={diagnosticId} className="logging-select" aria-label={tr("Niveau diagnostic", "Diagnostic level")}
                value={diagnosticLevel} disabled={busy || !data} onChange={event => setDiagnosticLevel(event.target.value)}>
                <option>Debug</option><option>Trace</option>
              </select>
            </div>
          </div>
          <div className="indexer-row indexer-row--settings logging-diagnostic-field">
            <label htmlFor={durationId}>{tr("Durée", "Duration")}</label>
            <div className="indexer-actions">
              <select id={durationId} className="logging-select" aria-label={tr("Durée du diagnostic", "Diagnostic duration")}
                value={duration} disabled={busy || !data} onChange={event => setDuration(Number(event.target.value))}>
                {[15, 30, 60].map(minutes => <option key={minutes} value={minutes}>{minutes} min</option>)}
              </select>
            </div>
          </div>
        </div>}
        {!inlineSave && <dl className="logging-retention" aria-label={tr("Limites fixes de rétention des diagnostics", "Fixed diagnostic retention limits")}>
          <dt>{tr("Durée maximale", "Maximum age")}</dt><dd>{tr("7 jours", "7 days")}</dd>
          <dt>{tr("Nombre maximal", "Maximum entries")}</dt><dd>10 000</dd>
        </dl>}
        {data?.diagnosticDropped > 0 && <p className="muted" role="status">{tr("Diagnostics écartés (limites ou stockage)", "Diagnostics dropped (limits or storage)")} · {data.diagnosticDropped}</p>}
        {diagnosticError && <p className="errorbox" role="alert">{diagnosticError}</p>}
        <div className="logging-diagnostic-actions">
          {diagnosticActive && <span className="muted">{data.diagnosticLevel} · <span className="logging-timer" role="timer">{formatDiagnosticTime(remaining)}</span></span>}
          <button className="btn" type="button" disabled={busy || !data} onClick={toggleDiagnostic}>
            {diagnosticActive ? tr("Arrêter", "Stop") : tr("Démarrer", "Start")}
          </button>
        </div>
      </div>
    </div>
  </section>;
}
