import { tr } from "../../app/uiText.js";
import InfoTooltip from "../../ui/InfoTooltip.jsx";
import React from "react";

export default function SettingsGeneral({
  hostPort,
  urlBase,
}) {
  return (
    <>
    <div className="settings-card" id="host">
      <div className="settings-card__title">Host</div>
      <div className="indexer-list">
        <div className="indexer-card">
          <div className="indexer-row indexer-row--settings">
            <span className="settings-label-info"><span className="indexer-title">Port Number</span><InfoTooltip label={tr("Port Number", "Port Number")}>{tr("Configuré côté serveur, par variable d’environnement ou appsettings.json. Ce champ est en lecture seule.", "Configured server-side through an environment variable or appsettings.json. This field is read-only.")}</InfoTooltip></span>
            <div className="indexer-actions">
              <input
                type="number"
                value={hostPort}
                readOnly
                disabled
                className="input--readonly"
              />
            </div>
          </div>
        </div>
        <div className="indexer-card">
          <div className="indexer-row indexer-row--settings">
            <span className="settings-label-info"><span className="indexer-title">URL Base</span><InfoTooltip label={tr("URL Base", "URL Base")}>{tr("Préfixe de chemin pour le reverse proxy, configuré côté serveur. Ce champ est en lecture seule.", "Reverse proxy path prefix, configured server-side. This field is read-only.")}</InfoTooltip></span>
            <div className="indexer-actions">
              <input
                type="text"
                value={urlBase || "(none)"}
                readOnly
                disabled
                className="input--readonly"
              />
            </div>
          </div>
        </div>
      </div>
    </div>
    </>
  );
}
