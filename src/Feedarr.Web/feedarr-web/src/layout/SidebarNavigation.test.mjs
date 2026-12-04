import test from 'node:test';
import assert from 'node:assert/strict';
import React, { act } from 'react';
import { build } from 'esbuild';
import { createRequire } from 'node:module';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { createDomEnvironment } from '../test/domEnvironment.mjs';
const require = createRequire(import.meta.url);
const result = await build({
  stdin: { contents: `export {router} from './src/app/router.jsx'; export {RouterProvider} from 'react-router-dom';`, resolveDir: fileURLToPath(new URL('../../', import.meta.url)), loader: 'jsx' },
  bundle: true, platform: 'node', format: 'esm', write: false, jsx: 'automatic', loader: { '.css': 'empty' },
  define: { 'import.meta.env': JSON.stringify({ BASE_URL: '/' }) },
  plugins: [{ name: 'navigation-fixtures', setup(b) {
    b.onResolve({ filter: /^(?:react(?:$|[-/])|react-router-dom$|lucide-react$)/ }, args => ({ path: pathToFileURL(require.resolve(args.path)).href, external: true }));
    b.onLoad({ filter: /\/auth\/AuthGate\.jsx$/ }, () => ({ contents: `import React from 'react'; import {Outlet} from 'react-router-dom'; export default function Gate(){return <Outlet/>}`, loader: 'jsx' }));
    b.onLoad({ filter: /\/layout\/Shell\.jsx$/ }, () => ({ contents: `import React,{useState} from 'react'; import {Outlet} from 'react-router-dom'; import Sidebar from './Sidebar.jsx'; import {SubbarProvider} from './SubbarContext.jsx'; import {useSubbar} from './useSubbar.js'; function Actions(){return useSubbar().content} export default function Shell(){const [open,setOpen]=useState(true);return <SubbarProvider><div data-mobile-open={open}><Sidebar onNavigate={()=>setOpen(false)}/><Actions/><Outlet/></div></SubbarProvider>}`, loader: 'jsx' }));
    b.onLoad({ filter: /\/badges\/useBadgeStore\.js$/ }, async ({ path }) => ({
      contents: (await readFile(path, "utf8")).replace(
        "return useContext(BadgeStoreContext);", "return { activity: 3, activityTone: 'warn', releases: 2, isUpdateAvailable: true, system: 'warn' };"
      ),
      loader: "js",
    }));
    b.onLoad({ filter: /\/hooks\/useTasks\.js$/ }, () => ({ contents: `export default function useTasks(){return []}`, loader: 'js' }));
    // Real routes, Sidebar and Appearance form; unrelated pages are lightweight destinations.
    b.onLoad({ filter: /\/pages\/(Library|TopReleases|Activity|History|Indexers|Providers|Login)\.jsx$|\/pages\/system\/System(StatisticsPage|Indexers|Updates)\.jsx$/ }, () => ({ contents: `import React from 'react'; export default function Destination(){return <h1>Destination</h1>}`, loader: 'jsx' }));
    b.onLoad({ filter: /\/pages\/system\/useSystemController\.js$/ }, () => ({ contents: `const load=()=>{}; const updates={hasUnseenUpdate:true}; export default function useSystemController(section){return {showUpdates:section==='updates', load, updates}}`, loader: 'js' }));
  }}],
});
let sequence = 0;
async function mount(path, persisted = {}) {
  const env = createDomEnvironment({ url: `https://feedarr.test${path}` }); const requests = [];
  globalThis.fetch = async (url, init = {}) => {
    const method = init.method || 'GET';
    requests.push({ url, method });
    if (new URL(url, window.location.origin).pathname === '/api/settings/ui') {
      if (method === 'PUT') Object.assign(persisted, JSON.parse(init.body));
      return Response.json({ theme: 'light', hideSeenByDefault: false, ...persisted });
    }
    return Response.json({ theme: 'light', hideSeenByDefault: false });
  };
  const pages = await import(`data:text/javascript;base64,${Buffer.from(result.outputFiles[0].text).toString('base64')}#${sequence++}`);
  const { createRoot } = await import('react-dom/client'); const root = createRoot(document.getElementById('root'));
  await act(async () => root.render(React.createElement(pages.RouterProvider, { router: pages.router })));
  return { ...pages, requests, async close() { await act(async () => root.unmount()); pages.router.dispose(); env.restore(); } };
}
const group = name => [...document.querySelectorAll('.snav__group')].find(node => node.textContent.includes(name));
const submenu = name => document.getElementById(`sidebar-${name}-submenu`);
const toggle = async name => act(async () => group(name).click());

test('badge display follows saved preferences and keeps system warnings independent', async () => {
  const persisted = {};
  const page = await mount('/settings/ui', persisted);
  const badge = (selector) => document.querySelector(selector)?.querySelector('.snav__badge');
  const systemBadge = () => group('Système').querySelector('.snav__badge');
  const change = async (name) => act(async () => document.querySelector(`[role="switch"][aria-label="${name}"]`).click());
  const save = async () => {
    await act(async () => document.querySelector('[aria-label="Enregistrer"]').click());
    // Let the settings page finish its minimum save-feedback interval.
    await act(async () => new Promise(resolve => setTimeout(resolve, 1050)));
  };
  try {
    await act(async () => document.getElementById('settings-ui-tab-logs').click());
    const cards = [...document.querySelectorAll('#settings-ui-panel-logs .settings-card')];
    assert.deepEqual(cards.map(card => card.querySelectorAll('[role=switch]').length), [1, 5, 2]);
    assert.equal(badge('a[href="/library"]').textContent, '2');
    assert.equal(systemBadge().textContent, '1');

    await change('Badge des nouvelles releases');
    await change('Badge de mise à jour disponible');
    assert.equal(badge('a[href="/library"]').textContent, '2');
    await save();
    assert.equal(persisted.badgeNewReleases, false);
    assert.equal(persisted.badgeUpdateAvailable, false);
    assert.equal(persisted.badgeSystemAlert, true);
    assert.ok(!badge('a[href="/library"]'));
    assert.ok(systemBadge().classList.contains('snav__badge--warn'));
    await toggle('Système');
    assert.ok(!badge('a[href="/system/updates"]'));

    await change('Badge de mise à jour disponible');
    await change('Badge d’alerte système');
    await save();
    assert.equal(systemBadge().textContent, '1');
    assert.equal(badge('a[href="/system/updates"]').textContent, '1');
    assert.equal(persisted.badgeSystemAlert, false);

    await change('Badge des nouvelles releases');
    await change('Badge de mise à jour disponible');
    await save();
    assert.equal(badge('a[href="/library"]').textContent, '2');
    assert.equal(systemBadge(), null);
    assert.equal(badge('a[href="/activity"]').textContent, '3');

    await change('Badge d’alerte système');
    await save();
    assert.ok(systemBadge().classList.contains('snav__badge--warn'));
    assert.equal(window.location.pathname, '/settings/ui');
    await act(async () => new Promise(resolve => setTimeout(resolve, 1000)));
    await act(async () => page.router.navigate('/system/updates'));
    const updateAction = document.querySelector('[aria-label="Mise à jour"]');
    assert.ok(updateAction);
    assert.equal(updateAction.querySelector('.subaction__badge'), null);
  } finally { await page.close(); }
});

test('update action keeps its unread badge with legacy preferences', async () => {
  const page = await mount('/system/updates');
  try {
    assert.equal(document.querySelector('[aria-label="Mise à jour"] .subaction__badge').textContent, '1');
  } finally { await page.close(); }
});

test('sidebar loads previously saved disabled badges when mounted', async () => {
  const page = await mount('/system/statistics', { badgeNewReleases: false, badgeUpdateAvailable: false });
  try {
    assert.equal(document.querySelector('a[href="/library"] .snav__badge'), null);
    assert.equal(document.querySelector('a[href="/system/updates"] .snav__badge'), null);
    assert.ok(group('Système').querySelector('.snav__badge--warn'));
  } finally { await page.close(); }
});

for (const [path, target, opened] of [['/settings', '/settings/ui', 'Paramètres'], ['/settings/', '/settings/ui', 'Paramètres'], ['/system', '/system/statistics', 'Système'], ['/settings/ui', '/settings/ui', 'Paramètres'], ['/system/storage', '/system/storage', 'Système'], ['/indexers', '/indexers', 'Paramètres']]) {
  test(`direct access ${path} opens its group and keeps compatibility routes`, async () => {
    const page = await mount(path);
    try {
      assert.equal(page.router.state.location.pathname, target); assert.equal(window.location.pathname, target);
      assert.equal(group(opened).getAttribute('aria-expanded'), 'true');
      assert.equal(document.querySelectorAll('.snav__group[aria-expanded=true]').length, 1);
      assert.equal(group(opened).tagName, 'BUTTON'); assert.equal(group(opened).type, 'button');
      assert.ok(group(opened).classList.contains('is-active'));
      assert.equal(document.querySelector('a[href="/settings"]'), null); assert.equal(document.querySelector('a[href="/system"]'), null);
      assert.equal(document.querySelector('#host'), null);
      if (['/settings', '/settings/', '/system'].includes(path)) assert.equal(window.history.length, 1);
    } finally { await page.close(); }
  });
}

test('parent toggles preserve the real Appearance draft, URL, requests and mobile drawer', async () => {
  const page = await mount('/settings/ui');
  try {
    const draft = document.querySelector('#ui [role=switch]'); assert.ok(draft);
    await act(async () => draft.click()); assert.equal(draft.getAttribute('aria-checked'), 'true');
    const save = document.querySelector('[aria-label="Enregistrer"]'); assert.ok(save); assert.equal(save.disabled, false);
    const location = page.router.state.location; const requestCount = page.requests.length;
    group('Système').focus(); assert.equal(document.activeElement, group('Système'));
    await toggle('Système');
    assert.equal(submenu('settings').hidden, true); assert.equal(submenu('system').hidden, false);
    assert.ok(group('Paramètres').classList.contains('is-active')); assert.ok(!group('Système').classList.contains('is-active'));
    assert.equal(group('Système').querySelector('.snav__badge').textContent, '1');
    await toggle('Système'); assert.equal(submenu('system').hidden, true); await toggle('Paramètres');
    assert.equal(page.router.state.location, location); assert.equal(window.location.pathname, '/settings/ui'); assert.equal(page.requests.length, requestCount);
    assert.equal(page.requests.filter(row => row.method !== 'GET').length, 0);
    assert.equal(document.querySelector('#ui [role=switch]'), draft); assert.equal(draft.getAttribute('aria-checked'), 'true'); assert.equal(save.disabled, false);
    assert.equal(document.querySelector('[data-mobile-open]').getAttribute('data-mobile-open'), 'true');
    await toggle('Système'); await act(async () => document.querySelector('a[href="/system/statistics"]').click());
    assert.equal(window.location.pathname, '/system/statistics'); assert.equal(document.querySelector('[data-mobile-open]').getAttribute('data-mobile-open'), 'false');
  } finally { await page.close(); }
});

test('browser back/forward reopens the destination group despite manual toggles', async () => {
  const page = await mount('/settings/ui');
  const pop = async delta => act(async () => {
    const changed = new Promise(resolve => window.addEventListener('popstate', resolve, { once: true }));
    void page.router.navigate(delta); await changed;
  });
  try {
    await toggle('Système'); await act(async () => document.querySelector('a[href="/system/statistics"]').click());
    await toggle('Système'); assert.equal(submenu('system').hidden, true);
    await pop(-1); assert.equal(window.location.pathname, '/settings/ui'); assert.equal(submenu('settings').hidden, false); assert.equal(submenu('system').hidden, true);
    await toggle('Paramètres'); assert.equal(submenu('settings').hidden, true);
    await pop(1); assert.equal(window.location.pathname, '/system/statistics'); assert.equal(submenu('system').hidden, false); assert.equal(submenu('settings').hidden, true);
  } finally { await page.close(); }
});
