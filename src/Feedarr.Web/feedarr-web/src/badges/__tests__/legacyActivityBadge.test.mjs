import { test } from "node:test";
import assert from "node:assert/strict";
import { extractActivityInfoFromLegacy } from "../legacyActivityBadge.js";

const event = (level, createdAt, eventType = "source") => ({ level, createdAt, eventType });

test("only unread Logs rows contribute to the count and highest tone", () => {
  const rows = [
    event("error", 1),
    event("Fatal", 3, "SYNC"),
    event("Information", 2),
  ];
  assert.deepEqual(extractActivityInfoFromLegacy({ value: rows }, 1, { badgeInfo: true }), {
    latestActivityTs: 2,
    activityCount: 1,
    activityTone: "info",
  });
  assert.equal(extractActivityInfoFromLegacy(rows, 2, { badgeInfo: true }).activityCount, 0);
});

test("respects each preference and ranks enabled aliases", () => {
  const rows = ["Error", " Critical ", "Fatal", "Warning", "Warn", "Information", "Info", "Debug", "Trace", "unknown", ""]
    .map((level, index) => event(level, index + 1));
  const disabled = { badgeInfo: false, badgeWarn: false, badgeError: false, badgeDebug: false, badgeTrace: false };
  for (const [flag, expected, tone] of [
    ["badgeInfo", 2, "info"],
    ["badgeWarn", 2, "warn"],
    ["badgeError", 3, "error"],
    ["badgeDebug", 1, "info"],
    ["badgeTrace", 1, "info"],
  ]) {
    const badge = extractActivityInfoFromLegacy(rows, 0, { ...disabled, [flag]: true });
    assert.equal(badge.activityCount, expected, flag);
    assert.equal(badge.activityTone, tone, flag);
  }
  assert.equal(extractActivityInfoFromLegacy(rows, 0, {}).activityTone, "error");
  assert.equal(extractActivityInfoFromLegacy(rows, 0, { badgeError: false }).activityTone, "warn");
  assert.equal(extractActivityInfoFromLegacy(rows, 0, null).activityCount, 0);
  assert.equal(extractActivityInfoFromLegacy(rows, 0, disabled).activityCount, 0);
});
