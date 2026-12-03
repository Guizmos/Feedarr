import test from "node:test";
import assert from "node:assert/strict";
import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { build } from "esbuild";
import { createRequire } from "node:module";
import { fileURLToPath, pathToFileURL } from "node:url";
import { mkdtempSync, writeFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

// Compile the actual JSX view using Vite's existing esbuild toolchain; no DOM dependency.
const require = createRequire(import.meta.url);
const result = await build({
  entryPoints: [fileURLToPath(new URL("../SystemUpdates.jsx", import.meta.url))],
  bundle: true, platform: "node", format: "esm", write: false,
  banner: { js: `import { createRequire as createNodeRequire } from "node:module"; const require = createNodeRequire(${JSON.stringify(new URL("../../../../package.json", import.meta.url).href)});` },
  plugins: [{ name: "external-react", setup(builder) {
    builder.onResolve({ filter: /^react$/ }, () => ({ path: require.resolve("react"), external: true }));
  } }],
});
const temporary = mkdtempSync(join(tmpdir(), "feedarr-notice-test-"));
let SystemUpdates;
try {
  const bundle = join(temporary, "notice.mjs");
  writeFileSync(bundle, result.outputFiles[0].text);
  ({ default: SystemUpdates } = await import(pathToFileURL(bundle).href));
} finally { rmSync(temporary, { recursive: true, force: true }); }
const render = props => renderToStaticMarkup(React.createElement(SystemUpdates, { updatesEnabled: true, releases: [], ...props }));

test("release retrieval errors are explicit and keep cached changelog", () => {
  const html = render({ error: "Connexion GitHub impossible", latestVersion: "v2.5.17", releases: [{ tagName: "v2.5.17", body: "Changelog conservé" }] });
  assert.match(html, /Impossible de vérifier/);
  assert.match(html, /Connexion GitHub impossible/);
  assert.match(html, /Changelog conservé/);
  assert.doesNotMatch(html, /Inconnu/);
});

test("empty release list differs from a loading or error state", () => {
  assert.match(render({}), /Impossible de vérifier/);
  assert.match(render({ loading: true }), /Vérification en cours/);
});

test("successful release displays version, publication date and changelog", () => {
  const release = { tagName: "v2.5.17", publishedAt: "2026-10-27T18:12:38Z", body: "Correctifs release" };
  const html = render({ latestVersion: release.tagName, latestPublishedAt: release.publishedAt, releases: [release] });
  assert.match(html, /v2.5.17/);
  assert.match(html, /2026/);
  assert.match(html, /Correctifs release/);
});

test("About retains unique information from the removed System overview without adding summary cards", () => {
  const html = render({ status: { appName: "Feedarr", environment: "Production", dataDir: "/config/feedarr", sourcesCount: 0, releasesLatestTs: 1700000000 } });
  assert.match(html, /Production/); assert.match(html, /\/config\/feedarr/);
  assert.match(html, /Sources configurées/); assert.match(html, /Dernière release/);
  assert.match(html, /2023/);
  assert.equal((html.match(/settings-card settings-card--full/g) || []).length, 2);
  assert.doesNotMatch(html, /system-overview-cards/);
});

test("About shows the Docker channel and check time separately from the stable changelog", () => {
  const html = render({
    channel: "beta",
    latestVersion: "2.5.18-beta.1",
    checkedAt: "2025-11-02T18:12:38Z",
    isUpdateAvailable: true,
    changelogChannel: "stable",
    releases: [{ tagName: "v2.5.17", body: "Notes stables" }],
  });
  assert.match(html, /Canal de publication/);
  assert.match(html, />beta</);
  assert.match(html, /v2.5.18-beta.1/);
  assert.match(html, /Dernière vérification/);
  assert.match(html, /2025/);
  assert.match(html, /Mise à jour disponible/);
  assert.match(html, /Changelog stable/);
  assert.match(html, /Notes stables/);
});
