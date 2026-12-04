import test from "node:test";
import assert from "node:assert/strict";
import {
  badgeRegistry,
  getBadgeDefinition,
  selectRouteSeenKeys,
} from "../badgeRegistry.js";
import {
  computeBadgeSnapshot,
  legacySystemTonePatch,
  hydrateSeenState,
  mergeSeenEntry,
  mergeSeenState,
  normalizePath,
  persistSeenEntry,
} from "../useBadgeStore.js";

function createStorage(seed = {}) {
  const map = new Map(Object.entries(seed));
  return {
    getItem(key) {
      return map.has(key) ? map.get(key) : null;
    },
    setItem(key, value) {
      map.set(key, String(value));
    },
    removeItem(key) {
      map.delete(key);
    },
    dump() {
      return Object.fromEntries(map.entries());
    },
  };
}

function latestTemplate() {
  return {
    releases: { cursor: 1700000010, meta: { totalCount: 42, newSinceTsCount: 2 } },
    updates: {
      cursor: "v1.2.3",
      meta: {
        isUpdateAvailable: true,
        latestRelease: { tagName: "v1.2.3" },
        releases: [],
        enabled: true,
        checkIntervalHours: 6,
        currentVersion: "1.2.2",
      },
    },
  };
}

test("computeBadgeSnapshot returns 0/false when latest cursor equals seen cursor", () => {
  const latest = latestTemplate();
  const seen = {
    releases: { cursor: 1700000010, meta: { value: 42 } },
    updates: { cursor: "v1.2.3", meta: { value: 100 } },
  };

  const computed = computeBadgeSnapshot(badgeRegistry, latest, seen);
  assert.equal(computed.releases.value, 0);
  assert.equal(computed.updates.value, false);
});

test("computeBadgeSnapshot returns non-zero / true when latest cursor is newer", () => {
  const latest = latestTemplate();
  const seen = {
    releases: { cursor: 1700000000, meta: { value: 40 } },
    updates: { cursor: "v1.2.2", meta: { value: 100 } },
  };

  const computed = computeBadgeSnapshot(badgeRegistry, latest, seen);
  assert.equal(computed.releases.value, 2);
  assert.equal(computed.updates.value, true);
});

test("hydrateSeenState + persistSeenEntry roundtrip localStorage", () => {
  const updatesDef = getBadgeDefinition("updates");
  const releasesDef = getBadgeDefinition("releases");
  const storage = createStorage({
    "feedarr:lastSeen:releases_ts": "1700000000",
    "feedarr:lastSeen:releases": "39",
    "feedarr:lastSeenReleaseTag": "v1.2.2",
    "feedarr:lastSeenReleaseTag:ts": "1234",
  });

  const seen = hydrateSeenState(badgeRegistry, storage);
  assert.equal(seen.releases.cursor, 1700000000);
  assert.equal(seen.releases.meta.value, 39);
  assert.equal(seen.updates.cursor, "v1.2.2");
  assert.equal(seen.updates.meta.value, 1234);

  persistSeenEntry(releasesDef, { cursor: 1700001111, meta: { value: 40 } }, storage);
  persistSeenEntry(updatesDef, { cursor: "v1.2.3", meta: { value: 2222 } }, storage);

  const dumped = storage.dump();
  assert.equal(dumped["feedarr:lastSeen:releases_ts"], "1700001111");
  assert.equal(dumped["feedarr:lastSeen:releases"], "40");
  assert.equal(dumped["feedarr:lastSeenReleaseTag"], "v1.2.3");
  assert.equal(dumped["feedarr:lastSeenReleaseTag:ts"], "2222");
});

test("Logs route never acquits from the generic route listener", () => {
  const path = normalizePath("/feedarr/activity/", "/feedarr/");
  const noLatest = selectRouteSeenKeys({
    normalizedPath: path,
    latestByKey: {
      releases: { cursor: 0, meta: {} },
      updates: { cursor: "", meta: {} },
    },
  });
  assert.deepEqual(noLatest, []);

  const withLatest = selectRouteSeenKeys({
    normalizedPath: path,
    latestByKey: {
      activity: { cursor: 1700002000, meta: {} },
      releases: { cursor: 0, meta: {} },
      updates: { cursor: "", meta: {} },
    },
  });
  assert.deepEqual(withLatest, []);
});

test("normalizePath handles basename and trailing slash (prod-safe)", () => {
  assert.equal(normalizePath("/feedarr/library/", "/feedarr/"), "/library");
  assert.equal(normalizePath("feedarr/library", "/feedarr"), "/library");
  assert.equal(normalizePath("/library/", "/"), "/library");
  assert.equal(normalizePath("/feedarr", "/feedarr/"), "/");
});

test("mergeSeenState is monotonic for numeric cursors and update tag seenAt", () => {
  const current = {
    releases: { cursor: 1700000100, meta: { value: 50 } },
    updates: { cursor: "v1.2.3", meta: { value: 200 } },
  };

  const olderPatch = {
    releases: { cursor: 1700000000, meta: { value: 49 } },
    updates: { cursor: "v1.2.2", meta: { value: 100 } },
  };
  const mergedOlder = mergeSeenState(badgeRegistry, current, olderPatch);
  assert.equal(mergedOlder.releases.cursor, 1700000100);
  assert.equal(mergedOlder.updates.cursor, "v1.2.3");

  const newerPatch = {
    releases: { cursor: 1700000400, meta: { value: 51 } },
    updates: { cursor: "v1.2.4", meta: { value: 300 } },
  };
  const mergedNewer = mergeSeenState(badgeRegistry, current, newerPatch);
  assert.equal(mergedNewer.releases.cursor, 1700000400);
  assert.equal(mergedNewer.releases.meta.value, 51);
  assert.equal(mergedNewer.updates.cursor, "v1.2.4");
});

test("mergeSeenEntry keeps current update tag when incoming seenAt is stale", () => {
  const updatesDef = getBadgeDefinition("updates");
  const current = { cursor: "v2.0.0", meta: { value: 500 } };
  const incoming = { cursor: "v1.9.9", meta: { value: 499 } };
  const merged = mergeSeenEntry(updatesDef, current, incoming);
  assert.equal(merged.cursor, "v2.0.0");
  assert.equal(merged.meta.value, 500);
});

test("no reappear after seen on internal nav without new backend data", () => {
  const latest = latestTemplate();
  const unseen = {
    releases: { cursor: 0, meta: { value: 0 } },
    updates: { cursor: "", meta: { value: 0 } },
  };
  const seen = {
    releases: { cursor: latest.releases.cursor, meta: { value: latest.releases.meta.totalCount } },
    updates: { cursor: latest.updates.cursor, meta: { value: 999 } },
  };

  const before = computeBadgeSnapshot(badgeRegistry, latest, unseen);
  const after = computeBadgeSnapshot(badgeRegistry, latest, seen);
  const afterInternalNav = computeBadgeSnapshot(badgeRegistry, latest, seen);

  assert.equal(before.releases.value > 0, true);
  assert.equal(before.updates.value, true);

  assert.equal(after.releases.value, 0);
  assert.equal(after.updates.value, false);

  assert.equal(afterInternalNav.releases.value, 0);
  assert.equal(afterInternalNav.updates.value, false);
});



test("release errors survive badge metadata selection and keep cached changelog", () => {
  const release = { tagName: "v2.5.17", body: "Cached changelog" };
  const latest = getBadgeDefinition("updates").selectLatest(null, {
    error: "GitHub quota dépassé", latestRelease: release, releases: [release],
  });
  assert.equal(latest.meta.error, "GitHub quota dépassé");
  assert.equal(latest.meta.latestRelease.body, "Cached changelog");
  assert.equal(latest.meta.releases.length, 1);
});

test("the same displayed Docker version can have a new update badge", () => {
  const definition = getBadgeDefinition("updates");
  const release = {
    channel: "beta",
    latestVersion: "2.5.18-beta.1",
    isUpdateAvailable: true,
    latestRelease: { tagName: "v2.5.17" },
  };
  const first = definition.selectLatest(null, { ...release, updateId: "beta:sha256:first" });
  const next = definition.selectLatest(null, { ...release, updateId: "beta:sha256:next" });
  const seen = { updates: { cursor: first.cursor, meta: {} } };
  assert.equal(first.meta.latestVersion, next.meta.latestVersion);
  assert.equal(computeBadgeSnapshot(badgeRegistry, { updates: first }, seen).updates.value, false);
  assert.equal(computeBadgeSnapshot(badgeRegistry, { updates: next }, seen).updates.value, true);
});

test("legacy system badge clears after recovery", () => {
  for (const previous of ["error", "warn"]) {
    const extras = { systemTone: previous };
    const patch = legacySystemTonePatch({
      status: "fulfilled",
      value: { status: "ok", errors: 0, warnings: 0 },
    });
    assert.equal({ ...extras, ...patch }.systemTone, null);
  }
});

test("legacy system badge preserves alerts on failed or invalid responses", () => {
  for (const response of [
    { status: "rejected" },
    { status: "fulfilled", value: null },
    { status: "fulfilled", value: {} },
  ]) {
    assert.deepEqual(legacySystemTonePatch(response), {});
  }
});

test("legacy system badge still reports warning and error", () => {
  assert.deepEqual(
    legacySystemTonePatch({
      status: "fulfilled",
      value: { status: "warning" },
    }),
    { systemTone: "warn" }
  );
  assert.deepEqual(
    legacySystemTonePatch({
      status: "fulfilled",
      value: { ok: false },
    }),
    { systemTone: "error" }
  );
});
