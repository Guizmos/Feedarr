import test from "node:test";
import assert from "node:assert/strict";
import React, { act } from "react";
import { build } from "esbuild";
import { createRequire } from "node:module";
import { mkdtemp, writeFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { createDomEnvironment } from "../../test/domEnvironment.mjs";
import { defaultUi } from "./hooks/useUiSettings.js";
const require = createRequire(import.meta.url);
const compiled = await build({
  stdin: { contents: `export {default as MatchingReplay} from './src/pages/settings/MatchingReplayPanel.jsx'; export {default as Automatic} from './src/pages/settings/AutomaticHistoryMaintenance.jsx'; export {default as Maintenance} from './src/pages/settings/SettingsMaintenance.jsx'; export {default as MetadataPage} from './src/pages/settings/SettingsProviders.jsx'; export {default as useProviderInstances} from './src/pages/settings/hooks/useExternalProviderInstances.js'; export {default as UI} from './src/pages/settings/SettingsUI.jsx'; export {default as Users} from './src/pages/settings/SettingsUsers.jsx'; export {default as Backup} from './src/pages/settings/SettingsBackup.jsx'; export {default as Sync} from './src/components/indexers/IndexersSyncSettingsCard.jsx'; export {default as Providers} from './src/pages/Providers.jsx'; export {default as Indexers} from './src/pages/Indexers.jsx'; export {default as Metadata} from './src/pages/settings/ExternalProviderInstancesSection.jsx'; export {default as Applications} from './src/pages/settings/SettingsApplications.jsx'; export {SubbarProvider} from './src/layout/SubbarContext.jsx';`, resolveDir: fileURLToPath(new URL("../../../", import.meta.url)), loader: "jsx" },
  loader: { ".css": "empty" }, jsx: "automatic", bundle: true, platform: "node", format: "esm", write: false,
  define: { "import.meta.env": JSON.stringify({ BASE_URL: "/" }) },
  plugins: [{ name: "react", setup(b) { b.onResolve({ filter: /^(?:react(?:$|[-/])|lucide-react$)/ }, args => ({ path: pathToFileURL(require.resolve(args.path)).href, external: true })); } }],
});
const temp = await mkdtemp(join(tmpdir(), "feedarr-settings-tooltips-"));
await writeFile(join(temp, "pages.mjs"), compiled.outputFiles[0].text);
const pages = await import(pathToFileURL(join(temp, "pages.mjs")));
await rm(temp, { recursive: true });

test("UI language descriptions use the shared tooltip while reload warnings remain visible", async () => {
  const env = createDomEnvironment(); const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.UI, { ui: defaultUi, setUiField: () => {}, handleThemeChange: () => {}, sourceOptions: [], appOptions: [], categoryOptions: [] })));
    assert.equal(document.querySelectorAll('#language .info-tooltip-trigger').length, 2);
    assert.ok(document.querySelector('#language .settings-help').textContent.includes("Rechargement"));
    assert.equal(document.querySelector('[role=tooltip]'), null);
    await act(async () => document.querySelector('#language .info-tooltip-trigger').focus());
    assert.match(document.querySelector('[role=tooltip]').textContent, /synopsis/);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("security help remains available in tooltips and backup prerequisites remain visible", async () => {
  const env = createDomEnvironment(); const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.Users, { security: { username: "admin", password: "", passwordConfirmation: "", publicBaseUrl: "", requireHttps: false }, setSecurity: () => {} })));
    assert.equal(document.querySelectorAll('.info-tooltip-trigger').length, 3);
    await act(async () => document.querySelector('[aria-label="Transport"].info-tooltip-trigger').focus());
    assert.ok(document.querySelector('[role=tooltip]').textContent.includes("HTTP n’est pas chiffré"));
    await act(async () => document.querySelector('.settings-card__title .info-tooltip-trigger').focus());
    assert.ok(document.querySelector('[role=tooltip]').textContent.includes("Security__AllowHttpRecovery=true"));
    await act(async () => document.querySelector('[aria-label="URL publique"].info-tooltip-trigger').focus());
    assert.ok(document.querySelector('[role=tooltip]').textContent.includes("cookies de session"));
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(pages.Backup))));
    assert.ok(document.body.textContent.includes("Conservez le mot de passe"));
    await act(async () => document.querySelector('[aria-label="Restauration"]').focus());
    assert.ok(document.querySelector('[role=tooltip]').textContent.includes("réactivation demande une confirmation"));
    assert.ok(document.body.textContent.includes("Le compte administrateur, la politique HTTP/HTTPS et votre bibliothèque restent conservés"));
    assert.equal(document.querySelector('#backup-password').minLength, 12); assert.equal(document.querySelector('#restore-file').required, true);
    assert.equal(document.querySelectorAll('.info-tooltip-trigger').length, 2);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("RSS descriptions move to tooltips without hiding limits or changing controls and network writes", async () => {
  const env = createDomEnvironment(); const writes = [];
  globalThis.fetch = async (_url, init = {}) => { if (init.method && init.method !== "GET") writes.push(init); return Response.json({ rssLimitPerCategory: 50, rssLimitGlobalPerSource: 250 }); };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.Sync)));
    assert.equal(document.querySelectorAll('.info-tooltip-trigger').length, 2);
    assert.ok(document.body.textContent.includes("Doit être ≥ à la limite par catégorie"));
    const inputs = [...document.querySelectorAll('input[type=number]')]; assert.ok(inputs.some(input => input.min === "10" && input.max === "500"));
    await act(async () => document.querySelector('.info-tooltip-trigger').focus());
    assert.ok(document.querySelector('[role=tooltip]').textContent.includes("purge des plus anciens")); assert.deepEqual(writes, []);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("maintenance moves secondary performance explanations to tooltips while keeping destructive consequences visible", async () => {
  const env = createDomEnvironment();
  globalThis.fetch = async () => Response.json({ automaticHistoryPurgeEnabled: false });
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  const activeText = () => [...document.querySelectorAll('.settings-help')].filter(node => !node.closest('[hidden]')).map(node => node.textContent).join(' ');
  const select = async name => act(async () => [...document.querySelectorAll('[role=tab]')].find(node => node.textContent === name).click());
  try {
    await act(async () => root.render(React.createElement(pages.Maintenance, { maintenanceSettings: { maintenanceAdvancedOptionsEnabled: true }, initialMaintenanceSettings: {} })));
    const stateCard = document.querySelector('[aria-labelledby="maintenance-state-title"]');
    const automationCard = document.querySelector('[aria-labelledby="maintenance-automation-title"]');
    assert.equal(stateCard.parentElement, automationCard.parentElement);
    assert.ok(stateCard.parentElement.classList.contains("settings-grid"));
    assert.equal(stateCard.querySelector('.settings-help'), null);
    assert.ok(stateCard.querySelector('.settings-card__title .info-tooltip-trigger'));
    await select("Avancés");
    assert.equal(activeText().includes("sans effet runtime pour l'instant"), false);
    const row = [...document.querySelectorAll('.indexer-card')].find(node => node.textContent.includes("Poster workers") && !node.closest('[hidden]'));
    await act(async () => row.querySelector('.info-tooltip-trigger').focus());
    assert.ok(document.querySelector('[role=tooltip]').textContent.includes("sans effet runtime pour l'instant"));
    await act(async () => row.querySelector('.info-tooltip-trigger').blur());
    await select("Posters"); assert.ok(activeText().includes("Supprime les posters téléchargés localement"));
    await select("Historique"); assert.ok(activeText().includes("Supprime les logs d'activité"));
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("cycle modal uses a compact result table, valid totals and preserves technical protections", async () => {
  const env = createDomEnvironment();
  const report = { dryRun: true, entitiesExamined: 10, storesEligible: 7, storesDeleted: 3, logsExamined: 40, logsEligible: 8, logsDeleted: 4, arrStatusesExamined: 50, arrNegativesEligible: 9, arrNegativesDeleted: 5, directoryNamesEnumerated: 77, directoryEnumerationMs: 200, technicalLogClassification: { manual_or_durable_trace: 6 }, cleanup: { entityCandidates: 999, entitiesDeleted: 1, postersScanned: 20, posterCandidates: 6, postersDeleted: 2, storesScanned: 30, errors: 0, derivedStoresReconstructible: 0, derivedStoresDetached: 0, reclaimedBytes: 0, protectionReasons: { "entity:unknown_provenance": 12 } } };
  globalThis.fetch = async () => Response.json({ automaticHistoryPurgeEnabled: false, lastReport: report });
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.Automatic)));
    await act(async () => [...document.querySelectorAll('button')].find(button => button.textContent === "Détails").click());
    const modal = document.querySelector('[role=dialog]');
    assert.ok(modal.textContent.includes("Simulation")); assert.equal(modal.querySelectorAll('tbody tr').length, 5);
    assert.deepEqual([...modal.querySelectorAll('tfoot td')].map(cell => cell.textContent), ["150", "—", "15"]);
    assert.deepEqual([...modal.querySelectorAll('.maintenance-cycle__overview dd')].map(cell => cell.textContent), ["150", "15", "0"]);
    assert.ok(modal.querySelector('details').textContent.includes("Provenance historique inconnue"));
    assert.ok(modal.querySelector('details').textContent.includes("Traces manuelles ou durables"));
    assert.ok(modal.querySelector('details').textContent.includes("77"));
    assert.ok(modal.querySelector('.maintenance-cycle__additional').textContent.includes("0 B"));
    assert.equal(modal.querySelectorAll('.maintenance-cycle__table tbody .info-tooltip-trigger').length, 2);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("cycle modal keeps missing counters distinct from actual zero", async () => {
  const env = createDomEnvironment();
  globalThis.fetch = async () => Response.json({ automaticHistoryPurgeEnabled: false, lastReport: { entitiesExamined: 0, cleanup: { errors: 0, derivedStoresReconstructible: 0 } } });
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.Automatic)));
    await act(async () => [...document.querySelectorAll('button')].find(button => button.textContent === "Détails").click());
    const modal = document.querySelector('[role=dialog]');
    assert.deepEqual([...modal.querySelectorAll('tfoot td')].map(cell => cell.textContent), ["—", "—", "—"]);
    assert.deepEqual([...modal.querySelectorAll('.maintenance-cycle__additional dd')].map(cell => cell.textContent), ["0", "—", "—"]);
    assert.equal(modal.querySelector('tbody td').textContent, "0");
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("automation explanations use tooltips without bypassing purge confirmation", async () => {
  const env = createDomEnvironment(); let changes = 0;
  globalThis.fetch = async () => Response.json({ automaticHistoryPurgeEnabled: false });
  window.confirm = () => false;
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.Automatic, { settingsLoaded: true, settings: {}, initialSettings: {}, setSettings: () => changes++ })));
    const control = document.querySelector('[aria-labelledby="maintenance-purge-label"]');
    await act(async () => control.click()); assert.equal(changes, 0);
    assert.ok(document.body.textContent.includes("supprime définitivement"));
    assert.equal(document.querySelector('#maintenance-purge-help'), null);
    const label = document.getElementById('maintenance-purge-label');
    await act(async () => label.parentElement.querySelector('.info-tooltip-trigger').focus());
    assert.ok(document.querySelector('[role=tooltip]').textContent.includes("Corrections manuelles"));
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("matching diagnostic uses shared spaced actions and preserves the analysis request", async () => {
  const env = createDomEnvironment(); const writes = [];
  globalThis.fetch = async (_url, init = {}) => {
    if (init.method === "POST") writes.push(JSON.parse(init.body));
    return Response.json({ generation: 4, running: false, entries: [] });
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(pages.MatchingReplay)));
    const input = document.getElementById('matching-replay-ids');
    const actions = input.closest('.indexer-card').querySelector('.formactions');
    assert.ok(actions.classList.contains('formactions--spaced'));
    await act(async () => { Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value").set.call(input, "42, 43"); input.dispatchEvent(new window.Event("input", { bubbles: true })); });
    await act(async () => [...actions.querySelectorAll('button')].find(button => button.textContent === "Analyser").click());
    assert.deepEqual(writes, [{ count: 10, mode: "tmdb", budget: 30, generation: 4, selection: { method: "ids", releaseIds: [42, 43] } }]);
    assert.ok([...actions.querySelectorAll('button')].some(button => button.textContent === "Actualiser"));
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("the Posters modal refreshes a single library coverage snapshot and keeps the separate file count", async (t) => {
  t.mock.timers.enable({ apis: ["setInterval"] });
  const env = createDomEnvironment();
  const { createRoot } = await import("react-dom/client");
  const root = createRoot(document.getElementById("root"));
  let coverage = { total: 3942, count: 39 };
  let local = { count: 1250 };
  const requests = [];
  globalThis.fetch = async (url) => {
    const path = new URL(url, window.location.origin).pathname;
    requests.push(path);
    const data = path === "/api/posters/count" ? local : coverage;
    assert.ok(["/api/posters/count", "/api/posters/missing-count"].includes(path));
    return Response.json(data);
  };

  function Harness({ open }) {
    const controller = pages.useProviderInstances();
    return React.createElement(pages.MetadataPage, { controller, posterModalOpen: open, closePosterModal() {} });
  }

  function rows() {
    return [...document.querySelectorAll('[role="dialog"] .indexer-row')].map((row) =>
      [row.querySelector(".indexer-title").textContent, row.querySelector(".indexer-status").textContent.trim()]);
  }

  try {
    await act(async () => root.render(React.createElement(Harness, { open: false })));
    assert.deepEqual(requests, []);
    await act(async () => root.render(React.createElement(Harness, { open: true })));
    assert.deepEqual(rows(), [
      ["Posters locaux", "1250"],
      ["Releases totales", "3942"],
      ["Posters manquants", "39"],
      ["Pourcentage de matching", "99.01%"],
    ]);
    coverage = { total: 3943, count: 38 };
    await act(async () => t.mock.timers.tick(4000));
    assert.deepEqual(rows().map(([, value]) => value), ["1250", "3943", "38", "99.04%"]);

    coverage = { total: 0, count: 0 };
    local = { count: 1251 };
    await act(async () => document.dispatchEvent(new window.Event("visibilitychange")));
    assert.deepEqual(rows().map(([, value]) => value), ["1251", "0", "0", "0.00%"]);
    await act(async () => root.render(React.createElement(Harness, { open: false })));
    const requestCount = requests.length;
    await act(async () => t.mock.timers.tick(4000));
    assert.equal(requests.length, requestCount);
  } finally {
    await act(async () => root.unmount());
    env.restore();
  }
});
