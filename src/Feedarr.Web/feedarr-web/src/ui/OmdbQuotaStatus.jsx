import { tr } from "../app/uiText.js";

export default function OmdbQuotaStatus({ quota }) {
  const suspendedUntil = quota?.suspendedUntil ? new Date(quota.suspendedUntil) : null;
  return (
    <span>
      <a href="https://www.omdbapi.com/" target="_blank" rel="noopener noreferrer">
        {tr("Métadonnées OMDb", "OMDb metadata")}
      </a>
      {quota && <> · {tr(
        `${quota.used}/${quota.budget} sur 24 h, ${quota.remaining} restantes, dont ${quota.automaticRemaining} automatiques`,
        `${quota.used}/${quota.budget} over 24h, ${quota.remaining} left, ${quota.automaticRemaining} available for automatic use`
      )}</>}
      {suspendedUntil && <> · {tr("Suspendu jusqu’au", "Suspended until")} {suspendedUntil.toLocaleString()}</>}
    </span>
  );
}
