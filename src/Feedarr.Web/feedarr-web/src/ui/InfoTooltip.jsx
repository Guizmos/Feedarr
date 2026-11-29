import React, { useEffect, useId, useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import "./InfoTooltip.css";

export default function InfoTooltip({ label, children }) {
  const id = useId();
  const trigger = useRef(null);
  const tooltip = useRef(null);
  const timer = useRef(null);
  const [open, setOpen] = useState(false);
  const [position, setPosition] = useState(null);
  const show = () => { clearTimeout(timer.current); setOpen(true); };
  const hideSoon = () => {
    if (document.activeElement !== trigger.current) timer.current = setTimeout(() => setOpen(false), 120);
  };
  useEffect(() => () => clearTimeout(timer.current), []);
  useLayoutEffect(() => {
    if (!open) return;
    function place() {
      const anchor = trigger.current?.getBoundingClientRect();
      const box = tooltip.current?.getBoundingClientRect();
      if (!anchor || !box) return;
      const pad = 8;
      const left = Math.max(pad, Math.min(anchor.left + anchor.width / 2 - box.width / 2, window.innerWidth - box.width - pad));
      const below = anchor.bottom + pad;
      const top = below + box.height <= window.innerHeight - pad ? below : Math.max(pad, anchor.top - box.height - pad);
      setPosition({ left, top });
    }
    function dismiss(event) {
      if (!trigger.current?.contains(event.target) && !tooltip.current?.contains(event.target)) setOpen(false);
    }
    function escape(event) { if (event.key === "Escape") { event.stopPropagation(); setOpen(false); } }
    place();
    window.addEventListener("resize", place);
    window.addEventListener("scroll", place, true);
    document.addEventListener("pointerdown", dismiss);
    document.addEventListener("keydown", escape, true);
    return () => {
      window.removeEventListener("resize", place);
      window.removeEventListener("scroll", place, true);
      document.removeEventListener("pointerdown", dismiss);
      document.removeEventListener("keydown", escape, true);
    };
  }, [open, children]);
  return <>
    <button ref={trigger} className="info-tooltip-trigger" type="button" aria-label={label}
      aria-describedby={open ? id : undefined} aria-expanded={open}
      onMouseEnter={show} onMouseLeave={hideSoon} onFocus={show} onBlur={() => setOpen(false)} onClick={show}>
      <span aria-hidden="true">i</span>
    </button>
    {open && createPortal(<div ref={tooltip} id={id} role="tooltip" className="info-tooltip"
      style={{ ...position, visibility: position ? "visible" : "hidden" }} onMouseEnter={show} onMouseLeave={hideSoon}>{children}</div>, document.body)}
  </>;
}
