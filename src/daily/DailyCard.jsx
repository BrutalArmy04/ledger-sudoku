import React, { useEffect, useState } from "react";
import { fetchDailyMetadata } from "../lib/leaderboardClient.js";

export default function DailyCard({
  T,
  fontScale = 1,
  apiClient,
  persona,
  loading,
  onStartDaily,
  onLeaderboard,
}) {
  const [state, setState] = useState({ status: "loading", daily: null });
  const fs = (px) => Math.round(px * fontScale);

  useEffect(() => {
    let cancelled = false;

    async function load() {
      const res = await fetchDailyMetadata(apiClient);
      if (cancelled) return;
      if (res.ok) {
        setState({ status: "ready", daily: res.daily });
      } else {
        setState({ status: res.kind, daily: null });
      }
    }

    load();
    return () => {
      cancelled = true;
    };
  }, [apiClient]);

  if (state.status === "loading") {
    return (
      <div
        data-testid="daily-card"
        style={{ width: "100%", maxWidth: 380, marginTop: 14, textAlign: "center", fontSize: fs(12), color: T.textMuted }}
      >
        Checking today&apos;s Daily…
      </div>
    );
  }

  if (state.status === "not_found") {
    return (
      <div
        data-testid="daily-card"
        style={{ width: "100%", maxWidth: 380, marginTop: 14, textAlign: "center", fontSize: fs(13), color: T.textMuted }}
      >
        Today&apos;s Daily is not ready yet
      </div>
    );
  }

  if (state.status !== "ready" || !state.daily) {
    return (
      <div
        data-testid="daily-card"
        style={{ width: "100%", maxWidth: 380, marginTop: 14, textAlign: "center", fontSize: fs(13), color: T.textMuted }}
      >
        Daily unavailable
      </div>
    );
  }

  const { date, difficulty, clueCount } = state.daily;
  const playDisabled = loading || !persona;

  return (
    <div
      data-testid="daily-card"
      style={{
        width: "100%",
        maxWidth: 380,
        marginTop: 14,
        background: T.paper,
        border: `1px solid ${T.border}`,
        borderRadius: 10,
        padding: "14px 18px",
      }}
    >
      <div style={{ display: "flex", justifyContent: "space-between", alignItems: "baseline", marginBottom: 4 }}>
        <span
          style={{
            fontFamily: "'JetBrains Mono', monospace",
            fontSize: fs(11),
            letterSpacing: "0.1em",
            color: T.accent,
            fontWeight: 600,
          }}
        >
          DAILY PUZZLE · {date}
        </span>
        <span style={{ fontFamily: "'JetBrains Mono', monospace", fontSize: fs(12), color: T.textMuted }}>
          {difficulty} · {clueCount} clues
        </span>
      </div>

      {!persona && (
        <div style={{ fontSize: fs(12), color: T.textMuted, marginTop: 6 }}>
          Pick a persona to play
        </div>
      )}

      <div style={{ display: "flex", gap: 8, marginTop: 10 }}>
        <button
          onClick={onStartDaily}
          disabled={playDisabled}
          style={{
            flex: 1,
            background: playDisabled ? T.border : T.accent,
            color: playDisabled ? T.textMuted : "#fff",
            border: "none",
            borderRadius: 8,
            padding: "9px 14px",
            fontWeight: 600,
            fontSize: fs(14),
            cursor: playDisabled ? "default" : "pointer",
          }}
        >
          Play Daily
        </button>
        <button
          onClick={onLeaderboard}
          style={{
            background: "transparent",
            color: T.accent,
            border: `1px solid ${T.border}`,
            borderRadius: 8,
            padding: "9px 14px",
            fontWeight: 600,
            fontSize: fs(14),
          }}
        >
          Leaderboard
        </button>
      </div>
    </div>
  );
}
