import React, { useEffect } from "react";
import SystemUpdates from "./system/SystemUpdates.jsx";
import { useLocation } from "react-router-dom";
import { useSubbarSetter } from "../layout/useSubbar.js";
import SubAction from "../ui/SubAction.jsx";
import Loader from "../ui/Loader.jsx";
import InfoTooltip from "../ui/InfoTooltip.jsx";
import { useBadgeDisplaySettings } from "../badges/useBadgeStore.js";
import useSystemController from "./system/useSystemController.js";
import { fmtBytes, fmtMs, fmtTs } from "./system/systemUtils.js";

export default function System() {
  const setContent = useSubbarSetter();
  const location = useLocation();
  const section = location.pathname.split("/")[2] || "storage";
  const {
    systemTitle,
    showStorage,
    showProviders,
    showUpdates,
    loading,
    err,
    status,
    metadataProviderRows,
    missingPosterCount,
    storageInfo,
    load,
    matchingPercent,
    matchingColor,
    updates,
  } = useSystemController(section);
  const { badgeUpdateAvailable } = useBadgeDisplaySettings(showUpdates);
  useEffect(() => {
    setContent(
      <>
        <SubAction icon="refresh" label="Rafraîchir" onClick={load} />
        {showUpdates ? (
          <SubAction
            icon={updates?.updatesChecking ? "progress_activity" : "sync"}
            label="Mise à jour"
            onClick={() => updates?.checkForUpdates?.(true)}
            disabled={updates?.updatesChecking}
            className={[
              "subaction--system-verify",
              updates?.updatesChecking ? "is-loading" : "",
            ].filter(Boolean).join(" ")}
            badge={badgeUpdateAvailable && updates?.hasUnseenUpdate ? 1 : null}
            badgeTone="error"
          />
        ) : null}
      </>
    );
    return () => setContent(null);
  }, [badgeUpdateAvailable, setContent, load, showUpdates, updates]);

  return (
    <div className="page page--system">
      <div className="pagehead">
        <div>
          <h1>{systemTitle}</h1>
          <div className="muted">Configuration de l'application</div>
        </div>
      </div>
      <div className="pagehead__divider" />


      {loading && <Loader label="Chargement du statut système…" />}

      {!loading && err && (
        <div className="errorbox">
          <div className="errorbox__title">Attention</div>
          <div className="muted">{err}</div>
        </div>
      )}

      {!loading && (
        <div className="settings-grid">
          {showStorage && (
            <>
              <div className="card-row card-row-third" style={{ gridColumn: "1 / -1", marginBottom: 20 }}>
                <div className="card card-third">
                  <div className="card-title">Base de données</div>
                  <div className="card-value">{fmtBytes(storageInfo.usage?.databaseBytes || 0)}</div>
                </div>
                <div className="card card-third">
                  <div className="card-title">Posters</div>
                  <div className="card-value">{fmtBytes(storageInfo.usage?.postersBytes || 0)}</div>
                  <div className="muted">{storageInfo.usage?.postersCount || 0} fichiers</div>
                </div>
                <div className="card card-third">
                  <div className="card-title">Sauvegardes</div>
                  <div className="card-value">{fmtBytes(storageInfo.usage?.backupsBytes || 0)}</div>
                  <div className="muted">{storageInfo.usage?.backupsCount || 0} fichiers</div>
                </div>
              </div>

              <div className="settings-card settings-card--full" id="storage-volumes">
                <div className="settings-card__title">Espace disque</div>
                <div className="storage-table stats-table">
                  <div className="thead">
                    <div className="th">Emplacement</div>
                    <div className="th th-right">Espace libre</div>
                    <div className="th th-right">Espace total</div>
                    <div className="th th-progress">Utilisation</div>
                  </div>
                  {(storageInfo.volumes || []).length === 0 ? (
                    <div className="trow">
                      <div className="td td-path"><span className="muted">Aucun volume détecté</span></div>
                      <div className="td td-right">-</div>
                      <div className="td td-right">-</div>
                      <div className="td td-progress">-</div>
                    </div>
                  ) : (
                    (storageInfo.volumes || []).map((vol) => {
                      const usedPercent = vol.totalBytes > 0
                        ? Math.round(((vol.totalBytes - vol.freeBytes) / vol.totalBytes) * 100)
                        : 0;
                      const isWarning = usedPercent >= 80;
                      const isCritical = usedPercent >= 95;
                      return (
                        <div className="trow" key={vol.path}>
                          <div className="td td-path">{vol.path}</div>
                          <div className="td td-right">{fmtBytes(vol.freeBytes)}</div>
                          <div className="td td-right">{fmtBytes(vol.totalBytes)}</div>
                          <div className="td td-progress">
                            <div className={`storage-bar${isWarning ? " storage-bar--warn" : ""}${isCritical ? " storage-bar--critical" : ""}`}>
                              <div
                                className="storage-bar__fill"
                                style={{ width: `${usedPercent}%` }}
                              />
                            </div>
                            <span className="storage-usage">{usedPercent}%</span>
                          </div>
                        </div>
                      );
                    })
                  )}
                </div>
              </div>
            </>
          )}

          {showProviders && (
            <>
              <div className="card-row card-row-third" style={{ gridColumn: "1 / -1" }}>
                <div className="card card-third">
                  <div className="card-title">Dernier sync</div>
                  <div className="card-value">{fmtTs(status?.lastSyncAtTs)}</div>
                </div>
                <div className="card card-third">
                  <div className="card-title settings-label-info">Couverture posters<InfoTooltip label="Couverture posters">Proportion de releases avec poster parmi celles des indexeurs actifs.</InfoTooltip></div>
                  <div className="card-value" style={{ color: matchingColor }}>
                    {matchingPercent == null ? "—" : `${matchingPercent}%`}
                  </div>
                  <div className="muted">Posters</div>
                </div>
                <div className="card card-third">
                  <div className="card-title">Posters manquants</div>
                  <div className="card-value">{missingPosterCount ?? "—"}</div>
                </div>
              </div>
              <div className="settings-card settings-card--full">
                <div className="settings-card__title">Métadonnées</div>
                <div className="indexer-list">
                  {metadataProviderRows.length === 0 ? (
                    <div className="indexer-card">
                      <div className="indexer-row indexer-row--settings indexer-row--providers">
                        <span className="indexer-title muted">Aucun provider metadata configuré</span>
                      </div>
                    </div>
                  ) : metadataProviderRows.map((provider) => (
                    <div className="indexer-card" key={provider.instanceId}>
                      <div className="indexer-row indexer-row--settings indexer-row--providers">
                        <span className="indexer-title">{provider.label}</span>
                        <div className="provider-badges provider-badges--left">
                          <span className={`settings-badge settings-badge--lg settings-badge--fixed ${provider.apiStatusClass}`}>
                            Clé API {provider.apiStatus}
                          </span>
                          <span className="settings-badge settings-badge--lg settings-badge--fixed">
                            Réponse {fmtMs(provider.avgMs)}
                          </span>
                        </div>
                        <div className="provider-badges provider-badges--right">
                          <span className="settings-badge settings-badge--lg settings-badge--fixed">Appels {provider.calls}</span>
                          <span className="settings-badge settings-badge--lg settings-badge--fixed">Échecs {provider.failures}</span>
                        </div>
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            </>
          )}

          {showUpdates && (
            <SystemUpdates
              status={status}
              loading={updates?.updatesLoading || updates?.updatesChecking}
              error={updates?.updatesError}
              updatesEnabled={updates?.updatesEnabled}
              currentVersion={updates?.currentVersion}
              isUpdateAvailable={updates?.isUpdateAvailable}
              channel={updates?.channel}
              latestVersion={updates?.latestVersion}
              latestPublishedAt={updates?.latestPublishedAt}
              checkedAt={updates?.checkedAt}
              changelogChannel={updates?.changelogChannel}
              releases={updates?.releases}
              checkIntervalHours={updates?.checkIntervalHours}
            />
          )}

        </div>
      )}
    </div>
  );
}
