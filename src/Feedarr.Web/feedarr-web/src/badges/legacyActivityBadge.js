import { normalizeLogLevel } from "../utils/logLevels.js";
import { parseTs } from "./badgeMappers.js";

export function extractActivityInfoFromLegacy(activityPayload, lastSeen, ui, useIds = false) {
  const rows = Array.isArray(activityPayload?.value)
    ? activityPayload.value
    : Array.isArray(activityPayload)
      ? activityPayload
      : [];
  const levels = new Map([
    ["info", ui?.badgeInfo ?? false],
    ["warn", ui?.badgeWarn ?? true],
    ["error", ui?.badgeError ?? true],
    ["debug", ui?.badgeDebug ?? false],
    ["trace", ui?.badgeTrace ?? false],
  ]);

  let latestActivityTs = 0;
  let latestActivityId = 0;
  let activityCount = 0;
  let activityTone = "info";
  for (const item of rows) {
    // Older servers can ignore the scope parameter.
    if (String(item?.eventType ?? item?.EventType ?? item?.event_type ?? "").toLowerCase() === "sync") continue;
    const ts = parseTs(item?.createdAt ?? item?.createdAtTs ?? item?.created_at_ts ?? item?.timestamp);
    latestActivityTs = Math.max(latestActivityTs, ts);
    const cursor = useIds ? Number(item?.id ?? item?.Id) : ts;
    if (!Number.isSafeInteger(cursor) || cursor <= 0) continue;
    if (useIds) latestActivityId = Math.max(latestActivityId, cursor);
    if (!ui || cursor <= lastSeen) continue;

    const level = normalizeLogLevel(item?.level ?? item?.Level);
    if (!levels.get(level)) continue;

    activityCount++;
    if (level === "error" || (level === "warn" && activityTone === "info")) activityTone = level;
  }

  return { latestActivityTs, activityCount, activityTone, ...(useIds ? { latestActivityId } : {}) };
}
