import React from "react";
import { WAKING_UP_MESSAGE, useSlowNotice } from "../lib/useSlowNotice.js";

function formatElapsed(seconds) {
  return `${Math.floor(seconds / 60)}:${(seconds % 60).toString().padStart(2, "0")}`;
}

// Shown while POST /api/daily/start waits, which can take minutes if the server was asleep.
export default function DailyWaitNotice({ T, fontScale = 1, onCancel }) {
  const fs = (px) => Math.round(px * fontScale);
  const { seconds, isSlow } = useSlowNotice(true);

  return (
    <div
      data-testid="daily-wait"
      style={{ marginTop: 18, color: T.textMuted, fontSize: fs(13), textAlign: "center", maxWidth: 380 }}
    >
      <div role="status">{isSlow ? WAKING_UP_MESSAGE : "Opening today's Daily…"}</div>
      {isSlow && (
        <>
          <div style={{ marginTop: 4, fontFamily: "'JetBrains Mono', monospace" }}>{formatElapsed(seconds)}</div>
          <div style={{ marginTop: 4 }}>
            If this is your first try today, your time starts when the puzzle opens.
          </div>
        </>
      )}
      <button
        onClick={onCancel}
        style={{
          marginTop: 10,
          background: "transparent",
          color: T.text,
          border: `1px solid ${T.border}`,
          borderRadius: 8,
          padding: "8px 16px",
          fontWeight: 600,
          fontSize: fs(13),
        }}
      >
        Cancel
      </button>
    </div>
  );
}
