import test from "node:test";
import assert from "node:assert/strict";
import React, { act, useEffect, useState } from "react";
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
  stdin: { contents: `export {default as useMaintenanceSettings} from './src/pages/settings/hooks/useMaintenanceSettings.js'; export {SectionNavigationHeader as Header, SectionNavigationProvider as Provider} from './src/ui/SectionNavigation.jsx'; export {default as UI} from './src/pages/settings/SettingsUI.jsx'; export {default as Maintenance} from './src/pages/settings/SettingsMaintenance.jsx';`, resolveDir: fileURLToPath(new URL("../../../", import.meta.url)), loader: "jsx" },
  loader: { ".css": "empty" }, jsx: "automatic", bundle: true, platform: "node", format: "esm", write: false,
  define: { "import.meta.env": JSON.stringify({ BASE_URL: "/" }) },
  plugins: [{ name: "react", setup(b) { b.onResolve({ filter: /^(?:react(?:$|[-/])|lucide-react$)/ }, args => ({ path: pathToFileURL(require.resolve(args.path)).href, external: true })); } }],
});
const temp = await mkdtemp(join(tmpdir(), "feedarr-section-navigation-"));
await writeFile(join(temp, "pages.mjs"), compiled.outputFiles[0].text);
const pages = await import(pathToFileURL(join(temp, "pages.mjs")));
await rm(temp, { recursive: true });
const tab = label => [...document.querySelectorAll('[role="tab"]')].find(node => node.textContent === label);
const click = async label => act(async () => tab(label).click());
const visiblePanels = () => [...document.querySelectorAll('[role="tabpanel"]')].filter(node => !node.hidden);

test("UI segmented navigation supports keyboard, keeps cards mounted and preserves unsaved values", async () => {
  const env = createDomEnvironment(); let requests = 0;
  globalThis.fetch = async () => { requests++; throw new Error("UI category changes must not fetch"); };
  function Harness() {
    const [ui, setUi] = useState(defaultUi);
    return React.createElement(pages.Provider, null, React.createElement(pages.Header, null, React.createElement("h1", null, "UI")), React.createElement(pages.UI, { ui, setUiField: (key, value) => setUi(old => ({ ...old, [key]: value })), handleThemeChange: () => {}, sourceOptions: [], appOptions: [], categoryOptions: [] }));
  }
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(Harness)));
    assert.equal(document.querySelector(".pagehead [role=tablist]"), tab("Général").parentElement);
    assert.ok(document.querySelector(".pagehead").nextElementSibling.classList.contains("pagehead__divider"));
    assert.equal(tab("Général").getAttribute("aria-selected"), "true"); assert.equal(visiblePanels().length, 1);
    tab("Général").focus();
    await act(async () => tab("Général").dispatchEvent(new window.KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true })));
    assert.equal(document.activeElement, tab("Badges")); assert.equal(tab("Badges").tabIndex, 0); assert.equal(tab("Général").tabIndex, -1);
    assert.equal(visiblePanels()[0].id, tab("Badges").getAttribute("aria-controls"));
    const debug = document.querySelector('#logs [role="switch"]:nth-of-type(1)') || document.querySelector('#logs button');
    assert.ok(debug);
    await click("Bibliothèque");
    const input = [...document.querySelectorAll("#defaults select")].find(select => [...select.options].some(option => option.value === "500"));
    await act(async () => { input.value = "200"; input.dispatchEvent(new window.Event("change", { bubbles: true })); });
    await click("Général"); await click("Bibliothèque");
    assert.equal([...document.querySelectorAll("#defaults select")].find(select => [...select.options].some(option => option.value === "500")), input); assert.equal(input.value, "200");
    await act(async () => tab("Bibliothèque").dispatchEvent(new window.KeyboardEvent("keydown", { key: "End", bubbles: true })));
    assert.equal(document.activeElement, tab("Filtres"));
    await act(async () => tab("Filtres").dispatchEvent(new window.KeyboardEvent("keydown", { key: "Home", bubbles: true })));
    assert.equal(document.activeElement, tab("Général")); assert.equal(requests, 0);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("Maintenance keeps General default and diagnostic drafts mounted without repeated requests", async () => {
  const env = createDomEnvironment(); const requests = [];
  globalThis.fetch = async url => {
    const path = new URL(url, "https://feedarr.test").pathname; requests.push(path);
    if (path === "/api/settings/logging") return Response.json({ minimumLevel: "Information", diagnosticActive: false });
    return Response.json({ automaticHistoryPurgeEnabled: false });
  };
  function MaintenanceHarness() {
    const state = pages.useMaintenanceSettings();
    useEffect(() => { void state.loadMaintenanceSettings(); }, [state.loadMaintenanceSettings]);
    return React.createElement(pages.Provider, null, React.createElement(pages.Header, null, React.createElement("h1", null, "Maintenance")), React.createElement(pages.Maintenance, { maintenanceSettings: state.maintenanceSettings, initialMaintenanceSettings: state.initialMaintenanceSettings, loggingSettings: state.logging }));
  }
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  try {
    await act(async () => root.render(React.createElement(MaintenanceHarness)));
    assert.equal(document.querySelector(".pagehead [role=tablist]"), tab("Général").parentElement);
    assert.equal(document.querySelector(".system-section [role=tablist]"), null);
    assert.equal(tab("Général").getAttribute("aria-selected"), "true");
    assert.equal(requests.filter(p => p === "/api/settings/logging").length, 1);
    assert.deepEqual([...document.querySelectorAll('[role="tab"]')].map(t => t.textContent), ["Général", "Base de données", "Posters", "Historique", "Journalisation", "Avancés"]);
    await click("Journalisation");
    const select = document.getElementById("minimum-log-level");
    await act(async () => { select.value = "Debug"; select.dispatchEvent(new window.Event("change", { bubbles: true })); });
    const before = requests.length;
    await click("Historique"); await click("Avancés"); await click("Base de données"); await click("Général"); await click("Journalisation");
    assert.equal(document.getElementById("minimum-log-level"), select); assert.equal(select.value, "Debug");
    assert.equal(requests.length, before); assert.equal(visiblePanels().length, 1);
    assert.equal(visiblePanels()[0].id, tab("Journalisation").getAttribute("aria-controls"));
    assert.equal(requests.filter(p => p === "/api/settings/logging").length, 2);
  } finally { await act(async () => root.unmount()); env.restore(); }
});
