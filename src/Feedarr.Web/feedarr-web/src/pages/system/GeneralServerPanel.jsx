import React, { useEffect, useState } from "react";
import { apiGet } from "../../api/client.js";
import InfoTooltip from "../../ui/InfoTooltip.jsx";
import { tr } from "../../app/uiText.js";
import { getActiveUiLanguage } from "../../app/locale.js";
import { fmtBytes } from "./systemUtils.js";

const bytes = value => Number.isFinite(value) ? value === 0 ? "0 B" : fmtBytes(value) : "—";
const cpu = value => Number.isFinite(value) ? `${value.toFixed(1)} %` : "—";
const stamp = value => value ? new Date(typeof value === "number" ? value * 1000 : value).toLocaleString(getActiveUiLanguage()) : "—";

function Metric({ title, value, tone }) {
  return <div data-tone={tone}><dt>{title}</dt><dd>{value}</dd></div>;
}

// Real time positions and explicit gaps: never interpolate over absent samples.
export function ServerHistoryChart({ rows, field, days, bucketSeconds, format = bytes, color = "var(--accent)", end = Date.now() / 1000 }) {
  const start = end - days * 86400;
  const points = rows.filter(row => Number.isFinite(row[field]) && row.lastSampleAt >= start && row.firstSampleAt <= end);
  const max = Math.max(1, ...points.map(row => row[field]));
  const groups = [];
  for (const row of points) {
    const point = { x: Math.max(0, Math.min(1000, ((row.lastSampleAt - start) / (end - start)) * 1000)), y: 120 - row[field] / max * 110, row };
    const last = groups.at(-1);
    if (last && row.timestamp - last.at(-1).row.timestamp <= bucketSeconds) last.push(point);
    else groups.push([point]);
  }
  const label = ts => new Date(ts * 1000).toLocaleDateString(getActiveUiLanguage(), { day: "2-digit", month: "2-digit", timeZone: "UTC" });
  return <div className="statistics-server-history">
    {points.length ? <>
      <div className="statistics-server-scale"><span>{format(max)}</span><span>0</span></div>
      <svg className="statistics-server-plot" viewBox="0 0 1000 130" preserveAspectRatio="none" role="img" aria-label={tr("Évolution temporelle, moyennes par intervalle", "Time series, interval averages")}>
        {[10, 65, 120].map(y => <line key={y} x1="0" x2="1000" y1={y} y2={y} stroke="var(--panel-border)" vectorEffect="non-scaling-stroke" />)}
        {groups.map((group, i) => <polyline key={i} points={group.map(p => `${p.x},${p.y}`).join(" ")} stroke={color} strokeWidth="2" fill="none" vectorEffect="non-scaling-stroke" />)}
        {points.map((row, i) => <svg key={i} x={Math.max(0, Math.min(992, ((row.lastSampleAt - start) / (end - start)) * 1000 - 4))} y={116 - row[field] / max * 110} width="8" height="8" viewBox="0 0 8 8" preserveAspectRatio="xMidYMid meet"><circle cx="4" cy="4" r="3" fill={color}><title>{`${stamp(row.lastSampleAt)} · ${format(row[field])}`}</title></circle></svg>)}
      </svg>
      <div className="statistics-server-dates"><span>{label(start)}</span><span>{label(start + (end - start) / 2)}</span><span>{label(end)} UTC</span></div>
    </> : <div className="statistics-server-empty">{tr("Historique en cours de constitution", "History is being collected")}</div>}
  </div>;
}

export default function GeneralServerPanel({ refreshKey, children }) {
  const [days, setDays] = useState(30);
  const [data, setData] = useState(null);
  const [maintenance, setMaintenance] = useState(null);
  const [error, setError] = useState("");
  const [maintenanceError, setMaintenanceError] = useState(false);
  useEffect(() => {
    let cancelled = false;
    setError("");
    setData(null);
    apiGet(`/api/system/stats/server?days=${days}`).then(value => { if (!cancelled) setData(value); }).catch(e => { if (!cancelled) setError(e.message); });
    return () => { cancelled = true; };
  }, [days, refreshKey]);
  useEffect(() => {
    let cancelled = false;
    setMaintenanceError(false);
    apiGet('/api/maintenance/history-maintenance').then(value => { if (!cancelled) setMaintenance(value); }).catch(() => { if (!cancelled) setMaintenanceError(true); });
    return () => { cancelled = true; };
  }, [refreshKey]);
  const process = data?.current?.find(row => row.kind === "process");
  const storage = data?.current?.find(row => row.kind === "storage");
  const processRows = (data?.history || []).filter(row => row.kind === "process");
  const storageRows = (data?.history || []).filter(row => row.kind === "storage");
  const report = maintenance?.lastReport;
  const chart = (rows, field, format, color) => <ServerHistoryChart rows={rows} field={field} format={format} color={color} days={days} bucketSeconds={data?.bucketSeconds || 3600} />;
  return <>
    {children}
    <div className="statistics-card-heading statistics-server-heading">
      <h2 className="card-title settings-label-info">{tr("Supervision Feedarr", "Feedarr monitoring")}<InfoTooltip label={tr("Collecte et périmètre", "Collection and scope")}>{tr("CPU et mémoire : processus Feedarr uniquement, mesures toutes les 5 minutes. CPU : 100 % correspond à un cœur, pas au quota du conteneur. Stockage : volume contenant les données, toutes les heures. Historique conservé 90 jours ; moyennes horaires / 3 heures / 6 heures selon la période. Aucun historique antérieur reconstitué, aucune mesure absente transformée en zéro. Les interruptions restent des trous dans les courbes.", "CPU and memory: Feedarr process only, sampled every 5 minutes. CPU: 100% is one core, not the container quota. Storage: volume containing the data, sampled hourly. History retained for 90 days; hourly / 3-hour / 6-hour averages depending on the period. No reconstructed past history or missing values converted to zero. Interruptions remain gaps in the curves.")}</InfoTooltip></h2>
      <div className="period-selector">{[7, 30, 90].map(value => <button key={value} className={`period-btn${days === value ? " period-btn--active" : ""}`} aria-pressed={days === value} onClick={() => setDays(value)}>{value}{tr("j", "d")}</button>)}</div>
    </div>
    {error && <div className="errorbox" role="alert">{error}</div>}
    {!data && !error && <p className="muted" role="status">{tr("Chargement des mesures…", "Loading measurements…")}</p>}
    <section className="card statistics-group-card statistics-overview statistics-hero">
      <h2 className="card-title settings-label-info">SQLite<InfoTooltip label={tr("Fichiers et pages", "Files and pages")}>{tr("Taille du fichier principal et du journal WAL, sans checkpoint ni VACUUM. Espace réutilisable = pages libres × taille de page, déjà inclus dans SQLite ; il ne s’ajoute pas à l’espace disque disponible. Mesures horaires.", "Main file and WAL journal sizes, without checkpoint or VACUUM. Reusable space = free pages × page size, already included in SQLite; it is not additional available disk space. Hourly samples.")}</InfoTooltip></h2>
      <dl className="statistics-metrics"><Metric title={tr("Fichier principal", "Main file")} value={bytes(storage?.databaseBytes)} /><Metric title="WAL" value={bytes(storage?.walBytes)} /><Metric title={tr("Espace réutilisable", "Reusable space")} value={bytes(storage?.reusableBytes)} /><Metric title={tr("Pages libres", "Free pages")} value={storage?.freePages ?? "—"} /></dl>
      {chart(storageRows, "databaseBytes")}
      <p className="statistics-server-note">{tr("Dernière mesure", "Last sample")} : {stamp(storage?.sampledAt)}</p>
    </section>
    <div className="card-row card-row-half statistics-comparison-row">
      <section className="card statistics-group-card statistics-overview statistics-hero">
        <h2 className="card-title">{tr("Processus Feedarr · CPU", "Feedarr process · CPU")}</h2>
        <dl className="statistics-metrics"><Metric title={tr("CPU moyen depuis le relevé précédent", "Average CPU since previous sample")} value={cpu(process?.cpuPercent)} /></dl>
        {chart(processRows, "cpuPercent", cpu)}
        <p className="statistics-server-note">{tr("Première mesure CPU après deux relevés. 100 % = un cœur.", "First CPU measurement after two samples. 100% = one core.")}</p>
      </section>
      <section className="card statistics-group-card statistics-overview statistics-hero">
        <h2 className="card-title settings-label-info">{tr("Processus Feedarr · Mémoire", "Feedarr process · Memory")}<InfoTooltip label={tr("Mémoire résidente", "Resident memory")}>{tr("Working set / RSS du processus, incluant la mémoire gérée et native. Ce n’est ni la mémoire du conteneur entier, ni sa limite.", "Process working set / RSS, including managed and native memory. This is neither total container memory nor its limit.")}</InfoTooltip></h2>
        <dl className="statistics-metrics"><Metric title={tr("Mémoire résidente", "Resident memory")} value={bytes(process?.memoryBytes)} /></dl>
        {chart(processRows, "memoryBytes")}
        <p className="statistics-server-note">{tr("Dernière mesure", "Last sample")} : {stamp(process?.sampledAt)}</p>
      </section>
    </div>
    <section className="card statistics-group-card statistics-overview">
      <h2 className="card-title settings-label-info">{tr("Volume de données et posters", "Data volume and posters")}<InfoTooltip label={tr("Stockage observé", "Observed storage")}>{tr("Espace disponible sur le volume qui contient les données Feedarr, vu depuis le processus (pas le disque hôte complet ni un quota Docker). Posters : tailles logiques du dernier cache de stockage existant, repris uniquement s’il date de moins d’une heure. Aucun parcours de fichiers supplémentaire ; les mesures indisponibles restent absentes.", "Available space on the volume containing Feedarr data as seen by the process (not the entire host disk or a Docker quota). Posters: logical sizes from the existing storage cache, reused only when less than one hour old. No additional file traversal; unavailable observations remain missing.")}</InfoTooltip></h2>
      <dl className="statistics-metrics"><Metric title={tr("Espace disque disponible", "Available disk space")} value={bytes(storage?.diskFreeBytes)} /><Metric title={tr("Stockage posters observé", "Observed poster storage")} value={bytes(storage?.postersBytes)} /></dl>
      <div className="statistics-server-storage-charts"><div><h3>{tr("Espace disponible", "Available space")}</h3>{chart(storageRows, "diskFreeBytes")}</div><div><h3>{tr("Évolution des posters", "Poster storage history")}</h3>{chart(storageRows, "postersBytes", bytes, "var(--stats-green)")}</div></div>
      <p className="statistics-server-note">{tr("Observation du cache posters", "Poster cache observation")} : {stamp(storage?.postersMeasuredAt)}</p>
    </section>
    <section className="card statistics-group-card statistics-overview">
      <h2 className="card-title settings-label-info">{tr("Maintenance automatique", "Automatic maintenance")}<InfoTooltip label={tr("Fenêtre bornée", "Bounded window")}>{tr("État du service de maintenance existant. Les erreurs concernent le nettoyage du dernier rapport ; une interruption ou un report est indiqué séparément. Le mode des stores dérivés reste distinct de la purge d’historique.", "Status of the existing maintenance service. Errors refer to cleanup in the last report; interruption or deferral is shown separately. Derived-store mode remains distinct from history purge.")}</InfoTooltip></h2>
      {maintenanceError ? <p className="muted" role="status">{tr("État de maintenance indisponible", "Maintenance status unavailable")}</p> : <>
        <dl className="statistics-metrics statistics-maintenance-metrics"><Metric title={tr("Purge historique", "History purge")} value={!maintenance ? "—" : maintenance.automaticHistoryPurgeEnabled ? tr("Active", "Active") : tr("Simulation", "Dry run")} /><Metric title={tr("Stores dérivés", "Derived stores")} value={!maintenance ? "—" : maintenance.automaticHistoryPurgeEnabled && maintenance.automaticDerivedStoreEvictionEnabled ? tr("Actifs", "Active") : tr("Simulation", "Dry run")} /><Metric title={tr("Erreurs de nettoyage", "Cleanup errors")} value={report?.cleanup?.errors ?? "—"} tone="error" /></dl>
        <dl className="statistics-server-details"><dt>{tr("Dernier passage", "Last run")}</dt><dd>{stamp(report?.startedAt)}</dd><dt>{tr("Prochaine exécution", "Next run")}</dt><dd>{stamp(maintenance?.nextRunAt)}</dd><dt>{tr("Durée", "Duration")}</dt><dd>{Number.isFinite(report?.durationMs) ? `${Math.round(report.durationMs)} ms` : "—"}</dd><dt>{tr("Résultat", "Result")}</dt><dd>{!report ? "—" : report.deferredReason || (report.interrupted ? tr("Interrompu", "Interrupted") : report.completedAt ? tr("Terminé", "Completed") : tr("En cours / incomplet", "Running / incomplete"))}</dd></dl>
      </>}
    </section>
  </>;
}
