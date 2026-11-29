import React, { Suspense, useEffect, useRef, useState } from "react";
import { useLocation } from "react-router-dom";
import { useSubbarSetter } from "../layout/useSubbar.js";
import SubAction from "../ui/SubAction.jsx";
import Loader from "../ui/Loader.jsx";
import { SectionNavigationHeader, SectionNavigationProvider } from "../ui/SectionNavigation.jsx";

import useSettingsController from "./settings/useSettingsController.js";
import SettingsGeneral from "./settings/SettingsGeneral.jsx";
import SettingsProviders from "./settings/SettingsProviders.jsx";
import SettingsBackup from "./settings/SettingsBackup.jsx";

const SettingsMaintenance = React.lazy(() => import("./settings/SettingsMaintenance.jsx"));
const SettingsUiPage = React.lazy(() => import("./settings/SettingsUiPage.jsx"));
const SettingsSecurityPage = React.lazy(() => import("./settings/SettingsSecurityPage.jsx"));
const SettingsArrPage = React.lazy(() => import("./settings/SettingsArrPage.jsx"));

export default function Settings() {
  const location = useLocation();
  const section = location.pathname.split("/")[2] || "general";

  if (section === "backup") return <SettingsBackup />;

  if (section === "ui") {
    return (
      <Suspense fallback={<Loader label="Chargement des paramètres…" />}>
        <SettingsUiPage />
      </Suspense>
    );
  }
  if (section === "users") {
    return (
      <Suspense fallback={<Loader label="Chargement des paramètres…" />}>
        <SettingsSecurityPage />
      </Suspense>
    );
  }
  if (section === "applications") {
    return (
      <Suspense fallback={<Loader label="Chargement des paramètres…" />}>
        <SettingsArrPage />
      </Suspense>
    );
  }

  return <SettingsStandardPage section={section} />;
}

function SettingsStandardPage({ section }) {
  const setContent = useSubbarSetter();
  const controller = useSettingsController(section);

  const {
    settingsTitle,
    loading,
    err,
    showGeneral,
    showExternals,
    showMaintenance,
    handleRefresh,
    handleSave,
    saveState,
    canSave,
    openExternalModalAdd,
    canAddExternalProvider,
    general,
    providers,
    maintenance,
  } = controller;

  // Refs for stable callback references in subbar - direct assignment (refs don't trigger re-renders)
  const handleSaveRef = useRef(null);
  const openExternalModalAddRef = useRef(null);

  // Sync refs directly during render (safe because refs don't trigger re-renders)
  handleSaveRef.current = handleSave;
  openExternalModalAddRef.current = openExternalModalAdd;
  const [posterModalOpen, setPosterModalOpen] = useState(false);
  useEffect(() => {
    setContent(
      <div
        className="settings-subbar-content"
        subbarClassName=""
      >
        <SubAction
          icon="refresh"
          label="Rafraîchir"
          onClick={handleRefresh}
        />
        {showMaintenance && (
          <>
            <SubAction
              icon={
                saveState === "loading"
                  ? "progress_activity"
                  : saveState === "success"
                  ? "check_circle"
                  : saveState === "error"
                  ? "cancel"
                  : "save"
              }
              label="Enregistrer"
              onClick={() => handleSaveRef.current?.()}
              disabled={saveState === "loading" || !canSave}
              className={
                saveState === "loading"
                  ? "is-loading"
                  : saveState === "success"
                  ? "is-success"
                  : saveState === "error"
                  ? "is-error"
                  : ""
              }
            />
            <div className="subspacer" />
            <SubAction
              icon="settings"
              label="Options avancées"
              onClick={maintenance.toggleAdvancedOptions}
              active={!!maintenance.maintenanceSettings?.maintenanceAdvancedOptionsEnabled}
              className="subaction--maintenance-advanced"
              title={
                maintenance.maintenanceSettings?.maintenanceAdvancedOptionsEnabled
                  ? "Options avancées activées"
                  : "Afficher les options avancées"
              }
            />
          </>
        )}
        {!showMaintenance && !showExternals && (
          <SubAction
            icon={
              saveState === "loading"
                ? "progress_activity"
                : saveState === "success"
                ? "check_circle"
                : saveState === "error"
                ? "cancel"
                : "save"
            }
            label="Enregistrer"
            onClick={() => handleSaveRef.current?.()}
            disabled={saveState === "loading" || !canSave}
            className={
              saveState === "loading"
                ? "is-loading"
                : saveState === "success"
                ? "is-success"
                : saveState === "error"
                ? "is-error"
                : ""
            }
          />
        )}
        {showExternals && (
          <>
            <SubAction
              icon="add_circle"
              label="Ajouter"
              onClick={() => openExternalModalAddRef.current?.()}
              disabled={!canAddExternalProvider}
              title={!canAddExternalProvider ? "Aucun provider disponible" : "Ajouter"}
            />
            <SubAction icon="settings" label="Options" onClick={() => setPosterModalOpen(true)} />
          </>
        )}
      </div>
    );
    return () => setContent(null);
  }, [
    setContent,
    handleRefresh,
    showMaintenance,
    loading,
    showExternals,
    saveState,
    canSave,
    canAddExternalProvider,
    maintenance.toggleAdvancedOptions,
    maintenance.maintenanceSettings?.maintenanceAdvancedOptionsEnabled,
  ]);

  const PageNavigation = showMaintenance ? SectionNavigationProvider : React.Fragment;
  const PageHeader = showMaintenance ? SectionNavigationHeader : React.Fragment;
  return (
    <PageNavigation>
    <div className={`page page--settings${showMaintenance ? " section-navigation-page" : ""}`}>
      <PageHeader>
      <div className={showMaintenance ? undefined : "pagehead"}>
        <div>
          <h1>{settingsTitle}</h1>
          <div className="muted">{showMaintenance
            ? "Outils d’entretien, diagnostic et optimisation de l’application"
            : "Configuration de l'application"}</div>
        </div>
      </div>
      {!showMaintenance && <div className="pagehead__divider" />}
      </PageHeader>

      {loading && <Loader label="Chargement des paramètres…" />}

      {!loading && err && (
        <div className="errorbox">
          <div className="errorbox__title">Erreur</div>
          <div className="muted">{err}</div>
        </div>
      )}

      {!loading && !err && (
        <div className="settings-grid">
          {showGeneral && <SettingsGeneral {...general} />}
          {showExternals && <SettingsProviders controller={providers} posterModalOpen={posterModalOpen} closePosterModal={() => setPosterModalOpen(false)} />}
          {showMaintenance && (
            <Suspense fallback={<Loader label="Chargement des paramètres…" />}>
              <SettingsMaintenance {...maintenance} />
            </Suspense>
          )}
        </div>
      )}
    </div>
    </PageNavigation>
  );
}
