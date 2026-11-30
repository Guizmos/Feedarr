import test from 'node:test';
import assert from 'node:assert/strict';
import React, { act } from 'react';
import { build } from 'esbuild';
import { createRequire } from 'node:module';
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
    b.onLoad({ filter: /\/hooks\/useBadges\.js$/ }, () => ({ contents: `export default function useBadges(){return {activity:3, activityTone:'warn', releases:2, isUpdateAvailable:true}}`, loader: 'js' }));
    b.onLoad({ filter: /\/hooks\/useTasks\.js$/ }, () => ({ contents: `export default function useTasks(){return []}`, loader: 'js' }));
    // Real routes, Sidebar and Appearance form; unrelated pages are lightweight destinations.
    b.onLoad({ filter: /\/pages\/(Library|TopReleases|Activity|History|Indexers|Providers|Login|System)\.jsx$|\/pages\/system\/System(StatisticsPage|Indexers)\.jsx$/ }, () => ({ contents: `import React from 'react'; export default function Destination(){return <h1>Destination</h1>}`, loader: 'jsx' }));
  }}],
});
let sequence = 0;
async function mount(path) {
  const env = createDomEnvironment({ url: `https://feedarr.test${path}` }); const requests = [];
  globalThis.fetch = async (url, init = {}) => { requests.push({ url, method: init.method || 'GET' }); return Response.json({ theme: 'light', hideSeenByDefault: false }); };
  const pages = await import(`data:text/javascript;base64,${Buffer.from(result.outputFiles[0].text).toString('base64')}#${sequence++}`);
  const { createRoot } = await import('react-dom/client'); const root = createRoot(document.getElementById('root'));
  await act(async () => root.render(React.createElement(pages.RouterProvider, { router: pages.router })));
  return { ...pages, requests, async close() { await act(async () => root.unmount()); pages.router.dispose(); env.restore(); } };
}
const group = name => [...document.querySelectorAll('.snav__group')].find(node => node.textContent.includes(name));
const submenu = name => document.getElementById(`sidebar-${name}-submenu`);
const toggle = async name => act(async () => group(name).click());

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
