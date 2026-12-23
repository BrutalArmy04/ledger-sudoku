import { parseGrid, serializeGrid } from "./gridFormat.js";
import { generateGameId } from "./syncQueue.js";

export const DEFAULT_POLL_INTERVAL_MS = 1000;
export const DEFAULT_MAX_POLLS = 10;

function defaultSleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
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

export async function startDailyPuzzle(client, { expectedOid } = {}) {
  if (!client || typeof client.isAvailable !== "function" || !client.isAvailable()) {
    return { ok: false, kind: "unavailable", message: "Daily puzzle is unavailable while offline." };
  }

  const res = await client.request("POST", "/api/daily/start", { auth: true, expectedOid });

  if (res.accountChanged) {
    return { ok: false, kind: "account_changed", message: "The account changed. Please try again." };
  }

  if (isSignInRefused(res)) {
    return {
      ok: false,
      kind: "sign_in_refused",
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

export async function submitAndPollDaily(
  client,
  { dailyPuzzleId, token, grid, clientSeconds = 0, gameId, expectedOid },
  {
    pollIntervalMs = DEFAULT_POLL_INTERVAL_MS,
    maxPolls = DEFAULT_MAX_POLLS,
    sleep = defaultSleep,
    generateId = generateGameId,
  } = {}
) {
  const id = typeof gameId === "string" && gameId.length > 0 ? gameId : generateId();

  if (!client || typeof client.isAvailable !== "function" || !client.isAvailable()) {
    return {
      status: "network_error",
      gameId: id,
      dailyPuzzleId,
      retryable: true,
      message: "Could not reach the server. Your board is kept — please retry.",
    };
  }

  let submittedGrid;
  try {
    submittedGrid = typeof grid === "string" ? grid : serializeGrid(grid);
  } catch {
    return {
      status: "rejected",
      gameId: id,
      dailyPuzzleId,
      message: "Board could not be serialized for submission.",
    };
  }

  const signedIn = { auth: true, expectedOid };
  const submitRes = await client.request("POST", "/api/daily/submit", {
    ...signedIn,
    body: {
      gameId: id,
      dailyPuzzleId,
      token,
      submittedGrid,
      clientSeconds: Math.max(0, Math.trunc(clientSeconds || 0)),
    },
  });

  if (submitRes.accountChanged) {
    return {
      status: "unauthenticated",
      gameId: id,
      dailyPuzzleId,
      retryable: true,
      message: "This Daily belongs to another account. Switch back to it, then retry.",
    };
  }

  if (isSignInRefused(submitRes)) {
    return {
      status: "network_error",
      gameId: id,
      dailyPuzzleId,
      retryable: true,
      message: "The server could not confirm your sign-in. Your board is kept — please retry.",
    };
  }

  if (submitRes.unauthenticated) {
    return {
      status: "unauthenticated",
      gameId: id,
      dailyPuzzleId,
      retryable: true,
      message: "Sign in to submit your Daily puzzle.",
    };
  }

  if (submitRes.status === 409) {
    // If a retry hit 409 because our earlier submission was already verified,
    // recover the verified server elapsed time from /status/{gameId}.
    const statusRes = await client.request("GET", `/api/daily/status/${id}`, signedIn);
    if (statusRes.ok && statusRes.data && statusRes.data.status === "verified") {
      return {
        status: "verified",
        gameId: id,
        dailyPuzzleId,
        serverElapsedSeconds: statusRes.data.serverElapsedSeconds,
        verifiedAtUtc: statusRes.data.verifiedAtUtc || null,
      };
    }
    return {
      status: "already_completed",
      gameId: id,
      dailyPuzzleId,
      message: "Already completed today.",
    };
  }

  if (submitRes.unavailable || submitRes.status === 0 || submitRes.status >= 500) {
    return {
      status: "network_error",
      gameId: id,
      dailyPuzzleId,
      retryable: true,
      message: "Could not reach the server. Your board is kept — please retry.",
    };
  }

  if (submitRes.status === 400) {
    return {
      status: "rejected",
      gameId: id,
      dailyPuzzleId,
      message: extractProblemMessage(submitRes.data) || "Submission was rejected by the server.",
    };
  }

  if (!submitRes.ok) {
    return {
      status: "network_error",
      gameId: id,
      dailyPuzzleId,
      retryable: true,
      message: "Submission failed. Please retry.",
    };
  }

  const polls = Math.max(1, Math.trunc(maxPolls));
  for (let attempt = 0; attempt < polls; attempt++) {
    if (attempt > 0) {
      await sleep(pollIntervalMs);
    }

    const statusRes = await client.request("GET", `/api/daily/status/${id}`, signedIn);

    if (statusRes.unauthenticated || statusRes.accountChanged) {
      return {
        status: "unauthenticated",
        gameId: id,
        dailyPuzzleId,
        message: "Sign in to check your Daily result.",
      };
    }

    if (statusRes.ok && statusRes.data && typeof statusRes.data === "object") {
      if (statusRes.data.status === "verified") {
        return {
          status: "verified",
          gameId: id,
          dailyPuzzleId,
          serverElapsedSeconds: statusRes.data.serverElapsedSeconds,
          verifiedAtUtc: statusRes.data.verifiedAtUtc || null,
        };
      }
      if (statusRes.data.status === "rejected") {
        return {
          status: "rejected",
          gameId: id,
          dailyPuzzleId,
          message: "Your submission was rejected during verification.",
        };
      }
    }
  }

  return {
    status: "pending_timeout",
    gameId: id,
    dailyPuzzleId,
    message: "Submitted — result pending.",
  };
}
