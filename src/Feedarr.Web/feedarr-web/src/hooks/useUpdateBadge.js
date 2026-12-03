import { useCallback } from "react";
import { apiGet } from "../api/client.js";
import { normalizeUpdatePayload } from "../badges/badgeRegistry.js";
import {
  getUpdateIntervalMs,
  UPDATE_LAST_CHECK_TS_KEY,
  UPDATE_LAST_SEEN_TAG_KEY,
  readSessionUpdate,
  persistCachedUpdate,
} from "../badges/badgeStorage.js";

/**
 * Encapsulates the "should I check for a new app update?" logic.
 *
 * Respects the `checkIntervalHours` hint returned by the backend and
 * caches the last payload in localStorage to avoid redundant fetches.
 *
 * @returns {{ resolve: () => Promise<{ isUpdateAvailable: boolean, hasUnseenUpdate: boolean, latestUpdateTag: string }> }}
 */
export default function useUpdateBadge() {
  const resolve = useCallback(async () => {
    let updatePayload = readSessionUpdate();
    try {
      const lastUpdateCheckTs = typeof window === "undefined"
        ? 0
        : Number(window.localStorage.getItem(UPDATE_LAST_CHECK_TS_KEY) || 0);
      const updateIntervalMs = getUpdateIntervalMs(updatePayload);
      const shouldCheckUpdates = !updatePayload || (Date.now() - lastUpdateCheckTs) >= updateIntervalMs;
      if (shouldCheckUpdates) {
        const fetched = await apiGet("/api/updates/latest");
        if (fetched && typeof fetched === "object") {
          updatePayload = fetched;
          persistCachedUpdate(fetched);
        }
      }
    } catch {
      // Keep previous cached update payload on failures.
    }

    const latestUpdateTag = normalizeUpdatePayload(updatePayload).updateId;
    const isUpdateAvailable = !!updatePayload?.isUpdateAvailable;
    const lastSeenUpdateTag = typeof window === "undefined"
      ? ""
      : String(window.localStorage.getItem(UPDATE_LAST_SEEN_TAG_KEY) || "");
    const hasUnseenUpdate = !!(
      isUpdateAvailable
      && latestUpdateTag
      && latestUpdateTag !== lastSeenUpdateTag
    );

    return { isUpdateAvailable, hasUnseenUpdate, latestUpdateTag };
  }, []);

  return { resolve };
}
