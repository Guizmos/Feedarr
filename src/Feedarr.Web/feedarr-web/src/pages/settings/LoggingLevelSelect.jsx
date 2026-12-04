import React from "react";
import { logLevelLabel, loggingLevels } from "./hooks/useLoggingSettings.js";
import { tr } from "../../app/uiText.js";
import "./SettingsLogging.css";

export default function LoggingLevelSelect({ id, value, disabled, onChange }) {
  return <select className="logging-select" id={id} value={value || ""} disabled={disabled}
    onChange={event => onChange(event.target.value)}>
    {!value && <option value="">{tr("Indisponible", "Unavailable")}</option>}
    {loggingLevels.map(level => <option key={level} value={level}>{logLevelLabel(level)}</option>)}
  </select>;
}
