import test from "node:test";
import assert from "node:assert/strict";
import React, { act } from "react";
import { createDomEnvironment } from "../../test/domEnvironment.mjs";
import { LOGS_SEEN_KEY, useLogsBadge } from "../useLogsBadge.js";

const db = "a".repeat(32);
const replacement = "b".repeat(32);
const summary = (throughId, latestId, unreadCount, tone = "error") => ({
  generation: db, throughId, latestId, unreadCount, tone, sequence: latestId,
});
const page = id => ({ activityGeneration: db, activityThroughId: id });

test("Logs acknowledges only the page watermark and ignores an in-flight aggregate based on old seen state", async () => {
  const env = createDomEnvironment();
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("root"));
  let store;
  let refreshes = 0;
  const requestRefresh = () => refreshes++;
  const broadcast = () => {};
  function Probe() { store = useLogsBadge({ requestRefresh, broadcast }); return null; }

  try {
    localStorage.setItem("feedarr:lastSeen:activity", "100");
    await act(async () => root.render(React.createElement(Probe)));
    assert.equal(store.queryFor(store.capture()).activitySinceTs, "100");
    await act(async () => store.applySummary(summary(6, 8, 2), store.capture()));
    assert.equal(store.queryFor(store.capture()).activitySinceId, "6");
    assert.equal(store.badge.count, 2);
    const pending = store.capture();

    Object.defineProperty(document, "visibilityState", { configurable: true, value: "hidden" });
    await act(async () => store.acknowledge(page(7), pending));
    assert.equal(store.capture().id, 6);
    Object.defineProperty(document, "visibilityState", { configurable: true, value: "visible" });
    await act(async () => store.acknowledge(page(7), pending));
    assert.equal(store.capture().id, 7);
    assert.equal(store.badge.count, 0);
    assert.equal(refreshes, 1);

    await act(async () => store.applySummary(summary(6, 9, 3), pending));
    assert.equal(store.badge.count, 0);
    await act(async () => store.applySummary(summary(7, 9, 1, "warn"), store.capture()));
    assert.equal(store.badge.count, 1);
    assert.equal(store.badge.tone, "warn");
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("Logs merges concurrent acknowledgements from two stores and ignores an old database generation", async () => {
  const env = createDomEnvironment();
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("root"));
  const tabs = {};
  const requestRefresh = () => {};
  function Probe({ name }) {
    tabs[name] = useLogsBadge({ requestRefresh, broadcast: entry => tabs[name === "A" ? "B" : "A"].syncSeen(entry) });
    return null;
  }

  try {
    localStorage.setItem(LOGS_SEEN_KEY, JSON.stringify({ generation: db, id: 2, revision: 1 }));
    await act(async () => root.render(React.createElement(React.Fragment, null,
      React.createElement(Probe, { name: "A" }), React.createElement(Probe, { name: "B" }))));
    const pending = tabs.B.capture();
    await act(async () => tabs.A.acknowledge(page(9), tabs.A.capture()));
    assert.equal(tabs.B.capture().id, 9);
    await act(async () => tabs.B.acknowledge(page(5), pending));
    await act(async () => tabs.A.syncSeen({ generation: db, id: 4, revision: 1 }));
    assert.equal(tabs.A.capture().id, 9);
    assert.equal(JSON.parse(localStorage.getItem(LOGS_SEEN_KEY)).id, 9);

    const previousDb = tabs.A.capture();
    await act(async () => tabs.A.applySummary({ ...summary(1, 1, 0), generation: replacement }, previousDb));
    await act(async () => tabs.A.acknowledge(page(10), previousDb));
    assert.equal(tabs.A.capture().generation, replacement);
    assert.equal(tabs.A.capture().id, 1);
  } finally { await act(async () => root.unmount()); env.restore(); }
});
