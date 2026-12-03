// ---------------------------------------------------------------------------
// localStorage keys
// ---------------------------------------------------------------------------
export const ACTIVITY_LAST_SEEN_KEY     = "feedarr:lastSeen:activity";
export const RELEASES_LAST_SEEN_KEY     = "feedarr:lastSeen:releases";
export const RELEASES_LAST_SEEN_TS_KEY  = "feedarr:lastSeen:releases_ts";
export const UPDATE_LAST_SEEN_TAG_KEY   = "feedarr:lastSeenReleaseTag";
export const UPDATE_CACHE_KEY           = "feedarr:update:latest:v2";
export const UPDATE_LAST_CHECK_TS_KEY   = "feedarr:update:lastCheckTs";

// ---------------------------------------------------------------------------
// Update-cache helpers
// ---------------------------------------------------------------------------

let validatedInSession;

export function readSessionUpdate() {
  // A reload may land on a different deployment at the same origin.
  if (!validatedInSession) return null;
  const cached = readCachedUpdate();
  return cached?.channel === validatedInSession.channel &&
    cached?.currentVersion === validatedInSession.currentVersion ? cached : null;
}

export function getUpdateIntervalMs(payload) {
  if (payload?.error) return 2 * 60 * 1000;
  const hours = Number(payload?.checkIntervalHours ?? 1);
  return Math.max(1, Number.isFinite(hours) ? hours : 1) * 60 * 60 * 1000;
}

export function readCachedUpdate() {
  if (typeof window === "undefined") return null;
  const raw = window.localStorage.getItem(UPDATE_CACHE_KEY);
  if (!raw) return null;
  try {
    const parsed = JSON.parse(raw);
    if (!parsed || typeof parsed !== "object") return null;

    const hasLegacyShape = !!parsed.latestRelease && !Object.prototype.hasOwnProperty.call(parsed, "releases");
    const hasInvalidReleases = Object.prototype.hasOwnProperty.call(parsed, "releases") && !Array.isArray(parsed.releases);
    const hasLegacyEmptyResult = parsed.enabled !== false && !parsed.latestRelease
      && !Object.prototype.hasOwnProperty.call(parsed, "error");
    if (hasLegacyShape || hasInvalidReleases || hasLegacyEmptyResult) {
      window.localStorage.removeItem(UPDATE_CACHE_KEY);
      window.localStorage.removeItem(UPDATE_LAST_CHECK_TS_KEY);
      return null;
    }

    return parsed;
  } catch {
    return null;
  }
}

export function persistCachedUpdate(payload) {
  if (typeof window === "undefined") return;
  validatedInSession = { channel: payload?.channel, currentVersion: payload?.currentVersion };
  window.localStorage.setItem(UPDATE_CACHE_KEY, JSON.stringify(payload || {}));
  const checkedAt = !payload?.error && Date.parse(payload?.checkedAt);
  window.localStorage.setItem(UPDATE_LAST_CHECK_TS_KEY, String(checkedAt || Date.now()));
}

// ---------------------------------------------------------------------------
// "Last seen" persistence helpers
// ---------------------------------------------------------------------------

export function setLastSeenActivityTs(ts) {
  if (typeof window === "undefined") return;
  window.localStorage.setItem(ACTIVITY_LAST_SEEN_KEY, String(Number(ts || 0)));
}

export function setLastSeenReleasesCount(count) {
  if (typeof window === "undefined") return;
  window.localStorage.setItem(RELEASES_LAST_SEEN_KEY, String(Number(count || 0)));
}

export function setLastSeenReleasesTs(ts) {
  if (typeof window === "undefined") return;
  window.localStorage.setItem(RELEASES_LAST_SEEN_TS_KEY, String(Number(ts || 0)));
}
