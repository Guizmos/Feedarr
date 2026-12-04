import { useSyncExternalStore } from "react";
import { apiDelete, apiGet, apiPost, apiPut } from "../../../api/client.js";
import { tr } from "../../../app/uiText.js";

const path = "/api/settings/logging";
const levels = ["Error", "Warning", "Information", "Debug", "Trace"];
const listeners = new Set();

let state = { data: null, error: "", busy: false, remaining: 0 };
let expiresAt = 0;
let lastCheck = 0;
let timer;
let readRequest;
let revision = 0;

export function logLevelLabel(level) {
  if (level === "Error") return tr("Erreur", "Error");
  if (level === "Warning") return tr("Avertissement", "Warning");
  return level;
}

export function formatDiagnosticTime(seconds) {
  return `${String(Math.floor(seconds / 60)).padStart(2, "0")}:${String(seconds % 60).padStart(2, "0")}`;
}

function publish(patch) {
  state = { ...state, ...patch };
  listeners.forEach(listener => listener());
}

function remainingTime() {
  return Math.max(0, Math.ceil((expiresAt - Date.now()) / 1000));
}

function apply(data) {
  if (!levels.includes(data?.minimumLevel))
    throw new Error(tr("Réponse de journalisation invalide.", "Invalid logging settings response."));

  // GET and diagnostic operations return server time remaining. PUT returns
  // the saved settings only, so retain the calibrated clock for the same session.
  if (!data.diagnosticLevel || data.diagnosticActive === false) expiresAt = 0;
  else if (Number.isFinite(data.remainingSeconds)) expiresAt = Date.now() + data.remainingSeconds * 1000;
  else if (data.diagnosticExpiresAt !== state.data?.diagnosticExpiresAt)
    expiresAt = Date.parse(data.diagnosticExpiresAt) || 0;

  publish({
    data: { diagnosticDropped: state.data?.diagnosticDropped, ...data },
    error: "",
    remaining: remainingTime(),
  });
}

export function refreshLoggingSettings() {
  if (readRequest || state.busy) return readRequest;
  const readRevision = revision;
  lastCheck = Date.now();
  readRequest = apiGet(path).then(data => {
    if (revision === readRevision) apply(data);
  }).catch(error => {
    if (revision === readRevision)
      publish({ error: error.message || tr("Journalisation indisponible.", "Logging settings unavailable.") });
  }).finally(() => {
    if (revision === readRevision) readRequest = undefined;
  });
  return readRequest;
}

async function change(request) {
  if (state.busy) throw new Error(tr("Une modification est en cours.", "A change is in progress."));
  revision++;
  readRequest = undefined;
  publish({ busy: true });
  try {
    apply(await request());
    lastCheck = Date.now();
  } finally {
    publish({ busy: false });
  }
}

export function saveMinimumLogLevel(minimumLevel) {
  return change(() => apiPut(path, { minimumLevel }));
}

export function loadLoggingOptions(signal) {
  return Promise.all([apiGet(`${path}/catalog`, { signal }), apiGet(`${path}?includePolicy=true`, { signal })]);
}

export function loadLoggingPolicy(signal) {
  return apiGet(`${path}?includePolicy=true`, { signal });
}

export function saveLoggingOptions(preferences) {
  return change(() => apiPut(path, preferences));
}

export function startLoggingDiagnostic(level, durationMinutes) {
  return change(() => apiPost(`${path}/diagnostic`, { level, durationMinutes }));
}

export function stopLoggingDiagnostic() {
  return change(() => apiDelete(`${path}/diagnostic`));
}

function subscribe(listener) {
  listeners.add(listener);
  if (listeners.size === 1) {
    timer = window.setInterval(() => {
      const remaining = remainingTime();
      if (remaining !== state.remaining) publish({ remaining });
      if (Date.now() - lastCheck >= 15000) void refreshLoggingSettings();
    }, 1000);
  }
  return () => {
    listeners.delete(listener);
    if (!listeners.size) window.clearInterval(timer);
  };
}

const ignoreSubscription = () => () => {};
const snapshot = () => state;

export default function useLoggingSettings(active = true) {
  return useSyncExternalStore(active ? subscribe : ignoreSubscription, snapshot, snapshot);
}

export { levels as loggingLevels };
