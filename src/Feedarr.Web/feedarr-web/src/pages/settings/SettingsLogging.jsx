import React, { useEffect, useRef, useState } from "react";
import { apiGet, apiPost, apiDelete } from "../../api/client.js";
import InfoTooltip from "../../ui/InfoTooltip.jsx";
import "./SettingsLogging.css";
import { tr } from "../../app/uiText.js";

export default function SettingsLogging({ settings = {} }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [diagnostic, setDiagnostic] = useState(null);
  const [diagnosticLevel, setDiagnosticLevel] = useState("Debug");
  const [duration, setDuration] = useState(15);
  const [now, setNow] = useState(Date.now());
  const mounted = useRef(false);
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000);
    const poll = setInterval(() => { apiGet("/api/settings/logging").then(value => { if (mounted.current) setDiagnostic(value); }).catch(() => {}); }, 15000);
    return () => { clearInterval(timer); clearInterval(poll); };
  }, []);
  const remaining = diagnostic?.diagnosticActive ? Math.max(0, Math.ceil((Date.parse(diagnostic.diagnosticExpiresAt) - now) / 1000)) : 0;
  async function toggleDiagnostic() {
    setBusy(true); setError("");
    try {
      const value = remaining > 0 ? await apiDelete("/api/settings/logging/diagnostic") : await apiPost("/api/settings/logging/diagnostic", { level: diagnosticLevel, durationMinutes: duration });
      if (mounted.current) { setDiagnostic(value); setNow(Date.now()); }
    } catch (failure) { if (mounted.current) setError(failure.message); }
    finally { if (mounted.current) setBusy(false); }
  }
  useEffect(() => {
    mounted.current = true;
    const controller = new AbortController();
    apiGet("/api/settings/logging", { signal: controller.signal }).then(value => {
      if (mounted.current && !controller.signal.aborted) { setDiagnostic(value); }
    }).catch(failure => { if (!controller.signal.aborted) setError(failure.message); });
    return () => { mounted.current = false; controller.abort(); };
  }, []);
  return <section className="settings-card" id="logging" aria-labelledby="logging-settings-title">
    <div className="settings-card__title" id="logging-settings-title">{tr("Journalisation", "Logging")}</div>
    <div className="indexer-list"><div className={`indexer-card${settings.pulse === "ok" ? " pulse-ok" : settings.pulse === "err" ? " pulse-err" : ""}`}><div className="indexer-row indexer-row--settings">
      <div className="logging-label"><label className="indexer-title" htmlFor="minimum-log-level">{tr("Niveau minimal", "Minimum level")}</label><InfoTooltip label={tr("À propos du niveau minimal", "About minimum level")}>{tr("Enregistrez avec le bouton Enregistrer de l’en-tête pour appliquer le niveau aux nouveaux logs Feedarr et le conserver après redémarrage. L’historique des synchronisations et les filtres du framework restent inchangés. Debug et Trace peuvent être volumineux : utilisez-les temporairement.", "Save using the header Save button to apply the level to new Feedarr logs and persist it across restarts. Synchronization history and framework filters remain unchanged. Debug and Trace can be verbose: use them temporarily.")}</InfoTooltip></div>
      <div className="indexer-actions">{settings.dirty && <span className="indexer-status">{tr("À sauvegarder", "Unsaved")}</span>}<select className="logging-select" id="minimum-log-level" value={settings.level || "Information"} disabled={!settings.loaded} onChange={event => settings.onChange?.(event.target.value)}>
        {[ ["Error", tr("Erreur", "Error")], ["Warning", tr("Avertissement", "Warning")], ["Information", "Information"], ["Debug", "Debug"], ["Trace", "Trace"] ].map(([value, label]) => <option key={value} value={value}>{label}</option>)}
      </select></div>
    </div>{settings.error && <p className="settings-help" style={{ color: "var(--danger, #ef4444)" }} role="alert">{settings.error}</p>}
    </div><div className="indexer-card">
    <div className="indexer-row indexer-row--settings">
      <div className="logging-label"><span className="indexer-title">{tr("Diagnostic temporaire", "Temporary diagnostics")}</span><InfoTooltip label={tr("À propos du diagnostic temporaire", "About temporary diagnostics")}>{tr("Diagnostics sélectionnés uniquement, sans données sensibles. Le niveau permanent enregistré est rétabli à expiration, même après redémarrage. Une modification non enregistrée du niveau permanent n’est pas appliquée. Conservation : 7 jours et 10 000 diagnostics maximum.", "Selected diagnostics only, without sensitive data. The saved permanent level resumes at expiry, including after restart. Unsaved permanent level changes are not applied. Retention: at most 7 days and 10,000 diagnostics.")}</InfoTooltip></div>
    </div>
    <div className="logging-diagnostic-fields">
      <div className="indexer-row indexer-row--settings logging-diagnostic-field"><label htmlFor="diagnostic-log-level">{tr("Niveau", "Level")}</label><div className="indexer-actions"><select id="diagnostic-log-level" className="logging-select" aria-label={tr("Niveau diagnostic", "Diagnostic level")} value={diagnosticLevel} disabled={busy || remaining > 0} onChange={event => setDiagnosticLevel(event.target.value)}><option>Debug</option><option>Trace</option></select></div></div>
      <div className="indexer-row indexer-row--settings logging-diagnostic-field"><label htmlFor="diagnostic-log-duration">{tr("Durée", "Duration")}</label><div className="indexer-actions"><select id="diagnostic-log-duration" className="logging-select" aria-label={tr("Durée du diagnostic", "Diagnostic duration")} value={duration} disabled={busy || remaining > 0} onChange={event => setDuration(Number(event.target.value))}>{[15, 30, 60].map(minutes => <option key={minutes} value={minutes}>{minutes} min</option>)}</select></div></div>
    </div>
    <dl className="logging-retention" aria-label={tr("Limites fixes de rétention des diagnostics", "Fixed diagnostic retention limits")}>
      <dt>{tr("Durée maximale", "Maximum age")}</dt><dd>{tr("7 jours", "7 days")}</dd>
      <dt>{tr("Nombre maximal", "Maximum entries")}</dt><dd>10 000</dd>
    </dl>
    {diagnostic?.diagnosticDropped > 0 && <p className="muted" role="status">{tr("Diagnostics écartés (limites ou stockage)", "Diagnostics dropped (limits or storage)")} : {diagnostic.diagnosticDropped}</p>}
    {error && <p className="errorbox" role="alert">{error}</p>}
    <div className="logging-diagnostic-actions">{remaining > 0 && <span className="muted" role="timer" style={{ fontVariantNumeric: "tabular-nums" }}>{String(Math.floor(remaining / 60)).padStart(2, "0")}:{String(remaining % 60).padStart(2, "0")}</span>}<button className="btn" type="button" disabled={busy || !diagnostic} onClick={toggleDiagnostic}>{remaining > 0 ? tr("Arrêter", "Stop") : tr("Démarrer", "Start")}</button></div>
    </div></div>
  </section>;
}
