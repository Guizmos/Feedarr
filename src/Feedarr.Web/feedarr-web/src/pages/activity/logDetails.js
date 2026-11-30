export function parseLogData(value) {
  if (typeof value !== "string") return value ?? null;
  try { return JSON.parse(value); } catch { return value; }
}
export function normalizeLogLevel(value) {
  const level = String(value || "").trim().toLowerCase();
  return ({ information: "info", warning: "warn", critical: "error", fatal: "error" })[level] || level || "info";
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

export async function copyLogDetails(entry) {
  const text = formatLogDetails(entry);
  if (navigator.clipboard?.writeText) {
    try { await navigator.clipboard.writeText(text); return; } catch { /* HTTP/LAN fallback below. */ }
  }
  const previous = document.activeElement;
  const textarea = document.createElement("textarea");
  textarea.value = text;
  textarea.setAttribute("readonly", "");
  textarea.style.position = "fixed";
  textarea.style.opacity = "0";
  document.body.appendChild(textarea);
  try {
    textarea.select();
    if (!document.execCommand?.("copy")) throw new Error("clipboard unavailable");
  } finally {
    textarea.remove();
    if (previous?.isConnected) previous.focus();
  }
}
