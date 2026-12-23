import React, { useCallback, useEffect, useState } from "react";
import { fetchLeaderboard } from "../lib/leaderboardClient.js";
import { WAKING_UP_MESSAGE, useSlowNotice } from "../lib/useSlowNotice.js";

function formatTime(totalSeconds) {
  const safe = Math.max(0, Math.trunc(totalSeconds || 0));
  const m = Math.floor(safe / 60);
  const s = safe % 60;
  return `${m}:${s.toString().padStart(2, "0")}`;
}

export default function LeaderboardScreen({
  T,
  fontScale = 1,
  apiClient,
  currentDisplayName = null,
  onBack,
}) {
  const [state, setState] = useState({ status: "loading", leaderboard: null });
  const [reloadNonce, setReloadNonce] = useState(0);
  const { isSlow } = useSlowNotice(state.status === "loading");
  const fs = (px) => Math.round(px * fontScale);

  const retry = useCallback(() => {
    setState({ status: "loading", leaderboard: null });
    setReloadNonce((n) => n + 1);
  }, []);

  useEffect(() => {
    const controller = new AbortController();

    async function load() {
      const res = await fetchLeaderboard(apiClient, { signal: controller.signal });
      if (controller.signal.aborted) return;
      if (res.ok) {
        setState({ status: "ready", leaderboard: res.leaderboard });
      } else {
        setState({ status: res.kind, leaderboard: null });
      }
    }

    load();
    return () => controller.abort();
  }, [apiClient, reloadNonce]);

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
          onClick={onBack}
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
          ← Back
        </button>

        <h2 style={{ fontSize: fs(26), fontWeight: 700, margin: "0 0 6px" }}>Daily Leaderboard</h2>

        {state.status === "loading" && (
          <div style={{ marginTop: 18, color: T.textMuted, fontSize: fs(14) }}>
            {isSlow ? WAKING_UP_MESSAGE : "Loading leaderboard…"}
          </div>
        )}

        {state.status === "not_found" && (
          <div style={{ marginTop: 18, color: T.textMuted, fontSize: fs(14) }}>
            Today&apos;s Daily puzzle is not ready yet.
          </div>
        )}

        {["unavailable", "error", "timeout"].includes(state.status) && (
          <div style={{ marginTop: 18 }}>
            <div style={{ color: T.textMuted, fontSize: fs(14), marginBottom: 12 }}>
              {state.status === "timeout"
                ? "The server did not respond."
                : "Leaderboard is unavailable right now."}
            </div>
            <button
              onClick={retry}
              style={{
                background: T.accent,
                color: "#fff",
                border: "none",
                borderRadius: 8,
                padding: "8px 16px",
                fontWeight: 600,
                fontSize: fs(13),
              }}
            >
              Retry
            </button>
          </div>
        )}

        {state.status === "ready" && state.leaderboard && (
          <>
            <div
              style={{
                fontFamily: "'JetBrains Mono', monospace",
                fontSize: fs(12),
                color: T.textMuted,
                marginBottom: 18,
              }}
            >
              {state.leaderboard.date} · {state.leaderboard.difficulty} · {state.leaderboard.totalEntries}{" "}
              {state.leaderboard.totalEntries === 1 ? "entry" : "entries"}
            </div>

            {state.leaderboard.entries.length === 0 ? (
              <div
                style={{
                  padding: "20px 16px",
                  background: T.paper,
                  border: `1px solid ${T.border}`,
                  borderRadius: 10,
                  color: T.textMuted,
                  fontSize: fs(14),
                  textAlign: "center",
                }}
              >
                No verified scores yet today.
              </div>
            ) : (
              <div>
                {state.leaderboard.entries.map((entry) => {
                  const isCurrent = Boolean(currentDisplayName && entry.displayName === currentDisplayName);
                  return (
                    <div
                      key={`${entry.rank}-${entry.displayName}-${entry.submittedAtUtc}`}
                      data-rank={entry.rank}
                      data-current-user={isCurrent ? "true" : "false"}
                      style={{
                        display: "flex",
                        justifyContent: "space-between",
                        alignItems: "center",
                        padding: "10px 14px",
                        background: isCurrent ? T.accentSoft : T.paper,
                        border: `1px solid ${isCurrent ? T.accent : T.border}`,
                        borderRadius: 8,
                        marginBottom: 6,
                        fontSize: fs(14),
                      }}
                    >
                      <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
                        <span
                          style={{
                            fontFamily: "'JetBrains Mono', monospace",
                            fontWeight: 700,
                            color: isCurrent ? T.accent : T.textMuted,
                            minWidth: 26,
                          }}
                        >
                          #{entry.rank}
                        </span>
                        <span style={{ fontWeight: isCurrent ? 700 : 500 }}>
                          {entry.displayName}
                          {isCurrent && (
                            <span
                              style={{
                                marginLeft: 8,
                                fontSize: fs(11),
                                color: T.accent,
                                fontWeight: 600,
                              }}
                            >
                              (You)
                            </span>
                          )}
                        </span>
                      </div>
                      <span
                        style={{
                          fontFamily: "'JetBrains Mono', monospace",
                          fontWeight: 600,
                          color: isCurrent ? T.accent : T.textMuted,
                        }}
                      >
                        {formatTime(entry.elapsedSeconds)}
                      </span>
                    </div>
                  );
                })}
              </div>
            )}
          </>
        )}
      </div>
    </div>
  );
}
