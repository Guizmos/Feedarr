import React, { useEffect, useMemo, useRef, useState } from "react";
import { getActiveUiLanguage } from "../../app/locale.js";
import { tr } from "../../app/uiText.js";
import AppIcon from "../../ui/AppIcon.jsx";
import Modal from "../../ui/Modal.jsx";
import ToggleSwitch from "../../ui/ToggleSwitch.jsx";
import LoggingLevelSelect from "../settings/LoggingLevelSelect.jsx";
import { loadLoggingOptions, loadLoggingPolicy, saveLoggingOptions } from "../settings/hooks/useLoggingSettings.js";
import { configurableGroups, eventEnabled, loggingDraftChanged, replayLoggingEdits } from "./loggingOptionsDraft.js";
import "./LogsOptionsModal.css";

function validatePolicy(value) {
  if (!Number.isSafeInteger(value?.version) || !Array.isArray(value.policy?.events)) {
    throw new Error(tr("Politique de journalisation indisponible.", "The logging policy is unavailable."));
  }
  return value;
}

function EventFamily({ group, draft, open, onToggle, edit, disabled, english }) {
  const name = english ? group.en : group.fr;
  const items = group.items.filter(item => !item.required);
  const count = items.filter(item => eventEnabled(draft, item)).length;
  const locked = group.items.length - items.length;
  const panelId = `logs-event-family-${group.id}`;
  const checked = items.length > 0 && count === items.length;
  const partial = count > 0 && !checked;
  return <div className="logs-options-family">
    <div className="indexer-row indexer-row--settings logs-options-family-head">
      <button className="snav__group logs-options-disclosure" type="button" aria-expanded={open} aria-controls={panelId} onClick={onToggle}>
        <AppIcon name="chevron_right" className={`snav__group-chevron${open ? " is-expanded" : ""}`} size={16} />
        <span className="indexer-title">{name}</span>
      </button>
      <span className="muted logs-options-family-count">
        {count}/{items.length}{locked > 0 && <> · <AppIcon name="lock" size={14} /> {locked}</>}
      </span>
      <ToggleSwitch role="checkbox" aria-label={name} aria-checked={partial ? "mixed" : checked} checked={checked}
        className={partial ? "is-mixed" : ""} disabled={disabled || !items.length}
        onChange={event => edit({ type: "family", id: group.id, value: event.target.checked })} />
    </div>
    <ul className="logs-options-events" id={panelId} hidden={!open}>
      {open && group.items.map(item => {
        const text = english ? item.en : item.fr;
        const id = `logs-event-${item.id}`;
        return <li key={item.id} className="indexer-row indexer-row--settings logs-options-event">
          <div className="logs-options-event-text">
            <label id={`${id}-label`} htmlFor={id} className="indexer-title">{text.label}</label>
            <div id={`${id}-description`} className="settings-help logs-options-description">
              {text.description}
              {item.required && <span className="logs-options-lock">
                <AppIcon name="lock" size={14} />
                {item.lockReason === "transactional_audit"
                  ? tr("Protégé · audit transactionnel", "Protected · transactional audit")
                  : tr("Protégé · toujours collecté", "Protected · always collected")}
              </span>}
            </div>
          </div>
          <ToggleSwitch id={id} checked={eventEnabled(draft, item)} disabled={disabled || item.required}
            aria-labelledby={`${id}-label`} aria-describedby={`${id}-description`}
            onChange={event => edit({ type: "event", item, value: event.target.checked })} />
        </li>;
      })}
    </ul>
  </div>;
}

export default function LogsOptionsModal({ onClose, busy }) {
  const heading = useRef(null);
  const [setup, setSetup] = useState(null);
  const [edits, setEdits] = useState([]);
  const [expanded, setExpanded] = useState({});
  const [attempt, setAttempt] = useState(0);
  const [working, setWorking] = useState(false);
  const [error, setError] = useState("");
  const [conflict, setConflict] = useState(false);
  const [confirmReset, setConfirmReset] = useState(false);
  const english = getActiveUiLanguage().startsWith("en");

  useEffect(() => { heading.current?.focus(); }, []);
  useEffect(() => {
    const controller = new AbortController();
    loadLoggingOptions(controller.signal).then(([catalog, data]) => {
      if (controller.signal.aborted) return;
      if (!Array.isArray(catalog?.families) || !Array.isArray(catalog.events))
        throw new Error(tr("Catalogue de journalisation indisponible.", "The logging catalog is unavailable."));
      setSetup({ catalog, base: validatePolicy(data) });
    }).catch(failure => {
      if (!controller.signal.aborted) setError(failure.message || tr("Options indisponibles.", "Options unavailable."));
    });
    return () => controller.abort();
  }, [attempt]);

  const groups = useMemo(() => setup ? configurableGroups(setup.catalog, setup.base.policy) : [], [setup]);
  const draft = useMemo(() => setup ? replayLoggingEdits(setup.base, groups, edits) : null, [setup, groups, edits]);
  const items = groups.flatMap(group => group.items);
  const configurable = items.filter(item => !item.required);
  const selected = draft ? configurable.filter(item => eventEnabled(draft, item)).length : 0;
  const protectedCount = items.length - configurable.length;
  const disabled = busy || working;
  const dirty = draft && loggingDraftChanged(setup.base, draft);

  function edit(change) {
    setEdits(previous => [...previous, change]);
    if (!conflict) setError("");
  }

  async function save() {
    setWorking(true);
    setError("");
    try {
      const version = setup.base.version;
      await saveLoggingOptions(edits.at(-1)?.type === "reset" ? { version, resetToDefaults: true } : { version, ...draft });
      onClose();
    } catch (failure) {
      if (failure.status === 409) {
        setConflict(true);
        setError(tr("Les réglages ont changé ailleurs. Rechargez la version actuelle pour revoir votre brouillon avant de l’appliquer.",
          "Settings changed elsewhere. Load the current version to review your draft before applying it."));
      } else {
        setError(failure.message || tr("Enregistrement impossible.", "Could not save logging settings."));
      }
    } finally {
      setWorking(false);
    }
  }

  async function reload() {
    setWorking(true);
    try {
      const base = validatePolicy(await loadLoggingPolicy());
      setSetup(previous => ({ ...previous, base }));
      setConflict(false);
      setError("");
    } catch (failure) {
      setError(failure.message || tr("Rechargement impossible.", "Could not reload logging settings."));
    } finally {
      setWorking(false);
    }
  }

  const footer = <>
    {error && <div className="logs-options-error" role="alert">
      <p>{error}</p>
      {conflict && <button className="btn" type="button" disabled={disabled} onClick={reload}>
        {tr("Recharger et conserver le brouillon", "Reload and keep draft")}
      </button>}
      {!draft && <button className="btn" type="button" onClick={() => { setError(""); setAttempt(value => value + 1); }}>
        {tr("Réessayer", "Retry")}
      </button>}
    </div>}
    {confirmReset && <div className="logs-options-reset-confirm" role="group" aria-label={tr("Confirmer la réinitialisation", "Confirm reset")}>
      <p>{tr("Rétablir le niveau et la sélection par défaut dans le brouillon ?", "Restore the default level and selection in the draft?")}</p>
      <button type="button" className="btn" onClick={() => setConfirmReset(false)}>{tr("Garder le brouillon", "Keep draft")}</button>
      <button type="button" className="btn" onClick={() => { edit({ type: "reset" }); setConfirmReset(false); }}>
        {tr("Confirmer", "Confirm")}
      </button>
    </div>}
    <div className="logs-options-actions">
      <button className="btn" type="button" disabled={!draft || disabled || confirmReset} onClick={() => setConfirmReset(true)}>
        {tr("Valeurs par défaut", "Restore defaults")}
      </button>
      <div>
        <button className="btn" type="button" disabled={disabled} onClick={onClose}>{tr("Annuler", "Cancel")}</button>
        <button className="btn btn-accent" type="button" disabled={!dirty || disabled || conflict || confirmReset} onClick={save}>
          {tr("Appliquer", "Apply")}
        </button>
      </div>
    </div>
  </>;

  const title = tr("Options des logs", "Log options");
  return <Modal open title={title} ariaLabel={title} onClose={onClose} closeDisabled={disabled} width={760}
    modalClassName="logs-options-modal" footer={footer} trapFocus>
    <div className="logging-settings logs-options-content">
      <div className="indexer-row indexer-row--settings logs-options-minimum">
        <label className="indexer-title" ref={heading} tabIndex={-1} htmlFor="logs-options-minimum-log-level">
          {tr("Niveau minimal", "Minimum level")}
        </label>
        <div className="indexer-actions">
          <LoggingLevelSelect id="logs-options-minimum-log-level" value={draft?.minimumLevel} disabled={!draft || disabled}
            onChange={value => edit({ type: "level", value })} />
        </div>
      </div>
      {!draft && !error && <p role="status">{tr("Chargement de la politique de collecte…", "Loading collection policy…")}</p>}
      {draft && <section aria-labelledby="logs-options-events-heading">
        <h2 id="logs-options-events-heading">{tr("Événements collectés", "Collected events")}</h2>
        <p className="muted logs-options-help">
          {tr("Ces choix s’appliquent aux futures écritures dans Logs, indépendamment du seuil et des badges. La console Docker, Historique et les lignes déjà enregistrées sont hors de ce réglage.",
            "These choices apply to future Logs entries, independently of the threshold and badges. The Docker console, History, and existing entries are outside this setting.")}
        </p>
        <div className="logs-options-selection">
          <div className="logs-options-overview">
            <strong aria-live="polite">{selected}/{configurable.length} {tr("configurables activés", "configurable events enabled")}</strong>
            {protectedCount > 0 && <span className="muted logs-options-lock"><AppIcon name="lock" size={14} /> {protectedCount} {tr("protégés", "protected")}</span>}
          </div>
          <div className="logs-options-all">
            <button type="button" className="btn" disabled={disabled} onClick={() => edit({ type: "all", value: true })}>
              {tr("Tout sélectionner", "Select all")}
            </button>
            <button type="button" className="btn" disabled={disabled} onClick={() => edit({ type: "all", value: false })}>
              {tr("Tout désélectionner", "Deselect all")}
            </button>
          </div>
        </div>
        <div className="settings-card logs-options-families">
          {groups.map(group => <EventFamily key={group.id} group={group} draft={draft} open={!!expanded[group.id]}
            edit={edit} disabled={disabled} english={english}
            onToggle={() => setExpanded(current => ({ ...current, [group.id]: !current[group.id] }))} />)}
        </div>
      </section>}
    </div>
  </Modal>;
}
