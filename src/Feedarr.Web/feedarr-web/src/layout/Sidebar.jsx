import { tr } from "../app/uiText.js";
import React, { useEffect, useRef, useState } from "react";
import { NavLink, useLocation } from "react-router-dom";
import useBadges from "../hooks/useBadges.js";
import { useBadgeDisplaySettings } from "../badges/useBadgeStore.js";
import useTasks from "../hooks/useTasks.js";
import AppIcon from "../ui/AppIcon.jsx";
import NotificationBadge from "../ui/NotificationBadge.jsx";

function Item({ to, icon, label, badge, end = true, onNavigate, forceActive = false, animateOnIncrease = false, onToggle, expanded, controls }) {
  const normalized =
    badge && typeof badge === "object"
      ? badge
      : { value: badge, tone: undefined };

  const badgeValue = normalized?.value;
  const badgeTone = normalized?.tone;
  const [isBumping, setIsBumping] = useState(false);
  const prevNumericRef = useRef(0);
  const bumpTimerRef = useRef(null);

  useEffect(() => {
    const numericValue = typeof badgeValue === "number"
      ? badgeValue
      : Number.isFinite(Number(badgeValue))
        ? Number(badgeValue)
        : 0;
    const previous = prevNumericRef.current;
    prevNumericRef.current = numericValue;

    if (animateOnIncrease && numericValue > previous && numericValue > 0) {
      setIsBumping(false);
      const raf = requestAnimationFrame(() => setIsBumping(true));
      if (bumpTimerRef.current) clearTimeout(bumpTimerRef.current);
      bumpTimerRef.current = setTimeout(() => setIsBumping(false), 460);
      return () => cancelAnimationFrame(raf);
    }
  }, [animateOnIncrease, badgeValue]);

  useEffect(() => () => {
    if (bumpTimerRef.current) clearTimeout(bumpTimerRef.current);
  }, []);

  const content = <>
      <AppIcon name={icon} className="snav__icon" />
      <span className="snav__label">{label}</span>
      <NotificationBadge
        value={badgeValue}
        tone={badgeTone}
        baseClass="snav__badge"
        extraClass={isBumping ? "snav__badge--pulse" : undefined}
      />
  </>;
  if (onToggle) return <button type="button" className={`snav__item snav__group${forceActive ? " is-active" : ""}`}
    aria-expanded={expanded} aria-controls={controls} onClick={onToggle}>
    {content}<AppIcon name="chevron_right" className={`snav__group-chevron${expanded ? " is-expanded" : ""}`} />
  </button>;
  return (
    <NavLink
      to={to}
      className={({ isActive }) => "snav__item" + (isActive || forceActive ? " is-active" : "")}
      end={end}
      onClick={onNavigate}
    >{content}</NavLink>
  );
}

export default function Sidebar({ onNavigate }) {
  const {
    activity,
    activityTone,
    system: systemBadge,
    releases,
    releasesTone,
    latestActivityTs,
    lastSeenActivityTs,
    markActivitySeen,
    latestReleasesCount,
    latestReleasesTs,
    lastSeenReleasesTs,
    markReleasesSeen,
    isUpdateAvailable,
  } = useBadges({
    pollMs: 25000,
    activityLimit: 200,
  });
  const tasks = useTasks();
  const { badgeNewReleases, badgeUpdateAvailable, badgeSystemAlert } = useBadgeDisplaySettings();
  const location = useLocation();
  const isIndexers = location.pathname.startsWith("/indexers");
  const isSettings = location.pathname.startsWith("/settings") || isIndexers;
  const isSystem = location.pathname.startsWith("/system");
  const path = location.pathname;
  const routeGroup = isSettings ? "settings" : isSystem ? "system" : null;
  const [openGroup, setOpenGroup] = useState(routeGroup);
  useEffect(() => {
    // A navigation (including POP or same-section links) reveals its group.
    // Toggling a parent alone never changes the route or this effect's inputs.
    setOpenGroup(routeGroup);
  }, [location.key, routeGroup]);
  const toggleGroup = group => setOpenGroup(current => current === group ? null : group);
  const isLibrary = path.startsWith("/library");
  const isLogs = path.startsWith("/activity");
  const updateBadge = badgeUpdateAvailable && isUpdateAvailable ? { value: 1, tone: "error" } : null;
  const systemItemBadge = updateBadge || (badgeSystemAlert && systemBadge ? { value: "warn", tone: systemBadge } : null);

  useEffect(() => {
    if (isLogs && latestActivityTs > 0 && latestActivityTs > lastSeenActivityTs) {
      markActivitySeen(latestActivityTs);
    }
  }, [isLogs, latestActivityTs, lastSeenActivityTs, markActivitySeen]);

  useEffect(() => {
    if (!isLibrary) return;
    const hasNewTs = latestReleasesTs > 0 && latestReleasesTs > lastSeenReleasesTs;
    if (hasNewTs) {
      markReleasesSeen(latestReleasesCount, latestReleasesTs);
    }
  }, [
    isLibrary,
    latestReleasesCount,
    latestReleasesTs,
    lastSeenReleasesTs,
    markReleasesSeen,
  ]);

  return (
    <aside className="sidebar drawer">
      <div className="snav">
        <Item
          to="/library"
          icon="video_library"
          label="Bibliothèque"
          badge={badgeNewReleases && !isLibrary && (releases > 0 || releasesTone === "warn")
          ? { value: releases > 0 ? releases : "!", tone: releasesTone === "warn" ? "warn" : undefined }
          : null}
          animateOnIncrease
          onNavigate={onNavigate}
        />

        {isLibrary && (
          <div className="snav__sub">
            <NavLink
              to="/library/top"
              className={() => "snav__subitem" + (path === "/library/top" ? " is-active" : "")}
              onClick={onNavigate}
            >
              <AppIcon name="military_tech" className="snav__subicon" />
              Top 24h
            </NavLink>
          </div>
        )}

        <Item
          icon="settings"
          label={tr("Paramètres", "Settings")}
          forceActive={isSettings}
          expanded={openGroup === "settings"}
          controls="sidebar-settings-submenu"
          onToggle={() => toggleGroup("settings")}
        />

          <div className="snav__sub" id="sidebar-settings-submenu" hidden={openGroup !== "settings"}>
            <NavLink
              to="/settings/ui"
              className={() => "snav__subitem" + (path === "/settings/ui" ? " is-active" : "")}
              onClick={onNavigate}
            >
              {tr("Apparence", "Appearance")}
            </NavLink>
            <NavLink
              to="/settings/providers"
              className={() => "snav__subitem" + (path === "/settings/providers" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Fournisseurs
            </NavLink>
            <NavLink
              to="/indexers"
              className={() => "snav__subitem" + (isIndexers ? " is-active" : "")}
              onClick={onNavigate}
            >
              Indexeurs
            </NavLink>
            <NavLink
              to="/settings/externals"
              className={() => "snav__subitem" + (path === "/settings/externals" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Métadonnées
            </NavLink>
            <NavLink
              to="/settings/applications"
              className={() => "snav__subitem" + (path === "/settings/applications" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Applications
            </NavLink>
            <NavLink
              to="/settings/users"
              className={() => "snav__subitem" + (path === "/settings/users" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Sécurité
            </NavLink>
            <NavLink
              to="/settings/maintenance"
              className={() => "snav__subitem" + (path === "/settings/maintenance" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Maintenance
            </NavLink>
            <NavLink
              to="/settings/backup"
              className={() => "snav__subitem" + (path === "/settings/backup" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Sauvegarde
            </NavLink>
          </div>

        {/* badge warning "!" */}
        <Item
          icon="dns"
          label={tr("Système", "System")}
          badge={systemItemBadge}
          forceActive={isSystem}
          expanded={openGroup === "system"}
          controls="sidebar-system-submenu"
          onToggle={() => toggleGroup("system")}
        />

          <div className="snav__sub" id="sidebar-system-submenu" hidden={openGroup !== "system"}>
            <NavLink
              to="/system/indexers"
              className={() => "snav__subitem" + (path === "/system/indexers" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Fournisseurs
            </NavLink>
            <NavLink
              to="/system/providers"
              className={() => "snav__subitem" + (path === "/system/providers" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Métadonnées
            </NavLink>
            <NavLink
              to="/system/statistics"
              className={() => "snav__subitem" + (path === "/system/statistics" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Statistiques
            </NavLink>
            <NavLink
              to="/system/storage"
              className={() => "snav__subitem" + (path === "/system/storage" ? " is-active" : "")}
              onClick={onNavigate}
            >
              Stockage
            </NavLink>
            <NavLink
              to="/system/updates"
              className={() => "snav__subitem" + (path === "/system/updates" ? " is-active" : "")}
              onClick={onNavigate}
            >
              <span>À propos</span>
              {updateBadge ? (
                <span className="snav__badge snav__badge--error snav__subbadge">1</span>
              ) : null}
            </NavLink>
          </div>

        {/* badge numérique */}
        <Item
          to="/history"
          icon="history"
          label="Historique"
          onNavigate={onNavigate}
        />
        <Item
          to="/activity"
          icon="schedule"
          label="Logs"
          badge={!isLogs && activity > 0 ? { value: activity, tone: activityTone } : null}
          onNavigate={onNavigate}
        />
      </div>

      {tasks.length > 0 && (
        <div className="sidebar__tasks">
          {/* Tâches du taskTracker (incluant retro-fetch) */}
          {tasks.map((task) => (
            <div key={task.key} className="sidebar__task" title={task.label}>
              <span className="sidebar__task-label">{task.label}</span>
              {task.meta && (
                <span className="sidebar__task-meta">{task.meta}</span>
              )}
            </div>
          ))}
        </div>
      )}
    </aside>
  );
}
