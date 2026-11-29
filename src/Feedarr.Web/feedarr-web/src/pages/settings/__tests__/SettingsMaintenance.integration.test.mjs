import test from "node:test";
import assert from "node:assert/strict";
import { build } from "esbuild";
import { fileURLToPath } from "node:url";
import React, { act } from "react";
import { JSDOM } from "jsdom";
import { createRoot } from "react-dom/client";
import { renderToStaticMarkup } from "react-dom/server";
import { defaultMaintenanceSettings } from "../hooks/useMaintenanceSettings.js";
const result = await build({ entryPoints: [fileURLToPath(new URL("../SettingsMaintenance.jsx", import.meta.url))], bundle: true, platform: "node", format: "esm", write: false, loader: { ".css": "empty" },
  plugins: [{ name: "real-react", setup(b) {
    b.onResolve({ filter: /^(?:react(?:-dom)?(?:\/.*)?|lucide-react)$/ }, args => ({ path: import.meta.resolve(args.path), external: true }));
  } }], });
const { default: Page } = await import(`data:text/javascript;base64,${Buffer.from(result.outputFiles[0].text).toString("base64")}`).catch(error => { throw new Error(error.message); });
test("Maintenance starts on Général with the Statistics navigation", () => {
  const html = renderToStaticMarkup(React.createElement(Page, { maintenanceSettings: defaultMaintenanceSettings, initialMaintenanceSettings: defaultMaintenanceSettings, maintenanceSettingsLoaded: true }));
  assert.match(html, /État de la maintenance/);
  assert.match(html, /id="settings-maintenance-tab-general"[^>]*aria-selected="true"/);
  assert.equal((html.match(/role="tab"/g) || []).length, 6);
  assert.match(html, /maintenance-status__options/);
  assert.doesNotMatch(html, /type="checkbox"[^>]*checked=""/);
});


test("each tab exposes its own operations and preserves an analysis while navigating", async () => {
  const dom = new JSDOM('<div id="root"></div>', { url: "http://localhost/" });
  const previous = { window: globalThis.window, document: globalThis.document, fetch: globalThis.fetch,
    IS_REACT_ACT_ENVIRONMENT: globalThis.IS_REACT_ACT_ENVIRONMENT };
  const calls = [];
  Object.assign(globalThis, {
    window: dom.window, document: dom.window.document, IS_REACT_ACT_ENVIRONMENT: true,
    fetch: async (url, init) => {
      calls.push([String(url), init.method]);
      return new Response(JSON.stringify(String(url).includes("history-cleanup")
        ? { dryRun: true, entityCandidates: 3, entityBatchCandidates: 3 }
        : { automaticHistoryPurgeEnabled: false, sqlite: { databaseBytes: 4096 } }), { headers: { "Content-Type": "application/json" } });
    },
  });
  const container = document.getElementById("root");
  const root = createRoot(container);
  const visible = label => [...container.querySelectorAll("button")].find(button =>
    (button.getAttribute("aria-label") || button.textContent) === label && !button.closest("[hidden]"));
  async function click(label) {
    const button = visible(label);
    assert.ok(button, label);
    await act(async () => button.click());
  }
  try {
    await act(async () => root.render(React.createElement(Page, {
      maintenanceSettings: defaultMaintenanceSettings,
      initialMaintenanceSettings: defaultMaintenanceSettings,
      maintenanceSettingsLoaded: true,
    })));
    assert.equal(visible("Général").getAttribute("aria-selected"), "true");
    assert.equal(visible("Analyser sans supprimer"), undefined);
    await click("Base de données");
    assert.match(container.querySelector('[aria-labelledby="maintenance-sqlite-title"]').textContent, /Journal WAL/);
    await click("Posters");
    assert.match(container.querySelector(".settings-card:not([hidden] *)").textContent, /Supprimer tous les posters en cache/);
    await click("Historique");
    await click("Analyser sans supprimer");
    assert.match(visible("Analyser sans supprimer").closest(".indexer-card").textContent, /3 \/ 3/);
    await click("Avancés");
    assert.match(container.textContent, /Activez « Options avancées »/);
    assert.equal(visible("Analyser sans supprimer"), undefined);
    await click("Historique");
    assert.match(visible("Analyser sans supprimer").closest(".indexer-card").textContent, /3 \/ 3/);
    assert.deepEqual(calls.map(([url]) => url.split("?")[0]), [
      "/api/maintenance/history-maintenance", "/api/maintenance/history-cleanup",
    ]);
    assert.ok(calls.every(([, method]) => method == null || method === "GET"));
  } finally {
    await act(async () => root.unmount());
    Object.assign(globalThis, previous);
    dom.window.close();
  }
});
