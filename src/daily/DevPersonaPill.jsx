import React from "react";
import { PERSONAS } from "../lib/devAuth.js";

export default function DevPersonaPill({ T, fontScale = 1, persona, onChange }) {
  const fs = (px) => Math.round(px * fontScale);

  return (
    <select
      aria-label="Dev persona"
      value={persona ? persona.oid : ""}
      onChange={(e) => onChange(e.target.value || null)}
      style={{
        background: persona ? T.accentSoft : "transparent",
        border: `1px solid ${persona ? T.accent : T.border}`,
        borderRadius: 20,
        padding: "5px 10px",
        color: persona ? T.accent : T.textMuted,
        fontSize: fs(13),
        fontWeight: persona ? 600 : 500,
        fontFamily: "inherit",
        cursor: "pointer",
      }}
    >
      <option value="" style={{ background: T.paper, color: T.text }}>
        Signed out
      </option>
      {PERSONAS.map((p) => (
        <option key={p.oid} value={p.oid} style={{ background: T.paper, color: T.text }}>
          {p.displayName}
        </option>
      ))}
    </select>
  );
}
