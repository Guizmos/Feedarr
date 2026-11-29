import test from "node:test";
import assert from "node:assert/strict";
import React, { act } from "react";
import { build } from "esbuild";
import { createRequire } from "node:module";
import { mkdtemp, writeFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { createDomEnvironment } from "../../../test/domEnvironment.mjs";
const require = createRequire(import.meta.url);
const compiled = await build({
  stdin: { contents: `export {default as Page} from './src/pages/system/SystemStatisticsPage.jsx'; export {SubbarProvider} from './src/layout/SubbarContext.jsx'; export {useSubbar} from './src/layout/useSubbar.js';`, resolveDir: fileURLToPath(new URL("../../../../", import.meta.url)), loader: "jsx" },
  loader: { ".css": "empty" }, jsx: "automatic", bundle: true, platform: "node", format: "esm", write: false,
  define: { "import.meta.env": JSON.stringify({ BASE_URL: "/" }) },
  plugins: [{ name: "react", setup(b) { b.onResolve({ filter: /^(?:react(?:$|[-/])|lucide-react$)/ }, args => ({ path: pathToFileURL(require.resolve(args.path)).href, external: true })); } }],
});
const temp = await mkdtemp(join(tmpdir(), "feedarr-statistics-ui-"));
await writeFile(join(temp, "page.mjs"), compiled.outputFiles[0].text);
const pages = await import(pathToFileURL(join(temp, "page.mjs")));
await rm(temp, { recursive: true });
function Actions() { return pages.useSubbar().content; }

test("Statistics relocates navigation metrics, retains charts and filters, and refreshes without remounting", async () => {
  const env = createDomEnvironment(); const calls = [];
  const payloads = {
    "/api/system/stats/summary": { version: "3.0.0", activeIndexers: 4, totalQueries: 90, totalCalls: 100, totalFailures: 10, releasesCount: 20, matchingPercent: 75 },
    "/api/system/stats/feedarr": { version: "3.0.0", uptimeSeconds: 3600, dbSizeMB: 12, localPosters: 15, releasesCount: 20, missingPosters: 5, releasesPerDay: [{ date: "2026-11-29", count: 20 }] },
    "/api/system/stats/indexers": { queries: 90, failures: 2, syncJobs: 8, syncFailures: 1, pagination: { mode: "cursor", nextCursor: "next-page", hasMore: true } },
    "/api/system/stats/providers": { tmdb: { calls: 40, failures: 3 } },
    "/api/providers/external": { definitions: [{ providerKey: "tmdb", displayName: "TMDB" }], instances: [{ providerKey: "tmdb", enabled: true }] },
    "/api/system/stats/releases": { releasesCount: 20, withPoster: 15, missingPoster: 5 },
  };
  globalThis.fetch = async (url, init = {}) => { assert.ok(!init.method || init.method === "GET"); const target = new URL(url, "https://feedarr.test"); calls.push(target.pathname + target.search); assert.ok(Object.hasOwn(payloads, target.pathname)); return Response.json(payloads[target.pathname]); };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  const tab = name => [...document.querySelectorAll('[role=tab]')].find(node => node.textContent === name);
  const click = async name => act(async () => tab(name).click());
  const panel = key => document.getElementById(`system-statistics-panel-${key}`);
  const metric = (key, label) => [...panel(key).querySelectorAll('.metric-tiles > div')].find(node => node.querySelector('dt').textContent.replace(/i$/, '') === label)?.querySelector('dd').textContent;
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions), React.createElement(pages.Page))));
    assert.equal(tab("Général").getAttribute("aria-selected"), "true");
    assert.equal(document.querySelector('.pagehead [role=tablist]'), tab("Général").parentElement);
    assert.ok(document.querySelector('.pagehead').textContent.includes("Activité et performances de Feedarr"));
    assert.equal(document.querySelector('.stat-tab'), null); assert.equal(panel('feedarr').querySelector('.statistics-overview').querySelectorAll('.metric-tiles > div').length, 4);
    assert.equal(metric('feedarr', 'Version Feedarr'), '3.0.0');
    const period = [...panel('feedarr').querySelectorAll('.period-btn')].find(node => node.textContent === '7j');
    await act(async () => period.click()); assert.ok(calls.includes('/api/system/stats/feedarr?days=7'));
    const chart = panel('feedarr').querySelector('.statistics-activity-chart');
    assert.ok(chart);
    await click("Indexeurs"); assert.equal(metric('indexers', 'Indexeurs actifs'), '4'); assert.equal(metric('indexers', 'Requêtes totales'), '90');
    await act(async () => [...panel('indexers').querySelectorAll('button')].find(node => node.textContent === 'Suiv. →').click());
    assert.ok(calls.includes('/api/system/stats/indexers?limit=50&cursor=next-page&direction=next'));
    await click("Métadonnées"); assert.equal(metric('providers', 'Appels, tous fournisseurs'), '100'); assert.equal(metric('providers', 'Appels, fournisseurs actifs'), '40');
    await click("Releases"); assert.equal(metric('releases', 'Couverture posters'), '75%'); assert.equal(metric('releases', 'Total Releases'), '20');
    const before = calls.length;
    await click("Général"); assert.equal(calls.length, before); assert.equal(panel('feedarr').querySelector('.statistics-activity-chart'), chart); assert.ok(period.classList.contains('period-btn--active'));
    await click("Métadonnées"); await click("Releases"); assert.equal(calls.length, before);
    await click("Général");
    await act(async () => document.querySelector('[aria-label="Rafraîchir"]').click());
    assert.equal(calls.filter(url => url === '/api/system/stats/feedarr?days=7').length, 2);
    assert.ok(period.classList.contains('period-btn--active')); assert.equal(panel('feedarr').querySelector('.statistics-activity-chart'), chart);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("Statistics empty states keep zero distinct from unknown and refresh failures preserve navigation", async () => {
  const env = createDomEnvironment(); let fail = false;
  globalThis.fetch = async url => {
    const path = new URL(url, 'https://feedarr.test').pathname;
    if (fail && path.endsWith('/summary')) return Response.json({ title: 'Statistics unavailable' }, { status: 503 });
    if (path.endsWith('/summary')) return Response.json({ activeIndexers: 0, version: '3.0.0' });
    if (path.endsWith('/feedarr')) return Response.json({ releasesCount: 0, releasesWithPoster: 0, missingPosters: 0, coverageByCategory: [], matchingEvidence: { manualEntities: 0, localReuseReleases: 0 }, distinctPosterFiles: 0, posterReuseRatio: 0, dailyActivity: [{ date: '2026-11-29', count: 0 }], storage: { databaseBytes: 0, postersBytes: 0, backupsBytes: 0 } });
    if (path.endsWith('/providers')) return Response.json({});
    if (path === '/api/providers/external') return Response.json({ instances: [], definitions: [] });
    return Response.json({});
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  const tab = name => [...document.querySelectorAll('[role=tab]')].find(node => node.textContent === name);
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions), React.createElement(pages.Page))));
    const general = document.getElementById('system-statistics-panel-feedarr');
    const tile = title => [...general.querySelectorAll('.metric-tiles > div')].find(node => node.querySelector('dt').textContent.replace(/i$/, '') === title).querySelector('dd').textContent;
    assert.equal(tile('Couverture posters'), '—'); assert.equal(tile('Posters manquants'), '0'); assert.equal(tile('Réutilisation posters'), '—');
    assert.ok([...general.querySelectorAll('.statistics-activity-chart div')].some(node => node.style.height === '0%'));
    await act(async () => tab('Métadonnées').click());
    assert.ok(document.getElementById('system-statistics-panel-providers').textContent.includes('Aucune release'));
    fail = true;
    await act(async () => document.querySelector('[aria-label="Rafraîchir"]').click());
    assert.ok(document.querySelector('[role=alert]')); assert.equal(tab('Métadonnées').getAttribute('aria-selected'), 'true');
    await act(async () => tab('Général').click()); assert.equal(general.hidden, false);
  } finally { await act(async () => root.unmount()); env.restore(); }
});
