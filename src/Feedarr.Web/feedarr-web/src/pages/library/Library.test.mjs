import test from "node:test";
import assert from "node:assert/strict";
import { act } from "react";
import { fixture } from "../../test/authDomFixture.mjs";
const json = value => Promise.resolve(Response.json(value));
const nav = () => document.querySelector('nav[aria-label="Pagination de la bibliothèque"]');
async function clickPage(label) {
  const button = nav().querySelector(`button[aria-label="${label}"]`);
  assert.ok(button && !button.disabled, label);
  await act(async () => button.click());
}
async function select(label, value) {
  const input = document.querySelector(`select[aria-label="${label}"]`); assert.ok(input, label);
  await act(async () => { input.value = value; input.dispatchEvent(new window.Event("change", { bubbles: true })); });
}
test("Library loads beyond 200, displays the SQL total, reaches the end and resets filters", async () => {
  const calls = [];
  let holdNext = false;
  let resolveOldPage;
  const f = await fixture(url => {
    const parsed = new URL(url, "https://fixture.test"), path = parsed.pathname, p = parsed.searchParams;
    if (path === "/api/auth/session") return json({ authenticated: true, authRequired: true, authConfigured: true, csrfToken: "fixture", initialAdminRequired: false });
    if (path === "/api/settings/ui") return json({ theme: "light", defaultView: "list", defaultLimit: 100, uiLanguage: "fr-FR" });
    if (path === "/api/sources") return json([{ id: 1, name: "alpha", enabled: 1 }, { id: 2, name: "zulu", enabled: 1 }]);
    if (path === "/api/apps") return json([]);
    if (path === "/api/feed/releases") {
      calls.push(new URLSearchParams(p));
      const totalCount = p.get("quality") ? 25 : 305;
      const start = Number(p.get("cursor") || 0), end = Math.min(totalCount, start + Number(p.get("limit")));
      const response = { totalCount, items: Array.from({ length: end - start }, (_, i) => ({ id: start + i + 1, sourceId: i % 2 + 1, title: `Release ${start + i + 1}`, unifiedCategoryKey: "films", resolution: "1080p", publishedAt: 100 })), pagination: { hasMore: end < totalCount, nextCursor: String(end) }, facets: start ? null : { categories: ["films", "series"], qualities: ["1080p", "720p"] } };
      if (holdNext && start > 0) {
        holdNext = false;
        return new Promise(resolve => { resolveOldPage = () => resolve(Response.json(response)); });
      }
      return json(response);
    }
    assert.ok(!/^\/api\/feed\/\d/.test(path), "no legacy per-source window");
    return json({});
  }, "/library?q=Amelie");
  const content = document.querySelector(".content");
  Object.defineProperties(content, { offsetWidth: { value: 1000 }, offsetHeight: { value: 800 } });
  const originalRect = window.HTMLElement.prototype.getBoundingClientRect;
  window.HTMLElement.prototype.getBoundingClientRect = function () {
    const rect = originalRect.call(this);
    return this.classList.contains("library-tbody-virtual") ? { ...rect, top: 96 } : rect;
  };
  const scrolls = [];
  content.scrollTo = options => { scrolls.push(options); };
  try {
    await f.waitFor(() => document.body.textContent.includes("Résultats : 305"));
    assert.equal(nav(), null);
    await select("Limit", "200");
    await f.waitFor(() => calls.at(-1)?.get("limit") === "200");
    assert.equal(nav(), null);
    await select("Limit", "500");
    await f.waitFor(() => calls.at(-1)?.get("cursor") === "200");
    assert.equal(nav(), null);
    await select("Limit", "all");
    await f.waitFor(() => nav()?.textContent.includes("Page 1 sur 4"));
    assert.ok(nav().querySelector("button").disabled);
    await clickPage("Page suivante");
    await f.waitFor(() => nav()?.textContent.includes("Page 2 sur 4"));
    assert.equal(calls.at(-1).get("cursor"), "100");
    assert.ok(document.body.textContent.includes("Release 101"));
    assert.equal(document.querySelector(".library-tbody-virtual").style.height, "3900px",
      "the virtual container must reserve all 100 rows without subtracting the 96px offset again");
    assert.equal(scrolls.at(-1)?.top, 0);
    const renderedRows = () => [...document.querySelectorAll(".library-trow")];
    for (const row of renderedRows()) {
      const releaseId = Number(row.textContent.match(/Release (\d+)/)[1]);
      assert.equal(row.classList.contains("library-trow--alternate"), releaseId % 2 === 0);
    }
    await act(async () => { content.scrollTop = 1200; content.dispatchEvent(new window.Event("scroll")); });
    await f.waitFor(() => !renderedRows()[0]?.textContent.includes("Release 101"));
    for (const row of renderedRows()) {
      const releaseId = Number(row.textContent.match(/Release (\d+)/)[1]);
      assert.equal(row.classList.contains("library-trow--alternate"), releaseId % 2 === 0);
    }

    const count = calls.length;
    await clickPage("Page précédente");
    await f.waitFor(() => nav()?.textContent.includes("Page 1 sur 4"));
    assert.equal(calls.length, count);
    assert.ok(document.body.textContent.includes("Release 1"));
    assert.ok(!document.body.textContent.includes("Release 101"));
    await clickPage("Page suivante");
    await f.waitFor(() => nav()?.textContent.includes("Page 2 sur 4"));
    assert.equal(calls.length, count);
    await clickPage("Page suivante");
    await f.waitFor(() => nav()?.textContent.includes("Page 3 sur 4"));
    assert.equal(calls.at(-1).get("cursor"), "200");
    assert.ok(document.body.textContent.includes("Release 201"));
    await clickPage("Page suivante");
    await f.waitFor(() => nav()?.textContent.includes("Page 4 sur 4"));
    assert.equal(calls.at(-1).get("cursor"), "300");
    assert.ok(document.body.textContent.includes("Release 301"));
    assert.ok(nav().querySelectorAll("button")[1].disabled);

    await f.click("Filtre"); await select("Qualité", "720p");
    await f.waitFor(() => document.body.textContent.includes("Résultats : 25") && nav()?.textContent.includes("Page 1 sur 1"));
    assert.equal(calls.at(-1).get("cursor"), null);
    await act(async () => document.querySelector("button.library-sort").click());
    await f.waitFor(() => calls.at(-1)?.get("sort") === "title" && nav());
    assert.equal(calls.at(-1).get("cursor"), null);
    await select("Qualité", "");
    await f.waitFor(() => nav()?.textContent.includes("Page 1 sur 4"));
    holdNext = true;
    await clickPage("Page suivante");
    await f.waitFor(() => resolveOldPage);
    await select("Qualité", "1080p");
    await f.waitFor(() => document.body.textContent.includes("Résultats : 25") && nav()?.textContent.includes("Page 1 sur 1"));
    await act(async () => resolveOldPage());
    assert.ok(nav().textContent.includes("Page 1 sur 1"));
  } finally { window.HTMLElement.prototype.getBoundingClientRect = originalRect; await f.close(); }
});

test("the manual poster modal searches on open and submit, and applies a supplemental preview by token", async () => {
  const originalTitle = "The.Matrix.1999.MULTi.1080p.BluRay.x264-SAMPLE";
  const searches = [];
  const copied = [];
  const writes = [];
  const f = await fixture((url, options) => {
    const { pathname, searchParams } = new URL(url, "https://fixture.test");
    if (pathname === "/api/auth/session") return json({ authenticated: true, authRequired: true, authConfigured: true, csrfToken: "fixture" });
    if (pathname === "/api/settings/ui") return json({ defaultView: "list", defaultLimit: 100, uiLanguage: "fr-FR" });
    if (pathname === "/api/sources") return json([{ id: 1, name: "alpha", enabled: 1 }]);
    if (pathname === "/api/apps") return json([]);
    if (pathname === "/api/feed/releases") return json({
      totalCount: 1, items: [{ id: 42, sourceId: 1, title: originalTitle, titleClean: "The Matrix", mediaType: "movie", unifiedCategoryKey: "films" }],
      pagination: { hasMore: false }, facets: { categories: ["films"] },
    });
    if (pathname === "/api/posters/search") {
      searches.push({ q: searchParams.get("q"), releaseId: searchParams.get("releaseId") });
      return json({ results: [{ title: "The Matrix", provider: "omdb", posterUrl: "/preview", artworkToken: "fixture-token" }] });
    }
    if (pathname === "/api/posters/release/42/manual") {
      writes.push(JSON.parse(options.body));
      return json({ ok: true, posterFile: "omdb-manual.png", posterUpdatedAtTs: 3 });
    }
    return json({});
  });
  const click = async selector => {
    await f.waitFor(() => document.querySelector(selector));
    await act(async () => document.querySelector(selector).click());
  };
  try {
    await click(".subaction--select");
    await f.waitFor(() => document.body.textContent.includes("Résultats : 1"));
    await f.click("Select all");
    await click('button[title="Poster manuel"]');
    const inputSelector = 'input[aria-label="Titre à rechercher pour le poster"]';
    await f.waitFor(() => document.querySelector(".posterManualResult a"));
    assert.deepEqual(searches, [{ q: "The Matrix", releaseId: "42" }]);
    assert.equal(document.querySelector(".posterManualResult a").href, "https://www.omdbapi.com/");
    const input = document.querySelector(inputSelector);
    const original = document.querySelector(".posterManualOriginalText");
    assert.equal(input.value, "The Matrix");
    assert.equal(original.textContent, originalTitle);
    assert.ok(original.compareDocumentPosition(input) & window.Node.DOCUMENT_POSITION_FOLLOWING);
    Object.defineProperty(navigator, "clipboard", {
      configurable: true, value: { writeText: async text => { copied.push(text); } },
    });
    await click('button[aria-label="Copier le titre original"]');
    assert.deepEqual(copied, [originalTitle]);
    await act(async () => {
      Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value").set.call(input, "Matrix");
      input.dispatchEvent(new window.Event("input", { bubbles: true }));
      await new Promise(resolve => setTimeout(resolve, 450));
    });
    assert.equal(searches.length, 1, "typing must never spend OMDb quota");
    await click(".posterManualSearch button");
    await f.waitFor(() => searches.length === 2);
    assert.deepEqual(searches[1], { q: "Matrix", releaseId: "42" });
    assert.equal(document.querySelector(".posterManualOriginalText").textContent, originalTitle);
    await click('[aria-label="Appliquer le poster The Matrix"]');
    await f.waitFor(() => writes.length === 1);
    assert.deepEqual(writes, [{ provider: "omdb", artworkToken: "fixture-token" }]);
  } finally { await f.close(); }
});
