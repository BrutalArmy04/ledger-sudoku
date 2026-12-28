import { SERVER_WAKE_TIMEOUT_MS } from "./apiClient.js";

export function parseDailyMetadata(data) {
  if (!data || typeof data !== "object" || Array.isArray(data)) return null;
  const { dailyPuzzleId, date, difficulty, clueCount } = data;
  if (
    typeof dailyPuzzleId !== "string" ||
    !dailyPuzzleId.trim() ||
    typeof date !== "string" ||
    !date.trim() ||
    typeof difficulty !== "string" ||
    !difficulty.trim() ||
    !Number.isInteger(clueCount) ||
    clueCount < 17 ||
    clueCount > 81
  ) {
    return null;
  }
  return { dailyPuzzleId, date, difficulty, clueCount };
}

export function parseLeaderboardResponse(data) {
  if (!data || typeof data !== "object" || Array.isArray(data)) return null;
  const { date, dailyPuzzleId, difficulty, totalEntries, entries } = data;
  if (
    typeof date !== "string" ||
    !date.trim() ||
    typeof dailyPuzzleId !== "string" ||
    !dailyPuzzleId.trim() ||
    typeof difficulty !== "string" ||
    !difficulty.trim() ||
    !Number.isInteger(totalEntries) ||
    totalEntries < 0 ||
    !Array.isArray(entries)
  ) {
    return null;
  }

  const parsedEntries = [];
  for (const item of entries) {
    if (!item || typeof item !== "object" || Array.isArray(item)) return null;
    const { rank, displayName, elapsedSeconds, submittedAtUtc } = item;
    if (
      !Number.isInteger(rank) ||
      rank < 1 ||
      typeof displayName !== "string" ||
      !displayName.trim() ||
      !Number.isInteger(elapsedSeconds) ||
      elapsedSeconds < 0 ||
      typeof submittedAtUtc !== "string" ||
      !submittedAtUtc.trim()
    ) {
      return null;
    }
    parsedEntries.push({ rank, displayName, elapsedSeconds, submittedAtUtc });
  }

  return {
    date,
    dailyPuzzleId,
    difficulty,
    totalEntries,
    entries: parsedEntries,
  };
}

export async function fetchDailyMetadata(client, { signal } = {}) {
  if (!client || typeof client.isAvailable !== "function" || !client.isAvailable()) {
    return { ok: false, kind: "unavailable" };
  }

  const res = await client.request("GET", "/api/daily", {
    auth: false,
    timeoutMs: SERVER_WAKE_TIMEOUT_MS,
    signal,
  });
  if (res?.timedOut) {
    return { ok: false, kind: "timeout" };
  }
  if (!res || res.unavailable || res.status === 0) {
    return { ok: false, kind: "unavailable" };
  }
  if (res.status === 404) {
    return { ok: false, kind: "not_found" };
  }
  if (!res.ok) {
    return { ok: false, kind: "error" };
  }

  const daily = parseDailyMetadata(res.data);
  if (!daily) {
    return { ok: false, kind: "error" };
  }
  return { ok: true, daily };
}

export async function fetchLeaderboard(client, { limit = 50, signal } = {}) {
  if (!client || typeof client.isAvailable !== "function" || !client.isAvailable()) {
    return { ok: false, kind: "unavailable" };
  }

  const safeLimit = Number.isInteger(limit) && limit >= 1 && limit <= 100 ? limit : 50;
  const res = await client.request("GET", `/api/leaderboard?limit=${safeLimit}`, {
    auth: false,
    timeoutMs: SERVER_WAKE_TIMEOUT_MS,
    signal,
  });
  if (res?.timedOut) {
    return { ok: false, kind: "timeout" };
  }
  if (!res || res.unavailable || res.status === 0) {
    return { ok: false, kind: "unavailable" };
  }
  if (res.status === 404) {
    return { ok: false, kind: "not_found" };
  }
  if (!res.ok) {
    return { ok: false, kind: "error" };
  }

  const leaderboard = parseLeaderboardResponse(res.data);
  if (!leaderboard) {
    return { ok: false, kind: "error" };
  }
  return { ok: true, leaderboard };
}
