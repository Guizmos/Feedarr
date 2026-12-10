import InfoTooltip from "../../ui/InfoTooltip.jsx";
import { tr } from "../../app/uiText.js";
import React from "react";
import Modal from "../../ui/Modal.jsx";
import usePolling from "../../hooks/usePolling.js";
import ExternalProviderInstancesSection from "./ExternalProviderInstancesSection.jsx";

export default function SettingsProviders({
  controller,
  posterModalOpen,
  closePosterModal,
}) {
  const {
    posterCount,
    missingPosterCount,
    releasesCount,
    loadPosterCounts,
    retroActive,
    retroLoading,
    retroStopLoading,
    retroPercent,
    retroDone,
    retroTotal,
    handleRetroFetch,
    handleRetroFetchStop,
  } = controller;

  usePolling(() => void loadPosterCounts(), 4000, posterModalOpen);

  return (
    <>
      <div id="externals">
        <ExternalProviderInstancesSection controller={controller} />
      </div>

      <Modal
        open={posterModalOpen}
        title="Posters"
        onClose={closePosterModal}
        width={520}
      >
        <div style={{ padding: 12 }}>
          <div className="indexer-list">
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <span className="indexer-title">Posters locaux</span>
                <div className="indexer-actions">
                  <span className="indexer-status">{posterCount}</span>
                </div>
              </div>
            </div>
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <span className="indexer-title">Releases totales</span>
                <div className="indexer-actions">
                  <span className="indexer-status">{releasesCount}</span>
                </div>
              </div>
            </div>
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <span className="settings-label-info"><span className="indexer-title">Posters manquants</span><InfoTooltip label={tr("Posters manquants", "Missing posters")}>{tr("Retro Fetch recherche les posters manquants via les fournisseurs de métadonnées configurés.", "Retro Fetch searches for missing posters using the configured metadata providers.")}</InfoTooltip></span>
                <div className="indexer-actions">
                  <span className="indexer-status">{Math.max(0, missingPosterCount || 0)}</span>
                </div>
              </div>
            </div>
            <div className="indexer-card">
              <div className="indexer-row indexer-row--settings">
                <span className="indexer-title">Pourcentage de matching</span>
                <div className="indexer-actions">
                  <span className="indexer-status">
                    {(releasesCount > 0
                      ? ((releasesCount - missingPosterCount) / releasesCount) * 100
                      : 0).toFixed(2)}%
                  </span>
                </div>
              </div>
            </div>
          </div>

          <div style={{ marginTop: 16, display: "flex", alignItems: "center", justifyContent: "flex-end", gap: 10 }}>
            {retroActive ? (
              <button
                className="btn btn-fixed-danger btn-nohover"
                type="button"
                onClick={handleRetroFetchStop}
                disabled={retroStopLoading}
              >
                {retroStopLoading ? "Arrêt..." : `Arrêter Retro Fetch (${retroPercent ?? 0}% — ${retroDone ?? 0}/${retroTotal ?? 0})`}
              </button>
            ) : (
              <button
                className="btn btn-hover-ok"
                type="button"
                onClick={handleRetroFetch}
                disabled={retroLoading}
              >
                {retroLoading ? "Lancement..." : "Retro Fetch"}
              </button>
            )}
          </div>
        </div>
      </Modal>
    </>
  );
}
