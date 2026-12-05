import { describeProviderAvailability } from "../../domain/providers/providerAvailability.js";
export function percentage(part, total) {
  if (!Number.isFinite(part) || !Number.isFinite(total) || total <= 0 || part < 0 || part > total) return null;
  return Math.round(part / total * 1000) / 10;
}
export function successPercentage(total, failures) {
  return Number.isFinite(total) && Number.isFinite(failures) ? percentage(total - failures, total) : null;
}
export function displayCount(value, locale = "fr-FR") {
  return Number.isFinite(value) ? value.toLocaleString(locale) : "—";
}
export function providerRows(stats, external) {
  const definitions = new Map((external?.definitions || []).map(row => [row.providerKey, row]));
  const instances = new Map((external?.instances || []).map(row => [row.providerKey, row]));
  const keys = new Set([...Object.keys(stats || {}).filter(key => !key.startsWith('_')), ...instances.keys()]);
  for (const key of ["thetvdb", "omdb"]) if (definitions.has(key)) keys.add(key);
  return [...keys].sort().map(key => {
    const instance = instances.get(key), row = stats?.[key];
    return { key, name: definitions.get(key)?.displayName || key.toUpperCase(), enabled: instance ? instance.enabled !== false : null,
      omdbQuota: instance?.omdbQuota,
      calls: row?.calls, failures: row?.failures, rate: percentage(row?.failures, row?.calls),
      latency: Number.isFinite(row?.avgMs) && row.avgMs > 0 ? row.avgMs : null, availability: describeProviderAvailability(instance) };
  });
}
