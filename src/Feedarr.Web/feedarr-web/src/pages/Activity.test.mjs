import test from "node:test";
import assert from "node:assert/strict";
import React, { act } from "react";
import { build } from "esbuild";
import { createRequire } from "node:module";
import { mkdtemp, writeFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { createDomEnvironment } from "../test/domEnvironment.mjs";
const require = createRequire(import.meta.url);
const compiled = await build({
  stdin: { contents: `import React, {useEffect} from 'react'; import Card from './src/pages/settings/SettingsLogging.jsx'; import useMaintenanceSettings from './src/pages/settings/hooks/useMaintenanceSettings.js'; export function LoggingSettings() { const state = useMaintenanceSettings(); useEffect(() => { void state.loadMaintenanceSettings(); }, [state.loadMaintenanceSettings]); return React.createElement(React.Fragment, null, React.createElement('button', {type:'button',disabled: !state.isDirty,onClick:()=>state.saveMaintenanceSettings().catch(()=>{})}, 'Enregistrer'), React.createElement(Card, {settings: state.logging})); } export {default as Logs} from './src/pages/Activity.jsx'; export {default as History} from './src/pages/History.jsx'; export {BadgeStoreProvider, useBadgeStoreContext} from './src/badges/useBadgeStore.js'; export {SubbarProvider} from './src/layout/SubbarContext.jsx'; export {useSubbar} from './src/layout/useSubbar.js';`, resolveDir: fileURLToPath(new URL("../../", import.meta.url)), loader: "jsx" },
  loader: { ".css": "empty" }, jsx: "automatic", bundle: true, platform: "node", format: "esm", write: false, define: { "import.meta.env": JSON.stringify({ BASE_URL: "/" }) },
  plugins: [{ name: "react", setup(b) { b.onResolve({ filter: /^(?:react(?:$|[-/])|lucide-react$)/ }, args => ({ path: pathToFileURL(require.resolve(args.path)).href, external: true })); } }],
});
const temp = await mkdtemp(join(tmpdir(), "feedarr-activity-dom-"));
await writeFile(join(temp, "pages.mjs"), compiled.outputFiles[0].text);
const pages = await import(pathToFileURL(join(temp, "pages.mjs")));
await rm(temp, { recursive: true });
function Actions() { return pages.useSubbar().content; }

for (const scope of ["logs", "history"]) test(`${scope}: confirmation, scoped purge and page refresh`, async () => {
  const env = createDomEnvironment();
  let rows = [
    { id: 1, sourceId: 1, eventType: "sync", level: "info", message: "sync sentinel", createdAt: 1700000001, dataJson: '{"items":4}' },
    { id: 2, sourceId: 2, eventType: "poster_fetch", level: "warn", message: "log sentinel", createdAt: 1700000002, dataJson: '{"logFile":"retro-fixture.csv"}' },
  ];
  const calls = [];
  globalThis.fetch = async (url, init = {}) => {
    const target = new URL(url, "https://feedarr.test"); calls.push({ target, init });
    if (target.pathname === "/api/settings/logging") return Response.json({ minimumLevel: "Information" });
    if (target.pathname === "/api/sources") return Response.json([{ id: 1, name: "History source" }, { id: 2, name: "Log source" }]);
    if (target.pathname === "/api/activity/purge") {
      assert.equal(target.searchParams.get("scope"), scope);
      rows = rows.filter(row => scope === "logs" ? row.eventType === "sync" : row.eventType !== "sync"); return Response.json({ ok: true });
    }
    assert.equal(target.pathname, scope === "logs" ? "/api/activity/logs" : "/api/activity");
    if (scope === "logs") assert.equal(target.searchParams.get("scope"), "logs");
    let visible = rows.filter(row => target.searchParams.get("scope") === "logs" ? row.eventType !== "sync" : true);
    for (const field of ["eventType", "level"]) if (target.searchParams.get(field)) visible = visible.filter(row => row[field] === target.searchParams.get(field));
    return Response.json(scope === "logs" ? { items: visible, total: visible.length, page: 1, pageSize: 15 } : visible);
  };
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("root"));
  const wait = async predicate => {
    for (let i = 0; i < 100 && !predicate(); i++) await act(async () => { await new Promise(resolve => setTimeout(resolve, 5)); });
    assert.ok(predicate(), document.body.textContent);
  };
  const click = async text => {
    const button = [...document.querySelectorAll("button")].find(b => b.textContent.trim() === text && !b.disabled);
    assert.ok(button, text); await act(async () => button.click());
  };
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions), React.createElement(scope === "logs" ? pages.Logs : pages.History))));
    await wait(() => document.body.textContent.includes(scope === "logs" ? "log sentinel" : "History source"));
    if (scope === "logs") {
      assert.ok(!document.body.textContent.includes("sync sentinel")); assert.equal(document.querySelector('option[value="sync"]'), null);
      for (const [label, value, field] of [["Type", "poster_fetch", "eventType"], ["Niveau", "warn", "level"]]) {
        const select = document.querySelector(`select[aria-label="${label}"]`);
        await act(async () => { select.value = value; select.dispatchEvent(new window.Event("change", { bubbles: true })); });
        await wait(() => calls.some(c => c.target.searchParams.get(field) === value));
      }
      await act(async () => document.querySelector('[role="row"][tabindex="0"]').click());
      assert.equal(document.querySelector('a[download]').getAttribute("href"), "/api/posters/retro-fetch/log/retro-fixture.csv");
      assert.ok(document.querySelector('[role="dialog"]').textContent.includes("retro-fixture.csv"));
      await act(async () => document.querySelector('[role="dialog"] .modal-head button').click());
    }
    await click("Effacer");
    const confirmation = document.querySelector('[role="dialog"]');
    const actions = [...confirmation.querySelectorAll(".modal-body button")];
    assert.deepEqual(actions.map(action => action.textContent), ["Annuler", "Confirmer"]);
    assert.equal(actions[0].parentElement, actions[1].parentElement);
    assert.equal(actions[0].parentElement.style.justifyContent, "flex-end");
    assert.equal(actions[0].parentElement.style.gap, "8px");
    assert.equal(rows.length, 2);
    await click("Confirmer");
    await wait(() => scope === "logs" ? !document.body.textContent.includes("log sentinel") : document.body.textContent.includes("Aucune entrée d'historique"));
    assert.equal(rows.length, 1); assert.equal(rows[0].eventType, scope === "logs" ? "sync" : "poster_fetch");
    assert.equal(calls.filter(c => c.target.pathname === "/api/activity/purge").length, 1);
  } finally { await act(async () => root.unmount()); env.restore(); }
});


test("logs: server paging, debounced search, accessible detail and complete copy", async () => {
  const env = createDomEnvironment();
  const rows = Array.from({ length: 34 }, (_, i) => ({ id: i + 1, sourceId: 2, createdAt: 1700000000 + i, level: "info", eventType: "poster_fetch", message: i === 0 ? "<script>full message</script>" : `entry ${i}`, dataJson: i === 0 ? '{"correlationId":"corr-42","exception":{"type":"TimeoutException","message":"safe failure"}}' : "legacy invalid JSON" }));
  const calls = []; let copied = "";
  Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText: async text => { copied = text; } } });
  globalThis.fetch = async (url) => {
    const target = new URL(url, "https://feedarr.test"); calls.push(target);
    if (target.pathname === "/api/sources") return Response.json([{ id: 2, name: "Provider" }]);
    const page = Number(target.searchParams.get("page") || 1), size = Number(target.searchParams.get("pageSize") || 15), search = target.searchParams.get("search") || "";
    const filtered = rows.filter(row => `${row.message} ${row.dataJson}`.includes(search));
    return Response.json({ items: filtered.slice((page - 1) * size, page * size), total: filtered.length, page, pageSize: size });
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  const wait = async fn => { for (let i = 0; i < 200 && !fn(); i++) await act(async () => { await new Promise(r => setTimeout(r, 5)); }); assert.ok(fn(), document.body.textContent); };
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions), React.createElement(pages.Logs))));
    await wait(() => document.querySelectorAll('.logs-row').length === 15);
    await act(async () => document.querySelector('[aria-label="Page suivante"]').click());
    await wait(() => document.querySelector('.history-pagecount').textContent === "2 / 3");
    assert.equal(document.querySelector('.logs-row').textContent.includes("entry 15"), true);
    const search = document.querySelector('[type="search"]');
    await act(async () => { Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value").set.call(search, "corr-42"); search.dispatchEvent(new window.Event("input", { bubbles: true })); });
    await wait(() => document.querySelectorAll('.logs-row').length === 1);
    assert.equal(document.querySelector('.history-pagecount').textContent, "1 / 1");
    assert.ok(calls.some(call => call.searchParams.get("search") === "corr-42"));
    const row = document.querySelector('.logs-row');
    await act(async () => row.dispatchEvent(new window.KeyboardEvent("keydown", { key: "Enter", bubbles: true })));
    const modal = document.querySelector('[role="dialog"]');
    assert.ok(modal.textContent.includes("TimeoutException")); assert.ok(modal.textContent.includes("corr-42"));
    assert.equal(modal.querySelector('script'), null);
    await act(async () => [...modal.querySelectorAll('button')].find(button => button.textContent.includes("Copier le log")).click());
    assert.equal(JSON.parse(copied).data.exception.type, "TimeoutException");
    assert.equal(JSON.parse(copied).message, rows[0].message);
    await act(async () => modal.querySelector('.modal-head button').click());
    assert.equal(document.activeElement, row);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("logging settings: reads the persisted level and saves only the logging setting", async () => {
  const env = createDomEnvironment(); const writes = [];
  globalThis.fetch = async (url, init = {}) => {
    if (new URL(url, "https://feedarr.test").pathname === "/api/settings/maintenance") return Response.json({});
    if (init.method === "PUT") { writes.push(JSON.parse(init.body)); return Response.json(JSON.parse(init.body)); }
    return Response.json({ minimumLevel: "Warning" });
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.LoggingSettings)));
    const select = document.getElementById("minimum-log-level"); assert.equal(select.value, "Warning");
    await act(async () => { select.value = "Debug"; select.dispatchEvent(new window.Event("change", { bubbles: true })); });
    await act(async () => document.querySelector('button').click());
    assert.deepEqual(writes, [{ minimumLevel: "Debug" }]);
    assert.ok(document.querySelector("#logging .pulse-ok"));
    assert.equal([...document.querySelectorAll("#logging button")].some(button => button.textContent === "Enregistrer"), false);
    assert.equal(document.querySelector('button').disabled, true);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("logs: a late response cannot replace the newest search results", async () => {
  const env = createDomEnvironment(); let releaseOld; let oldRequested = false;
  const row = message => ({ items: [{ id: 1, message, level: "info", eventType: "source" }], total: 1, page: 1 });
  globalThis.fetch = async url => {
    const target = new URL(url, "https://feedarr.test");
    if (target.pathname === "/api/sources") return Response.json([]);
    if (target.searchParams.get("search") === "old") { oldRequested = true; return new Promise(resolve => { releaseOld = () => resolve(Response.json(row("stale result"))); }); }
    return Response.json(row(target.searchParams.get("search") === "new" ? "newest result" : "initial result"));
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  const wait = async fn => { for (let i = 0; i < 200 && !fn(); i++) await act(async () => { await new Promise(r => setTimeout(r, 5)); }); assert.ok(fn()); };
  const search = async value => act(async () => {
    const input = document.querySelector('[type="search"]');
    Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value").set.call(input, value);
    input.dispatchEvent(new window.Event("input", { bubbles: true }));
  });
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(pages.Logs))));
    await search("old"); await wait(() => oldRequested);
    await search("new"); await wait(() => document.body.textContent.includes("newest result"));
    await act(async () => { releaseOld(); await new Promise(resolve => setTimeout(resolve, 10)); });
    assert.ok(document.body.textContent.includes("newest result")); assert.ok(!document.body.textContent.includes("stale result"));
  } finally { releaseOld?.(); await act(async () => root.unmount()); env.restore(); }
});

test("log details preserve legacy values and copy on HTTP without Clipboard API", async () => {
  const { parseLogData, formatLogDetails, copyLogDetails } = await import("./activity/logDetails.js");
  assert.equal(parseLogData("legacy broken JSON"), "legacy broken JSON");
  assert.equal(parseLogData("0"), 0); assert.equal(parseLogData("false"), false);
  const entry = { id: 3, message: "full message", dataJson: "legacy broken JSON", sourceId: null };
  assert.equal(JSON.parse(formatLogDetails(entry)).dataJson, entry.dataJson);
  const env = createDomEnvironment(); let copied;
  try {
    Object.defineProperty(navigator, "clipboard", { configurable: true, value: undefined });
    document.execCommand = operation => { assert.equal(operation, "copy"); copied = document.querySelector('textarea').value; return true; };
    await copyLogDetails(entry);
    assert.equal(JSON.parse(copied).data, entry.dataJson); assert.equal(document.querySelector('textarea'), null);
  } finally { env.restore(); }
});

test("logging settings: temporary diagnostic starts, counts down and stops without changing the permanent level", async () => {
  const env = createDomEnvironment(); const writes = [];
  let status = { minimumLevel: "Error", diagnosticActive: false };
  globalThis.fetch = async (url, init = {}) => {
    const path = new URL(url, "https://feedarr.test").pathname;
    if (path.endsWith("/diagnostic")) {
      writes.push({ method: init.method, body: init.body && JSON.parse(init.body) });
      const active = init.method === "POST";
      status = { ...status, diagnosticActive: active, diagnosticLevel: active ? "Debug" : null,
        diagnosticExpiresAt: active ? new Date(Date.now() + 15 * 60000).toISOString() : null };
    }
    return Response.json(status);
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.LoggingSettings)));
    await act(async () => [...document.querySelectorAll('button')].find(b => b.textContent === "Démarrer").click());
    assert.deepEqual(writes[0], { method: "POST", body: { level: "Debug", durationMinutes: 15 } });
    assert.match(document.querySelector('[role="timer"]').textContent, /^1[45]:\d\d$/);
    assert.equal(document.getElementById("minimum-log-level").value, "Error");
    await act(async () => [...document.querySelectorAll('button')].find(b => b.textContent === "Arrêter").click());
    assert.equal(writes[1].method, "DELETE"); assert.equal(document.querySelector('[role="timer"]'), null);
    assert.ok([...document.querySelectorAll('button')].some(b => b.textContent === "Démarrer"));
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("logs: remembered pagination survives mount and diagnostics remain filterable", async () => {
  const env = createDomEnvironment(); const calls = [];
  window.sessionStorage.setItem("feedarr.logs.page", "3"); window.sessionStorage.setItem("feedarr.logs.pageSize", "50");
  globalThis.fetch = async url => {
    const target = new URL(url, "https://feedarr.test");
    if (target.pathname === "/api/sources") return Response.json([]);
    if (target.pathname === "/api/settings/logging") return Response.json({ minimumLevel: "Information" });
    calls.push(target.searchParams);
    return Response.json({ items: [{ id: 1, level: "debug", eventType: "diagnostic", message: "safe diagnostic", dataJson: '{"family":"rss"}' }], total: 150, page: Number(target.searchParams.get("page")), pageSize: 50 });
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions), React.createElement(pages.Logs))));
    assert.equal(calls[0].get("page"), "3"); assert.equal(calls[0].get("pageSize"), "50");
    const select = [...document.querySelectorAll('select')].find(s => [...s.options].some(o => o.value === "diagnostic"));
    await act(async () => { select.value = "diagnostic"; select.dispatchEvent(new window.Event("change", { bubbles: true })); });
    assert.equal(calls.at(-1).get("eventType"), "diagnostic"); assert.equal(calls.at(-1).get("page"), "1");
    assert.ok(document.body.textContent.includes("Filtres actifs"));
    assert.equal(window.sessionStorage.getItem("feedarr.logs.page"), "1");
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("log detail display deserializes once, preserves distinct data and leaves copy/export unchanged", async () => {
  const { formatLogDisplay, formatLogDetails } = await import("./activity/logDetails.js");
  const entry = { id: 42, message: "complete", dataJson: '{ "nested": { "value": 0 }, "safe": true }', data: { nested: { value: 0 }, safe: true }, extra: "kept" };
  const before = JSON.stringify(entry);
  const view = JSON.parse(formatLogDisplay(entry));
  assert.deepEqual(view.data, entry.data); assert.equal(view.context.extra, "kept");
  assert.ok(!Object.hasOwn(view, "additionalData")); assert.ok(!Object.hasOwn(view.context, "dataJson"));
  assert.equal(JSON.stringify(entry), before);
  const exported = JSON.parse(formatLogDetails(entry));
  assert.equal(exported.dataJson, entry.dataJson); assert.deepEqual(exported.data, entry.data);
  assert.deepEqual(JSON.parse(formatLogDisplay({ ...entry, data: { other: "kept" } })).additionalData, { other: "kept" });
  for (const value of ["legacy broken JSON", "false", "0", "null", "[]"]) {
    const result = JSON.parse(formatLogDisplay({ dataJson: value }));
    assert.deepEqual(result.data, value === "legacy broken JSON" ? value : JSON.parse(value));
  }
});

test("central logging save keeps diagnostics immediate, preserves drafts and shows row-level save failures", async () => {
  const env = createDomEnvironment(); const writes = []; let permanent = "Warning"; let rejectSave = true;
  globalThis.fetch = async (url, init = {}) => {
    const path = new URL(url, "https://feedarr.test").pathname;
    if (path === "/api/settings/maintenance") return Response.json({});
    if (init.method && init.method !== "GET") writes.push({ path, method: init.method, body: init.body && JSON.parse(init.body) });
    if (init.method === "PUT") {
      if (rejectSave) return Response.json({ title: "SQLite unavailable" }, { status: 503 });
      permanent = JSON.parse(init.body).minimumLevel;
    }
    return Response.json({
      minimumLevel: permanent,
      diagnosticActive: init.method === "POST",
      diagnosticLevel: init.method === "POST" ? "Debug" : null,
      diagnosticExpiresAt: init.method === "POST" ? new Date(Date.now() + 900000).toISOString() : null,
    });
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.LoggingSettings)));
    const select = document.getElementById("minimum-log-level");
    await act(async () => { select.value = "Error"; select.dispatchEvent(new window.Event("change", { bubbles: true })); });
    const save = document.querySelector("button"); assert.equal(save.disabled, false);
    await act(async () => [...document.querySelectorAll('button')].find(b => b.textContent === "Démarrer").click());
    assert.equal(permanent, "Warning"); assert.equal(select.value, "Error"); assert.equal(save.disabled, false);
    assert.deepEqual(writes, [{ path: "/api/settings/logging/diagnostic", method: "POST", body: { level: "Debug", durationMinutes: 15 } }]);
    await act(async () => [...document.querySelectorAll('button')].find(b => b.textContent === "Arrêter").click());
    assert.equal(writes[1].method, "DELETE"); assert.equal(select.value, "Error");
    await act(async () => save.click());
    assert.ok(document.querySelector("#logging .pulse-err")); assert.ok(document.querySelector("#logging [role=alert]"));
    assert.equal(select.value, "Error"); assert.equal(save.disabled, false);
    rejectSave = false;
    await act(async () => save.click());
    assert.equal(permanent, "Error"); assert.equal(save.disabled, true); assert.ok(document.querySelector("#logging .pulse-ok"));
    assert.equal(document.querySelector("#logging [role=alert]"), null);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("logging info tooltips support keyboard focus, Escape and touch-style clicks without saving", async () => {
  const env = createDomEnvironment();
  globalThis.fetch = async () => Response.json({ minimumLevel: "Information", diagnosticActive: false });
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.LoggingSettings)));
    const trigger = document.querySelector("#logging .info-tooltip-trigger");
    await act(async () => trigger.focus());
    let tooltip = document.querySelector('[role="tooltip"]');
    assert.ok(tooltip.textContent.includes("Enregistrer")); assert.equal(trigger.getAttribute("aria-describedby"), tooltip.id);
    await act(async () => trigger.dispatchEvent(new window.KeyboardEvent("keydown", { key: "Escape", bubbles: true })));
    assert.equal(document.querySelector('[role="tooltip"]'), null);
    await act(async () => trigger.click());
    tooltip = document.querySelector('[role="tooltip"]'); assert.ok(tooltip); assert.ok(Number.parseFloat(tooltip.style.left) >= 8);
    await act(async () => document.body.dispatchEvent(new window.Event("pointerdown", { bubbles: true })));
    assert.equal(document.querySelector('[role="tooltip"]'), null);
    assert.equal(document.querySelectorAll("#logging .info-tooltip-trigger").length, 2);
    assert.equal(document.querySelectorAll("#logging .logging-retention dd").length, 2);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("Logs options edit versioned selections, preserve drafts and share diagnostics with Maintenance", async () => {
  const env = createDomEnvironment();
  let time = Date.now();
  const originalNow = Date.now;
  Date.now = () => time;
  const timers = new Map();
  let nextTimer = 0;
  window.setInterval = callback => { timers.set(++nextTimer, callback); return nextTimer; };
  window.clearInterval = id => timers.delete(id);
  const calls = [];
  let value = { minimumLevel: "Warning", version: 1, families: {}, events: {} };
  let failRead = true;
  let failSave = false;
  const families = [{ id: "sources", fr: "Sources", en: "Sources" }, { id: "maintenance", fr: "Maintenance", en: "Maintenance" }];
  const events = [
    { id: "a", family: "sources", label: "Création", collectableInLogs: true },
    { id: "b", family: "sources", label: "Suppression", collectableInLogs: true },
    { id: "c", family: "maintenance", label: "Audit", collectableInLogs: true, required: true },
    { id: "d", family: "sources", label: "Candidat", collectableInLogs: false },
  ].map(item => ({ ...item, fr: { label: item.label, description: "Description" }, en: { label: item.label, description: "Description" } }));
  const status = () => {
    const remainingSeconds = value.diagnosticExpiresAt ? Math.max(0, Math.ceil((Date.parse(value.diagnosticExpiresAt) - time) / 1000)) : 0;
    return { ...value, diagnosticActive: remainingSeconds > 0, remainingSeconds };
  };

  globalThis.fetch = async (input, init = {}) => {
    const url = new URL(input, window.location.origin);
    const method = init.method || "GET";
    const body = init.body && JSON.parse(init.body);
    calls.push({ path: url.pathname, method, query: url.search, body });
    if (url.pathname === "/api/activity/logs") return Response.json({ items: [], total: 0, page: 1 });
    if (url.pathname === "/api/sources") return Response.json([]);
    if (url.pathname === "/api/settings/maintenance") return Response.json({});
    if (url.pathname.endsWith("/catalog")) return Response.json({ families, events });
    if (url.searchParams.has("includePolicy") && failRead)
      return Response.json({ title: "Read failed" }, { status: 503 });
    if (method === "PUT") {
      if (failSave) return Response.json({ title: "Save failed" }, { status: 503 });
      if (body.version !== undefined && body.version !== value.version)
        return Response.json({ error: "logging_version_conflict", version: value.version }, { status: 409 });
      if (body.resetToDefaults) value = { ...value, minimumLevel: "Information", families: {}, events: {} };
      else value = { ...value, ...body };
      value.version++;
    }
    if (method === "POST") {
      value = { ...value, version: value.version + 1, diagnosticLevel: body.level,
        diagnosticExpiresAt: new Date(time + body.durationMinutes * 60000).toISOString() };
    }
    if (method === "DELETE") value = { ...value, version: value.version + 1, diagnosticLevel: null, diagnosticExpiresAt: null };
    return Response.json({ ...status(), policy: { events: [{ id: "c", lockReason: "transactional_audit" }] } });
  };

  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("root"));
  const modal = () => document.querySelector('[role="dialog"][aria-label="Options des logs"]');
  const button = (text, parent = modal()) => [...parent.querySelectorAll("button")].find(node => node.textContent.trim() === text);
  const click = async node => act(async () => node.click());
  const select = async (node, next) => act(async () => {
    node.value = next;
    node.dispatchEvent(new window.Event("change", { bubbles: true }));
  });
  const control = id => modal().querySelector(`#${id}`);
  const heading = () => modal().querySelector('[aria-live="polite"]').textContent;
  const writes = () => calls.filter(({ method }) => method === "PUT");

  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions),
      React.createElement(pages.Logs), React.createElement(pages.LoggingSettings))));
    const header = document.querySelector(".logs-pagehead");
    const options = () => document.querySelector('.subaction[aria-label="Options"]');
    assert.ok(options().querySelector("svg.subaction__icon"));
    assert.ok(options().previousElementSibling.matches('.subaction[aria-label="Rafraîchir"]'));
    assert.ok(options().nextElementSibling.matches('.subaction[aria-label="Effacer"]'));
    assert.equal(timers.size, 1);

    await click(options());
    assert.match(modal().querySelector('[role="alert"]').textContent, /Read failed/);
    failRead = false;
    await click(button("Réessayer"));
    assert.match(heading(), /2\/2/);
    assert.ok(modal().contains(document.activeElement));
    assert.equal(modal().querySelectorAll('select').length, 1);
    assert.equal(modal().querySelectorAll('[aria-expanded="false"]').length, 2);
    assert.equal(control("logs-event-d"), null);

    await click(modal().querySelector('[aria-controls="logs-event-family-maintenance"]'));
    assert.equal(control("logs-event-c").getAttribute("aria-checked"), "true");
    assert.equal(control("logs-event-c").disabled, true);
    assert.match(modal().textContent, /audit transactionnel/);
    const disclosure = modal().querySelector('[aria-controls="logs-event-family-sources"]');
    assert.ok(disclosure.querySelector(".lucide-chevron-right"));
    await click(disclosure);
    assert.equal(disclosure.getAttribute("aria-expanded"), "true");
    assert.equal(control("logs-event-a").getAttribute("role"), "switch");
    await click(control("logs-event-a"));
    assert.match(heading(), /1\/2/);
    const family = modal().querySelector('[role="checkbox"][aria-label="Sources"]');
    assert.equal(family.getAttribute("aria-checked"), "mixed");
    assert.equal(family.classList.contains("is-mixed"), true);
    await click(family);
    assert.equal(disclosure.getAttribute("aria-expanded"), "true");
    assert.match(heading(), /2\/2/);
    await click(button("Tout désélectionner"));
    assert.match(heading(), /0\/2/);
    assert.equal(control("logs-event-c").getAttribute("aria-checked"), "true");
    await click(button("Tout sélectionner"));
    assert.match(heading(), /2\/2/);
    await click(button("Annuler"));
    assert.equal(writes().length, 0);

    await click(options());
    await click(button("Tout désélectionner"));
    await select(control("logs-options-minimum-log-level"), "Trace");
    failSave = true;
    await click(button("Appliquer"));
    assert.match(modal().querySelector('[role="alert"]').textContent, /Save failed/);
    assert.match(heading(), /0\/2/);
    assert.equal(control("logs-options-minimum-log-level").value, "Trace");
    failSave = false;
    value = { ...value, version: value.version + 1, events: { b: false } };
    await click(button("Appliquer"));
    assert.ok(button("Appliquer").disabled);
    assert.match(modal().querySelector('[role="alert"]').textContent, /ont changé/);
    await click(button("Recharger et conserver le brouillon"));
    assert.match(heading(), /0\/2/);
    await click(button("Appliquer"));
    assert.equal(modal(), null);
    assert.deepEqual(writes().at(-1).body, { version: 2, minimumLevel: "Trace", events: {}, families: { sources: false } });
    assert.match(header.textContent, /Collecte permanente.*Trace/);
    assert.equal(document.getElementById("minimum-log-level").value, "Trace");

    await click(options());
    await click(button("Valeurs par défaut"));
    assert.equal(writes().length, 3);
    await click(button("Confirmer"));
    assert.match(heading(), /2\/2/);
    assert.equal(control("logs-options-minimum-log-level").value, "Information");
    await click(button("Appliquer"));
    assert.deepEqual(writes().at(-1).body, { version: 3, resetToDefaults: true });

    const maintenance = document.getElementById("logging");
    await select(maintenance.querySelector("#diagnostic-log-level"), "Trace");
    await select(maintenance.querySelector("#diagnostic-log-duration"), "30");
    await click(button("Démarrer", maintenance));
    assert.match(header.textContent, /Diagnostic.*Trace.*30:00/);
    await click(options());
    assert.equal(modal().querySelector('[role="timer"]'), null);
    await act(async () => { time += 1000; timers.forEach(tick => tick()); });
    assert.equal(header.querySelector('[role="timer"]').textContent, "29:59");
    await click(button("Arrêter", maintenance));
    assert.equal(header.querySelector('[role="timer"]'), null);

    await act(async () => window.dispatchEvent(new window.KeyboardEvent("keydown", { key: "Escape" })));
    await act(async () => new Promise(resolve => requestAnimationFrame(resolve)));
    assert.equal(modal(), null);
    assert.equal(document.activeElement, options());
  } finally {
    await act(async () => root.unmount());
    Date.now = originalNow;
    env.restore();
  }
  assert.equal(timers.size, 0);
});


test("Logs acknowledges only successful visible loads, including newly discovered events", async () => {
  const env = createDomEnvironment();
  const generation = "c".repeat(32);
  const responses = [];
  let latest = 2;
  let store;
  function Probe() { store = pages.useBadgeStoreContext(); return null; }
  globalThis.fetch = async (url) => {
    const target = new URL(url, "https://feedarr.test");
    if (target.pathname === "/api/badges/summary") {
      const cursor = Number(target.searchParams.get("activitySinceId"));
      return Response.json({ activity: { generation, latestId: latest, sequence: latest, throughId: cursor, unreadCount: latest - cursor, tone: "error" } });
    }
    if (target.pathname === "/api/activity/logs") {
      return new Promise(resolve => responses.push(resolve));
    }
    if (target.pathname === "/api/sources") return Response.json([]);
    return Response.json({});
  };
  const page = id => Response.json({ items: [], total: 0, page: 1, pageSize: 15, activityGeneration: generation, activityThroughId: id });
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("root"));
  const render = show => root.render(React.createElement(pages.BadgeStoreProvider, null,
    React.createElement(pages.SubbarProvider, null, React.createElement(Probe), show && React.createElement(pages.Logs))));
  const resolvePage = async (i, response) => act(async () => responses[i](response));

  try {
    await act(async () => render(true));
    assert.equal(responses.length, 1);
    assert.equal(store.activity, 2);
    await act(async () => render(false));
    await resolvePage(0, page(2));
    assert.equal(store.activity, 2);
    assert.equal(store.captureLogsSeen().id, 0);

    await act(async () => render(true));
    await resolvePage(1, new Response("", { status: 500 }));
    assert.equal(store.captureLogsSeen().id, 0);
    await act(async () => render(false));

    Object.defineProperty(document, "visibilityState", { configurable: true, value: "hidden" });
    await act(async () => render(true));
    await resolvePage(2, page(2));
    assert.equal(store.captureLogsSeen().id, 0);

    Object.defineProperty(document, "visibilityState", { configurable: true, value: "visible" });
    await act(async () => document.dispatchEvent(new window.Event("visibilitychange")));
    await resolvePage(3, page(2));
    assert.equal(store.captureLogsSeen().id, 2);
    assert.equal(store.activity, 0);

    latest = 3;
    await act(async () => store.refresh());
    assert.equal(responses.length, 5);
    assert.equal(store.captureLogsSeen().id, 2);
    await resolvePage(4, page(3));
    assert.equal(store.captureLogsSeen().id, 3);
    assert.equal(store.activity, 0);

    await act(async () => render(false));
    latest = 4;
    await act(async () => store.refresh());
    assert.equal(store.activity, 1);
    const shared = { ...store.captureLogsSeen(), id: 4 };
    await act(async () => {
      const key = "feedarr:lastSeen:logs:v2";
      const newValue = JSON.stringify(shared);
      localStorage.setItem(key, newValue);
      window.dispatchEvent(new window.StorageEvent("storage", { key, newValue }));
    });
    assert.equal(store.captureLogsSeen().id, 4);
    assert.equal(store.activity, 0);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("the badge store drains an SSE invalidation received during a summary and refreshes on visibility", async () => {
  const env = createDomEnvironment();
  const originalEventSource = globalThis.EventSource;
  let source;
  globalThis.EventSource = class extends EventTarget {
    constructor() { super(); source = this; }
    close() {}
  };
  const generation = "d".repeat(32);
  const responses = [];
  let store;
  function Probe() { store = pages.useBadgeStoreContext(); return null; }
  globalThis.fetch = async (url) => {
    const target = new URL(url, "https://feedarr.test");
    if (target.pathname === "/api/badges/summary") return new Promise(resolve => responses.push(resolve));
    return Response.json({});
  };
  const summary = count => Response.json({
    activity: { generation, latestId: count, sequence: Math.max(1, count), throughId: 0, unreadCount: count, tone: count ? "error" : "info" },
    system: { tone: "warn" },
    releases: { totalCount: 2, latestTs: 20, newSinceTsCount: 2, tone: "info" },
  });
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("root"));

  try {
    await act(async () => root.render(React.createElement(pages.BadgeStoreProvider, null, React.createElement(Probe))));
    assert.equal(responses.length, 1);
    await act(async () => source.dispatchEvent(new Event("badges-changed")));
    assert.equal(responses.length, 1);
    await act(async () => responses[0](summary(1)));
    assert.equal(store.activity, 0);
    assert.equal(responses.length, 2);
    await act(async () => responses[1](summary(0)));
    assert.equal(store.activity, 0);
    assert.equal(store.activityTone, "info");
    assert.equal(store.system, "warn");
    assert.equal(store.releases, 2);

    Object.defineProperty(document, "hidden", { configurable: true, value: true });
    await act(async () => document.dispatchEvent(new window.Event("visibilitychange")));
    assert.equal(responses.length, 2);
    Object.defineProperty(document, "hidden", { configurable: true, value: false });
    await act(async () => document.dispatchEvent(new window.Event("visibilitychange")));
    assert.equal(responses.length, 3);
    await act(async () => responses[2](summary(1)));
    assert.equal(store.activity, 1);
    assert.equal(store.activityTone, "error");
  } finally {
    await act(async () => root.unmount());
    if (originalEventSource === undefined) delete globalThis.EventSource;
    else globalThis.EventSource = originalEventSource;
    env.restore();
  }
});
