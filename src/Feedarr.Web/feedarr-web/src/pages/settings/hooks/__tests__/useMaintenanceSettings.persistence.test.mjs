import test from "node:test";
import assert from "node:assert/strict";
import { build } from "esbuild";
import { fileURLToPath } from "node:url";
const built = await build({ entryPoints: [fileURLToPath(new URL("../useMaintenanceSettings.js", import.meta.url))], bundle: true, platform: "node", format: "esm", write: false,
  plugins: [{ name: "maintenance-settings-hook", setup(b) {
    b.onResolve({ filter: /^react$/ }, () => ({ path: "react", namespace: "test" }));
    b.onResolve({ filter: /api\/client\.js$/ }, () => ({ path: "api", namespace: "test" }));
    b.onLoad({ filter: /.*/, namespace: "test" }, a => ({ contents: a.path === "api"
      ? "export const apiDelete=()=>{};export const apiPost=()=>{};export const apiGet=(...a)=>globalThis.__maintenanceHook.get(...a);export const apiPut=(...a)=>globalThis.__maintenanceHook.put(...a);"
      : `export function useState(v){const s=globalThis.__maintenanceHook,i=s.index++;if(!(i in s.values))s.values[i]=v;return[s.values[i],v=>{s.values[i]=typeof v==='function'?v(s.values[i]):v;}];}
         export function useRef(v){const s=globalThis.__maintenanceHook,i=s.index++;if(!(i in s.values))s.values[i]={current:v};return s.values[i];}
         export const useSyncExternalStore=(_, getSnapshot)=>getSnapshot();export const useCallback=f=>f;export const useEffect=f=>globalThis.__maintenanceHook.effects.push(f);` }));
  } }], });
const { default: Hook } = await import(`data:text/javascript;base64,${Buffer.from(built.outputFiles[0].text).toString("base64")}`);
function harness(get = async () => ({})) {
  const writes = [], state = globalThis.__maintenanceHook = { index: 0, values: [], effects: [], get,
    put: async (path, body, options) => { writes.push([path, body, options]); return body; } };
  return { writes, render: () => { state.index = 0; return Hook(); }, cleanup: () => { state.effects.forEach(fn => fn()?.()); delete globalThis.__maintenanceHook; } };
}
test("loaded hook persists both opt-ins and retention through the existing Save action", async () => {
  const h = harness();
  try {
    await h.render().loadMaintenanceSettings();
    h.render().setMaintenanceSettings(current => ({ ...current, automaticHistoryPurgeEnabled: true, automaticDerivedStoreEvictionEnabled: true, automaticMaintenanceConfirmed: true, technicalLogRetentionDays: 120 }));
    assert.equal(h.render().isDirty, true);
    const changed = await h.render().saveMaintenanceSettings();
    assert.equal(changed.size, 3); assert.equal(h.writes.length, 1);
    assert.equal(h.writes[0][0], "/api/settings/maintenance");
    assert.equal(h.writes[0][1].automaticHistoryPurgeEnabled, true);
    assert.equal(h.writes[0][1].automaticDerivedStoreEvictionEnabled, true);
    assert.equal(h.writes[0][1].technicalLogRetentionDays, 120);
    assert.equal(h.writes[0][2].headers["X-Feedarr-Confirm-Maintenance"], "ENABLE_AUTOMATIC_HISTORY_MAINTENANCE");
    assert.equal("automaticMaintenanceConfirmed" in h.writes[0][1], false);
    assert.equal(h.render().isDirty, false);
  } finally { h.cleanup(); }
});
test("failed loads and invalid retention never overwrite saved settings", async () => {
  const broken = harness(async () => { throw new Error("offline"); });
  try { await broken.render().loadMaintenanceSettings(); await assert.rejects(broken.render().saveMaintenanceSettings()); assert.equal(broken.writes.length, 0); }
  finally { broken.cleanup(); }
  const h = harness();
  try {
    await h.render().loadMaintenanceSettings();
    h.render().setMaintenanceSettings(current => ({ ...current, technicalLogRetentionDays: "" }));
    await assert.rejects(h.render().saveMaintenanceSettings());
    assert.equal(h.writes.length, 0); assert.ok(h.render().fieldErrors.technicalLogRetentionDays);
  } finally { h.cleanup(); }
});

test("central Save persists maintenance and logging independently with the same confirmation pulses", async () => {
  const h = harness(async path => path.endsWith("/logging") ? { minimumLevel: "Information" } : {});
  try {
    await h.render().loadMaintenanceSettings();
    h.render().logging.onChange("Error");
    h.render().setMaintenanceSettings(current => ({ ...current, technicalLogRetentionDays: 120 }));
    assert.equal(h.render().isDirty, true);
    const keys = await h.render().saveMaintenanceSettings();
    assert.equal(h.writes.length, 2);
    assert.equal(h.writes[0][0], "/api/settings/maintenance");
    assert.equal(h.writes[1][0], "/api/settings/logging");
    assert.deepEqual(h.writes[1][1], { minimumLevel: "Error" });
    assert.ok(keys.has("logging.minimumLevel"));
    assert.equal(h.render().logging.pulse, "ok"); assert.equal(h.render().isDirty, false);
    assert.equal(Object.values(h.render().pulseKinds).every(kind => kind === "ok"), true);
  } finally { h.cleanup(); }
});

test("entity and poster retention validate independently and save without an activation header", async () => {
  const h = harness();
  try {
    await h.render().loadMaintenanceSettings();
    assert.equal(h.render().maintenanceSettings.historicalEntityRetentionDays, 30);
    assert.equal(h.render().maintenanceSettings.orphanPosterRetentionDays, 30);
    h.render().setMaintenanceSettings(current => ({ ...current, historicalEntityRetentionDays: 0, orphanPosterRetentionDays: 366 }));
    await assert.rejects(h.render().saveMaintenanceSettings());
    assert.equal(h.writes.length, 0);
    assert.ok(h.render().fieldErrors.historicalEntityRetentionDays);
    assert.ok(h.render().fieldErrors.orphanPosterRetentionDays);
    h.render().setMaintenanceSettings(current => ({ ...current, historicalEntityRetentionDays: "1", orphanPosterRetentionDays: "365" }));
    const keys = await h.render().saveMaintenanceSettings();
    assert.deepEqual([...keys], ["maintenance.historicalEntityRetentionDays", "maintenance.orphanPosterRetentionDays"]);
    assert.equal(h.writes.length, 1);
    const [, body, options] = h.writes[0];
    assert.equal(body.historicalEntityRetentionDays, 1);
    assert.equal(body.orphanPosterRetentionDays, 365);
    assert.equal(body.automaticHistoryPurgeEnabled, false);
    assert.equal(body.automaticDerivedStoreEvictionEnabled, false);
    assert.deepEqual(options.headers, {});
    assert.equal(h.render().isDirty, false);
  } finally { h.cleanup(); }
});

test("release expiration validates duration and uses its own confirmation header", async () => {
  const h = harness();
  try {
    await h.render().loadMaintenanceSettings();
    assert.equal(h.render().maintenanceSettings.releaseRetentionDays, 30);
    assert.equal(h.render().maintenanceSettings.automaticReleaseExpirationEnabled, false);
    h.render().setMaintenanceSettings(current => ({ ...current, releaseRetentionDays: "30.5" }));
    await assert.rejects(h.render().saveMaintenanceSettings());
    assert.equal(h.writes.length, 0);
    h.render().setMaintenanceSettings(current => ({
      ...current, releaseRetentionDays: "45", automaticReleaseExpirationEnabled: true, releaseExpirationConfirmed: true,
    }));
    await h.render().saveMaintenanceSettings();
    const [, body, options] = h.writes[0];
    assert.equal(body.releaseRetentionDays, 45);
    assert.equal(body.automaticReleaseExpirationEnabled, true);
    assert.equal(body.automaticHistoryPurgeEnabled, false);
    assert.equal("releaseExpirationConfirmed" in body, false);
    assert.deepEqual(options.headers, { "X-Feedarr-Confirm-Release-Expiration": "ENABLE_RELEASE_EXPIRATION" });
  } finally { h.cleanup(); }
});
