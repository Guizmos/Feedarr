import { buildIndexerPillStyle, getSourceColor } from "../../utils/sourceColors.js";
import { getIndexerClass } from "../library/utils/helpers.js";
import { CategoryBubble } from "../../ui/ItemRow.jsx";
import OmdbQuotaStatus from "../../ui/OmdbQuotaStatus.jsx";
import { percentage, successPercentage, displayCount, providerRows } from "./statisticsModel.js";
import SectionNavigation from "../../ui/SectionNavigation.jsx";
import InfoTooltip from "../../ui/InfoTooltip.jsx";
import "./SystemStatistics.css";
import GeneralServerPanel from "./GeneralServerPanel.jsx";
import React, { useEffect, useMemo, useState, useCallback, useLayoutEffect, useRef } from 'react';
import { apiGet } from '../../api/client.js';
import { fmtUptime, fmtBytes } from './systemUtils.js';
import { getActiveUiLanguage } from '../../app/locale.js';
import { tr } from '../../app/uiText.js';
import { CATEGORY_GROUP_LABELS, normalizeCategoryGroupKey } from '../../domain/categories/index.js';

/* ─────────────────────── Helpers ─────────────────────── */

function formatNumber(num) {
  if (!Number.isFinite(num)) return "—";
  if (num >= 1000000) return (num / 1000000).toFixed(1) + 'M';
  if (num >= 1000) return (num / 1000).toFixed(num >= 10000 ? 0 : 1) + 'K';
  return num.toString();
}

/* ─────────────────────── Category mapping ─────────────────────── */

const CATEGORY_COLOR_FALLBACK = "var(--cat-stats-unknown)";

const cssVarCache = new Map();

function getCssVar(name) {
  if (cssVarCache.has(name)) return cssVarCache.get(name);
  const value = getComputedStyle(document.documentElement)
    .getPropertyValue(name)
    .trim();
  cssVarCache.set(name, value);
  return value;
}

function getCategoryColor(key) {
  const normalized = String(key || "").trim().toLowerCase();
  if (!normalized) return CATEGORY_COLOR_FALLBACK;
  if (typeof window === "undefined" || typeof document === "undefined") {
    return `var(--cat-${normalized})`;
  }
  const value = getCssVar(`--cat-${normalized}`);
  return value || CATEGORY_COLOR_FALLBACK;
}

const MAIN_CATEGORY_FALLBACKS = {
  1: { tokenKey: "stats-games", name: "Console" },
  2: { tokenKey: "stats-films", name: "Films" },
  3: { tokenKey: "stats-audio", name: "Audio" },
  4: { tokenKey: "stats-pc", name: "PC" },
  5: { tokenKey: "stats-series", name: "Séries" },
  6: { tokenKey: "stats-xxx", name: "XXX" },
  7: { tokenKey: "stats-books", name: "Livres" },
  8: { tokenKey: "stats-other", name: "Autre" },
};

const CATEGORY_ID_OVERRIDES = {
  2145: { tokenKey: "stats-animation", name: "Animation" },
  2185: { tokenKey: "stats-animation", name: "Animation" },
  5070: { tokenKey: "stats-animation", name: "Anime" },
  2182: { tokenKey: "stats-emissions", name: "Émissions" },
  5080: { tokenKey: "stats-emissions", name: "Émissions" },
  2090: { tokenKey: "stats-spectacle", name: "Spectacle" },
  2190: { tokenKey: "stats-spectacle", name: "Spectacle" },
  2178: { tokenKey: "stats-documentaire", name: "Documentaire" },
  2070: { tokenKey: "stats-documentaire", name: "Documentaire" },
  2181: { tokenKey: "stats-sport", name: "Sport" },
  5060: { tokenKey: "stats-sport", name: "Sport" },
  2188: { tokenKey: "stats-pc", name: "Clip" },
  2189: { tokenKey: "stats-other", name: "Autre Vidéo" },
};

const UNIFIED_CATEGORY_INFO = {
  films: { tokenKey: "stats-films", name: CATEGORY_GROUP_LABELS.films || "Films" },
  series: { tokenKey: "stats-series", name: CATEGORY_GROUP_LABELS.series || "Série TV" },
  emissions: { tokenKey: "stats-emissions", name: CATEGORY_GROUP_LABELS.emissions || "Émissions" },
  games: { tokenKey: "stats-pc", name: CATEGORY_GROUP_LABELS.games || "Jeux Vidéo" },
  comics: { tokenKey: "stats-books", name: CATEGORY_GROUP_LABELS.comics || "Comics" },
  books: { tokenKey: "stats-books", name: CATEGORY_GROUP_LABELS.books || "Livres" },
  audio: { tokenKey: "stats-audio", name: CATEGORY_GROUP_LABELS.audio || "Audio" },
  anime: { tokenKey: "stats-animation", name: CATEGORY_GROUP_LABELS.anime || "Anime" },
  spectacle: { tokenKey: "stats-spectacle", name: CATEGORY_GROUP_LABELS.spectacle || "Spectacle" },
  animation: { tokenKey: "stats-animation", name: CATEGORY_GROUP_LABELS.animation || "Animation" },
  jeuwindows: { tokenKey: "stats-pc", name: "PC Games" },
  autre: { tokenKey: "stats-unknown", name: "Autre" },
};

const STATS_TOKEN_BY_CANONICAL_CATEGORY = {
  films: "stats-films",
  series: "stats-series",
  animation: "stats-animation",
  anime: "stats-animation",
  games: "stats-pc",
  comics: "stats-books",
  books: "stats-books",
  audio: "stats-audio",
  spectacle: "stats-spectacle",
  emissions: "stats-emissions",
};

function getCategoryInfoById(categoryId) {
  if (!categoryId) return { color: getCategoryColor("stats-unknown"), name: "Autre" };
  let normalizedId = categoryId;
  if (categoryId >= 100000) normalizedId = categoryId % 100000;

  const override = CATEGORY_ID_OVERRIDES[normalizedId];
  if (override) {
    return { color: getCategoryColor(override.tokenKey), name: override.name };
  }

  const mainCatDigit = Math.floor(normalizedId / 1000);
  const fallback = MAIN_CATEGORY_FALLBACKS[mainCatDigit];
  if (fallback) {
    return { color: getCategoryColor(fallback.tokenKey), name: fallback.name };
  }

  return { color: getCategoryColor("stats-unknown"), name: "Autre" };
}

function getCategoryInfoForStats(categoryId, unifiedCategory) {
  const canonicalKey = normalizeCategoryGroupKey(unifiedCategory);
  if (canonicalKey) {
    const fromUnified = UNIFIED_CATEGORY_INFO[canonicalKey];
    const tokenKey = fromUnified?.tokenKey || STATS_TOKEN_BY_CANONICAL_CATEGORY[canonicalKey] || "stats-unknown";
    const name = CATEGORY_GROUP_LABELS[canonicalKey] || fromUnified?.name || canonicalKey;
    return {
      color: getCategoryColor(tokenKey),
      name,
    };
  }

  const legacyKey = String(unifiedCategory || "").trim().toLowerCase();
  if (legacyKey && UNIFIED_CATEGORY_INFO[legacyKey]) {
    const legacy = UNIFIED_CATEGORY_INFO[legacyKey];
    return { color: getCategoryColor(legacy.tokenKey), name: legacy.name };
  }
  return getCategoryInfoById(categoryId);
}

const CATEGORY_ORDER = [
  "Films", "Séries", "Émissions", "Spectacle", "Documentaire", "Animation",
  "Anime", "Sport", "Musique", "Audio", "Jeux Vidéo", "PC Games", "Console",
  "Livres", "BD", "Mangas", "Comics", "XXX", "Autre"
];

/* ─────────────────────── Chart components ─────────────────────── */

function HorizontalBarChart({
  data, valueKey, labelKey, secondaryKey,
  color = "#5cb3ff", secondaryColor = "#f0c54d",
  height = 280, showLegend = false, legendLabels = [],
  barGap = 16, barMaxWidth, stretchBars = false,
  valueFormatter = formatNumber,
}) {
  const maxValue = Math.max(...data.map(d => Math.max(d[valueKey] || 0, d[secondaryKey] || 0)), 1);
  const columnCount = Math.max(1, data.length);
  const columnWidth = stretchBars && columnCount > 0
    ? `calc((100% - ${Math.max(0, columnCount - 1) * barGap}px) / ${columnCount})` : undefined;
  const justifyContent = stretchBars ? "space-between" : "flex-start";

  return (
    <div style={{ height, width: "100%", display: "flex", flexDirection: "column" }}>
      {showLegend && legendLabels.length > 0 && (
        <div style={{ display: "flex", justifyContent: "center", gap: 24, marginBottom: 12, fontSize: 12 }}>
          {legendLabels.map((label, i) => (
            <div key={i} style={{ display: "flex", alignItems: "center", gap: 6 }}>
              <div style={{ width: 16, height: 12, backgroundColor: i === 0 ? color : secondaryColor, borderRadius: 2 }} />
              <span>{label}</span>
            </div>
          ))}
        </div>
      )}
      <div style={{ flex: 1, width: "100%", display: "flex", alignItems: "stretch", gap: barGap, justifyContent }}>
        {data.map((item, i) => {
          const value = item[valueKey] || 0;
          const secondary = secondaryKey ? (item[secondaryKey] || 0) : 0;
          const percentage = (value / maxValue) * 100;
          const secondaryPercentage = secondary > 0 ? (secondary / maxValue) * 100 : 0;
          return (
            <div key={i} style={{ flex: stretchBars ? `0 0 ${columnWidth}` : 1, width: stretchBars ? columnWidth : "100%", display: "flex", flexDirection: "column", alignItems: "center", minWidth: 0 }}>
              <div style={{ fontSize: 12, marginBottom: 6, color: "var(--muted)", fontWeight: 600 }}>
                {value > 0 ? valueFormatter(value) : ""}
              </div>
              <div style={{ flex: 1, width: "100%", display: "flex", flexDirection: "column", justifyContent: "flex-end", gap: 2 }}>
                {secondaryKey && secondary > 0 && (
                  <div style={{ width: "100%", maxWidth: barMaxWidth ?? 36, height: `${Math.max(secondaryPercentage, 3)}%`, backgroundColor: secondaryColor, borderRadius: "4px 4px 0 0", margin: "0 auto", transition: "height 0.3s ease" }} />
                )}
                <div style={{ width: "100%", maxWidth: barMaxWidth ?? 36, height: `${value > 0 ? Math.max(percentage, 3) : 0}%`, backgroundColor: item.color || color, borderRadius: secondaryKey && secondary > 0 ? "0 0 4px 4px" : 4, margin: "0 auto", transition: "height 0.3s ease" }} />
              </div>
              <div className="statistics-chart-label">
                {item[labelKey]}
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
}

function RankedChart({ data, valueKey, valueFormatter = formatNumber }) {
  const max = Math.max(1, ...data.map(row => row[valueKey] || 0));
  return <div className="statistics-ranked">{data.map((row, i) => <div className="statistics-ranked-row" key={row.name || i}>
    <div className="statistics-ranked-label"><SourcePill source={row} /></div>
    <div className="statistics-ranked-track"><div style={{ width: `${(row[valueKey] || 0) / max * 100}%`, background: row.color }} /></div>
    <strong>{valueFormatter(row[valueKey])}</strong>
  </div>)}</div>;
}

// Presentation-only measurement: use one intrinsic label width across all three
// indexer charts, capped by the narrowest chart so long names can wrap on mobile.
function IndexerChartLayout({ sources, children }) {
  const layoutRef = useRef(null);
  const measureRef = useRef(null);
  useLayoutEffect(() => {
    const layout = layoutRef.current;
    const ruler = measureRef.current;
    let disposed = false;
    const charts = [...layout.querySelectorAll(".statistics-ranked, .statistics-stacked")];
    const measure = () => {
      if (disposed) return;
      const widths = charts.map(chart => chart.clientWidth).filter(width => width > 0);
      if (!widths.length) return;
      const valueWidth = parseFloat(getComputedStyle(layout).getPropertyValue("--indexer-chart-value-width"));
      const available = Math.min(...widths) - valueWidth - 28 - 48;
      const width = Math.max(24, Math.min(Math.ceil(ruler.getBoundingClientRect().width), available));
      const value = `${width}px`;
      if (layout.style.getPropertyValue("--indexer-chart-label-width") !== value)
        layout.style.setProperty("--indexer-chart-label-width", value);
    };
    measure();
    const observer = typeof ResizeObserver === "undefined" ? null : new ResizeObserver(measure);
    charts.forEach(chart => observer?.observe(chart));
    observer?.observe(ruler);
    window.addEventListener("resize", measure);
    document.fonts?.ready.then(measure);
    return () => { disposed = true; observer?.disconnect(); window.removeEventListener("resize", measure); };
  }, [sources]);
  return <div className="statistics-indexer-charts" ref={layoutRef}>
    <div className="statistics-indexer-label-ruler" aria-hidden="true"><div ref={measureRef}>
      {sources.map((source, i) => <SourcePill key={i} source={source} />)}
    </div></div>
    {children}
  </div>;
}

function CoverageProgress({ value }) {
  return <div className="statistics-coverage-track" role="progressbar" aria-label={tr("Couverture posters", "Poster coverage")} aria-valuemin={0} aria-valuemax={100} aria-valuenow={value ?? undefined}><span style={{ width: `${value ?? 0}%` }} /></div>;
}

function ActivityChart({ data, days }) {
  const end = new Date();
  end.setUTCHours(0, 0, 0, 0);
  const start = new Date(end);
  start.setUTCDate(start.getUTCDate() - days + 1);
  const max = Math.max(1, ...data.map(row => row.value || 0));
  const dateLabel = date => date.toLocaleDateString(getActiveUiLanguage(), { day: "2-digit", month: "2-digit", timeZone: "UTC" });
  return <div className="statistics-activity-chart">
    <div className="statistics-activity-scale"><span>{formatNumber(max)}</span><span>{formatNumber(Math.round(max / 2))}</span><span>0</span></div>
    <div className="statistics-activity-plot">
      <div className="statistics-activity-bars">{data.map((row, i) => {
        const date = new Date(`${row.date?.slice(0, 10)}T00:00:00Z`);
        const slot = Math.round((date - start) / 86400000);
        if (slot < 0 || slot >= days || !Number.isFinite(slot)) return null;
        return <div className="statistics-activity-slot" key={i} style={{ left: `${(slot + .5) / days * 100}%`, width: `${100 / days}%` }} title={`${dateLabel(date)}: ${displayCount(row.value)}`}><span style={{ height: `${Math.max(0, (row.value || 0) / max * 100)}%` }} /></div>;
      })}</div>
      <div className="statistics-activity-dates">{[0, .25, .5, .75, 1].map(part => <span key={part}>{dateLabel(new Date(+start + Math.round((days - 1) * part) * 86400000))}</span>)}</div>
    </div>
    <p className="statistics-chart-note">{tr("Jours non retournés : absence de mesure, pas un zéro déduit.", "Days not returned: no measurement, not an inferred zero.")}</p>
  </div>;
}

function FailureBarChart({ data, valueKey, labelKey, height = 200, barGap = 24 }) {
  const maxValue = Math.max(...data.map(d => d[valueKey] || 0), 0);
  return (
    <div style={{ height, width: "100%", display: "flex", alignItems: "stretch", gap: barGap }}>
      {data.map((item, i) => {
        const value = item[valueKey] || 0;
        const percent = maxValue > 0 ? (value / maxValue) * 100 : 0;
        const barStyle = value <= 0 ? { height: 2 } : { height: `${Math.max(percent, 3)}%` };
        return (
          <div key={i} style={{ flex: 1, minWidth: 0, display: "flex", flexDirection: "column", alignItems: "center" }}>
            <div style={{ fontSize: 12, marginBottom: 6, color: "var(--muted)" }}>{value.toFixed(2)}</div>
            <div style={{ flex: 1, width: "100%", display: "flex", flexDirection: "column", justifyContent: "flex-end" }}>
              <div style={{ width: "100%", ...barStyle, backgroundColor: value > 0 ? "#f8a0a0" : "rgba(248,160,160,0.25)", borderRadius: 4, transition: "height 0.3s ease" }} />
            </div>
            <div className="statistics-chart-label">{item[labelKey]}</div>
          </div>
        );
      })}
    </div>
  );
}

function StackedHorizontalBarChart({ data, barGap = 12 }) {
  if (!data || data.length === 0) {
    return <div style={{ minHeight: 100, display: "flex", alignItems: "center", justifyContent: "center", color: "var(--muted)" }}>Aucune donnée</div>;
  }
  const maxTotal = Math.max(...data.map(d => d.total || 0), 1);
  const categoryMap = new Map();
  data.forEach(d => {
    (d.categories || []).forEach(c => {
      if (!categoryMap.has(c.name)) {
        const info = getCategoryInfoForStats(c.categoryId, c.unifiedCategory);
        categoryMap.set(c.name, { name: c.name, color: info.color });
      }
    });
  });
  const categoryList = Array.from(categoryMap.values()).sort((a, b) => {
    const orderA = CATEGORY_ORDER.indexOf(a.name);
    const orderB = CATEGORY_ORDER.indexOf(b.name);
    return (orderA === -1 ? 999 : orderA) - (orderB === -1 ? 999 : orderB);
  });

  return (
    <div className="statistics-stacked">
      <div className="statistics-chart-legend">
        {categoryList.map(cat => (
          <div key={cat.name} style={{ display: "flex", alignItems: "center", gap: 4 }}>
            <div style={{ width: 10, height: 10, backgroundColor: cat.color, borderRadius: 2 }} />
            <span style={{ color: "var(--muted)" }}>{cat.name}</span>
          </div>
        ))}
      </div>
      <div style={{ flex: 1, display: "flex", flexDirection: "column", gap: barGap }}>
        {data.map((item, i) => {
          const totalWidth = (item.total / maxTotal) * 100;
          return (
            <div key={i} className="statistics-stacked-row">
              <div className="statistics-ranked-label">{item.source ? <SourcePill source={item.source} /> : item.name}</div>
              <div style={{ flex: 1, height: 20, display: "flex", borderRadius: 4, overflow: "hidden", backgroundColor: "var(--page-bg)" }}>
                {(item.categories || []).map((cat, j) => {
                  const segmentWidth = item.total > 0 ? (cat.count / item.total) * totalWidth : 0;
                  const info = getCategoryInfoForStats(cat.categoryId, cat.unifiedCategory);
                  return <div key={j} style={{ width: `${segmentWidth}%`, height: "100%", backgroundColor: info.color, transition: "width 0.3s ease" }} title={`${info.name}: ${cat.count}`} />;
                })}
              </div>
              <div style={{ width: 40, fontSize: 11, color: "var(--muted)", textAlign: "right", flexShrink: 0 }}>{formatNumber(item.total)}</div>
            </div>
          );
        })}
      </div>
    </div>
  );
}

/* ─────────────────────── NEW: Donut Chart ─────────────────────── */

function DonutChart({ data, size = 200, thickness = 40, valueFormatter = formatNumber }) {
  if (!data || data.length === 0) {
    return <div style={{ width: size, height: size, display: "flex", alignItems: "center", justifyContent: "center", color: "var(--muted)" }}>Aucune donnée</div>;
  }
  const total = data.reduce((s, d) => s + d.value, 0);
  if (total === 0) {
    return <div style={{ width: size, height: size, display: "flex", alignItems: "center", justifyContent: "center", color: "var(--muted)" }}>Aucune donnée</div>;
  }
  const radius = (size - thickness) / 2;
  const center = size / 2;
  const circumference = 2 * Math.PI * radius;
  let offset = 0;

  return (
    <div className="statistics-donut" style={{ display: "flex", alignItems: "center", gap: 24, justifyContent: "center" }}>
      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`}>
        {data.map((item, i) => {
          const pct = item.value / total;
          const dash = pct * circumference;
          const gap = circumference - dash;
          const currentOffset = offset;
          offset += dash;
          return (
            <circle
              key={i}
              cx={center} cy={center} r={radius}
              fill="none" stroke={item.color} strokeWidth={thickness}
              strokeDasharray={`${dash} ${gap}`}
              strokeDashoffset={-currentOffset}
              style={{ transition: "stroke-dasharray 0.4s ease, stroke-dashoffset 0.4s ease" }}
            >
              <title>{`${item.label}: ${valueFormatter(item.value)} (${(pct * 100).toFixed(1)}%)`}</title>
            </circle>
          );
        })}
        <text x={center} y={center - 6} textAnchor="middle" fill="var(--text)" fontSize="18" fontWeight="800">{valueFormatter(total)}</text>
        <text x={center} y={center + 14} textAnchor="middle" fill="var(--muted)" fontSize="11">total</text>
      </svg>
      <div style={{ display: "flex", flexDirection: "column", gap: 6 }}>
        {data.map((item, i) => (
          <div key={i} style={{ display: "flex", alignItems: "center", gap: 8, fontSize: 12 }}>
            <div style={{ width: 10, height: 10, borderRadius: 2, backgroundColor: item.color, flexShrink: 0 }} />
            <span style={{ color: "var(--text)" }}>{item.label}</span>
            <span style={{ color: "var(--muted)", marginLeft: "auto", fontWeight: 600 }}>{valueFormatter(item.value)}</span>
          </div>
        ))}
      </div>
    </div>
  );
}

/* ─────────────────────── NEW: Line Chart ─────────────────────── */

/* ─────────────────────── NEW: Period Selector ─────────────────────── */

function PeriodSelector({ value, onChange }) {
  const options = [7, 30, 90].map(v => ({ v, l: `${v}${tr("j", "d")}` }));
  return (
    <div className="period-selector">
      {options.map(o => (
        <button key={o.v} className={`period-btn${value === o.v ? ' period-btn--active' : ''}`} onClick={() => onChange(o.v)}>
          {o.l}
        </button>
      ))}
    </div>
  );
}

/* ─────────────────────── Loading / Metric card ─────────────────────── */

function PanelLoading() {
  return <div className="card" style={{ padding: 32, textAlign: "center", color: "var(--muted)" }}>Chargement...</div>;
}

function MetricCard({ title, value, color, help, tone }) {
  return <div data-tone={tone}>
    <dt className="settings-label-info">{title}{help && <InfoTooltip label={title}>{help}</InfoTooltip>}</dt>
    <dd style={color ? { color } : undefined}>{value}</dd>
  </div>;
}

function SourcePill({ source }) {
  return <span title={source.name} className={`banner-pill banner-pill--indexer ${getIndexerClass(source.name)}`} style={buildIndexerPillStyle(getSourceColor(source.id, source.color))}>{source.name}</span>;
}
function CoverageTable({ rows }) {
  return <section className="card statistics-overview statistics-group-card"><h2 className="card-title">{tr("Couverture par catégorie", "Coverage by category")}</h2>
    {!rows ? <div className="muted">{tr("Données indisponibles", "Data unavailable")}</div> : rows.length === 0 ? <div className="muted">{tr("Aucune release", "No releases")}</div> : <div className="statistics-table-wrap"><table className="stats-table"><thead><tr>{[tr("Catégorie", "Category"), "Releases", tr("Avec poster", "With poster"), tr("Manquants", "Missing"), tr("Couverture", "Coverage")].map(label => <th key={label}>{label}</th>)}</tr></thead><tbody>{rows.map(row => <tr key={row.categoryKey}><th scope="row">{row.categoryKey ? <a href={`${import.meta.env.BASE_URL}library?categoryId=${encodeURIComponent(row.categoryKey)}`}><CategoryBubble unifiedKey={row.categoryKey} label={CATEGORY_GROUP_LABELS[row.categoryKey] || row.categoryKey} /></a> : tr("Non classé", "Unclassified")}</th><td>{displayCount(row.count)}</td><td>{displayCount(row.withPoster)}</td><td>{displayCount(row.count - row.withPoster)}</td><td>{percentage(row.withPoster, row.count) == null ? "—" : `${percentage(row.withPoster, row.count)}%`}</td></tr>)}</tbody></table></div>}
  </section>;
}

function GeneralInformation({ data, summary }) {
  data = data || {};
  return (
      <section className="card statistics-overview statistics-system-strip">
        <h2 className="card-title settings-label-info">{tr("Informations générales", "General information")}<InfoTooltip label={tr("Fraîcheur des données", "Data freshness")}>{tr("Réponses statistiques mises en cache pendant 20 secondes. Stockage issu du cache dédié, 30 secondes par défaut, rafraîchi en arrière-plan. Les compteurs d’appels sont des cumuls persistés, non limités à la période du graphique.", "Statistics responses are cached for 20 seconds. Storage uses its own cache, 30 seconds by default, refreshed in the background. Call counters are persisted cumulative totals, not limited to the chart period.")}</InfoTooltip></h2>
        <dl className="statistics-metrics">
          <MetricCard title={tr("Version Feedarr", "Feedarr version")} value={data.version ?? summary?.version ?? "—"} />
          <MetricCard title={tr("Temps de fonctionnement", "Uptime")} value={fmtUptime(data.uptimeSeconds)} help={tr("Durée depuis le démarrage du processus Feedarr.", "Time since the Feedarr process started.")} />
          <MetricCard title={tr("Posters locaux", "Local posters")} value={formatNumber(data.localPosters)} help={tr("Fichiers de posters stockés localement ; un fichier peut être partagé par plusieurs releases.", "Locally stored poster files; several releases can share a file.")} />
          <MetricCard title={tr("Indexeurs actifs", "Active indexers")} value={displayCount(summary?.activeIndexers)} tone="volume" />
        </dl>
      </section>
  );
}

function GeneralPanel({ refreshKey, summary, overview }) {
  return <GeneralServerPanel refreshKey={refreshKey}><GeneralInformation data={overview} summary={summary} /></GeneralServerPanel>;
}

/* ─────────────────────── PANEL: Feedarr ─────────────────────── */

function FeedarrPanel({ refreshKey, onOverview }) {
  const [data, setData] = useState(null);
  const [days, setDays] = useState(30);
  const [error, setError] = useState("");

  const load = useCallback(async (d) => {
    setError("");
    try {
      const res = await apiGet(`/api/system/stats/feedarr?days=${d}`);
      setData(res);
      onOverview?.(res);
    } catch (e) { setError(e?.message || "Erreur"); }
  }, [onOverview]);

  useEffect(() => { load(days); }, [refreshKey, days, load]);

  const handlePeriod = useCallback((d) => { setDays(d); }, []);

  if (error) return <div className="card" style={{ color: "red", fontWeight: 700 }}>Erreur: {error}</div>;
  if (!data) return <PanelLoading />;

  const matchCount = Number.isFinite(data.releasesWithPoster) ? data.releasesWithPoster : Number.isFinite(data.releasesCount) && Number.isFinite(data.missingPosters) ? data.releasesCount - data.missingPosters : null;
  const matchPct = percentage(matchCount, data.releasesCount);

  const storageData = [];
  if (data.storage?.databaseBytes > 0) storageData.push({ label: tr("Base de données", "Database"), value: data.storage.databaseBytes, color: "#5cb3ff" });
  if (data.storage?.postersBytes > 0) storageData.push({ label: "Posters", value: data.storage.postersBytes, color: "#22c55e" });
  if (data.storage?.backupsBytes > 0) storageData.push({ label: "Backups", value: data.storage.backupsBytes, color: "#f59e0b" });

  const lineData = (data.dailyActivity || data.releasesPerDay || []).map(d => ({
    date: d.date,
    value: d.count
  }));

  const appTypeMeta = {
    sonarr: { color: "#5cb3ff", label: "Sonarr" },
    radarr: { color: "#f59e0b", label: "Radarr" },
    overseerr: { color: "#ef4444", label: "Overseerr" },
    jellyseerr: { color: "#14b8a6", label: "Jellyseerr" },
    seer: { color: "#a855f7", label: "Seer" }
  };

  const appStats = (Array.isArray(data.arrApps) ? data.arrApps : []).map((app) => {
    const type = String(app?.type || "").toLowerCase();
    const isRequestType = type === "overseerr" || type === "jellyseerr" || type === "seer";
    const displayCount = isRequestType
      ? (app.lastSyncAt != null && Number.isFinite(app.lastSyncCount) ? app.lastSyncCount : null)
      : (Number.isFinite(app.libraryCount) ? app.libraryCount : null);
    const meta = appTypeMeta[type] || { color: "var(--accent)", label: type || "Application" };
    const isEnabled = !!app?.enabled;
    return {
      id: app?.id ?? `${type}-${app?.name || "app"}`,
      name: String(app?.name || meta.label),
      typeLabel: meta.label,
      color: meta.color,
      enabled: isEnabled,
      displayCount: Number.isFinite(displayCount) ? Math.max(0, Math.trunc(displayCount)) : null,
      metricLabel: isRequestType ? tr("demandes (dernière sync)", "requests (last sync)") : tr("éléments en bibliothèque", "library items")
    };
  });

  return (
    <>
      <div className="statistics-summary-grid">
      <section className="card statistics-overview statistics-hero statistics-group-card">
        <h2 className="card-title settings-label-info">{tr("Bibliothèque et posters", "Library and posters")}<InfoTooltip label={tr("Couverture", "Coverage")}>{tr("Couverture = releases avec une référence de poster / releases conservées des indexeurs actifs. Ce n’est ni une vérification des fichiers sur disque, ni une mesure de précision du matching.", "Coverage = retained releases with a poster reference / retained releases from active indexers. It is neither a disk-file integrity check nor matching accuracy.")}</InfoTooltip></h2>
        <dl className="statistics-metrics">
          <MetricCard title={tr("Total releases", "Total releases")} value={displayCount(data.releasesCount)} tone="volume" />
          <MetricCard title={tr("Couverture posters", "Poster coverage")} value={matchPct == null ? "—" : `${matchPct}%`} tone="success" />
          <MetricCard title={tr("Posters manquants", "Missing posters")} value={displayCount(data.missingPosters)} tone="missing" />

        </dl>
        <CoverageProgress value={matchPct} />
      </section>
      <section className="card statistics-overview statistics-efficiency statistics-group-card"><h2 className="card-title">{tr("Efficacité des posters", "Poster efficiency")}</h2><dl className="statistics-metrics">          <MetricCard title={tr("Réutilisation posters", "Poster reuse")} value={data.distinctPosterFiles > 0 && Number.isFinite(data.posterReuseRatio) ? `${data.posterReuseRatio}×` : "—"} tone="reuse" help={tr("Releases des indexeurs actifs avec poster / fichiers de posters distincts qu’elles référencent. Une référence peut être partagée entre plusieurs releases.", "Releases from active indexers with posters / distinct poster files they reference. Several releases can share a reference.")} />
          <MetricCard title={tr("Fichiers référencés uniques", "Unique referenced files")} value={displayCount(data.distinctPosterFiles)} tone="reuse" />
</dl></section>
      </div>

      <div className="card statistics-overview">
        <div className="statistics-card-heading">
          <h2 className="card-title settings-label-info">{tr("Activité quotidienne", "Daily activity")}<InfoTooltip label={tr("Période UTC", "UTC period")}>{tr("Releases encore conservées, regroupées par jour de création UTC. Zéro signifie aucune release actuellement conservée pour ce jour ; l’historique des éléments supprimés n’est pas reconstitué. Les fenêtres couvrent 7/30/90 jours calendaires UTC.", "Retained releases grouped by UTC creation day. Zero means no currently retained releases for that day; deleted history is not reconstructed. Windows cover 7/30/90 UTC calendar days.")}</InfoTooltip></h2>
          <PeriodSelector value={days} onChange={handlePeriod} />
        </div>
        <ActivityChart data={lineData} days={days} />
      </div>

      {/* Storage + Arr Apps row */}
      <div className="card-row card-row-half statistics-resources">
        {/* Storage */}
        <div className="card statistics-group-card">
          <div className="card-title" style={{ marginBottom: 16 }}>{tr('Répartition stockage', 'Storage breakdown')}</div>
          {storageData.length > 0 ? (
            <DonutChart
              data={storageData.map(d => ({ ...d, label: d.label, value: d.value }))}
              valueFormatter={fmtBytes}
              size={160}
              thickness={32}
            />
          ) : (
            <div style={{ color: "var(--muted)", textAlign: "center", padding: 24 }}>{data.storage ? tr("Aucun espace comptabilisé", "No recorded usage") : tr("Mesure indisponible", "Measurement unavailable")}</div>
          )}
        </div>

        {/* Arr Apps */}
        <div className="card statistics-group-card">
          <div className="card-title settings-label-info" style={{ marginBottom: 16 }}>{tr("Applications", "Applications")}<InfoTooltip label={tr("Périmètre par application", "Per-application scope")}>{tr("Sonarr/Radarr : nombre d’éléments dans la bibliothèque synchronisée de chaque application. Applications de demandes : nombre retourné par la dernière synchronisation. Ce ne sont pas des comptes de matching Feedarr par instance.", "Sonarr/Radarr: items in each application’s synchronized library. Request applications: count returned by the last sync. These are not per-instance Feedarr matching counts.")}</InfoTooltip></div>
          {appStats.length > 0 ? (
            <>
              <div className="statistics-table-wrap"><table className="stats-table"><thead><tr><th>{tr("Application", "Application")}</th><th>{tr("Bibliothèque / demandes", "Library / requests")}</th><th>{tr("État", "Status")}</th><th>{tr("Dernière sync", "Last sync")}</th></tr></thead><tbody>{(data.arrApps || []).map(app => <tr key={app.id}><th scope="row"><span style={{ color: appStats.find(row => row.id === app.id)?.color }}>{app.name}</span></th><td title={appStats.find(row => row.id === app.id)?.metricLabel}>{displayCount(appStats.find(row => row.id === app.id)?.displayCount)}</td><td>{!app.enabled ? tr("Désactivée", "Disabled") : app.lastError ? tr("Erreur", "Error") : app.lastSyncAt ? "OK" : tr("Sans données", "No data")}{app.lastError && <InfoTooltip label={tr("Dernière erreur", "Last error")}>{app.lastError}</InfoTooltip>}</td><td>{app.lastSyncAt ? new Date(typeof app.lastSyncAt === "number" ? app.lastSyncAt * 1000 : app.lastSyncAt).toLocaleString(getActiveUiLanguage()) : "—"}</td></tr>)}</tbody></table></div>
            </>
          ) : (
            <div style={{ color: "var(--muted)", textAlign: "center", padding: 24 }}>{tr('Aucune application connectée', 'No connected applications')}</div>
          )}
        </div>
      </div>
    </>
  );
}

/* ─────────────────────── PANEL: Indexeurs ─────────────────────── */

function IndexersPanel({ refreshKey, summary }) {
  const [data, setData] = useState(null);
  const [error, setError] = useState("");
  // cursorState is a new object on every navigation/refresh → triggers fetch effect
  const [cursorState, setCursorState] = useState({ cursor: null, direction: "next" });
  const [paginationInfo, setPaginationInfo] = useState(null);

  // Reset to page 1 when user requests a full refresh
  useEffect(() => {
    setCursorState({ cursor: null, direction: "next" });
    setPaginationInfo(null);
  }, [refreshKey]);

  // Fetch whenever cursorState changes (includes initial mount and cursor navigation)
  useEffect(() => {
    let cancelled = false;
    (async () => {
      setError("");
      const { cursor, direction } = cursorState;
      const url = cursor
        ? `/api/system/stats/indexers?limit=50&cursor=${encodeURIComponent(cursor)}&direction=${direction}`
        : '/api/system/stats/indexers?limit=50';
      try {
        const result = await apiGet(url);
        if (!cancelled) { setData(result); setPaginationInfo(result?.pagination ?? null); }
      }
      catch (e) { if (!cancelled) setError(e?.message || "Erreur"); }
    })();
    return () => { cancelled = true; };
  }, [cursorState]);

  const stackedByIndexer = useMemo(() => {
    if (!data?.releasesByCategoryByIndexer) return [];
    const byIndexer = {};
    const sourceMap = new Map((data.indexerDetails || []).map(row => [row.id, row]));
    data.releasesByCategoryByIndexer.forEach(item => {
      const sourceKey = String(item.sourceId ?? item.sourceName);
      if (!byIndexer[sourceKey]) byIndexer[sourceKey] = { name: item.sourceName, source: sourceMap.get(item.sourceId) || { id: item.sourceId, name: item.sourceName }, categoriesMap: {}, total: 0 };
      const info = getCategoryInfoForStats(item.categoryId, item.unifiedCategory);
      const key = info.name;
      if (!byIndexer[sourceKey].categoriesMap[key]) byIndexer[sourceKey].categoriesMap[key] = {
        categoryId: item.categoryId,
        unifiedCategory: item.unifiedCategory,
        name: info.name,
        count: 0
      };
      byIndexer[sourceKey].categoriesMap[key].count += item.count;
      byIndexer[sourceKey].total += item.count;
    });
    return Object.values(byIndexer)
      .map(ix => ({ name: ix.name, source: ix.source, total: ix.total, categories: Object.values(ix.categoriesMap).sort((a, b) => (CATEGORY_ORDER.indexOf(a.name) === -1 ? 999 : CATEGORY_ORDER.indexOf(a.name)) - (CATEGORY_ORDER.indexOf(b.name) === -1 ? 999 : CATEGORY_ORDER.indexOf(b.name))) }))
      .sort((a, b) => b.total - a.total).slice(0, 8);
  }, [data?.releasesByCategoryByIndexer, data?.indexerDetails]);

  if (error) return <div className="card statistics-group-card" style={{ color: "red", fontWeight: 700 }}>Erreur: {error}</div>;
  if (!data) return <PanelLoading />;

  const indexerChartData = (data.indexerStatsBySource || []).map(src => ({ id: src.id, name: src.name, color: getSourceColor(src.id, src.color), releases: src.releaseCount, failed: src.lastStatus === "error" ? 1 : 0 }));
  const responseChartData = (data.indexerResponseMsBySource || []).filter(src => src.avgMs > 0).map(src => ({ id: src.id, name: src.name, color: getSourceColor(src.id, src.color || data.indexerDetails?.find(row => row.id === src.id)?.color), avgMs: src.avgMs }));

  // Pagination controls
  const isCursorMode = paginationInfo?.mode === "cursor";
  const hasPrev = isCursorMode && paginationInfo?.prevCursor != null;
  const hasNext = isCursorMode
    ? paginationInfo?.hasMore === true
    : (data?.releasesByCategoryByIndexer?.length ?? 0) >= 50;
  const showPagination = hasPrev || hasNext;

  // Build a base64url cursor token from the last offset-mode row to transition to cursor mode
  const buildNextCursorFromLastRow = () => {
    const rows = data?.releasesByCategoryByIndexer;
    if (!rows?.length) return null;
    const last = rows[rows.length - 1];
    try {
      const json = JSON.stringify({ sourceName: last.sourceName, count: last.count, sourceId: last.sourceId, unifiedCategory: last.unifiedCategory });
      const bytes = new TextEncoder().encode(json);
      const binary = Array.from(bytes, b => String.fromCharCode(b)).join('');
      return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    } catch { return null; }
  };

  const goNext = () => {
    if (isCursorMode) setCursorState({ cursor: paginationInfo.nextCursor, direction: "next" });
    else { const tok = buildNextCursorFromLastRow(); if (tok) setCursorState({ cursor: tok, direction: "next" }); }
  };
  const goPrev = () => { if (hasPrev) setCursorState({ cursor: paginationInfo.prevCursor, direction: "prev" }); };

  return (
    <>
      {/* Metric cards */}
      <div className="card statistics-group-card statistics-overview statistics-hero">
        <h2 className="card-title">{tr("Supervision des indexeurs", "Indexer supervision")}</h2>
        <dl className="statistics-metrics">
          <MetricCard title={tr("Indexeurs actifs", "Active indexers")} value={data.activeIndexers ?? summary?.activeIndexers ?? "—"} help={tr("Nombre de sources activées dans Feedarr, y compris les sources RSS directes ; ce n’est pas le nombre de serveurs Jackett/Prowlarr.", "Number of enabled Feedarr sources, including direct RSS sources; not the number of Jackett/Prowlarr servers.")} />
          <MetricCard title={tr("Requêtes totales", "Total queries")} value={formatNumber(data.queries)} />
          <MetricCard title={tr("Échecs requêtes", "Query failures")} value={data.failures ?? "—"} tone="error" />
          <MetricCard title={tr("Sync Jobs", "Sync jobs")} value={formatNumber(data.syncJobs)} />
          <MetricCard title={tr("Échecs sync", "Sync failures")} value={data.syncFailures ?? "—"} tone="error" />
          <MetricCard title={tr("Réussite des requêtes", "Query success rate")} value={successPercentage(data.queries, data.failures) == null ? "—" : `${successPercentage(data.queries, data.failures)}%`} tone="success" help={tr("(Requêtes − échecs) / requêtes, sur les compteurs cumulés persistés. Ce n’est pas un taux de réussite du matching.", "(Queries − failures) / queries using persisted cumulative counters. This is not matching success.")} />
        </dl>
      </div>

      <IndexerChartLayout sources={[...indexerChartData, ...responseChartData, ...stackedByIndexer.map(row => row.source || { name: row.name })]}>
      {/* Charts */}
      {(indexerChartData.length > 0 || responseChartData.length > 0) && (
        <div className="card-row card-row-half statistics-comparison-row">
          {indexerChartData.length > 0 && (
            <div className="card statistics-group-card">
              <div className="card-title" style={{ marginBottom: 12 }}>{tr('Releases par fournisseur', 'Releases by source')}</div>
              <RankedChart data={indexerChartData} valueKey="releases" />
            </div>
          )}
          {responseChartData.length > 0 && (
            <div className="card statistics-group-card">
              <div className="card-title settings-label-info" style={{ marginBottom: 12 }}>{tr("Durée moyenne des synchronisations", "Mean synchronization duration")}<InfoTooltip label={tr("Périmètre", "Scope")}>{tr("Événements sync conservés : durée totale, pas seulement le réseau. Absence de mesure non représentée.", "Retained sync events: full duration, not network time alone. Unmeasured sources are not plotted.")}</InfoTooltip></div>
              <RankedChart data={responseChartData} valueKey="avgMs" valueFormatter={(value) => `${Math.round(value)} ms`} />
            </div>
          )}
        </div>
      )}
      {stackedByIndexer.length > 0 && (
        <div className="card statistics-group-card">
          <div className="card-title" style={{ marginBottom: 8 }}>{tr('Catégories par indexeur', 'Categories by indexer')}</div>
          <StackedHorizontalBarChart data={stackedByIndexer} height={260} barGap={8} />
        </div>
      )}
      </IndexerChartLayout>
      {showPagination && (
        <div style={{ display: "flex", justifyContent: "flex-end", marginBottom: 20, paddingTop: 8 }}>
          <div className="period-selector">
            <button className="period-btn" disabled={!hasPrev} style={{ opacity: hasPrev ? 1 : 0.35 }} onClick={goPrev}>← Préc.</button>
            <button className="period-btn" disabled={!hasNext} style={{ opacity: hasNext ? 1 : 0.35 }} onClick={goNext}>Suiv. →</button>
          </div>
        </div>
      )}

      {/* Indexer detail table */}
      {data.indexerDetails?.length > 0 && (
        <div className="card statistics-group-card">
          <div className="card-title" style={{ marginBottom: 16 }}>{tr('Détail fournisseurs', 'Source details')}</div>
          <div className="statistics-table-wrap">
            <table className="stats-table">
              <thead>
                <tr>
                  <th>{tr("Nom", "Name")}</th>
                  <th>{tr("Actif", "Active")}</th>
                  <th>Releases</th>
                  <th className="settings-label-info">{tr("Durée de sync", "Sync duration")}<InfoTooltip label={tr("Durée moyenne", "Mean duration")}>{tr("Moyenne des durées complètes de synchronisation enregistrées dans les événements sync conservés. Ce n’est pas la latence réseau d’une requête.", "Mean full synchronization duration in retained sync events. This is not request network latency.")}</InfoTooltip></th><th>{tr("Dernier Sync", "Last sync")}</th>
                  <th>{tr("Statut", "Status")}</th>
                  <th>{tr("Derniers items", "Last items")}</th>
                </tr>
              </thead>
              <tbody>
                {data.indexerDetails.map(ix => (
                  <tr key={ix.id}>
                    <td><SourcePill source={ix} /></td>
                    <td>
                      <span style={{ display: "inline-block", width: 8, height: 8, borderRadius: "50%", backgroundColor: ix.enabled ? "#22c55e" : "#94a3b8" }} />
                    </td>
                    <td>{formatNumber(ix.releaseCount)}</td><td>{ix.syncElapsedMs == null ? "—" : `${ix.syncElapsedMs} ms`}</td>
                    <td style={{ fontSize: 12, color: "var(--muted)" }}>
                      {ix.lastSyncAtTs ? new Date(ix.lastSyncAtTs * 1000).toLocaleString(getActiveUiLanguage()) : "-"}
                    </td>
                    <td>
                      <span className={`status-badge status-badge--${!ix.enabled ? "unknown" : ix.lastStatus === "ok" ? "ok" : ix.lastStatus === "error" ? "error" : "unknown"}`}>
                        {!ix.enabled ? tr("Désactivé", "Disabled") : ix.lastStatus === "error" ? tr("Erreur", "Error") : ix.lastStatus === "ok" ? "OK" : tr("Sans données", "No data")}
                      </span>
                    </td>
                    <td>{ix.lastItemCount || 0}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </>
  );
}

/* ─────────────────────── PANEL: Providers ─────────────────────── */

function ProvidersPanel({ refreshKey, summary, overview }) {
  const [data, setData] = useState(null);
  const [externalProviders, setExternalProviders] = useState({ definitions: [], instances: [] });
  const [error, setError] = useState("");

  useEffect(() => {
    (async () => {
      setError("");
      try {
        const [statsData, providersData] = await Promise.all([
          apiGet('/api/system/stats/providers'),
          apiGet('/api/providers/external'),
        ]);
        setData(statsData || {});
        setExternalProviders({
          definitions: Array.isArray(providersData?.definitions) ? providersData.definitions : [],
          instances: Array.isArray(providersData?.instances) ? providersData.instances : [],
        });
      }
      catch (e) { setError(e?.message || "Erreur"); }
    })();
  }, [refreshKey]);

  if (error) return <div className="card statistics-group-card" style={{ color: "red", fontWeight: 700 }}>Erreur: {error}</div>;
  if (!data) return <PanelLoading />;

  const labels = {
    tmdb: 'TMDB',
    tvmaze: 'TVmaze',
    fanart: 'Fanart',
    igdb: 'IGDB',
    jikan: 'Jikan (MAL)',
    googlebooks: 'Google Books',
    theaudiodb: 'TheAudioDB',
    comicvine: 'Comic Vine',
  };

  const activeProviderKeys = (externalProviders?.instances || [])
    .filter((instance) => instance?.enabled !== false)
    .map((instance) => String(instance?.providerKey || "").toLowerCase())
    .filter(Boolean);

  const providerKeys = Array.from(new Set(activeProviderKeys)).sort((a, b) => a.localeCompare(b));

  const providerData = providerKeys.map(p => ({
    provider: labels[p] || p.toUpperCase(),
    calls: Number.isFinite(data?.[p]?.calls) ? data[p].calls : null,
    failures: Number.isFinite(data?.[p]?.failures) ? data[p].failures : null,
    avgMs: Number(data?.[p]?.avgMs || 0),
  }));
  // In cursor mode _matchingByProvider is a list [{providerKey, matchedCount}]; in offset mode it's a dict {key: count}
  const matchingByProvider = Array.isArray(data?._matchingByProvider)
    ? Object.fromEntries(data._matchingByProvider.map(x => [x.providerKey, x.matchedCount]))
    : (data?._matchingByProvider ?? {});
  const matchingData = providerKeys.map((key) => ({
    provider: labels[key] || key.toUpperCase(),
    matched: Number(matchingByProvider[key] || 0),
  }));
  const failureData = providerData.filter(p => p.calls > 0 && Number.isFinite(p.failures)).map(p => ({ provider: p.provider, rate: p.calls > 0 ? (p.failures / p.calls) : 0 }));

  const totalCalls = providerData.every(p => Number.isFinite(p.calls)) ? providerData.reduce((s, p) => s + p.calls, 0) : null;
  const totalFails = providerData.every(p => Number.isFinite(p.failures)) ? providerData.reduce((s, p) => s + p.failures, 0) : null;
  const rate = percentage(totalFails, totalCalls);
  const globalRate = rate == null ? "—" : `${rate}%`;

  return (
    <>
      <section className="card statistics-group-card statistics-overview statistics-hero">
        <h2 className="card-title settings-label-info">{tr("Qualité des métadonnées", "Metadata quality")}<InfoTooltip label={tr("Périmètre et preuves", "Scope and evidence")}>{tr("La couverture des posters concerne les indexeurs actifs. La provenance historique de la bibliothèque n’est pas déduite. Les identités manuelles explicites et la réutilisation locale sont mesurables, mais pas le nombre de matchs automatiques V2 ni leur précision. Les causes des posters manquants ne sont pas enregistrées de manière exhaustive.", "Poster coverage includes active indexers. Historical library provenance is not inferred. Explicit manual identities and local reuse are measurable, but V2 automatic match counts and accuracy are not. Missing-poster causes are not recorded exhaustively.")}</InfoTooltip></h2>
        <dl className="statistics-metrics">
          <MetricCard title={tr("Couverture posters", "Poster coverage")} value={percentage(overview?.releasesWithPoster, overview?.releasesCount) == null ? "—" : `${percentage(overview.releasesWithPoster, overview.releasesCount)}%`} tone="success" />
          <MetricCard title={tr("Posters manquants", "Missing posters")} value={displayCount(overview?.missingPosters)} tone="missing" />
          <MetricCard title={tr("Identités manuelles (entités)", "Manual identities (entities)")} value={displayCount(overview?.matchingEvidence?.manualEntities)} help={tr("Entités encore liées à des releases avec un fournisseur et un identifiant manuel explicites. État actuel, pas un historique des actions ni un compteur garanti V2.", "Entities still linked to releases with explicit manual provider and ID. Current state, not an action history or guaranteed V2-only counter.")} />
          <MetricCard title={tr("Réutilisation locale (releases)", "Local reuse (releases)")} value={displayCount(overview?.matchingEvidence?.localReuseReleases)} tone="reuse" help={tr("Releases possédant une preuve local_identity_reuse conservée. Ce compteur ne couvre pas toutes les formes de cache et de réutilisation.", "Releases with a retained local_identity_reuse record. This does not cover all caching and reuse mechanisms.")} />
        </dl>
      </section>
      <div className="card-row card-row-half statistics-comparison-row">
        <CoverageTable rows={overview?.coverageByCategory} />
      {/* Matching */}
      <div className="card statistics-group-card">
        <div className="card-title settings-label-info" style={{ marginBottom: 12 }}>{tr("Attributions historiques", "Historical attributions")}<InfoTooltip label={tr("Moteurs non distingués", "Engines not separated")}>{tr("Associations enregistrées, sans séparation fiable V1/V2. Ni une mesure de précision, ni un compteur des décisions automatiques V2.", "Stored associations without reliable V1/V2 separation. Neither accuracy nor a count of V2 automatic decisions.")}</InfoTooltip></div>
        <HorizontalBarChart data={matchingData} valueKey="matched" labelKey="provider" color="#f59e0b" height={220} barGap={12} stretchBars />
      </div>
      </div>
      {/* Metric cards */}
      <section className="card statistics-group-card statistics-provider-operations"><h2 className="card-title">{tr("Activité des fournisseurs", "Provider activity")}</h2>
        <dl className="statistics-metrics">
          <MetricCard title={tr("Appels, tous fournisseurs", "Calls, all providers")} value={summary?.totalCalls == null ? "—" : formatNumber(summary.totalCalls)} help={tr("Compteurs cumulés persistés, sans période ni séparation V1/V2. Les graphiques ci-dessous portent sur les fournisseurs actifs.", "Persisted cumulative counters, without a time window or V1/V2 split. Charts below cover active providers.")} />
          <MetricCard title={tr("Échecs, tous fournisseurs", "Failures, all providers")} value={summary?.totalFailures ?? "—"} />
          <MetricCard title={tr("Appels, fournisseurs actifs", "Calls, active providers")} value={formatNumber(totalCalls)} />
          <MetricCard title={tr("Échecs, fournisseurs actifs", "Failures, active providers")} value={formatNumber(totalFails)} tone="error" />
          <MetricCard title={tr("Taux d’échec, fournisseurs actifs", "Failure rate, active providers")} value={globalRate} tone="error" />
        </dl>


      {/* Charts row */}
      <div className="statistics-provider-charts">
        <div className="statistics-chart-section">
          <div className="card-title" style={{ marginBottom: 12 }}>{tr('Appels API', 'API calls')}</div>
          <HorizontalBarChart data={providerData.filter(row => Number.isFinite(row.calls))} valueKey="calls" labelKey="provider" color="#5cb3ff" height={160} barGap={8} stretchBars />
        </div>
        <div className="statistics-chart-section">
          <div className="card-title" style={{ marginBottom: 12 }}>{tr("Taux d'échec", 'Failure rate')}</div>
          <FailureBarChart data={failureData} valueKey="rate" labelKey="provider" height={160} barGap={8} />
        </div>
        <div className="statistics-chart-section">
          <div className="card-title" style={{ marginBottom: 12 }}>{tr('Temps de réponse moyen', 'Average response time')}</div>
          <HorizontalBarChart data={providerData.filter(row => row.avgMs > 0)} valueKey="avgMs" labelKey="provider" color="#22c55e" height={160} barGap={8} stretchBars />
        </div>
      </div>

      </section>

      <section className="card statistics-group-card statistics-overview">
        <h2 className="card-title settings-label-info">{tr("Fournisseurs de métadonnées", "Metadata providers")}<InfoTooltip label={tr("Statistiques historiques", "Historical statistics")}>{tr("Cumuls persistés, moteurs V1/V2 non distingués. La latence fournie est une estimation historique (durée cumulée / tous les appels), pouvant inclure des appels non chronométrés. — indique une absence de mesure exploitable. Les limitations proviennent de l’état déjà en cache, sans test réseau.", "Persisted totals without V1/V2 separation. Latency is a historical estimate (accumulated duration / all calls), potentially including untimed calls. — means no usable measurement. Limits use cached availability without network probes.")}</InfoTooltip></h2>
        <div className="statistics-table-wrap"><table className="stats-table"><thead><tr>{[tr("Fournisseur", "Provider"), tr("Appels", "Calls"), tr("Échecs", "Failures"), tr("Taux d’échec", "Failure rate"), tr("Latence estimée", "Estimated latency"), tr("État / limites", "Status / limits")].map(label => <th key={label}>{label}</th>)}</tr></thead><tbody>
          {providerRows(data, externalProviders).map(row => <tr key={row.key}><th scope="row">{row.name}</th><td>{displayCount(row.calls)}</td><td>{displayCount(row.failures)}</td><td>{row.rate == null ? "—" : `${row.rate}%`}</td><td>{row.latency == null ? "—" : `${row.latency} ms`}</td><td>{row.enabled === false ? tr("Désactivé", "Disabled") : (row.availability ? tr(row.availability.fr, row.availability.en) : null) || (row.enabled ? tr("Actif", "Enabled") : tr("Non configuré", "Not configured"))}{row.key === "omdb" && <><br /><OmdbQuotaStatus quota={row.omdbQuota} /></>}</td></tr>)}
        </tbody></table></div>
      </section>


    </>
  );
}

/* ─────────────────────── PANEL: Releases ─────────────────────── */

function ReleasesPanel({ refreshKey }) {
  const [data, setData] = useState(null);
  const [error, setError] = useState("");

  useEffect(() => {
    (async () => {
      setError("");
      try { setData(await apiGet('/api/system/stats/releases')); }
      catch (e) { setError(e?.message || "Erreur"); }
    })();
  }, [refreshKey]);

  if (error) return <div className="card statistics-group-card" style={{ color: "red", fontWeight: 700 }}>Erreur: {error}</div>;
  if (!data) return <PanelLoading />;

  const donutData = (data.releasesByCategory || [])
    .slice()
    .sort((a, b) => (b.count || 0) - (a.count || 0))
    .map((category) => {
      const rawKey = category.key || category.categoryKey || "";
      const canonicalKey = normalizeCategoryGroupKey(rawKey);
      const tokenKey = canonicalKey
        ? STATS_TOKEN_BY_CANONICAL_CATEGORY[canonicalKey] || "stats-unknown"
        : "stats-unknown";
      return {
        key: canonicalKey || String(rawKey || "").toLowerCase(),
        label: canonicalKey
          ? CATEGORY_GROUP_LABELS[canonicalKey] || category.label || canonicalKey
          : category.label || category.key || "Autre",
        value: category.count || 0,
        color: getCategoryColor(tokenKey),
      };
    });

  const categorizedTotal = donutData.reduce((total, row) => total + row.value, 0);
  if (Number.isFinite(data.releasesCount) && data.releasesCount > categorizedTotal)
    donutData.push({ key: "__unlisted", label: tr("Autres / non classées", "Other / unclassified"), value: data.releasesCount - categorizedTotal, color: getCategoryColor("stats-unknown") });

  const sizeData = (data.sizeDistribution || []);
  const seedData = (data.seedersDistribution || []);

  return (
    <>
      {/* Metric cards */}
      <div className="card statistics-group-card statistics-overview statistics-hero">
        <h2 className="card-title">{tr("État de la bibliothèque", "Library overview")}</h2>
        <dl className="statistics-metrics">
          <MetricCard title={tr("Couverture posters", "Poster coverage")} tone="success" value={percentage(data.withPoster, data.releasesCount) == null ? "—" : `${percentage(data.withPoster, data.releasesCount)}%`} help={tr("Part des releases des indexeurs actifs disposant d’un poster, directement ou via leur entité média. Ce taux ne mesure pas la fiabilité de l’identification.", "Share of releases from active indexers with a poster, directly or through their media entity. This does not measure identification accuracy.")} />
          <MetricCard title={tr("Total Releases", "Total releases")} value={formatNumber(data.releasesCount)} />
          <MetricCard title={tr("Avec Poster", "With poster")} value={formatNumber(data.withPoster)} tone="success" />
          <MetricCard title={tr("Sans Poster", "Without poster")} value={formatNumber(data.missingPoster)} tone="missing" />
        </dl>
        <CoverageProgress value={percentage(data.withPoster, data.releasesCount)} />
      </div>

      {/* Donut + distributions */}
      <div className="statistics-release-charts">
        <div className="card statistics-group-card">
          <div className="card-title" style={{ marginBottom: 16 }}>{tr('Top Catégories', 'Categories')}</div>
          <DonutChart data={donutData} size={190} thickness={36} />
          <div className="statistics-category-links">{donutData.map(category => category.key === "__unlisted" ? <CategoryBubble key={category.key} unifiedKey="unknown" label={category.label} /> : <a key={category.key} href={`${import.meta.env.BASE_URL}library?categoryId=${encodeURIComponent(category.key)}`}><CategoryBubble unifiedKey={category.key} label={category.label} /></a>)}</div>
        </div>
        <div className="card statistics-group-card">
          <div className="card-title" style={{ marginBottom: 12 }}>{tr('Distribution par taille', 'Size distribution')}</div>
          <HorizontalBarChart data={sizeData.map(d => ({ label: d.range, value: d.count }))} valueKey="value" labelKey="label" color="#8b5cf6" height={160} barGap={8} stretchBars />
        </div>


      {/* Seeders distribution */}
      <div className="card statistics-group-card">
        <div className="card-title" style={{ marginBottom: 12 }}>{tr('Distribution Seeders', 'Seeder distribution')}</div>
        <HorizontalBarChart data={seedData.map(d => ({ label: d.range, value: d.count }))} valueKey="value" labelKey="label" color="#22c55e" height={160} barGap={12} stretchBars />
      </div>

      </div>

      {/* Top grabbed */}
      {data.topGrabbed?.length > 0 && (
        <div className="card statistics-group-card">
          <div className="card-title" style={{ marginBottom: 16 }}>{tr('Top Releases (Grabs)', 'Top releases (grabs)')}</div>
          <div className="statistics-table-wrap">
            <table className="stats-table">
              <thead>
                <tr>
                  <th style={{ width: "45%" }}>{tr("Titre", "Title")}</th>
                  <th>{tr("Source", "Source")}</th><th>{tr("Catégorie", "Category")}</th>
                  <th>Grabs</th>
                  <th>Seeders</th>
                  <th>{tr("Taille", "Size")}</th>
                </tr>
              </thead>
              <tbody>
                {data.topGrabbed.map((r, i) => {
                  const categoryKey = normalizeCategoryGroupKey(r.categoryKey) || String(r.categoryKey || "").toLowerCase();
                  const categoryLabel = categoryKey
                    ? CATEGORY_GROUP_LABELS[categoryKey] || r.categoryLabel || r.categoryKey || "Autre"
                    : r.categoryLabel || r.categoryKey || "Autre";
                  return (
                    <tr key={i}>
                      <td style={{ maxWidth: 300, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }} title={r.title}>{r.title}</td>
                      <td>{r.sourceId ? <SourcePill source={{ id: r.sourceId, name: r.sourceName, color: r.sourceColor }} /> : "—"}</td><td><CategoryBubble unifiedKey={categoryKey} label={categoryLabel} /></td>
                      <td style={{ fontWeight: 700, color: "var(--accent)" }}>{r.grabs}</td>
                      <td>{r.seedersKnown === false ? "—" : r.seeders}</td>
                      <td>{r.sizeKnown === false ? "—" : r.sizeBytes === 0 ? "0 B" : fmtBytes(r.sizeBytes)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </>
  );
}

/* ─────────────────────── MAIN COMPONENT ─────────────────────── */

export default function SystemStatistics({ refreshKey = 0 }) {
  const [activeTab, setActiveTab] = useState('general');
  const [panels, setPanels] = useState({ general: refreshKey, feedarr: refreshKey });
  useEffect(() => {
    setPanels(current => current[activeTab] === refreshKey && current.feedarr === refreshKey ? current : { ...current, feedarr: refreshKey, [activeTab]: refreshKey });
  }, [activeTab, refreshKey]);
  const [summary, setSummary] = useState(null);
  const [overview, setOverview] = useState(null);
  const [error, setError] = useState("");

  useEffect(() => {
    (async () => {
      setError("");
      try { setSummary(await apiGet('/api/system/stats/summary')); }
      catch (e) { setError(e?.message || "Erreur chargement statistiques"); }
    })();
  }, [refreshKey]);


  return (
    <section className="system-section">
      <SectionNavigation id="system-statistics" label={tr("Sections statistiques", "Statistics sections")} value={activeTab} onChange={setActiveTab}
        sections={[{ id: "general", label: tr("Général", "General") }, { id: "feedarr", label: tr("Posters", "Posters") }, { id: "indexers", label: tr("Indexeurs", "Indexers") }, { id: "providers", label: tr("Métadonnées", "Metadata") }, { id: "releases", label: "Releases" }]} />
      {error && <div className="errorbox" role="alert">{error}</div>}
      {[
        ["general", GeneralPanel], ["feedarr", FeedarrPanel], ["indexers", IndexersPanel], ["providers", ProvidersPanel], ["releases", ReleasesPanel],
      ].map(([id, Panel]) => <div key={id} className={`section-navigation-panel statistics-panel statistics-panel--${id}`} role="tabpanel" id={`system-statistics-panel-${id}`} aria-labelledby={`system-statistics-tab-${id}`} hidden={activeTab !== id} tabIndex={0}>
        {Object.hasOwn(panels, id) && React.createElement(Panel, { refreshKey: panels[id], summary, overview, onOverview: setOverview })}
      </div>)}
    </section>
  );
}
