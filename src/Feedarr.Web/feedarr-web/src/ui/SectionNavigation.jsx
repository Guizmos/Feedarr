import React, { createContext, useContext, useRef, useState } from "react";
import { createPortal } from "react-dom";
import "./SectionNavigation.css";

const NavigationHeaderContext = createContext(null);

export function SectionNavigationProvider({ children }) {
  const [target, setTarget] = useState(null);
  return <NavigationHeaderContext.Provider value={{ target, setTarget }}>{children}</NavigationHeaderContext.Provider>;
}

export function SectionNavigationHeader({ children }) {
  const header = useContext(NavigationHeaderContext);
  return <>
    <div className="pagehead section-navigation-header">
      <div className="section-navigation-header__title">{children}</div>
      <div className="section-navigation-header__slot" ref={header?.setTarget} />
    </div>
    <div className="pagehead__divider" />
  </>;
}

export default function SectionNavigation({ id, label, sections, value, onChange }) {
  const buttons = useRef(new Map());
  const header = useContext(NavigationHeaderContext);
  function onKeyDown(event, index) {
    let next;
    if (event.key === "ArrowRight") next = (index + 1) % sections.length;
    else if (event.key === "ArrowLeft") next = (index - 1 + sections.length) % sections.length;
    else if (event.key === "Home") next = 0;
    else if (event.key === "End") next = sections.length - 1;
    else return;
    event.preventDefault();
    const key = sections[next].id;
    onChange(key);
    buttons.current.get(key)?.focus();
    buttons.current.get(key)?.scrollIntoView?.({ block: "nearest", inline: "nearest", behavior: "auto" });
  }
  const navigation = <div className="section-navigation" role="tablist" aria-label={label}>
    {sections.map((section, index) => <button key={section.id}
      ref={node => { if (node) buttons.current.set(section.id, node); else buttons.current.delete(section.id); }}
      id={`${id}-tab-${section.id}`} type="button" role="tab"
      aria-selected={value === section.id} aria-controls={section.panelId || `${id}-panel-${section.id}`}
      tabIndex={value === section.id ? 0 : -1}
      onClick={() => onChange(section.id)} onKeyDown={event => onKeyDown(event, index)}>
      {section.label}
    </button>)}
  </div>;
  return header ? (header.target ? createPortal(navigation, header.target) : null) : navigation;
}
