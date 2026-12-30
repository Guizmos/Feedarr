import test from "node:test";
import assert from "node:assert/strict";
import { build } from "esbuild";
import { fileURLToPath } from "node:url";
const result = await build({ entryPoints: [fileURLToPath(new URL("../AutomaticHistoryMaintenance.jsx", import.meta.url))], bundle: true, platform: "node", format: "esm", write: false, loader: { ".css": "empty" },
  plugins: [{ name: "auto-maintenance", setup(b) {
    b.onResolve({ filter: /ui\/InfoTooltip\.jsx$/ }, () => ({ path: "tooltip", namespace: "tooltip" }));
    b.onLoad({ filter: /.*/, namespace: "tooltip" }, () => ({
      contents: "export default ({label,children})=>({type:'tooltip',props:{label},children:[]});",
    }));
    b.onResolve({ filter: /ui\/AppIcon\.jsx$/ }, () => ({ path: "icon", namespace: "icon" }));
    b.onLoad({ filter: /.*/, namespace: "icon" }, () => ({
      contents: "export default ()=>null;",
    }));
    b.onResolve({ filter: /^react$/ }, () => ({ path: "react", namespace: "test" }));
    b.onResolve({ filter: /api\/client\.js$/ }, () => ({ path: "api", namespace: "test" }));
    b.onResolve({ filter: /ui\/Modal\.jsx$/ }, () => ({ path: "modal", namespace: "test" }));
    b.onLoad({ filter: /^modal$/, namespace: "test" }, () => ({
      contents: "export default ({open,title,children})=>open?{type:'dialog',props:{title},children}:null;",
    }));
    b.onLoad({ filter: /.*/, namespace: "test" }, a => ({ contents: a.path === "api" ? "export const apiGet=(...a)=>globalThis.__auto.get(...a);" : `
      const React={Fragment:'fragment',createElement:(type,props,...children)=>({type,props:props||{},children})};export default React;
      export function useState(initial){const s=globalThis.__auto,i=s.index++;if(!(i in s.values))s.values[i]=initial;return[s.values[i],v=>{s.values[i]=typeof v==='function'?v(s.values[i]):v;}];}
      export const useCallback=f=>f;export const useEffect=f=>globalThis.__auto.effects.push(f);` }));
  } }], });
const { default: Panel } = await import(`data:text/javascript;base64,${Buffer.from(result.outputFiles[0].text).toString("base64")}`);
const nodes = n => !n || typeof n !== "object" ? [] : Array.isArray(n) ? n.flatMap(nodes) : typeof n.type === "function" ? nodes(n.type({ ...n.props, children: n.children })) : [n, ...n.children.flatMap(nodes)];
const text = n => n == null || typeof n === "boolean" ? "" : typeof n !== "object" ? String(n) : Array.isArray(n) ? n.map(text).join(" ") : typeof n.type === "function" ? text(n.type({ ...n.props, children: n.children })) : n.children.map(text).join(" ");
const defaults = { automaticHistoryPurgeEnabled: false, automaticDerivedStoreEvictionEnabled: false, technicalLogRetentionDays: 90 };
const status = { ...defaults, nextRunAt: "2026-11-28T11:00:00Z", lastReport: null,
  sqlite: { databaseBytes: 1048576, walBytes: 0, pageCount: 256, pageSize: 4096, freelistCount: 100, reusableBytes: 409600 } };
function harness(get = async () => status) {
  const state = globalThis.__auto = { values: [], index: 0, effects: [], get, settings: { ...defaults } };
  return { state, render: (extra = {}) => { state.index = 0; return Panel({ settingsLoaded: true, initialSettings: defaults, settings: state.settings, setSettings: fn => { state.settings = fn(state.settings); }, ...extra }); },
    effects: () => state.effects.splice(0).map(fn => fn()) };
}
const flush = () => new Promise(resolve => setImmediate(resolve));

test("GET-only loading, empty state, SQLite and disabled-by-default opt-ins", async () => {
  const calls = []; const h = harness(async path => { calls.push(path); return status; });
  try {
    assert.match(text(h.render()), /Chargement/); const cleanups = h.effects(); await flush();
    const tree = h.render(); assert.deepEqual(calls, ["/api/maintenance/history-maintenance"]);
    assert.match(text(tree), /Aucun passage enregistré/); assert.match(text(tree), /simulation, aucune suppression/);
    const database = text(h.render({ panel: "database" }));
    assert.match(database, /Pages libres/); assert.match(database, /Espace interne réutilisable estimé/);
    const checks = nodes(tree).filter(n => n.props.role === "switch");
    assert.equal(checks.length, 3); assert.ok(checks.every(n => n.props["aria-checked"] === false)); cleanups.forEach(fn => fn?.());
  } finally { delete globalThis.__auto; }
});
test("counters, eviction, durable protections, errors and deferred state", async () => {
  const h = harness(async () => ({ ...status, automaticHistoryPurgeEnabled: true, lastReport: {
    startedAt: "2026-11-28T10:00:00Z", durationMs: 30000, dryRun: false, deferredReason: "time_budget", deferredItems: 8,
    entitiesExamined: 100, storesEligible: 12, storesDeleted: 3, logsExamined: 500, logsEligible: 45, logsDeleted: 40,
    technicalLogClassification: { manual_or_durable_trace: 20 }, cleanup: { entityCandidates: 10, entitiesDeleted: 4,
      historicalEntityRetentionDays: 15, orphanPosterRetentionDays: 60,
      postersScanned: 250, posterCandidates: 20, postersDeleted: 15, storesScanned: 200, derivedStoresReconstructible: 6,
      missingPosterFiles: 2, missingStoreDirectories: 1, posterDeleteFailures: 3, storeDeleteFailures: 1, posterAttemptLimitDeferrals: 15,
      derivedStoresDetached: 2, errors: 1, reclaimedBytes: 1024, protectionReasons: { "entity:unknown_provenance": 80 } } } }));
  try {
    h.render(); h.effects(); await flush();
    const tree = h.render();
    assert.match(text(tree), /purge automatique active/); assert.match(text(tree), /30 secondes atteint/);
    nodes(tree).find(n => n.type === "button" && text(n) === "Détails").props.onClick();
    const dialog = nodes(h.render()).find(n => n.type === "dialog");
    assert.equal(dialog.props.title, "Détails du dernier cycle");
    assert.match(text(dialog), /Copies reconstructibles\s+6/);
    assert.match(text(dialog), /Posters absents\s+2/);
    assert.match(text(dialog), /Stores absents\s+1/);
    assert.match(text(dialog), /Échecs de suppression de posters\s+3/);
    assert.match(text(dialog), /Échecs de suppression de stores\s+1/);
    assert.match(text(dialog), /Posters reportés par le plafond\s+15/);
    assert.match(text(dialog), /Logs techniques\s+500\s+45\s+40/);
    assert.match(text(dialog), /Provenance historique inconnue/);
    assert.match(text(dialog), /Traces manuelles ou durables/);
    assert.match(text(dialog), /Conservation des entités historiques\s+15\s+jours/);
    assert.match(text(dialog), /Conservation des posters orphelins\s+60\s+jours/);
  } finally { delete globalThis.__auto; }
});
test("separate opt-ins require confirmation and only stage settings until Save", async () => {
  const previous = globalThis.window, confirmations = [], h = harness();
  try {
    h.render(); h.effects(); await flush(); globalThis.window = { confirm: message => { confirmations.push(message); return false; } };
    let inputs = nodes(h.render()).filter(n => n.props.role === "switch" || n.type === "input"); inputs[0].props.onClick();
    assert.equal(h.state.settings.automaticHistoryPurgeEnabled, false);
    globalThis.window.confirm = message => { confirmations.push(message); return true; };
    inputs[0].props.onClick(); inputs[1].props.onClick();
    assert.equal(h.state.settings.automaticHistoryPurgeEnabled, true); assert.equal(h.state.settings.automaticDerivedStoreEvictionEnabled, true);
    assert.notEqual(confirmations[1], confirmations[2]); assert.match(text(h.render()), /Modifications à enregistrer/);
    const before = confirmations.length; inputs = nodes(h.render()).filter(n => n.props.role === "switch" || n.type === "input");
    inputs[0].props.onClick(); assert.equal(confirmations.length, before);
    inputs[2].props.onClick();
    assert.equal(h.state.settings.automaticReleaseExpirationEnabled, true);
    assert.equal(h.state.settings.releaseExpirationConfirmed, true);
    assert.notEqual(confirmations.at(-1), confirmations[2]);
    nodes(h.render()).find(n => n.props.id === "maintenance-log-days").props.onChange({ target: { value: "120" } }); assert.equal(h.state.settings.technicalLogRetentionDays, "120");
  } finally { globalThis.window = previous; delete globalThis.__auto; }
});
test("failed or unloaded settings disable opt-ins; retry uses GET", async () => {
  let fail = true; const h = harness(async () => { if (fail) throw new Error("État indisponible"); return status; });
  try {
    h.render(); h.effects(); await flush(); let tree = h.render();
    assert.match(text(tree), /État indisponible/); assert.ok(nodes(tree).filter(n => n.type === "input" || n.props.role === "switch").every(n => n.props.disabled));
    fail = false; nodes(tree).find(n => n.type === "button" && text(n) === "Actualiser").props.onClick(); h.render(); h.effects(); await flush();
    tree = h.render({ settingsLoaded: false }); assert.ok(nodes(tree).filter(n => n.type === "input" || n.props.role === "switch").every(n => n.props.disabled));
    assert.doesNotMatch(text(h.render()), /État indisponible/);
  } finally { delete globalThis.__auto; }
});

test("separate sections and accessible switches", async () => {
 const h=harness();
 try {
 h.render(); h.effects(); await flush(); const all=nodes(h.render());
 assert.deepEqual(all.filter(n=>n.props.className?.split(" ").includes("settings-card__title")).map(n => text(n).trim()), ["État de la maintenance","Automatisation"]);
 for(const control of all.filter(n=>n.props.role==="switch")) {
 assert.ok(all.some(n=>n.props.id===control.props["aria-labelledby"]));
 if (control.props["aria-describedby"]) assert.ok(all.some(n=>n.props.id===control.props["aria-describedby"]));
 }
 assert.equal(all.filter(n=>n.props.type==="checkbox").length,0);
 } finally { delete globalThis.__auto; }
});

test("history retention fields stage independent covered durations without enabling deletion", async () => {
  const h = harness();
  try {
    h.render(); h.effects(); await flush();
    const controls = nodes(h.render()).filter(n => n.props.id === "maintenance-entity-days" || n.props.id === "maintenance-poster-days");
    assert.equal(controls.length, 2);
    for (const control of controls) {
      assert.equal(control.props.value, 30);
      assert.equal(control.props.min, "1");
      assert.equal(control.props.max, 365);
    }
    controls[0].props.onChange({ target: { value: "16" } });
    controls[1].props.onChange({ target: { value: "73" } });
    assert.equal(h.state.settings.historicalEntityRetentionDays, "16");
    assert.equal(h.state.settings.orphanPosterRetentionDays, "73");
    assert.equal(h.state.settings.automaticHistoryPurgeEnabled, false);
    assert.equal(h.state.settings.automaticDerivedStoreEvictionEnabled, false);
    assert.match(text(h.render()), /Modifications à enregistrer/);
  } finally { delete globalThis.__auto; }
});
