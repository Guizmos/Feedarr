import React from "react";

export default function StatTab({ id, label, value, sub, active, onClick }) {
  const isActive = active === id;
  const content = <>
    <div className="card-title" style={{ fontSize: 13 }}>{label}</div>
    <div className="card-value" style={{ fontSize: 22 }}>{value ?? '-'}</div>
    {sub && <div className="stat-tab__sub" style={{ fontSize: 11, color: "var(--muted)", marginTop: 2 }}>{sub}</div>}
  </>;

  return (
    <button
      className={`card card-fourth stat-tab${isActive ? ' stat-tab--active' : ''}`}
      onClick={() => onClick(id)}
      type="button"
      aria-pressed={isActive}
      aria-label={label}
    >
      {content}
    </button>
  );
}
