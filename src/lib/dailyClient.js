import { SERVER_WAKE_TIMEOUT_MS } from "./apiClient.js";
import { parseGrid, serializeGrid } from "./gridFormat.js";
import { generateGameId } from "./syncQueue.js";

export const DEFAULT_POLL_INTERVAL_MS = 1000;
export const DEFAULT_MAX_POLLS = 10;

function defaultSleep(ms, signal) {
  return new Promise((resolve) => {
    const timer = setTimeout(resolve, ms);
    signal?.addEventListener(
      "abort",
      () => {
        clearTimeout(timer);
        resolve();
      },
      { once: true }
    );
  });
}

function extractProblemMessage(data) {
  if (!data || typeof data !== "object") return null;
  if (typeof data.detail === "string" && data.detail.trim()) return data.detail.trim();
  if (data.errors && typeof data.errors === "object") {
    const firstList = Object.values(data.errors).find((v) => Array.isArray(v) && v.length > 0);
    if (firstList && typeof firstList[0] === "string") return firstList[0];
  }
  if (typeof data.title === "string" && data.title.trim()) return data.title.trim();
  return null;
}

// The server refused a token that this device sent. The account may be fine: the API also
// answers 401 while it cannot reach the sign-in service.
function isSignInRefused(res) {
  return !res.unauthenticated && (res.status === 401 || res.status === 403);
}

// `ensureSession` checks, before anything is opened, that the sign-in lasts long enough.
export async function startDailyPuzzle(client, { expectedOid, signal, ensureSession } = {}) {
  if (!client || typeof client.isAvailable !== "function" || !client.isAvailable()) {
    return { ok: false, kind: "unavailable", message: "Daily puzzle is unavailable while offline." };
  }

  if (ensureSession) {
    const session = await ensureSession({ signal });
    if (!session.ok) return session;
  }

  const res = await client.request("POST", "/api/daily/start", {
    auth: true,
    expectedOid,
    timeoutMs: SERVER_WAKE_TIMEOUT_MS,
    signal,
  });

  // Without an answer the attempt may exist all the same. Starting again returns that attempt.
  if (res.cancelled) {
    return {
      ok: false,
      kind: "cancelled",
      message: "Cancelled. If the puzzle had already opened on the server, your time is running.",
    };
  }

  if (res.timedOut) {
    return {
      ok: false,
      kind: "timeout",
      retryable: true,
      message:
        "The server did not respond. If the puzzle had already opened there, your time is running.",
    };
  }

  if (res.accountChanged) {
    return { ok: false, kind: "account_changed", message: "The account changed. Please try again." };
  }

  if (isSignInRefused(res)) {
    return {
      ok: false,
      kind: "sign_in_refused",
      retryable: true,
      message: "The server could not confirm your sign-in. Please try again.",
    };
  }

  if (res.unauthenticated) {
    return {
      ok: false,
      kind: "unauthenticated",
      message: "Sign in to play today's Daily puzzle.",
    };
  }

  if (res.unavailable || res.status === 0) {
    return {
      ok: false,
      kind: "unavailable",
      retryable: true,
      message: "Daily puzzle is unavailable while offline.",
    };
  }

  if (res.status === 404) {
    return {
      ok: false,
      kind: "not_found",
      message: "Today's Daily puzzle is not available yet.",
    };
  }

  if (!res.ok || !res.data || typeof res.data !== "object") {
    return {
      ok: false,
      kind: "error",
      status: res.status,
      message: extractProblemMessage(res.data) || "Could not start today's Daily puzzle.",
    };
  }

  const {
    dailyPuzzleId,
    date,
    difficulty,
    clueCount,
    clues,
    startedAtUtc,
    expiresAtUtc,
    token,
    completed,
  } = res.data;

  if (
    typeof dailyPuzzleId !== "string" ||
    !dailyPuzzleId ||
    typeof date !== "string" ||
    typeof difficulty !== "string" ||
    typeof startedAtUtc !== "string" ||
    typeof token !== "string" ||
    !token
  ) {
    return { ok: false, kind: "error", message: "Received an invalid Daily puzzle response." };
  }

  let puzzle;
  try {
    puzzle = parseGrid(clues);
  } catch {
    return { ok: false, kind: "error", message: "Received invalid Daily puzzle clues." };
  }

  return {
    ok: true,
    session: {
      dailyPuzzleId,
      date,
      difficulty,
      clueCount: Number.isInteger(clueCount) ? clueCount : 0,
      puzzle,
      startedAtUtc,
      expiresAtUtc: typeof expiresAtUtc === "string" ? expiresAtUtc : null,
      token,
      completed: completed === true,
      ownerOid: expectedOid ?? null,
    },
  };
}

// Sends a solved Daily and waits for the result.
// `checkFirst` is for a retry: an earlier attempt without an answer may still have been accepted,
// so the server is asked about this `gameId` before anything is sent again.
// `onPhase` reports what is being waited for: "checking", "submitting" or "verifying".
export async function submitAndPollDaily(
  client,
  { dailyPuzzleId, token, grid, clientSeconds = 0, gameId, expectedOid },
  {
    pollIntervalMs = DEFAULT_POLL_INTERVAL_MS,
    maxPolls = DEFAULT_MAX_POLLS,
    sleep = defaultSleep,
    generateId = generateGameId,
    checkFirst = false,
    signal = null,
    onPhase = () => {},
  } = {}
) {
  const id = typeof gameId === "string" && gameId.length > 0 ? gameId : generateId();
  const outcome = (status, details) => ({ status, gameId: id, dailyPuzzleId, ...details });
  const signedIn = { auth: true, expectedOid, signal };
  const getStatus = (options) =>
    client.request("GET", `/api/daily/status/${id}`, { ...signedIn, ...options });

  if (!client || typeof client.isAvailable !== "function" || !client.isAvailable()) {
    return outcome("network_error", {
      retryable: true,
      message: "Could not reach the server. Your board is kept — please retry.",
    });
  }

  let submittedGrid;
  try {
    submittedGrid = typeof grid === "string" ? grid : serializeGrid(grid);
  } catch {
    return outcome("rejected", { message: "Board could not be serialized for submission." });
  }

  // The final result in a status response, or null.
  function finalResult(res) {
    if (!res.ok || !res.data || typeof res.data !== "object") return null;
    if (res.data.status === "verified") {
      return outcome("verified", {
        serverElapsedSeconds: res.data.serverElapsedSeconds,
        verifiedAtUtc: res.data.verifiedAtUtc || null,
      });
    }
    if (res.data.status === "rejected") {
      return outcome("rejected", { message: "Your submission was rejected during verification." });
    }
    return null;
  }

  // The request brought no usable answer. The board and the game id stay, so all of these can be retried.
  function notAnswered(res) {
    if (res.cancelled) {
      return outcome("unconfirmed", {
        retryable: true,
        message: "Stopped waiting. The server may already have your solution. Retry checks that first.",
      });
    }
    if (res.timedOut) {
      return outcome("unconfirmed", {
        retryable: true,
        message: "The server did not respond. It may already have your solution. Retry checks that first.",
      });
    }
    if (res.accountChanged) {
      return outcome("unauthenticated", {
        retryable: true,
        message: "This Daily belongs to another account. Switch back to it, then retry.",
      });
    }
    if (isSignInRefused(res)) {
      return outcome("network_error", {
        retryable: true,
        message: "The server could not confirm your sign-in. Your board is kept — please retry.",
      });
    }
    if (res.unauthenticated) {
      return outcome("unauthenticated", {
        retryable: true,
        message: "Sign in to submit your Daily puzzle.",
      });
    }
    if (res.unavailable || res.status === 0 || res.status >= 500) {
      return outcome("network_error", {
        retryable: true,
        message: "Could not reach the server. Your board is kept — please retry.",
      });
    }
    return outcome("network_error", { retryable: true, message: "Submission failed. Please retry." });
  }

  // Resolves to the final result, or to null if there is none yet.
  async function waitForResult() {
    onPhase("verifying");
    const polls = Math.max(1, Math.trunc(maxPolls));
    for (let attempt = 0; attempt < polls; attempt++) {
      if (attempt > 0) {
        await sleep(pollIntervalMs, signal);
      }
      if (signal?.aborted) return null;

      const statusRes = await getStatus();
      if (statusRes.unauthenticated || statusRes.accountChanged) {
        return outcome("unauthenticated", {
          retryable: true,
          message: "Sign in to check your Daily result.",
        });
      }

      const result = finalResult(statusRes);
      if (result) return result;
    }
    return null;
  }

  if (checkFirst) {
    onPhase("checking");
    const statusRes = await getStatus({ timeoutMs: SERVER_WAKE_TIMEOUT_MS });
    const known = finalResult(statusRes);
    if (known) return known;

    if (statusRes.ok && statusRes.data?.status === "pending") {
      const result = await waitForResult();
      if (result) return result;
      if (signal?.aborted) return notAnswered({ cancelled: true });
      // Still pending: the server may have noted the attempt but stopped before queueing it.
      // Sending it again is safe, because the server scores each Daily only once per player.
    } else if (statusRes.status !== 404) {
      return notAnswered(statusRes);
    }
  }

  onPhase("submitting");
  const submitRes = await client.request("POST", "/api/daily/submit", {
    ...signedIn,
    timeoutMs: SERVER_WAKE_TIMEOUT_MS,
    body: {
      gameId: id,
      dailyPuzzleId,
      token,
      submittedGrid,
      clientSeconds: Math.max(0, Math.trunc(clientSeconds || 0)),
    },
  });

  if (submitRes.status === 409) {
    // If a retry hit 409 because our earlier submission was already verified,
    // recover the verified server elapsed time from /status/{gameId}.
    const result = finalResult(await getStatus());
    return result?.status === "verified"
      ? result
      : outcome("already_completed", { message: "Already completed today." });
  }

  if (submitRes.status === 400) {
    return outcome("rejected", {
      message: extractProblemMessage(submitRes.data) || "Submission was rejected by the server.",
    });
  }

  if (!submitRes.ok) return notAnswered(submitRes);

  return (await waitForResult()) ?? outcome("pending_timeout", { message: "Submitted — result pending." });
}
