import { copyText } from "../../utils/clipboard.js";
import { normalizeLogLevel as normalizeLevel } from "../../utils/logLevels.js";

export function parseLogData(value) {
  if (typeof value !== "string") return value ?? null;
  try { return JSON.parse(value); } catch { return value; }
}
export function normalizeLogLevel(value) {
  return normalizeLevel(value) || "info";
}
export function formatLogDetails(entry) {
  return JSON.stringify({ ...entry, data: parseLogData(entry?.dataJson) }, null, 2);
}

// Display only: retain the original export/copy contract, including raw legacy JSON.
export function formatLogDisplay(entry) {
  const { dataJson, data, ...context } = entry || {};
  const parsed = parseLogData(dataJson);
  const hasRaw = dataJson !== undefined && dataJson !== null;
  const view = { context, data: hasRaw ? parsed : data ?? null };
  if (hasRaw && data !== undefined && JSON.stringify(data) !== JSON.stringify(parsed)) view.additionalData = data;
  return JSON.stringify(view, null, 2);
}

export function copyLogDetails(entry) {
  return copyText(formatLogDetails(entry));
}
