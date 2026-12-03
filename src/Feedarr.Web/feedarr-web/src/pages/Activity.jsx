import { useOptionalBadgeStore } from "../badges/useBadgeStore.js";
import React, { useState, useEffect, useCallback, useRef } from "react";
import { useSubbarSetter } from "../layout/useSubbar.js";
import SubAction from "../ui/SubAction.jsx";
import { apiGet, apiPost, resolveApiUrl } from "../api/client.js";
import Loader from "../ui/Loader.jsx";
import Modal from "../ui/Modal.jsx";
import AppIcon from "../ui/AppIcon.jsx";
import ErrorBoundary from "../ui/ErrorBoundary.jsx";
import SubSelectIcon from "./topReleases/components/TopReleasesSubSelectIcon.jsx";
import { buildIndexerPillStyle, getSourceColor } from "../utils/sourceColors.js";
import { getIndexerClass } from "./library/utils/helpers.js";
import { getActiveUiLanguage } from "../app/locale.js";
import { tr } from "../app/uiText.js";
import { copyLogDetails, formatLogDisplay, normalizeLogLevel, parseLogData } from "./activity/logDetails.js";
import SettingsLogging from "./settings/SettingsLogging.jsx";
import useLoggingSettings, {
  formatDiagnosticTime, logLevelLabel, refreshLoggingSettings, saveMinimumLogLevel,
} from "./settings/hooks/useLoggingSettings.js";
import "../styles/logs.css";

function fmtTs(ts) { return ts ? new Date(ts * 1000).toLocaleString(getActiveUiLanguage()) : "—"; }

function LogLevelBadge({ value, label }) {
  const level = normalizeLogLevel(value);
  return <span className={`pill logs-level${level === "warn" ? " pill-warn" : ""} logs-level--${level}`}>{label || level.toUpperCase()}</span>;
}

function LogsHeader({ refresh, loading, clearDisabled, onClear, eventType, onEventTypeChange, levelFilter, onLevelFilterChange }) {
  const setContent = useSubbarSetter();
  const status = useLoggingSettings();
  const [open, setOpen] = useState(false);
  const [draft, setDraft] = useState(null);
  const [error, setError] = useState("");
  const optionsButton = useRef(null);
  const permanent = status.data?.minimumLevel;
  const level = draft ?? permanent;
  const dirty = !!permanent && level !== permanent;

  useEffect(() => { void refreshLoggingSettings(); }, []);
  const close = useCallback(() => {
    setOpen(false);
    optionsButton.current?.focus();
  }, []);

  const openOptions = useCallback(event => {
    optionsButton.current = event.currentTarget;
    setDraft(null);
    setError("");
    if (status.error) void refreshLoggingSettings();
    setOpen(true);
  }, [status.error]);

  useEffect(() => {
    setContent(<>
      <SubAction icon="refresh" label={tr("Rafraîchir", "Refresh")} onClick={refresh} disabled={loading} />
      <SubAction icon="settings" label={tr("Options", "Options")} onClick={openOptions}
        ariaHasPopup="dialog" ariaExpanded={open} />
      <SubAction icon="delete" label={tr("Effacer", "Clear")} onClick={onClear} disabled={clearDisabled} />
      <span className="subsep" /><div className="subspacer" />
      <SubSelectIcon icon="filter_list" label={tr("Type", "Type")} value={eventType} onChange={onEventTypeChange}>
        <option value="">{tr("Tous", "All")}</option><option value="diagnostic">Diagnostic</option><option value="source">{tr("Source", "Source")}</option><option value="poster_fetch">{tr("Posters", "Posters")}</option><option value="maintenance">{tr("Maintenance", "Maintenance")}</option><option value="arr">Arr</option><option value="provider">{tr("Fournisseurs", "Providers")}</option>
      </SubSelectIcon>
      <SubSelectIcon icon="priority_high" label={tr("Niveau", "Level")} value={levelFilter} onChange={onLevelFilterChange}>
        <option value="">{tr("Tous", "All")}</option><option value="error">{tr("Erreur", "Error")}</option><option value="warn">{tr("Avertissement", "Warning")}</option><option value="info">Information</option><option value="debug">Debug</option><option value="trace">Trace</option>
      </SubSelectIcon>
    </>);
    return () => setContent(null);
  }, [setContent, refresh, loading, openOptions, open, onClear, clearDisabled, eventType, onEventTypeChange, levelFilter, onLevelFilterChange]);

  async function save() {
    setError("");
    try {
      await saveMinimumLogLevel(level);
      setDraft(null);
    } catch (failure) {
      setError(failure.message || tr("Enregistrement impossible.", "Could not save logging settings."));
    }
  }

  const optionsTitle = tr("Options des logs", "Log options");
  return <>
    <div className="pagehead logs-pagehead">
      <div>
        <h1>Logs</h1>
        <div className="muted">{tr("Événements et diagnostics de l’application", "Application events and diagnostics")}</div>
        <div className="logs-collection muted">
          {permanent && <span>{tr("Collecte permanente", "Permanent level")} <LogLevelBadge value={permanent} label={logLevelLabel(permanent)} /></span>}
          {status.remaining > 0 && <span>Diagnostic <LogLevelBadge value={status.data.diagnosticLevel} label={status.data.diagnosticLevel} />
            <span className="logging-timer" role="timer">{formatDiagnosticTime(status.remaining)}</span>
          </span>}
        </div>
      </div>
    </div>
    <Modal open={open} title={optionsTitle} ariaLabel={optionsTitle} onClose={close} closeDisabled={status.busy} width={600}
      modalClassName="logs-options-modal">
      <SettingsLogging settings={{ status, level, dirty, error, onChange: value => { setDraft(value); setError(""); } }} onApply={save} />
    </Modal>
  </>;
}

function rememberedPagination(key, fallback) {
  try { const value = Number(window.sessionStorage.getItem(`feedarr.logs.${key}`)); return key === "pageSize" ? ([15, 50, 100, 200].includes(value) ? value : fallback) : (Number.isInteger(value) && value > 0 && value <= 1000000 ? value : fallback); } catch { return fallback; }
}

export default function Activity() {
  const [loading, setLoading] = useState(true);
  const [err, setErr] = useState("");
  const [result, setResult] = useState({ items: [], total: 0, page: 1 });
  const [sources, setSources] = useState({});
  const [sourcePillStyles, setSourcePillStyles] = useState({});
  const [eventType, setEventType] = useState("");
  const [level, setLevel] = useState("");
  const [search, setSearch] = useState("");
  const [query, setQuery] = useState("");
  const [page, setPage] = useState(() => rememberedPagination("page", 1));
  const [pageSize, setPageSize] = useState(() => rememberedPagination("pageSize", 15));
  const [refreshKey, setRefreshKey] = useState(0);
  const [selected, setSelected] = useState(null);
  const [copyState, setCopyState] = useState("");
  const [purgeOpen, setPurgeOpen] = useState(false);
  const [purgeLoading, setPurgeLoading] = useState(false);
  const trigger = useRef(null);
  const searchInput = useRef(null);
  const detailHeading = useRef(null);
  const refresh = useCallback(() => { setPage(1); setRefreshKey(value => value + 1); }, []);
  const openPurge = useCallback(() => setPurgeOpen(true), []);
  const changeEventType = useCallback(event => { setEventType(event.target.value); setPage(1); }, []);
  const changeLevel = useCallback(event => { setLevel(event.target.value); setPage(1); }, []);

  const { acknowledgeLogs, captureLogsSeen, logsGeneration, latestLogId, refresh: refreshBadges, sseConnected } = useOptionalBadgeStore() ?? {};
  const reloadLogs = useCallback(() => setRefreshKey(value => value + 1), []);
  const lastReloadHint = useRef("");

  useEffect(() => {
    if (!acknowledgeLogs) return undefined;
    function onVisibilityChange() {
      if (document.visibilityState === "visible") reloadLogs();
    }
    document.addEventListener("visibilitychange", onVisibilityChange);
    return () => document.removeEventListener("visibilitychange", onVisibilityChange);
  }, [acknowledgeLogs, reloadLogs]);

  useEffect(() => {
    if (!logsGeneration || !result.activityGeneration || document.visibilityState !== "visible") return;
    if (logsGeneration === result.activityGeneration && latestLogId <= result.activityThroughId) return;
    const hint = `${logsGeneration}:${latestLogId}`;
    if (lastReloadHint.current === hint) return;
    lastReloadHint.current = hint;
    reloadLogs();
  }, [latestLogId, logsGeneration, reloadLogs, result.activityGeneration, result.activityThroughId]);

  const previousSearch = useRef(search);
  useEffect(() => {
    try { window.sessionStorage.setItem("feedarr.logs.page", String(page)); window.sessionStorage.setItem("feedarr.logs.pageSize", String(pageSize)); } catch { /* Storage may be disabled. */ }
  }, [page, pageSize]);
  useEffect(() => {
    if (previousSearch.current === search) return;
    previousSearch.current = search;
    const timer = setTimeout(() => { setQuery(search.trim()); setPage(1); }, 250);
    return () => clearTimeout(timer);
  }, [search]);
  useEffect(() => {
    const controller = new AbortController();
    const requestedLogsSeen = captureLogsSeen?.();
    setLoading(true); setErr("");
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize), scope: "logs" });
    if (eventType) params.set("eventType", eventType);
    if (level) params.set("level", level);
    if (query) params.set("search", query);
    apiGet(`/api/activity/logs?${params}`, { signal: controller.signal }).then(data => {
      if (!controller.signal.aborted) {
        setResult(data);
        acknowledgeLogs?.(data, requestedLogsSeen);
      }
    }).catch(error => {
      if (!controller.signal.aborted) setErr(error.message || tr("Logs indisponibles", "Logs unavailable"));
    }).finally(() => { if (!controller.signal.aborted) setLoading(false); });
    return () => controller.abort();
  }, [acknowledgeLogs, captureLogsSeen, page, pageSize, eventType, level, query, refreshKey]);
  useEffect(() => {
    const controller = new AbortController();
    apiGet("/api/sources", { signal: controller.signal }).then(rows => {
      if (!controller.signal.aborted) {
        const sourceRows = Array.isArray(rows) ? rows : [];
        setSources(Object.fromEntries(sourceRows.map(row => [row.id ?? row.sourceId, row.name])));
        setSourcePillStyles(Object.fromEntries(sourceRows.map(row => {
          const id = row.id ?? row.sourceId;
          return [id, buildIndexerPillStyle(getSourceColor(id, row.color))];
        })));
      }
    }).catch(() => {});
    return () => controller.abort();
  }, []);
  useEffect(() => { if (selected) detailHeading.current?.focus(); }, [selected]);

  const closeDetails = useCallback(() => { setSelected(null); setCopyState(""); if (trigger.current?.isConnected) trigger.current.focus(); }, []);
  async function copyDetails() {
    try {
      await copyLogDetails(selected);
      setCopyState("success");
    } catch { setCopyState("error"); }
  }
  async function purgeLogs() {
    setPurgeLoading(true);
    try {
      await apiPost("/api/activity/purge?scope=logs", {});
      closeDetails(); setPurgeOpen(false); setPage(1); refresh();
      if (!sseConnected) void refreshBadges?.();
    } catch (error) { setErr(error.message || tr("Échec de la purge", "Could not clear logs")); }
    finally { setPurgeLoading(false); }
  }
  const currentPage = result.page || 1;
  const totalPages = Math.max(1, Math.ceil((result.total || 0) / pageSize));
  const data = parseLogData(selected?.dataJson);
  const logFile = data && typeof data === "object" && typeof data.logFile === "string" ? data.logFile : null;
  const exception = data && typeof data === "object" ? data.exception ?? data.exceptions ?? data.error ?? data.stackTrace : null;
  const types = [tr("Date", "Date"), tr("Niveau", "Level"), tr("Type", "Type"), tr("Source", "Source"), tr("Message", "Message")];
  return <ErrorBoundary label="Logs"><div className="page logs-page">
    <LogsHeader refresh={refresh} loading={loading} clearDisabled={purgeLoading || !result.total} onClear={openPurge}
      eventType={eventType} onEventTypeChange={changeEventType} levelFilter={level} onLevelFilterChange={changeLevel} />
    <div className="pagehead__divider" />
    <div className="logs-tools">
      {(eventType || level || query) && <span className="muted" role="status">{tr("Filtres actifs", "Active filters")} · {[eventType, level, query].filter(Boolean).length}</span>}
      <div className="topbar-search logs-search" role="search" onClick={() => searchInput.current?.focus()}>
        <AppIcon name="search" className="topbar-search__icon" />
        <input ref={searchInput} type="search" value={search} maxLength={200}
          onChange={event => setSearch(event.target.value)}
          placeholder={tr("Rechercher dans les messages, le contexte, les identifiants…", "Search messages, context and identifiers…")}
          aria-label={tr("Rechercher dans les logs", "Search logs")} />
        {search && <button className="iconbtn logs-search-clear" type="button"
          aria-label={tr("Effacer la recherche", "Clear search")}
          title={tr("Effacer la recherche", "Clear search")}
          onClick={event => { event.stopPropagation(); setSearch(""); setQuery(""); setPage(1); searchInput.current?.focus(); }}>
          <AppIcon name="close" />
        </button>}
      </div>
      <SubSelectIcon label={`${tr("Par page", "Per page")} · ${pageSize}`} value={pageSize}
        title={tr("Nombre de logs par page", "Logs per page")}
        onChange={event => { setPageSize(Number(event.target.value)); setPage(1); }}>
        {[15, 50, 100, 200].map(size => <option key={size} value={size}>{size}</option>)}
      </SubSelectIcon>
    </div>
    {err && <div className="errorbox" role="alert">{err}</div>}
    <div className="logs-results" aria-busy={loading}>
      {loading && <Loader label={tr("Chargement des logs…", "Loading logs…")} />}
      <div className="history-table logs-table table" role="table" aria-label="Logs">
        <div className="thead" role="row">{types.map(label => <div key={label} className="th" role="columnheader">{label}</div>)}</div>
        {!result.items?.length && !loading && !err && <div className="logs-empty muted">{tr("Aucun log pour ces filtres", "No logs match these filters")}</div>}
        {(result.items || []).map(entry => <div className="trow logs-row" key={entry.id} role="row" tabIndex={0} aria-haspopup="dialog" aria-label={`${tr("Afficher détails", "Show details")} : ${entry.message || entry.id}`} onClick={event => { trigger.current = event.currentTarget; setCopyState(""); setSelected(entry); }} onKeyDown={event => { if (event.key === "Enter" || event.key === " ") { event.preventDefault(); trigger.current = event.currentTarget; setCopyState(""); setSelected(entry); } }}>
          <div className="td logs-date" role="cell">{fmtTs(entry.createdAt)}</div>
          <div className="td logs-level-cell" role="cell"><LogLevelBadge value={entry.level} /></div>
          <div className="td" role="cell">{entry.eventType || "—"}</div>
          <div className="td logs-source" role="cell" title={sources[entry.sourceId] || (entry.sourceId ? `#${entry.sourceId}` : "")}>
            {entry.sourceId ? <span
              className={`banner-pill banner-pill--indexer ${getIndexerClass(sources[entry.sourceId])}`.trim()}
              style={sourcePillStyles[entry.sourceId] || buildIndexerPillStyle(getSourceColor(entry.sourceId, null))}>
              <span className="logs-source-label">{sources[entry.sourceId] || `#${entry.sourceId}`}</span>
            </span> : <span className="muted">—</span>}
          </div>
          <div className="td logs-message" role="cell" title={entry.message || ""}>{entry.message || "—"}</div>
        </div>)}
      </div>
    </div>
    <div className="history-footer"><div className="history-meta muted" aria-live="polite">{tr("Total entrées", "Total records")} : {result.total || 0}</div><div className="history-pager">
      {[["first_page", tr("Première page", "First page"), 1, currentPage <= 1], ["chevron_left", tr("Page précédente", "Previous page"), currentPage - 1, currentPage <= 1]].map(([icon, label, target, disabled]) => <button key={icon} className="iconbtn" type="button" aria-label={label} title={label} disabled={loading || disabled} onClick={() => setPage(target)}><AppIcon name={icon} /></button>)}
      <div className="history-pagecount">{currentPage} / {totalPages}</div>
      {[["chevron_right", tr("Page suivante", "Next page"), currentPage + 1, currentPage >= totalPages], ["last_page", tr("Dernière page", "Last page"), totalPages, currentPage >= totalPages]].map(([icon, label, target, disabled]) => <button key={icon} className="iconbtn" type="button" aria-label={label} title={label} disabled={loading || disabled} onClick={() => setPage(target)}><AppIcon name={icon} /></button>)}
    </div></div>
    <Modal open={!!selected} title={tr("Détail du log", "Log details")} onClose={closeDetails} width={860} modalClassName="logs-detail-modal">
      {selected && <div className="logs-detail">
        <h2 ref={detailHeading} tabIndex={-1}>{selected.eventType || tr("Événement", "Event")} <span className="muted">#{selected.id}</span></h2>
        <dl className="logs-context"><dt>{tr("Date", "Date")}</dt><dd>{fmtTs(selected.createdAt)}</dd><dt>{tr("Niveau", "Level")}</dt><dd>{selected.level}</dd><dt>{tr("Source", "Source")}</dt><dd>{sources[selected.sourceId] || "—"} {selected.sourceId != null ? `(#${selected.sourceId})` : ""}</dd></dl>
        <h3>{tr("Message intégral", "Full message")}</h3><pre className="logs-json">{selected.message || "—"}</pre>
        {exception != null && <><h3>{tr("Exception / erreur", "Exception / error")}</h3><pre className="logs-json">{typeof exception === "string" ? exception : JSON.stringify(exception, null, 2)}</pre></>}
        <h3>{tr("Contexte et données structurées", "Context and structured data")}</h3><pre className="logs-json" tabIndex={0}>{formatLogDisplay(selected)}</pre>
        <div className="logs-detail-actions"><button type="button" className="btn-soft" onClick={copyDetails}><AppIcon name="content_copy" />{tr("Copier le log", "Copy log")}</button>{logFile && <a className="btn-soft" href={resolveApiUrl(`/api/posters/retro-fetch/log/${encodeURIComponent(logFile)}`)} download><AppIcon name="download" />{tr("Télécharger", "Download")}</a>}<span role="status">{copyState === "success" ? tr("Copié", "Copied") : copyState === "error" ? tr("Copie indisponible : sélectionnez le texte ci-dessus.", "Copy unavailable: select the text above.") : ""}</span></div>
      </div>}
    </Modal>
    <Modal open={purgeOpen} title={tr("Effacer les logs", "Clear logs")} onClose={() => setPurgeOpen(false)} closeDisabled={purgeLoading} width={520}>
      <p>{tr("Confirmer la purge des logs. Cette action est définitive ; l’historique sera conservé.", "Confirm log purge. This is permanent; history will be preserved.")}</p><div className="logs-detail-actions"><button className="btn" type="button" onClick={() => setPurgeOpen(false)} disabled={purgeLoading}>{tr("Annuler", "Cancel")}</button><button className="btn btn-accent" type="button" onClick={purgeLogs} disabled={purgeLoading}>{purgeLoading ? tr("Suppression…", "Deleting…") : tr("Confirmer", "Confirm")}</button></div>
    </Modal>
  </div></ErrorBoundary>;
}
