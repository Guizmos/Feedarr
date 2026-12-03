import test from "node:test";
import assert from "node:assert/strict";
import React, { act } from "react";
import { useBadgeStore } from "../useBadgeStore.js";
import { createDomEnvironment } from "../../test/domEnvironment.mjs";
import {
  getUpdateIntervalMs, persistCachedUpdate, readCachedUpdate, readSessionUpdate,
  UPDATE_CACHE_KEY, UPDATE_LAST_CHECK_TS_KEY,
} from "../badgeStorage.js";

test("old empty update cache is invalidated so the beta metadata fix is fetched immediately", () => {
  const previous = globalThis.window;
  const values = new Map([[UPDATE_CACHE_KEY, JSON.stringify({ enabled: true, latestRelease: null, releases: [] })], [UPDATE_LAST_CHECK_TS_KEY, String(Date.now())]]);
  globalThis.window = { localStorage: { getItem: key => values.get(key), removeItem: key => values.delete(key) } };
  try {
    assert.equal(readCachedUpdate(), null);
    assert.equal(values.has(UPDATE_LAST_CHECK_TS_KEY), false);
    values.set(UPDATE_CACHE_KEY, JSON.stringify({ enabled: true, latestRelease: null, releases: [], error: "GitHub inaccessible" }));
    assert.equal(readCachedUpdate().error, "GitHub inaccessible");
    values.set(UPDATE_CACHE_KEY, JSON.stringify({ enabled: true, latestRelease: null, releases: [], error: null }));
    assert.equal(readCachedUpdate().error, null);
  } finally { globalThis.window = previous; }
});

test("browser cache uses the effective server check time and excludes another installed channel", () => {
  const previous = globalThis.window;
  const values = new Map();
  globalThis.window = {
    localStorage: {
      getItem: key => values.get(key),
      setItem: (key, value) => values.set(key, value),
      removeItem: key => values.delete(key),
    },
  };
  const beta = { channel: "beta", currentVersion: "2.5.18-beta.1", error: null, checkedAt: "2026-10-28T18:12:38Z" };
  try {
    values.set(UPDATE_CACHE_KEY, JSON.stringify(beta));
    assert.equal(readSessionUpdate(), null);
    persistCachedUpdate(beta);
    assert.deepEqual(readSessionUpdate(), beta);
    assert.equal(Number(values.get(UPDATE_LAST_CHECK_TS_KEY)), Date.parse(beta.checkedAt));
    values.set(UPDATE_CACHE_KEY, JSON.stringify({ ...beta, channel: "dev" }));
    assert.equal(readSessionUpdate(), null);
    assert.equal(getUpdateIntervalMs(beta), 3600000);
    assert.equal(getUpdateIntervalMs({ checkIntervalHours: 9 }), 32400000);
    assert.equal(getUpdateIntervalMs({ error: "offline" }), 120000);
  } finally { globalThis.window = previous; }
});

test("manual update checking requests a fresh server check while polling reuses the cache", async () => {
  const env = createDomEnvironment();
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("root"));
  const queries = [];
  const checkedAt = new Date();
  const forcedCheckedAt = new Date(checkedAt.getTime() + 1000).toISOString();
  let badgeStore;
  function Probe() {
    badgeStore = useBadgeStore();
    return null;
  }

  globalThis.fetch = async (input) => {
    const url = new URL(input, window.location.origin);
    if (url.pathname !== "/api/updates/latest") return Response.json({});
    queries.push(url.search);
    const forced = url.searchParams.get("force") === "true";
    return Response.json({
      channel: "beta",
      currentVersion: "2.5.18-beta.1",
      latestVersion: "2.5.18-beta.1",
      latestRelease: null,
      releases: [],
      error: null,
      checkedAt: forced ? forcedCheckedAt : checkedAt.toISOString(),
      isUpdateAvailable: forced,
      updateId: forced ? "beta:sha256:new" : "beta:sha256:installed",
    });
  };

  try {
    await act(async () => root.render(React.createElement(Probe)));
    await act(async () => badgeStore.refresh());
    assert.deepEqual(queries, [""]);
    assert.equal(badgeStore.updates.checkedAt, checkedAt.toISOString());

    await act(async () => badgeStore.updates.checkForUpdates({ force: true }));
    assert.deepEqual(queries, ["", "?force=true"]);
    assert.equal(badgeStore.updates.checkedAt, forcedCheckedAt);
    assert.equal(badgeStore.isUpdateAvailable, true);
    assert.equal(badgeStore.latestUpdateTag, "beta:sha256:new");
  } finally {
    try { await act(async () => root.unmount()); }
    finally { env.restore(); }
  }
});
