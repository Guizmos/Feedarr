import React, { useEffect, useMemo, useRef, useState, useSyncExternalStore } from "react";
import { appUrl, getSessionSnapshot, subscribeSession, login, createInitialAdmin, refreshSession } from "../auth/session.js";
import { tr } from "../app/uiText.js";
import HttpTransportNotice from "../layout/HttpTransportNotice.jsx";
import AppIcon from "../ui/AppIcon.jsx";

export default function Login({ createAdmin = false }) {
  const { state } = useSyncExternalStore(subscribeSession, getSessionSnapshot, getSessionSnapshot);
  const submitting = useRef(false);
  const [busy, setBusy] = useState(false);
  const [visible, setVisible] = useState(false);
  const [error, setError] = useState("");

  const deadline = useMemo(() => performance.now() + Math.max(0, state?.initializationRemainingSeconds ?? 0) * 1000, [state]);
  const [now, setNow] = useState(() => performance.now());
  const [expiredState, setExpiredState] = useState(null);
  const title = useRef(null);
  const remaining = Math.max(0, Math.min(300, state?.initializationRemainingSeconds ?? 0, Math.ceil((deadline - now) / 1000)));
  const expired = createAdmin && (expiredState === state || remaining === 0);
  const wasExpired = useRef(expired);
  useEffect(() => {
    if (!createAdmin) return undefined;
    const timer = setInterval(() => setNow(performance.now()), 250);
    return () => clearInterval(timer);
  }, [createAdmin]);
  useEffect(() => {
    if (expired && !wasExpired.current) title.current?.focus();
    wasExpired.current = expired;
  }, [expired]);
  const shownRemaining = expired ? 0 : remaining;
  const countdown = `${String(Math.floor(shownRemaining / 60)).padStart(2, "0")}:${String(shownRemaining % 60).padStart(2, "0")}`;

  async function submit(event) {
    event.preventDefault();
    if (submitting.current || expired) return;
    submitting.current = true;
    setBusy(true); setError("");
    const form = event.currentTarget;
    const fields = new FormData(form);
    try {
      if (createAdmin) {
        await createInitialAdmin(String(fields.get("username")), String(fields.get("password")), String(fields.get("confirmation")));
      } else await login(String(fields.get("username")), String(fields.get("password")), fields.get("rememberMe") === "on");
    } catch (failure) {
      if (failure.code === "initialization_expired") setExpiredState(state);
      const message = failure.code === "administrator_already_created" ? tr("Un administrateur existe déjà. Actualisez pour vous connecter.", "An administrator already exists. Refresh to sign in.")
        : failure.code === "restore_restart_required" ? tr("Une restauration est en attente. Redémarrez Feedarr avant de créer le compte.", "A restore is pending. Restart Feedarr before creating the account.")
        : failure.code === "password_complexity_required" ? tr("Utilisez au moins 12 caractères avec majuscule, minuscule, chiffre et symbole.", "Use at least 12 characters including uppercase, lowercase, a number and a symbol.")
        : failure.code === "invalid_administrator_credentials" ? tr("Vérifiez l’identifiant et la confirmation du mot de passe.", "Check the username and password confirmation.")
        : failure.status === 401 ? tr("Identifiant ou mot de passe incorrect.", "Incorrect username or password.")
        : failure.status === 429 ? tr("Trop de tentatives. Patientez avant de réessayer.", "Too many attempts. Please wait before retrying.")
        : failure.code === "https_required" || failure.message === "https_required" ? tr("Cette instance impose HTTPS. Utilisez HTTPS ou la récupération sur le serveur.", "This instance requires HTTPS. Use HTTPS or server recovery.")
        : failure.status === 403 ? tr("Connexion refusée. Actualisez la page et vérifiez la configuration de sécurité.", "Sign-in denied. Reload and check the security configuration.")
        : failure.status === 409 ? tr("La configuration a changé. Actualisez la page.", "The configuration changed. Reload this page.")
        : tr("Le serveur est injoignable. Vérifiez votre connexion puis réessayez.", "Cannot reach the server. Check your connection and retry.");
      setError(message);
      form.elements.password.value = "";
    } finally { submitting.current = false; setBusy(false); }
  }

  const available = createAdmin || state?.webSessionAvailable;
  return <><HttpTransportNotice /><main className="auth-page">
    <section className={`auth-card${createAdmin ? " auth-initialization" : ""}`} aria-labelledby="login-title" style={createAdmin ? { "--initialization-hue": Math.round(remaining / 300 * 140) } : undefined}>
      <img className="auth-logo" src={appUrl("/icon-192.png?v=9d1d5be2bd5c")} alt="Feedarr" width="76" height="76" />
      <h1 id="login-title" ref={title} tabIndex={-1}>{expired ? tr("Initialisation expirée", "Initialization expired") : createAdmin ? tr("Créer votre compte administrateur", "Create your administrator account") : tr("Connexion à Feedarr", "Sign in to Feedarr")}</h1>
      <p className="auth-description">{createAdmin ? tr("Cinq minutes pour créer votre compte et sécuriser cette instance.", "Five minutes to create your account and secure this instance.") : tr("Retrouvez votre bibliothèque, en toute simplicité.", "Your library, just a sign-in away.")}</p>
      {createAdmin && <div className="auth-initialization-clock">
        <div className="auth-initialization-time"><span><AppIcon name="schedule" />{tr("Fenêtre d’initialisation", "Initialization window")}</span><strong role="timer" aria-live="off" aria-label={tr("Temps restant", "Time remaining")}>{countdown}</strong></div>
        <div className="auth-initialization-track" role="progressbar" aria-label={tr("Temps restant pour créer le compte", "Time remaining to create the account")} aria-valuemin={0} aria-valuemax={300} aria-valuenow={shownRemaining} aria-valuetext={countdown}><span style={{ transform: `scaleX(${shownRemaining / 300})` }} /></div>
      </div>}
      <div className={createAdmin ? `auth-initialization-body${expired ? " is-expired" : ""}` : undefined}>
      <form method="post" action={appUrl(createAdmin ? "/api/auth/create-admin" : "/api/auth/login")} onSubmit={submit} aria-busy={busy} aria-hidden={expired || undefined} inert={expired || undefined}>
        <label htmlFor="login-username">{tr("Identifiant", "Username")}</label>
        <input id="login-username" name="username" autoComplete="username" autoCapitalize="none" spellCheck="false" required disabled={busy} />
        <label htmlFor="login-password">{tr("Mot de passe", "Password")}</label>
        <div className="auth-password">
          <input id="login-password" name="password" type={visible ? "text" : "password"} autoComplete={createAdmin ? "new-password" : "current-password"} required disabled={busy} />
          <button type="button" className="auth-reveal" onClick={() => setVisible(!visible)} aria-label={visible ? tr("Masquer le mot de passe", "Hide password") : tr("Afficher le mot de passe", "Show password")} aria-pressed={visible} disabled={busy}><AppIcon name={visible ? "visibility_off" : "visibility"} /></button>
        </div>
        {createAdmin && <>
          <label htmlFor="admin-confirmation">{tr("Confirmer le mot de passe", "Confirm password")}</label>
          <input id="admin-confirmation" name="confirmation" type="password" autoComplete="new-password" required disabled={busy} />
          <p className="muted">{tr("Au moins 12 caractères, avec majuscule, minuscule, chiffre et symbole.", "At least 12 characters, including uppercase, lowercase, a number and a symbol.")}</p>
        </>}
        {!createAdmin && <label className="auth-remember"><input name="rememberMe" type="checkbox" disabled={busy} />{tr("Rester connecté", "Stay signed in")}</label>}
        {!available && <p className="auth-error" role="alert">{createAdmin
          ? "Cette instance impose HTTPS pour créer le compte. Utilisez HTTPS ou la récupération sur le serveur."
          : !state?.authConfigured ? "Les identifiants de cette instance sont absents ou incomplets. Rétablissez une sauvegarde valide ou utilisez la récupération administrateur locale."
          : tr("Cette instance impose HTTPS pour les accès privés. Utilisez HTTPS ou la récupération sur le serveur.", "This instance requires HTTPS for private access. Use HTTPS or server recovery.")}</p>}
        {error && <p className="auth-error" role="alert">{error}</p>}
        <button className="btn btn-accent auth-submit" type="submit" disabled={busy || !available || expired}>{busy ? tr("Connexion…", "Signing in…") : createAdmin ? tr("Créer le compte", "Create account") : tr("Se connecter", "Sign in")}</button>
      </form>
      {createAdmin && <div className="auth-initialization-expired" aria-hidden={!expired || undefined} inert={!expired || undefined}>
        <div className="auth-initialization-icon"><AppIcon name="lock" /></div>
        <p>{tr("La création du compte est verrouillée pour protéger votre instance.", "Account creation is locked to protect your instance.")}</p>
        <p className="muted">{tr("Redémarrez le processus Feedarr ou son conteneur Docker pour ouvrir une nouvelle fenêtre de 5 minutes. Actualiser cette page ne relance pas le délai.", "Restart the Feedarr process or its Docker container to open a new 5-minute window. Refreshing this page does not restart the timer.")}</p>
        <button type="button" className="btn btn-accent" onClick={() => { void refreshSession({ force: true }).catch(() => {}); }}><AppIcon name="refresh" />{tr("Vérifier le redémarrage", "Check for restart")}</button>
      </div>}
      </div>
    </section>
  </main></>;
}
