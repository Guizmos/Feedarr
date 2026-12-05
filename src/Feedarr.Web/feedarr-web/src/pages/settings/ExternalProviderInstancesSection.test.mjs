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
const require = createRequire(import.meta.url);
const compiled = await build({
  stdin: { contents: `export {default} from './src/pages/settings/ExternalProviderInstancesSection.jsx';`, resolveDir: fileURLToPath(new URL("../../../", import.meta.url)), loader: "jsx" },
  loader: { ".css": "empty" }, jsx: "automatic", bundle: true, platform: "node", format: "esm", write: false,
  define: { "import.meta.env": JSON.stringify({ BASE_URL: "/" }) },
  plugins: [{ name: "react", setup(b) { b.onResolve({ filter: /^(?:react(?:$|[-/])|lucide-react$)/ }, args => ({ path: pathToFileURL(require.resolve(args.path)).href, external: true })); } }],
});
const temp = await mkdtemp(join(tmpdir(), "feedarr-provider-ui-"));
await writeFile(join(temp, "providers.mjs"), compiled.outputFiles[0].text);
const { default: Providers } = await import(pathToFileURL(join(temp, "providers.mjs")));
await rm(temp, { recursive: true });

test("RAWG quota appears in existing settings and only an explicit test requests recovery", async () => {
  const env = createDomEnvironment(); let tests = 0;
  const { createRoot } = await import("react-dom/client");
  const container = document.createElement("div"); document.body.append(container);
  const root = createRoot(container);
  const controller = { definitions: [{ providerKey: "rawg", displayName: "RAWG", kind: "game" }], instances: [{ instanceId: "rawg", providerKey: "rawg", enabled: true, availability: { status: "quota_exhausted", reason: "rawg_quota_exhausted", suspended: true } }],
    testStatusByExternal: {}, isInstanceConfigured: () => true, testExternal: () => { tests++; } };
  try {
    await act(async () => root.render(React.createElement(Providers, { controller })));
    assert.match(container.textContent, /Quota mensuel épuisé/);
    assert.match(container.textContent, /Appels RAWG suspendus/);
    assert.doesNotMatch(container.textContent, /clé invalide/);
    assert.equal(tests, 0);
    const button = container.querySelector(".itemrow__action--science"); assert.ok(button);
    await act(async () => button.click()); assert.equal(tests, 1);
    controller.instances[0].availability = { status: "ready", suspended: false };
    await act(async () => root.render(React.createElement(Providers, { controller: { ...controller } })));
    assert.match(container.textContent, /Disponible/); assert.doesNotMatch(container.textContent, /Appels RAWG suspendus/);
    await act(async () => root.render(React.createElement(Providers, { controller: { ...controller, isInstanceConfigured: () => false } })));
    assert.match(container.textContent, /NO/); assert.doesNotMatch(container.textContent, /Disponible/);
  } finally { await act(async () => root.unmount()); env.restore(); }
});

test("metadata cards share the same official link position and OMDb appends the remaining budget to its counters", async () => {
  const env = createDomEnvironment();
  const { createRoot } = await import("react-dom/client");
  const container = document.createElement("div");
  document.body.append(container);
  const root = createRoot(container);
  const providers = [
    ["tmdb", "TMDB", "https://www.themoviedb.org/"],
    ["tvmaze", "TVmaze", "https://www.tvmaze.com/"],
    ["thetvdb", "TheTVDB", "https://thetvdb.com/"],
    ["omdb", "OMDb", "https://www.omdbapi.com/"],
    ["fanart", "Fanart TV", "https://fanart.tv/"],
    ["igdb", "IGDB", "https://www.igdb.com/"],
    ["jikan", "Jikan (MAL)", "https://jikan.moe/"],
    ["googlebooks", "Google Books", "https://books.google.com/"],
    ["theaudiodb", "TheAudioDB", "https://www.theaudiodb.com/"],
    ["comicvine", "Comic Vine", "https://comicvine.gamespot.com/"],
    ["musicbrainz", "MusicBrainz", "https://musicbrainz.org/"],
    ["openlibrary", "Open Library", "https://openlibrary.org/"],
    ["rawg", "RAWG", "https://rawg.io/"],
  ];
  const controller = {
    definitions: providers.map(([providerKey, displayName]) => ({ providerKey, displayName })),
    instances: providers.map(([providerKey]) => ({
      instanceId: providerKey, providerKey, displayName: "Custom name", enabled: true,
      ...(providerKey === "omdb" ? { omdbQuota: { used: 23, budget: 800, remaining: 777, automaticRemaining: 677 } } : {}),
    })),
    providerStats: { omdb: { calls: 1, failures: 0 } },
    testStatusByExternal: {},
    isInstanceConfigured: () => true,
  };
  try {
    await act(async () => root.render(React.createElement(Providers, { controller })));
    const links = [...container.querySelectorAll(".itemrow__meta + .itemrow__meta-sub > a")];
    assert.equal(links.length, providers.length);
    providers.forEach(([, name, site], index) => {
      assert.equal(links[index].textContent.trim(), `Métadonnées ${name}`);
      assert.equal(links[index].href, site);
      assert.equal(links[index].target, "_blank");
      assert.equal(links[index].rel, "noopener noreferrer");
    });
    const quotaLink = links[3];
    assert.equal(quotaLink.parentElement.previousElementSibling.textContent, "Appels: 1 | Echecs: 0 | Restant: 777");
    assert.equal(quotaLink.parentElement.textContent.trim(), "Métadonnées OMDb");
    assert.doesNotMatch(links[0].parentElement.previousElementSibling.textContent, /Restant/);
  } finally { await act(async () => root.unmount()); env.restore(); }
});
