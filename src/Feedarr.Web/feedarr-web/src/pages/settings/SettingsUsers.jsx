import { tr } from "../../app/uiText.js";
import InfoTooltip from "../../ui/InfoTooltip.jsx";
import React from "react";

export default function SettingsUsers({ security, setSecurity }) {
  const field = (key, value) => setSecurity(current => ({ ...current, [key]: value }));
  return <section className="settings-card" id="security">
    <div className="settings-card__title settings-label-info">{tr("Compte administrateur et connexion", "Administrator account and sign-in")}<InfoTooltip label={tr("Compte administrateur et connexion", "Administrator account and sign-in")}>{tr("Laissez les mots de passe vides pour conserver l’actuel. Après un changement, reconnectez-vous. Si HTTPS devient indisponible, activez temporairement Security__AllowHttpRecovery=true sur le serveur puis connectez-vous avec vos identifiants pour corriger la politique.", "Leave passwords blank to keep the current password. Sign in again after a change. If HTTPS becomes unavailable, temporarily enable Security__AllowHttpRecovery=true on the server, then sign in with your credentials to correct the policy.")}</InfoTooltip></div>
    <div className="indexer-list">
      <div className="indexer-card"><div className="indexer-row indexer-row--settings">
        <div className="settings-label-info"><label className="indexer-title" htmlFor="transport-policy">Transport</label><InfoTooltip label={tr("Transport", "Transport")}>{tr("L’authentification est toujours obligatoire. HTTP n’est pas chiffré. Pour imposer HTTPS, ouvrez d’abord Feedarr via une configuration HTTPS fonctionnelle.", "Authentication is always required. HTTP is not encrypted. Before requiring HTTPS, open Feedarr through a working HTTPS configuration.")}</InfoTooltip></div>
        <div className="indexer-actions"><select id="transport-policy" value={String(security.requireHttps)} onChange={e => field("requireHttps", e.target.value === "true")}>
          <option value="false">HTTP et HTTPS autorisés</option><option value="true">HTTPS obligatoire</option>
        </select></div>
      </div></div>
      {security.transportMigration && <p className="settings-help" role="status">Politique migrée : les anciens modes protégés conservent HTTPS obligatoire. Une instance anciennement Open exige désormais un compte administrateur.</p>}
      {[["username", "Identifiant", "text", "username"], ["password", "Nouveau mot de passe", "password", "new-password"], ["passwordConfirmation", "Confirmer le mot de passe", "password", "new-password"], ["publicBaseUrl", "URL publique", "url", "url"]].map(([key, label, type, autoComplete]) =>
        <div className="indexer-card" key={key}><div className="indexer-row indexer-row--settings">
          <div className="settings-label-info"><label className="indexer-title" htmlFor={`security-${key}`}>{label}</label>{key === "publicBaseUrl" && <InfoTooltip label={tr("URL publique", "Public URL")}>{tr("Adresse externe complète de Feedarr, avec son éventuel sous-chemin. Elle permet de définir le chemin des cookies de session derrière un reverse proxy qui retire ce préfixe.", "Full external Feedarr address, including any path prefix. It supplies the session-cookie path when a reverse proxy strips that prefix.")}</InfoTooltip>}</div>
          <div className="indexer-actions"><div className="fieldWrap"><input id={`security-${key}`} type={type} autoComplete={autoComplete} value={security[key]} onChange={e => field(key, e.target.value)} /></div></div>
        </div></div>)}
    </div>
  </section>;
}
