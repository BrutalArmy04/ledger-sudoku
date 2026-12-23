import { describe, expect, it, vi } from "vitest";
import { SERVER_WAKE_TIMEOUT_MS } from "./apiClient.js";
import {
  fetchDailyMetadata,
  fetchLeaderboard,
  parseDailyMetadata,
  parseLeaderboardResponse,
} from "./leaderboardClient.js";

describe("leaderboardClient: fetchDailyMetadata & parseDailyMetadata", () => {
  it("parses valid GET /api/daily metadata anonymously", async () => {
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        unavailable: false,
        data: {
          dailyPuzzleId: "pid-1",
          date: "2026-12-16",
          difficulty: "Hard",
          clueCount: 28,
        },
      }),
    };

    const res = await fetchDailyMetadata(client);
    expect(res).toEqual({
      ok: true,
      daily: {
        dailyPuzzleId: "pid-1",
        date: "2026-12-16",
        difficulty: "Hard",
        clueCount: 28,
      },
    });
    expect(client.request).toHaveBeenCalledWith("GET", "/api/daily", {
      auth: false,
      timeoutMs: SERVER_WAKE_TIMEOUT_MS,
    });
  });

  it("returns unavailable without calling request when client is unavailable", async () => {
    const client = { isAvailable: () => false, request: vi.fn() };
    expect(await fetchDailyMetadata(client)).toEqual({ ok: false, kind: "unavailable" });
    expect(client.request).not.toHaveBeenCalled();
  });

  it("maps 404, network error, and malformed payloads cleanly", async () => {
    const c404 = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: false, status: 404, data: null }),
    };
    expect(await fetchDailyMetadata(c404)).toEqual({ ok: false, kind: "not_found" });

    const cNet = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: false, status: 0, unavailable: true, data: null }),
    };
    expect(await fetchDailyMetadata(cNet)).toEqual({ ok: false, kind: "unavailable" });

    const cBad = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: true, status: 200, data: { dailyPuzzleId: "p1", clueCount: 5 } }),
    };
    expect(await fetchDailyMetadata(cBad)).toEqual({ ok: false, kind: "error" });
    expect(parseDailyMetadata(null)).toBeNull();
  });
});

describe("leaderboardClient: fetchLeaderboard & parseLeaderboardResponse", () => {
  it("parses valid GET /api/leaderboard responses anonymously", async () => {
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        unavailable: false,
        data: {
          date: "2026-12-16",
          dailyPuzzleId: "pid-1",
          difficulty: "Hard",
          totalEntries: 2,
          entries: [
            { rank: 1, displayName: "Alice", elapsedSeconds: 5, submittedAtUtc: "2026-12-16T20:21:13Z" },
            { rank: 2, displayName: "Bob", elapsedSeconds: 12, submittedAtUtc: "2026-12-16T20:25:00Z" },
          ],
        },
      }),
    };

    const res = await fetchLeaderboard(client);
    expect(res.ok).toBe(true);
    expect(res.leaderboard.totalEntries).toBe(2);
    expect(res.leaderboard.entries).toHaveLength(2);
    expect(res.leaderboard.entries[0]).toMatchObject({ rank: 1, displayName: "Alice", elapsedSeconds: 5 });
    expect(client.request).toHaveBeenCalledWith("GET", "/api/leaderboard?limit=50", {
      auth: false,
      timeoutMs: SERVER_WAKE_TIMEOUT_MS,
    });
  });

  it("handles unavailable client, 404, network error, and invalid entry shapes", async () => {
    const cOff = { isAvailable: () => false, request: vi.fn() };
    expect(await fetchLeaderboard(cOff)).toEqual({ ok: false, kind: "unavailable" });
    expect(cOff.request).not.toHaveBeenCalled();

    const c404 = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: false, status: 404, data: null }),
    };
    expect(await fetchLeaderboard(c404)).toEqual({ ok: false, kind: "not_found" });

    const cNet = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: false, status: 0, unavailable: true, data: null }),
    };
    expect(await fetchLeaderboard(cNet)).toEqual({ ok: false, kind: "unavailable" });

    expect(parseLeaderboardResponse(null)).toBeNull();
    expect(
      parseLeaderboardResponse({
        date: "2026-12-16",
        dailyPuzzleId: "pid-1",
        difficulty: "Hard",
        totalEntries: 1,
        entries: [{ rank: 0, displayName: "BadRank", elapsedSeconds: 1, submittedAtUtc: "2026-12-16T00:00:00Z" }],
      })
    ).toBeNull();
  });
});

describe("leaderboardClient: slow server", () => {
  it.each([fetchDailyMetadata, fetchLeaderboard])("reports a timeout and passes Cancel on", async (load) => {
    const { signal } = new AbortController();
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: false, status: 0, data: null, unavailable: true, timedOut: true }),
    };

    expect(await load(client, { signal })).toEqual({ ok: false, kind: "timeout" });
    expect(client.request.mock.calls[0][2].signal).toBe(signal);
  });
});
