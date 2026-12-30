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
  stdin: { contents: `export {default as Page} from './src/pages/system/SystemStatisticsPage.jsx'; export {SubbarProvider} from './src/layout/SubbarContext.jsx'; export {ServerHistoryChart} from './src/pages/system/GeneralServerPanel.jsx'; export {useSubbar} from './src/layout/useSubbar.js';`, resolveDir: fileURLToPath(new URL("../../../../", import.meta.url)), loader: "jsx" },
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
    "/api/system/stats/server": { current: [], history: [] },
    "/api/maintenance/history-maintenance": {},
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
  const metric = (key, label) => [...panel(key).querySelectorAll('.statistics-metrics > div')].find(node => node.querySelector('dt').textContent.replace(/i$/, '') === label)?.querySelector('dd').textContent;
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions), React.createElement(pages.Page))));
    assert.equal(tab("Général").getAttribute("aria-selected"), "true");
    assert.equal(document.querySelector('.pagehead [role=tablist]'), tab("Général").parentElement);
    assert.ok(document.querySelector('.pagehead').textContent.includes("Activité et performances de Feedarr"));
    assert.equal(document.querySelector('.stat-tab'), null); assert.equal(panel('feedarr').querySelector('.statistics-overview').querySelectorAll('.statistics-metrics > div').length, 3);
    assert.equal(metric('general', 'Version Feedarr'), '3.0.0');
    await click('Posters');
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
    await click("Posters"); assert.equal(calls.length, before); assert.equal(panel('feedarr').querySelector('.statistics-activity-chart'), chart); assert.ok(period.classList.contains('period-btn--active'));
    await click("Métadonnées"); await click("Releases"); assert.equal(calls.length, before);
    await click("Posters");
    await act(async () => document.querySelector('[aria-label="Rafraîchir"]').click());
    assert.equal(calls.filter(url => url === '/api/system/stats/feedarr?days=7').length, 2);
    assert.ok(period.classList.contains('period-btn--active')); assert.equal(panel('feedarr').querySelector('.statistics-activity-chart'), chart);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("Statistics empty states keep zero distinct from unknown and refresh failures preserve navigation", async () => {
  const env = createDomEnvironment(); let fail = false;
  const yesterday = new Date(Date.now() - 86_400_000).toISOString().slice(0, 10);
  globalThis.fetch = async url => {
    const path = new URL(url, 'https://feedarr.test').pathname;
    if (fail && path.endsWith('/summary')) return Response.json({ title: 'Statistics unavailable' }, { status: 503 });
    if (path.endsWith('/summary')) return Response.json({ activeIndexers: 0, version: '3.0.0' });
    if (path.endsWith('/feedarr')) return Response.json({ releasesCount: 0, releasesWithPoster: 0, missingPosters: 0, coverageByCategory: [], matchingEvidence: { manualEntities: 0, localReuseReleases: 0 }, distinctPosterFiles: 0, posterReuseRatio: 0, dailyActivity: [{ date: yesterday, count: 0 }], storage: { databaseBytes: 0, postersBytes: 0, backupsBytes: 0 } });
    if (path.endsWith('/providers')) return Response.json({});
    if (path === '/api/providers/external') return Response.json({ instances: [], definitions: [] });
    return Response.json({});
  };
  const { createRoot } = await import("react-dom/client"); const root = createRoot(document.getElementById("root"));
  const tab = name => [...document.querySelectorAll('[role=tab]')].find(node => node.textContent === name);
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions), React.createElement(pages.Page))));
    const general = document.getElementById('system-statistics-panel-feedarr');
    const tile = title => [...general.querySelectorAll('.statistics-metrics > div')].find(node => node.querySelector('dt').textContent.replace(/i$/, '') === title).querySelector('dd').textContent;
    assert.equal(tile('Couverture posters'), '—'); assert.equal(tile('Posters manquants'), '0'); assert.equal(tile('Réutilisation posters'), '—');
    assert.ok([...general.querySelectorAll('.statistics-activity-chart span')].some(node => node.style.height === '0%'));
    await act(async () => tab('Métadonnées').click());
    assert.ok(document.getElementById('system-statistics-panel-providers').textContent.includes('Aucune release'));
    fail = true;
    await act(async () => document.querySelector('[aria-label="Rafraîchir"]').click());
    assert.ok(document.querySelector('[role=alert]')); assert.equal(tab('Métadonnées').getAttribute('aria-selected'), 'true');
    await act(async () => tab('Posters').click()); assert.equal(general.hidden, false);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("Grouped dashboards retain source colors, matching attribution and release links", async () => {
  const env = createDomEnvironment();
  const source = { id: 1, name: 'Indexeur personnalisé avec un libellé particulièrement long', color: '#8055cc', enabled: true, releaseCount: 12 };
  const payloads = {
    '/api/system/stats/server': { current: [], history: [] },
    '/api/maintenance/history-maintenance': {},
    '/api/system/stats/summary': { activeIndexers: 1 },
    '/api/system/stats/feedarr': { releasesCount: 12, releasesWithPoster: 9, missingPosters: 3, coverageByCategory: [{ categoryKey: 'films', count: 12, withPoster: 9 }] },
    '/api/system/stats/indexers': { indexerStatsBySource: [source], indexerResponseMsBySource: [{ ...source, avgMs: 125 }], indexerDetails: [source], releasesByCategoryByIndexer: [{ sourceId: 1, sourceName: source.name, unifiedCategory: 'films', count: 12 }] },
    '/api/system/stats/providers': { tmdb: { calls: 42, failures: 2 }, _matchingByProvider: [{ providerKey: 'tmdb', matchedCount: 8 }] },
    '/api/providers/external': { instances: [{ providerKey: 'tmdb', enabled: true }] },
    '/api/system/stats/releases': { releasesCount: 12, withPoster: 9, missingPoster: 3, releasesByCategory: [{ key: 'films', count: 12 }], topGrabbed: [{ title: 'Release populaire', sourceId: 1, sourceName: source.name, sourceColor: source.color, categoryKey: 'films', grabs: 5, seedersKnown: false, sizeKnown: false }] },
  };
  globalThis.fetch = async (url, init = {}) => {
    assert.ok(!init.method || init.method === 'GET');
    return Response.json(payloads[new URL(url, 'https://feedarr.test').pathname]);
  };
  const { createRoot } = await import('react-dom/client');
  const root = createRoot(document.getElementById('root'));
  const panel = id => document.getElementById(`system-statistics-panel-${id}`);
  const select = async name => act(async () => [...document.querySelectorAll('[role=tab]')].find(node => node.textContent === name).click());
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(pages.Page))));
    const generalBefore = panel('feedarr').innerHTML;
    await select('Indexeurs');
    assert.equal(panel('indexers').querySelectorAll('.statistics-ranked').length, 2);
    for (const chart of panel('indexers').querySelectorAll('.statistics-ranked')) {
      assert.equal(chart.querySelector('.banner-pill--indexer').textContent, source.name);
      assert.equal(chart.querySelector('.statistics-ranked-track > div').style.background, 'rgb(128, 85, 204)');
    }
    assert.equal(panel('indexers').querySelector('.statistics-stacked .banner-pill--indexer').textContent, source.name);
    await select('Métadonnées');
    const comparisons = panel('providers').querySelector('.statistics-comparison-row');
    assert.ok(comparisons.querySelector('.stats-table').textContent.includes('75%'));
    assert.ok(comparisons.textContent.includes('Attributions historiques'));
    assert.ok(comparisons.textContent.includes('8'));
    await select('Releases');
    assert.equal(panel('releases').querySelector('[role=progressbar]').getAttribute('aria-valuenow'), '75');
    assert.ok(panel('releases').querySelector('a[href="/library?categoryId=films"]'));
    const popular = panel('releases').querySelector('.stats-table');
    assert.ok(popular.textContent.includes('Release populaire'));
    assert.equal([...popular.querySelectorAll('tbody td')].slice(-2).map(cell => cell.textContent).join(''), '——');
    await select('Posters');
    assert.equal(panel('feedarr').innerHTML, generalBefore);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("Server overview is the default, periods stay independent and SQLite zeros remain measured", async () => {
  const env = createDomEnvironment(); const calls = [];
  globalThis.fetch = async url => {
    const target = new URL(url, 'https://feedarr.test'); calls.push(target.pathname + target.search);
    if (target.pathname.endsWith('/server')) return Response.json({ bucketSeconds: 3600, current: [{ kind: 'process', sampledAt: 1000, cpuPercent: null, memoryBytes: 0 }, { kind: 'storage', sampledAt: 1000, databaseBytes: 1024, walBytes: 0, reusableBytes: 0, freePages: 0, postersBytes: null, diskFreeBytes: null }], history: [] });
    if (target.pathname.endsWith('/feedarr')) return Response.json({ version: 'test-version', releasesCount: 2, releasesWithPoster: 1, missingPosters: 1 });
    if (target.pathname.endsWith('/history-maintenance')) return Response.json({ automaticHistoryPurgeEnabled: false, automaticDerivedStoreEvictionEnabled: false, nextRunAt: '2026-11-29T13:00:00Z', lastReport: { startedAt: '2026-11-29T12:00:00Z', completedAt: '2026-11-29T12:00:01Z', durationMs: 1000, cleanup: { errors: 0 } } });
    return Response.json({});
  };
  const { createRoot } = await import('react-dom/client'); const root = createRoot(document.getElementById('root'));
  const panel = id => document.getElementById(`system-statistics-panel-${id}`);
  const select = async name => act(async () => [...document.querySelectorAll('[role=tab]')].find(node => node.textContent === name).click());
  try {
    await act(async () => root.render(React.createElement(pages.SubbarProvider, null, React.createElement(Actions), React.createElement(pages.Page))));
    assert.deepEqual([...document.querySelectorAll('[role=tab]')].map(node => node.textContent), ['Général', 'Posters', 'Indexeurs', 'Métadonnées', 'Releases']);
    assert.equal(panel('general').hidden, false);
    assert.equal(panel('feedarr').hidden, true);
    assert.equal(panel('general').querySelectorAll('.statistics-system-strip').length, 1);
    assert.equal(panel('feedarr').querySelectorAll('.statistics-system-strip').length, 0);
    const metric = label => [...panel('general').querySelectorAll('dt')].find(node => node.textContent === label).nextElementSibling.textContent;
    assert.equal(metric('WAL'), '0 B'); assert.equal(metric('Stockage posters observé'), '—');
    assert.equal(metric('CPU moyen depuis le relevé précédent'), '—'); assert.equal(metric('Mémoire résidente'), '0 B');
    assert.equal(metric('Purge historique'), 'Simulation'); assert.equal(metric('Erreurs de nettoyage'), '0');
    await act(async () => [...panel('general').querySelectorAll('.period-btn')].find(node => node.textContent === '90j').click());
    assert.ok(calls.includes('/api/system/stats/server?days=90'));
    await select('Posters');
    await act(async () => [...panel('feedarr').querySelectorAll('.period-btn')].find(node => node.textContent === '7j').click());
    await select('Général');
    assert.equal(panel('general').querySelector('.period-btn--active').textContent, '90j');
    assert.ok(calls.includes('/api/system/stats/feedarr?days=7'));
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("Server history renders zero and individual samples without bridging missing buckets", async () => {
  const env = createDomEnvironment();
  const { createRoot } = await import('react-dom/client'); const root = createRoot(document.getElementById('root'));
  const end = 1_000_000;
  const row = (offset, value) => ({ timestamp: end - offset, firstSampleAt: end - offset, lastSampleAt: end - offset, cpuPercent: value });
  try {
    await act(async () => root.render(React.createElement(pages.ServerHistoryChart, { rows: [row(10800, 5), row(7200, 0), row(3600, null), row(0, 10)], field: 'cpuPercent', days: 7, bucketSeconds: 3600, end, format: String })));
    assert.equal(document.querySelectorAll('polyline').length, 2);
    assert.equal(document.querySelectorAll('circle').length, 3);
    assert.ok([...document.querySelectorAll('circle title')].some(node => node.textContent.endsWith('· 0')));
    await act(async () => root.render(React.createElement(pages.ServerHistoryChart, { rows: [], field: 'cpuPercent', days: 7, bucketSeconds: 3600, end })));
    assert.equal(document.querySelector('svg'), null);
    assert.ok(document.body.textContent.includes('Historique en cours de constitution'));
  } finally { await act(async () => root.unmount()); env.restore(); }
});
