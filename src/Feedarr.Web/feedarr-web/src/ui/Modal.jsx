import React, { useEffect } from "react";
import { createPortal } from "react-dom";
import AppIcon from "./AppIcon.jsx";
import ModalErrorBoundary from "./ModalErrorBoundary.jsx";

export default function Modal({
  open,
  title,
  ariaLabel,
  onClose,
  closeDisabled = false,
  children,
  width = 560,
  titleClassName = "",
  modalClassName = "",
  modalStyle,
  footer,
  trapFocus = false,
}) {
  useEffect(() => {
    if (!open) return;
    function onKey(e) {
      if (e.key === "Escape" && !closeDisabled) onClose?.();
    }
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [open, onClose, closeDisabled]);

  useEffect(() => {
    if (!open || typeof document === "undefined") return;

    const body = document.body;
    const html = document.documentElement;
    const lockCount = Number(body.dataset.modalLockCount || "0");

    if (lockCount === 0) {
      const scrollbarWidth = Math.max(0, window.innerWidth - html.clientWidth);

      body.dataset.modalPrevBodyOverflow = body.style.overflow || "";
      body.dataset.modalPrevBodyPaddingRight = body.style.paddingRight || "";
      body.dataset.modalPrevHtmlOverflow = html.style.overflow || "";
      body.dataset.modalPrevHtmlOverscroll = html.style.overscrollBehavior || "";

      if (scrollbarWidth > 0) {
        body.style.paddingRight = `${scrollbarWidth}px`;
      }

      body.style.overflow = "hidden";
      html.style.overflow = "hidden";
      html.style.overscrollBehavior = "none";
      body.classList.add("modal-open");
    }

    body.dataset.modalLockCount = String(lockCount + 1);

    return () => {
      const nextCount = Math.max(0, Number(body.dataset.modalLockCount || "1") - 1);

      if (nextCount === 0) {
        body.style.overflow = body.dataset.modalPrevBodyOverflow || "";
        body.style.paddingRight = body.dataset.modalPrevBodyPaddingRight || "";
        html.style.overflow = body.dataset.modalPrevHtmlOverflow || "";
        html.style.overscrollBehavior = body.dataset.modalPrevHtmlOverscroll || "";
        body.classList.remove("modal-open");
        delete body.dataset.modalLockCount;
        delete body.dataset.modalPrevBodyOverflow;
        delete body.dataset.modalPrevBodyPaddingRight;
        delete body.dataset.modalPrevHtmlOverflow;
        delete body.dataset.modalPrevHtmlOverscroll;
      } else {
        body.dataset.modalLockCount = String(nextCount);
      }
    };
  }, [open]);

  if (!open) return null;
  if (typeof document === "undefined") return null;

  function containTab(event) {
    if (!trapFocus || event.key !== "Tab") return;
    const items = [...event.currentTarget.querySelectorAll(
      'button:not(:disabled), select:not(:disabled), input:not(:disabled), a[href], [tabindex="0"]'
    )].filter(element => element.getClientRects().length);
    if (!items.length) return;
    const edge = event.shiftKey ? items[0] : items.at(-1);
    if (document.activeElement !== edge) return;
    event.preventDefault();
    (event.shiftKey ? items.at(-1) : items[0]).focus();
  }

  return createPortal(
    <div className="modal-overlay" onClick={closeDisabled ? undefined : onClose}>
      <div
        className={`modal${modalClassName ? ` ${modalClassName}` : ""}`}
        style={{ width, ...modalStyle }}
        onClick={(e) => e.stopPropagation()}
        onKeyDown={trapFocus ? containTab : undefined}
        role="dialog"
        aria-modal="true"
        aria-label={ariaLabel}
      >
        <div className="modal-head">
          <div className={`modal-title${titleClassName ? ` ${titleClassName}` : ""}`}>{title}</div>
          <button className="iconbtn" type="button" onClick={onClose} disabled={closeDisabled} title="Fermer">
            <AppIcon name="close" />
          </button>
        </div>
        <div className="modal-body">
          <ModalErrorBoundary resetKey={title}>
            {children}
          </ModalErrorBoundary>
        </div>
        {footer && <div className="modal-footer">{footer}</div>}
      </div>
    </div>,
    document.body
  );
}
