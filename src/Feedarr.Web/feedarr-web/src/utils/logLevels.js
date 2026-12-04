const aliases = new Map([
  ["information", "info"],
  ["warning", "warn"],
  ["critical", "error"],
  ["fatal", "error"],
]);

export function normalizeLogLevel(value) {
  const level = String(value ?? "").trim().toLowerCase();
  return aliases.get(level) ?? level;
}
