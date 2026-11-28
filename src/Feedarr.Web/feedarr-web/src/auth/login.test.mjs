import test from "node:test";
import assert from "node:assert/strict";
import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { MemoryRouter } from "react-router-dom";
import { createServer } from "vite";

test("rendered login supports password managers, remember-me and accessible responsive controls", async () => {
  const server = await createServer({ server: { middlewareMode: true, hmr: false, watch: null }, logLevel: "silent" });
  const original = globalThis.fetch;
  try {
    const session = await server.ssrLoadModule("/src/auth/session.js");
    globalThis.fetch = async () => new Response(JSON.stringify({ authRequired: true, authConfigured: true, authenticated: false, setupCompleted: true, webSessionAvailable: true }));
    await session.refreshSession();
    const { default: Login } = await server.ssrLoadModule("/src/pages/Login.jsx");
    const html = renderToStaticMarkup(React.createElement(MemoryRouter, { initialEntries: ["/login?returnTo=%2Flibrary"] }, React.createElement(Login)));
    assert.match(html, /method="post"/);
    assert.match(html, /action="\/api\/auth\/login"/);
    const inputs = [...html.matchAll(/<input[^>]*>/g)].map((match) => match[0]);
    assert.match(inputs.find((input) => input.includes('name="username"')), /autoComplete="username"/);
    assert.match(inputs.find((input) => input.includes('name="password"')), /autoComplete="current-password"/);
    assert.match(html, /type="password"/);
    assert.match(inputs.find((input) => input.includes('name="rememberMe"')), /type="checkbox"/);
    assert.match(html, /aria-pressed="false"/);
    assert.match(html, /icon-192.png\?v=9d1d5be2bd5c/);
    assert.match(html, /<button[^>]*type="submit"/);
    assert.doesNotMatch(html, /Authorization|localStorage|sessionStorage/);
  } finally { globalThis.fetch = original; await server.close(); }
});

test("logout renders a touch-sized icon action with translated tooltip and accessible name", async () => {
  const server = await createServer({ server: { middlewareMode: true, hmr: false, watch: null }, logLevel: "silent" });
  const originalFetch = globalThis.fetch, originalDocument = globalThis.document;
  try {
    const session = await server.ssrLoadModule("/src/auth/session.js");
    globalThis.fetch = async () => new Response(JSON.stringify({ authRequired: true, authConfigured: true, authenticated: true, setupCompleted: true }));
    await session.refreshSession();
    const { default: LogoutButton } = await server.ssrLoadModule("/src/auth/LogoutButton.jsx");
    for (const [language, label] of [["fr-FR", "Déconnexion"], ["en-US", "Log out"]]) {
      globalThis.document = { documentElement: { getAttribute: () => language } };
      const html = renderToStaticMarkup(React.createElement(LogoutButton));
      assert.ok(html.includes(`title="${label}"`));
      assert.ok(html.includes(`aria-label="${label}"`));
      assert.match(html, /class="subaction auth-logout-action"/);
      assert.match(html, /lucide-log-out/);
      assert.match(html, /aria-hidden="true"/);
      assert.doesNotMatch(html, />Déconnexion<|>Log out<|class="btn"/);
    }
  } finally { globalThis.fetch = originalFetch; globalThis.document = originalDocument; await server.close(); }
});

test("auth gate keeps unknown and network failure states explicit", async () => {
  const server = await createServer({ server: { middlewareMode: true, hmr: false, watch: null }, logLevel: "silent" });
  const original = globalThis.fetch;
  try {
    const session = await server.ssrLoadModule("/src/auth/session.js");
    const { default: Gate } = await server.ssrLoadModule("/src/auth/AuthGate.jsx");
    session.lockSession();
    const render = () => renderToStaticMarkup(React.createElement(MemoryRouter, null, React.createElement(Gate)));
    assert.match(render(), /Vérification de la session/);
    globalThis.fetch = async () => new Response("offline", { status: 503 });
    await assert.rejects(session.refreshSession());
    assert.match(render(), /Réessayer/);
  } finally { globalThis.fetch = original; await server.close(); }
});

test("initial administrator shows a fixed-size countdown without the legacy wizard", async () => {
  const server = await createServer({ server: { middlewareMode: true, hmr: false, watch: null }, logLevel: "silent" });
  const original = globalThis.fetch;
  try {
    const session = await server.ssrLoadModule("/src/auth/session.js");
    globalThis.fetch = async () => new Response(JSON.stringify({ authRequired: true, authConfigured: false, authenticated: false, initialAdminRequired: true, initializationRemainingSeconds: 300, secureTransport: true }));
    await session.refreshSession();
    const { default: Login } = await server.ssrLoadModule("/src/pages/Login.jsx");
    const html = renderToStaticMarkup(React.createElement(Login, { createAdmin: true }));
    assert.match(html, /Créer votre compte administrateur/);
    assert.match(html, /action="\/api\/auth\/create-admin"/);
    assert.match(html, /name="confirmation"/);
    assert.doesNotMatch(html, /name="ownershipToken"/);
    assert.match(html, /role="timer"/);
    assert.match(html, /05:00/);
    assert.match(html, /aria-valuemax="300"/);
    assert.doesNotMatch(html, /is-expired/);
    assert.doesNotMatch(html, /bootstrap|secret initial/i);
    assert.doesNotMatch(html, /name="rememberMe"/);
  } finally { globalThis.fetch = original; await server.close(); }
});


test("expired initialization renders restart instructions in French and English with an inert form", async () => {
  const server = await createServer({ server: { middlewareMode: true, hmr: false, watch: null }, logLevel: "silent" });
  const originalFetch = globalThis.fetch, originalDocument = globalThis.document;
  try {
    const session = await server.ssrLoadModule("/src/auth/session.js");
    globalThis.fetch = async () => new Response(JSON.stringify({ authRequired: true, authConfigured: false, authenticated: false, initialAdminRequired: true, initializationRemainingSeconds: 0 }));
    await session.refreshSession();
    const { default: Login } = await server.ssrLoadModule("/src/pages/Login.jsx");
    for (const [language, title] of [["fr-FR", "Initialisation expirée"], ["en-US", "Initialization expired"]]) {
      globalThis.document = { documentElement: { getAttribute: () => language } };
      const html = renderToStaticMarkup(React.createElement(Login, { createAdmin: true }));
      assert.ok(html.includes(title));
      assert.match(html, /is-expired/);
      assert.match(html, /00:00/);
      assert.match(html, /aria-hidden="true" inert=""/);
      assert.match(html, /Docker/);
      assert.doesNotMatch(html, /name="ownershipToken"/);
    }
  } finally { globalThis.fetch = originalFetch; globalThis.document = originalDocument; await server.close(); }
});


test("mounted countdown transitions to expiry, focuses its title, and refresh cannot reopen it", async () => {
  const { fixture, app } = await import("../test/authDomFixture.mjs");
  const { act } = await import("react");
  const started = performance.now();
  const fetcher = async () => new Response(JSON.stringify({ authRequired: true, authConfigured: false, authenticated: false, initialAdminRequired: true, initializationRemainingSeconds: performance.now() - started < 1000 ? 1 : 0 }));
  const f = await fixture(fetcher, "/create-admin");
  try {
    await f.waitFor(() => document.querySelector('[role="timer"]')?.textContent === "00:01");
    await f.waitFor(() => document.querySelector(".auth-initialization-body.is-expired"));
    assert.equal(document.querySelector('[role="timer"]').textContent, "00:00");
    assert.equal(document.activeElement.id, "login-title");
    assert.ok(document.querySelector("form").hasAttribute("inert"));
    await act(async () => { await app.refreshSession({ force: true }); });
    assert.ok(document.querySelector(".auth-initialization-body.is-expired"));
    assert.equal(app.getSessionSnapshot().state.initializationRemainingSeconds, 0);
  } finally { await f.close(); }
});
