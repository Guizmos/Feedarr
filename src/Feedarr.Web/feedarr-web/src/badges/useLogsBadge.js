import { useCallback, useRef, useState } from "react";
import { normalizeActivityTone } from "./badgeMappers.js";
import { extractActivityInfoFromLegacy } from "./legacyActivityBadge.js";

export const LOGS_SEEN_KEY = "feedarr:lastSeen:logs:v2";
const LEGACY_KEY = "feedarr:lastSeen:activity";
const EMPTY_SEEN = { generation: "", id: 0, revision: 0 };
const EMPTY_BADGE = { generation: "", latestId: 0, count: 0, tone: "info" };

export function parseLogsSeen(raw) {
  try {
    const value = JSON.parse(raw);
    if (typeof value?.generation === "string" && /^[a-f0-9]{32}$/.test(value.generation) && Number.isSafeInteger(value.id) &&
        value.id >= 0 && Number.isSafeInteger(value.revision) && value.revision >= 0) return value;
  } catch { /* Invalid or unavailable storage. */ }
  return EMPTY_SEEN;
}

export function mergeLogsSeen(current, incoming) {
  if (current.generation !== incoming.generation) return current;
  if (incoming.revision > current.revision) return incoming;
  return incoming.revision === current.revision && incoming.id > current.id ? incoming : current;
}

export function useLogsBadge({ requestRefresh, broadcast }) {
  const [badge, setBadge] = useState(EMPTY_BADGE);
  const [initial] = useState(() => {
    try {
      const legacyTs = Number(window.localStorage.getItem(LEGACY_KEY));
      return {
        seen: parseLogsSeen(window.localStorage.getItem(LOGS_SEEN_KEY)),
        legacyTs: Number.isSafeInteger(legacyTs) && legacyTs > 0 ? legacyTs : 0,
      };
    } catch { return { seen: EMPTY_SEEN, legacyTs: 0 }; }
  });
  const seen = useRef(initial.seen);

  const updateSeen = useCallback((next, publish = false) => {
    if (next === seen.current) return false;
    seen.current = next;
    setBadge(previous => ({ ...previous, count: 0, tone: "info" }));
    if (publish) {
      try { window.localStorage.setItem(LOGS_SEEN_KEY, JSON.stringify(next)); } catch { /* Storage is optional. */ }
      broadcast(next);
    }
    return true;
  }, [broadcast]);

  const syncSeen = useCallback((incoming) => {
    const current = seen.current;
    const next = mergeLogsSeen(current, incoming);
    if (updateSeen(next)) {
      requestRefresh();
    } else if (incoming.generation && incoming.generation !== current.generation) {
      // Only a server response may confirm that the active database changed.
      requestRefresh();
    }
    const stored = readStoredLogsSeen();
    if (stored.generation === next.generation && mergeLogsSeen(stored, next) === next &&
        (stored.id !== next.id || stored.revision !== next.revision)) {
      try { window.localStorage.setItem(LOGS_SEEN_KEY, JSON.stringify(next)); } catch { /* Storage is optional. */ }
    }
  }, [requestRefresh, updateSeen]);

  const capture = useCallback(() => seen.current, []);
  const rebase = useCallback((generation, id, sequence) => {
    const previous = seen.current;
    const stored = readStoredLogsSeen();
    const sequenceRewound = previous.generation === generation;
    if (stored.generation === generation && stored.id <= sequence &&
        (!sequenceRewound || stored.revision > previous.revision)) {
      return { ...stored, id: Math.max(stored.id, id) };
    }
    return { generation, id, revision: sequenceRewound ? previous.revision + 1 : 0 };
  }, []);

  const queryFor = useCallback((requested) => ({
    activitySinceId: String(requested.id),
    activitySinceTs: String(requested.generation ? 0 : initial.legacyTs),
    ...(requested.generation ? { activityGeneration: requested.generation } : {}),
  }), [initial.legacyTs]);

  const reconcileStored = useCallback(() => {
    if (updateSeen(mergeLogsSeen(seen.current, readStoredLogsSeen()))) requestRefresh();
  }, [requestRefresh, updateSeen]);

  const applySummary = useCallback((payload, requested) => {
    if (!payload) return;
    reconcileStored();
    if (requested !== seen.current) {
      if (payload.generation === seen.current.generation && Number.isSafeInteger(payload.latestId)) {
        setBadge(previous => ({ ...previous, generation: payload.generation, latestId: previous.generation === payload.generation ? Math.max(previous.latestId, payload.latestId) : payload.latestId }));
      }
      return;
    }
    if (!payload.generation) {
      if (!requested.generation) setBadge({ ...EMPTY_BADGE, count: payload.unreadCount ?? 0, tone: normalizeActivityTone(payload.tone) });
      return;
    }
    const { generation, throughId, latestId, sequence } = payload;
    if (![throughId, latestId, sequence].every(Number.isSafeInteger)) return;
    if (requested.generation !== generation || requested.id !== throughId) {
      const next = rebase(generation, throughId, sequence);
      updateSeen(next, true);
      if (next.id !== throughId) {
        requestRefresh();
        return;
      }
    }
    setBadge({ generation, latestId, count: payload.unreadCount ?? 0, tone: normalizeActivityTone(payload.tone) });
  }, [rebase, reconcileStored, requestRefresh, updateSeen]);

  const applyLegacy = useCallback((rows, ui, requested) => {
    reconcileStored();
    if (requested !== seen.current) return;
    const { activityCount, activityTone, latestActivityId } = extractActivityInfoFromLegacy(
      rows, requested.generation ? requested.id : initial.legacyTs, ui, !!requested.generation
    );
    setBadge({
      generation: requested.generation,
      latestId: latestActivityId ?? 0,
      count: activityCount,
      tone: activityTone,
    });
  }, [initial.legacyTs, reconcileStored]);

  const acknowledge = useCallback((page, requested) => {
    if (document.visibilityState !== "visible") return;
    const { activityGeneration: generation, activityThroughId: id } = page;
    if (!generation || !Number.isSafeInteger(id) || id < 0) return;
    const current = seen.current;
    if (requested !== current && (generation !== current.generation || id <= current.id)) return;
    if (requested.revision !== current.revision && requested.generation === current.generation) return;

    const shared = mergeLogsSeen(current, readStoredLogsSeen());
    const sequenceRewound = requested === current && id < current.id;
    const next = shared.generation !== generation || sequenceRewound
      ? rebase(generation, id, id)
      : id > shared.id ? { ...shared, id } : shared;
    if (updateSeen(next, true)) requestRefresh();
  }, [rebase, requestRefresh, updateSeen]);

  return { badge, capture, queryFor, applySummary, applyLegacy, acknowledge, syncSeen };
}

export function readStoredLogsSeen() {
  try { return parseLogsSeen(window.localStorage.getItem(LOGS_SEEN_KEY)); }
  catch { return EMPTY_SEEN; }
}
