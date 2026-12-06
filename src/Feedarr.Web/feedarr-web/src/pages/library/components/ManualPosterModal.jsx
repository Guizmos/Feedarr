import React, { useState } from "react";
import { ImageOff } from "lucide-react";
import { tr } from "../../../app/uiText.js";
import AppIcon from "../../../ui/AppIcon.jsx";
import { copyText } from "../../../utils/clipboard.js";
import Modal from "../../../ui/Modal.jsx";
import { getPosterSizeLabel } from "../utils/helpers.js";

function OriginalTitle({ title }) {
  const [copyState, setCopyState] = useState("");
  const copyLabel = tr("Copier le titre original", "Copy original title");

  async function copyTitle() {
    try {
      await copyText(title);
      setCopyState("success");
    } catch {
      setCopyState("error");
    }
  }

  return (
    <div className="posterManualOriginal">
      <span className="muted">{tr("Titre original", "Original title")}</span>
      <span role="status" className="muted">
        {copyState === "success" ? tr("Copié", "Copied") :
          copyState === "error" ? tr("Copie indisponible", "Copy unavailable") : ""}
      </span>
      <div className="posterManualOriginalRow">
        <span className="posterManualOriginalText">{title}</span>
        <button type="button" className="iconbtn" title={copyLabel} aria-label={copyLabel} onClick={copyTitle}>
          <AppIcon name="content_copy" />
        </button>
      </div>
    </div>
  );
}

/**
 * Modal de recherche manuelle de poster
 */
export default function ManualPosterModal({
  open,
  onClose,
  originalTitle,
  query,
  setQuery,
  results,
  loading,
  error,
  onSearch,
  onApply,
  mediaType,
  providersErrored,
}) {
  const handleSubmit = (e) => {
    e.preventDefault();
    onSearch(query, mediaType);
  };

  return (
    <Modal open={open} title="Poster manuel" onClose={onClose} width={820} modalClassName="posterManualModal">
      <div className="posterManualContent">
        {originalTitle && <OriginalTitle title={originalTitle} />}
        <form onSubmit={handleSubmit} className="posterManualSearch">
          <input
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Rechercher un titre..."
            aria-label="Titre à rechercher pour le poster"
            autoFocus
          />
          <button className="btn" type="submit" disabled={loading}>
            {loading ? "Recherche…" : "Rechercher"}
          </button>
        </form>

        {error && <div className="errorbox" style={{ marginTop: 10 }}>{error}</div>}

        <div className="posterManualResults">
          {results.map((r, idx) => {
            const providerLabel = String(r?.provider || "tmdb").toUpperCase();
            const attribution = r?.provider === "thetvdb" ? "https://thetvdb.com/"
              : r?.provider === "omdb" ? "https://www.omdbapi.com/" : null;
            const posterLang = String(r?.posterLang || r?.lang || "").toUpperCase();
            const posterSize = getPosterSizeLabel(r);
            const isPosterMissing = !r?.posterPath && !r?.posterUrl;
            const Result = attribution && !isPosterMissing ? "div" : "button";
            const badges = [
              providerLabel ? { key: "provider", label: providerLabel } : null,
              posterLang ? { key: "lang", label: posterLang } : null,
              posterSize ? { key: "size", label: posterSize } : null,
            ].filter(Boolean);

            return (
              <Result
                key={`${r.provider || "tmdb"}-${r.igdbId ?? r.tmdbId ?? "0"}-${r.posterPath || r.posterUrl || "noposter"}-${idx}`}
                {...(Result === "div" ? {
                  role: "button",
                  tabIndex: 0,
                  onKeyDown: (event) => {
                    if (event.target !== event.currentTarget || !["Enter", " "].includes(event.key)) return;
                    event.preventDefault();
                    onApply(r);
                  },
                } : { type: "button", disabled: isPosterMissing })}
                className={`posterManualResult${isPosterMissing ? " posterManualResult--disabled" : ""}`}
                onClick={() => {
                  if (!isPosterMissing) onApply(r);
                }}
                aria-label={
                  isPosterMissing
                    ? `Poster indisponible pour ${r.title || "ce titre"}`
                    : `Appliquer le poster ${r.title || ""}`.trim()
                }
                title={isPosterMissing ? `Aucun poster disponible sur ${providerLabel}` : "Appliquer ce poster"}
              >
                {r.posterUrl ? (
                  <img src={r.posterUrl} alt={r.title || ""} loading="lazy" />
                ) : (
                  <div className="posterManualFallback">
                    <ImageOff className="posterManualFallback__icon" />
                  </div>
                )}
                <div className="posterManualMeta">
                  <div className="posterManualTitle">{r.title || "—"}</div>
                  {badges.length > 0 ? (
                    <div className="posterManualBadges">
                      {badges.map((badge) => (
                        badge.key === "provider" && attribution && Result === "div" ? (
                          <a
                            key={badge.key}
                            className="posterBadge posterBadge--provider"
                            href={attribution}
                            target="_blank"
                            rel="noopener noreferrer"
                            onClick={(event) => event.stopPropagation()}
                          >{badge.label}</a>
                        ) : (
                          <span key={`${badge.key}-${badge.label}`} className={`posterBadge posterBadge--${badge.key}`}>
                            {badge.label}
                          </span>
                        )
                      ))}
                    </div>
                  ) : null}
                  <div className="posterManualSub">
                    {r.year ? <span>{r.year}</span> : null}
                    {r.mediaType ? <span>{r.mediaType}</span> : null}
                  </div>
                </div>
              </Result>
            );
          })}

          {!loading && providersErrored && !results.some((result) => result.posterPath || result.posterUrl) && (
            <div className="warningbox" style={{ marginTop: 10 }}>
              Certains fournisseurs sont indisponibles — les résultats peuvent être incomplets.
            </div>
          )}
          {!loading && results.length === 0 && (
            <div className="muted" style={{ padding: 12 }}>Aucun résultat.</div>
          )}
        </div>
      </div>
    </Modal>
  );
}
