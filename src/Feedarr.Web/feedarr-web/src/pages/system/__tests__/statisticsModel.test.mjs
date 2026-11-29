import test from "node:test";
import assert from "node:assert/strict";
import { percentage, successPercentage, displayCount, providerRows } from "../statisticsModel.js";

test("unknown, empty and invalid denominators never become measured zero", () => {
  for (const value of [undefined, null, NaN]) { assert.equal(displayCount(value), "—"); assert.equal(percentage(value, 10), null); }
  assert.equal(displayCount(0), "0"); assert.equal(percentage(0, 10), 0);
  assert.equal(percentage(0, 0), null); assert.equal(percentage(11, 10), null);
  assert.equal(successPercentage(0, 0), null); assert.equal(successPercentage(10, undefined), null);
  assert.equal(successPercentage(10, 2), 80); assert.equal(successPercentage(10, 10), 0);
});
test("provider rows preserve disabled history and cached limits without inventing measurements", () => {
  const rows = providerRows({ old: { calls: 20, failures: 5, avgMs: 30 }, tmdb: { calls: 0, failures: 0, avgMs: 0 }, _matchingByProvider: {} }, { instances: [{ providerKey: "tmdb", enabled: false }, { providerKey: "rawg", enabled: true, availability: { status: "quota_exhausted", reason: "rawg_quota_exhausted", suspended: true } }] });
  assert.equal(rows.length, 3);
  const disabled = rows.find(row => row.key === "tmdb"); assert.equal(disabled.enabled, false); assert.equal(disabled.calls, 0); assert.equal(disabled.latency, null); assert.equal(disabled.rate, null);
  const legacy = rows.find(row => row.key === "old"); assert.equal(legacy.enabled, null); assert.equal(legacy.rate, 25);
  const rawg = rows.find(row => row.key === "rawg"); assert.equal(rawg.calls, undefined); assert.equal(rawg.rate, null); assert.equal(rawg.availability.warning, true);
});
