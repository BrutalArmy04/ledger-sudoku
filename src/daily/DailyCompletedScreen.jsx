import React from "react";

export default function DailyCompletedScreen({
  T,
  fontScale = 1,
  date,
  difficulty,
  onLeaderboard,
  onMenu,
}) {
  const fs = (px) => Math.round(px * fontScale);

  return (
    <div
      style={{
        minHeight: "100%",
        background: T.bg,
        color: T.text,
        fontFamily: "'Inter', system-ui, sans-serif",
        padding: "32px 20px 40px",
        display: "flex",
        flexDirection: "column",
        alignItems: "center",
      }}
    >
      <div style={{ width: "100%", maxWidth: 420 }}>
        <button
          onClick={onMenu}
          style={{
            background: "none",
            border: "none",
            color: T.accent,
            fontSize: fs(14),
            fontWeight: 600,
            marginBottom: 18,
            padding: 0,
          }}
        >
          ← Menu
        </button>

        <div
          style={{
            background: T.paper,
            border: `1px solid ${T.border}`,
            borderRadius: 12,
            padding: "28px 22px",
            textAlign: "center",
          }}
        >
          <div
            style={{
              fontFamily: "'JetBrains Mono', monospace",
              fontSize: fs(12),
              letterSpacing: "0.12em",
              color: T.accent,
              fontWeight: 600,
              marginBottom: 8,
            }}
          >
            DAILY PUZZLE · {date}
          </div>
          <h2 style={{ fontSize: fs(24), fontWeight: 700, margin: "0 0 8px" }}>Completed today</h2>
          <p style={{ fontSize: fs(14), color: T.textMuted, margin: "0 0 20px" }}>
            You already have a verified {difficulty} score for today&apos;s Daily puzzle.
          </p>
          <div style={{ display: "flex", gap: 10, justifyContent: "center", flexWrap: "wrap" }}>
            {onLeaderboard && (
              <button
                onClick={onLeaderboard}
                style={{
                  background: T.accent,
                  color: "#fff",
                  border: "none",
                  borderRadius: 8,
                  padding: "10px 20px",
                  fontWeight: 600,
                  fontSize: fs(14),
                }}
              >
                View Leaderboard
              </button>
            )}
            <button
              onClick={onMenu}
              style={{
                background: "transparent",
                color: T.text,
                border: `1px solid ${T.border}`,
                borderRadius: 8,
                padding: "10px 18px",
                fontWeight: 600,
                fontSize: fs(14),
              }}
            >
              Back to Menu
            </button>
          </div>
        </div>
      </div>
    </div>
  );
}
