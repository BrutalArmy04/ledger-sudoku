import React from "react";
import { useSlowNotice } from "../lib/useSlowNotice.js";

function formatTime(totalSeconds) {
  const safe = Math.max(0, Math.trunc(totalSeconds || 0));
  const m = Math.floor(safe / 60);
  const s = safe % 60;
  return `${m}:${s.toString().padStart(2, "0")}`;
}

export default function DailyResultOverlay({
  T,
  themeMode,
  fontScale = 1,
  difficulty,
  outcome,
  sessionEnded = false,
  onRetry,
  onCancel,
  onLeaderboard,
  onMenu,
}) {
  const fs = (px) => Math.round(px * fontScale);
  const status = outcome?.status || "submitting";
  const phase = outcome?.phase ?? null;
  const { isSlow } = useSlowNotice(status === "submitting", phase);

  let heading = "Verifying…";
  let body = "Checking your Daily solution with the server.";
  let timeText = null;
  let headingColor = T.accent;

  if (status === "submitting" && phase === "submitting") {
    heading = "Submitting…";
    body = isSlow
      ? "Submitting your solution. The server is waking up."
      : "Submitting your solution.";
  } else if (status === "submitting" && phase === "checking") {
    heading = "Checking…";
    body = isSlow
      ? "Checking whether the server already has your solution. The server is waking up."
      : "Checking whether the server already has your solution.";
  } else if (status === "verified") {
    heading = "Daily Verified";
    timeText = formatTime(outcome.serverElapsedSeconds);
    body = `Official server time · ${difficulty}`;
  } else if (status === "rejected") {
    heading = "Submission Rejected";
    headingColor = T.error;
    body = outcome.message || "Your submission was rejected during verification.";
  } else if (status === "pending_timeout") {
    heading = "Submitted";
    body = outcome.message || "Submitted — result pending.";
  } else if (status === "already_completed") {
    heading = "Already Completed";
    body = outcome.message || "Already completed today.";
  } else if (status === "unauthenticated") {
    heading = "Sign In Required";
    headingColor = T.error;
    body = sessionEnded
      ? "Your session has ended. Your board is kept: open the game in another tab, sign in there, then press Retry here."
      : outcome.message || "Sign in to submit your Daily puzzle.";
  } else if (status === "unconfirmed") {
    heading = "Not Confirmed Yet";
    body = outcome.message;
  } else if (status === "network_error") {
    heading = "Could Not Submit";
    headingColor = T.error;
    body = outcome.message || "Could not reach the server. Your board is kept — please retry.";
  }

  return (
    <div
      style={{
        position: "absolute",
        inset: 0,
        background: themeMode === "light" ? "rgba(247,246,243,0.96)" : "rgba(21,20,15,0.96)",
        borderRadius: 10,
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        zIndex: 5,
        flexDirection: "column",
        gap: 10,
        textAlign: "center",
        padding: 20,
      }}
    >
      <div style={{ fontSize: fs(24), fontWeight: 700, color: headingColor }}>{heading}</div>
      {timeText !== null && (
        <div style={{ fontFamily: "'JetBrains Mono', monospace", fontSize: fs(20), fontWeight: 700 }}>
          {timeText}
        </div>
      )}
      <div style={{ fontSize: fs(13), color: T.textMuted, maxWidth: 280 }}>{body}</div>

      <div style={{ display: "flex", gap: 10, marginTop: 8, flexWrap: "wrap", justifyContent: "center" }}>
        {outcome?.retryable && onRetry && (
          <button
            onClick={onRetry}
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
            Retry
          </button>
        )}
        {(status === "verified" || status === "already_completed") && onLeaderboard && (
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
            Leaderboard
          </button>
        )}
        {status === "submitting" && isSlow && onCancel && (
          <button
            onClick={onCancel}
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
            Cancel
          </button>
        )}
        {status !== "submitting" && (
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
        )}
      </div>
    </div>
  );
}
