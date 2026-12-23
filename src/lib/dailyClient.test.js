import { afterEach, describe, expect, it, vi } from "vitest";
import { SERVER_WAKE_TIMEOUT_MS } from "./apiClient.js";
import { parseGrid } from "./gridFormat.js";
import { startDailyPuzzle, submitAndPollDaily } from "./dailyClient.js";

const VALID_CLUES =
  "530070000600195000098000060800060003400803001700020006060000280000419005000080079";
const VALID_SOLUTION =
  "534678912672195348198342567859761423426853791713924856961537284287419635345286179";

afterEach(() => {
  vi.useRealTimers();
});

describe("dailyClient: startDailyPuzzle", () => {
  it("parses a 200 /api/daily/start response including completed flag", async () => {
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
          clues: VALID_CLUES,
          startedAtUtc: "2026-12-16T20:00:00Z",
          expiresAtUtc: "2026-12-17T20:00:00Z",
          token: "tok.sig",
          completed: true,
        },
      }),
    };

    const res = await startDailyPuzzle(client);
    expect(res.ok).toBe(true);
    expect(res.session.dailyPuzzleId).toBe("pid-1");
    expect(res.session.completed).toBe(true);
    expect(res.session.puzzle).toHaveLength(9);
    expect(client.request).toHaveBeenCalledWith("POST", "/api/daily/start", {
      auth: true,
      timeoutMs: SERVER_WAKE_TIMEOUT_MS,
    });
  });

  it("opens nothing when the sign-in would not last long enough", async () => {
    const client = { isAvailable: () => true, request: vi.fn() };
    const refusal = { ok: false, kind: "session_too_short", message: "Sign in again." };
    const ensureSession = vi.fn(async () => refusal);
    const { signal } = new AbortController();

    expect(await startDailyPuzzle(client, { signal, ensureSession })).toEqual(refusal);
    expect(ensureSession).toHaveBeenCalledWith({ signal });
    expect(client.request).not.toHaveBeenCalled();

    client.request.mockResolvedValue({ ok: false, status: 404, data: null });
    await startDailyPuzzle(client, { ensureSession: async () => ({ ok: true }) });
    expect(client.request).toHaveBeenCalledTimes(1);
  });

  it("handles 401 unauthenticated, 404 not found, offline unavailable, and bad clues", async () => {
    const c401 = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: false, status: 401, data: null, unauthenticated: true }),
    };
    expect(await startDailyPuzzle(c401)).toMatchObject({ ok: false, kind: "unauthenticated" });

    const c404 = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: false, status: 404, data: null }),
    };
    expect(await startDailyPuzzle(c404)).toMatchObject({ ok: false, kind: "not_found" });

    const cOffline = { isAvailable: () => false, request: vi.fn() };
    expect(await startDailyPuzzle(cOffline)).toMatchObject({ ok: false, kind: "unavailable" });
    expect(cOffline.request).not.toHaveBeenCalled();

    const cBadClues = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({
        ok: true,
        status: 200,
        data: {
          dailyPuzzleId: "pid-1",
          date: "2026-12-16",
          difficulty: "Hard",
          clueCount: 28,
          clues: "too-short",
          startedAtUtc: "2026-12-16T20:00:00Z",
          token: "tok.sig",
          completed: false,
        },
      }),
    };
    expect(await startDailyPuzzle(cBadClues)).toMatchObject({ ok: false, kind: "error" });
  });
});

describe("dailyClient: accounts", () => {
  const respond = (...responses) => ({
    isAvailable: () => true,
    request: vi.fn().mockImplementation(async () => responses.shift()),
  });
  const submitArgs = {
    dailyPuzzleId: "pid-1",
    token: "tok.sig",
    grid: VALID_SOLUTION,
    gameId: "game-1",
    expectedOid: "dev-alice",
  };
  const fast = { sleep: async () => {} };

  it("binds start to the account and remembers it in the session", async () => {
    const client = respond({
      ok: true,
      status: 200,
      data: {
        dailyPuzzleId: "pid-1",
        date: "2026-12-16",
        difficulty: "Hard",
        clues: VALID_CLUES,
        startedAtUtc: "2026-12-16T20:00:00Z",
        token: "tok.sig",
      },
    });

    const res = await startDailyPuzzle(client, { expectedOid: "dev-alice" });
    expect(res.session.ownerOid).toBe("dev-alice");
    expect(client.request.mock.calls[0][2]).toMatchObject({ auth: true, expectedOid: "dev-alice" });
  });

  it("binds submit and every status check to the account", async () => {
    const client = respond(
      { ok: true, status: 202, data: { status: "queued" } },
      { ok: true, status: 200, data: { status: "verified", serverElapsedSeconds: 5 } }
    );

    expect(await submitAndPollDaily(client, submitArgs, fast)).toMatchObject({ status: "verified" });
    expect(client.request.mock.calls.map((call) => call[2].expectedOid)).toEqual(["dev-alice", "dev-alice"]);
  });

  it.each([401, 403])("a %i from the server does not say that the user is signed out", async (status) => {
    const refused = { ok: false, status, data: null, unavailable: false };

    const started = await startDailyPuzzle(respond(refused));
    expect(started).toMatchObject({ ok: false, kind: "sign_in_refused" });

    const submitted = await submitAndPollDaily(respond(refused), submitArgs, fast);
    expect(submitted).toMatchObject({ status: "network_error", retryable: true, gameId: "game-1" });
  });

  it.each([401, 403])("a %i while waiting for the result keeps waiting", async (status) => {
    const client = respond(
      { ok: true, status: 202, data: { status: "queued" } },
      { ok: false, status, data: null, unavailable: false },
      { ok: true, status: 200, data: { status: "verified", serverElapsedSeconds: 5 } }
    );

    expect(await submitAndPollDaily(client, submitArgs, fast)).toMatchObject({ status: "verified" });
  });

  it("an account change keeps the solution and can be retried", async () => {
    const changed = { ok: false, status: 0, data: null, unavailable: false, accountChanged: true };

    expect(await startDailyPuzzle(respond(changed))).toMatchObject({ ok: false, kind: "account_changed" });
    expect(await submitAndPollDaily(respond(changed), submitArgs, fast)).toMatchObject({
      status: "unauthenticated",
      retryable: true,
      gameId: "game-1",
    });
  });
});

describe("dailyClient: submitAndPollDaily (with fake timers)", () => {
  const baseArgs = {
    dailyPuzzleId: "pid-1",
    token: "tok.sig",
    grid: parseGrid(VALID_SOLUTION),
    clientSeconds: 42,
    gameId: "game-1",
  };

  it("polls every 1s until verified and returns serverElapsedSeconds from status", async () => {
    vi.useFakeTimers();

    const responses = [
      { ok: true, status: 202, data: { gameId: "game-1", status: "queued", serverElapsedSeconds: 47 } },
      { ok: true, status: 200, data: { gameId: "game-1", status: "pending" } },
      { ok: true, status: 200, data: { gameId: "game-1", status: "pending" } },
      {
        ok: true,
        status: 200,
        data: {
          gameId: "game-1",
          dailyPuzzleId: "pid-1",
          status: "verified",
          serverElapsedSeconds: 47,
          verifiedAtUtc: "2026-12-16T20:00:47Z",
        },
      },
    ];
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockImplementation(async () => responses.shift()),
    };

    const promise = submitAndPollDaily(client, baseArgs);
    await vi.advanceTimersByTimeAsync(2000);
    const result = await promise;

    expect(result).toEqual({
      status: "verified",
      gameId: "game-1",
      dailyPuzzleId: "pid-1",
      serverElapsedSeconds: 47,
      verifiedAtUtc: "2026-12-16T20:00:47Z",
    });
    // 1 POST submit + 3 GET status polls
    expect(client.request).toHaveBeenCalledTimes(4);
    expect(client.request.mock.calls[0][1]).toBe("/api/daily/submit");
    expect(client.request.mock.calls[1][1]).toBe("/api/daily/status/game-1");
  });

  it("stops immediately when status becomes rejected", async () => {
    vi.useFakeTimers();

    const responses = [
      { ok: true, status: 202, data: { gameId: "game-1", status: "queued" } },
      { ok: true, status: 200, data: { gameId: "game-1", status: "pending" } },
      { ok: true, status: 200, data: { gameId: "game-1", status: "rejected" } },
    ];
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockImplementation(async () => responses.shift()),
    };

    const promise = submitAndPollDaily(client, baseArgs);
    await vi.advanceTimersByTimeAsync(1000);
    const result = await promise;

    expect(result).toMatchObject({ status: "rejected", gameId: "game-1" });
    expect(client.request).toHaveBeenCalledTimes(3);
  });

  it("returns pending_timeout after exactly 10 polls (9 x 1s intervals)", async () => {
    vi.useFakeTimers();

    let calls = 0;
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockImplementation(async () => {
        calls += 1;
        if (calls === 1) return { ok: true, status: 202, data: { status: "queued" } };
        return { ok: true, status: 200, data: { status: "pending" } };
      }),
    };

    const promise = submitAndPollDaily(client, baseArgs);
    await vi.advanceTimersByTimeAsync(10_000);
    const result = await promise;

    expect(result).toMatchObject({
      status: "pending_timeout",
      gameId: "game-1",
      message: "Submitted — result pending.",
    });
    // 1 POST submit + 10 GET status polls
    expect(client.request).toHaveBeenCalledTimes(11);
  });

  it("maps 401, 400, and network error without polling", async () => {
    const cases = [
      [{ ok: false, status: 401, data: null, unauthenticated: true }, "unauthenticated"],
      [{ ok: false, status: 400, data: { errors: { token: ["Invalid token"] } } }, "rejected"],
      [{ ok: false, status: 0, data: null, unavailable: true }, "network_error"],
    ];

    for (const [submitResponse, expectedStatus] of cases) {
      const client = {
        isAvailable: () => true,
        request: vi.fn().mockResolvedValue(submitResponse),
      };
      const result = await submitAndPollDaily(client, baseArgs);
      expect(result.status).toBe(expectedStatus);
      expect(client.request).toHaveBeenCalledTimes(1);
    }
  });

  it("reuses the caller-provided gameId on retry and resolves 409 via /status/{gameId}", async () => {
    // Retry #1 fails with network error; Retry #2 sends the exact same gameId and gets 409,
    // then checks /api/daily/status/{gameId} -> verified -> returns verified with serverElapsedSeconds.
    const responses = [
      { ok: false, status: 0, data: null, unavailable: true },
      { ok: false, status: 409, data: { detail: "Already scored" } },
      {
        ok: true,
        status: 200,
        data: {
          gameId: "stable-daily-id",
          dailyPuzzleId: "pid-1",
          status: "verified",
          serverElapsedSeconds: 51,
          verifiedAtUtc: "2026-12-16T20:00:51Z",
        },
      },
    ];
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockImplementation(async () => responses.shift()),
    };

    const args = { ...baseArgs, gameId: "stable-daily-id" };
    const first = await submitAndPollDaily(client, args);
    expect(first).toMatchObject({ status: "network_error", gameId: "stable-daily-id", retryable: true });

    const retry = await submitAndPollDaily(client, args);
    expect(retry).toEqual({
      status: "verified",
      gameId: "stable-daily-id",
      dailyPuzzleId: "pid-1",
      serverElapsedSeconds: 51,
      verifiedAtUtc: "2026-12-16T20:00:51Z",
    });
    expect(client.request.mock.calls[0][2].body.gameId).toBe("stable-daily-id");
    expect(client.request.mock.calls[1][2].body.gameId).toBe("stable-daily-id");
    expect(client.request.mock.calls[2][1]).toBe("/api/daily/status/stable-daily-id");
  });

  it("returns already_completed when 409 is followed by 404 on /status/{gameId}", async () => {
    const responses = [
      { ok: false, status: 409, data: { detail: "Already scored" } },
      { ok: false, status: 404, data: null },
    ];
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockImplementation(async () => responses.shift()),
    };

    const result = await submitAndPollDaily(client, { ...baseArgs, gameId: "other-id" });
    expect(result).toMatchObject({
      status: "already_completed",
      gameId: "other-id",
      message: "Already completed today.",
    });
    expect(client.request).toHaveBeenCalledTimes(2);
    expect(client.request.mock.calls[1][1]).toBe("/api/daily/status/other-id");
  });
});

describe("dailyClient: no answer, Cancel and Retry", () => {
  const NO_ANSWER = { ok: false, status: 0, data: null, unavailable: true };
  const TIMED_OUT = { ...NO_ANSWER, timedOut: true };
  const CANCELLED = { ...NO_ANSWER, cancelled: true };
  const NOT_FOUND = { ok: false, status: 404, data: null };
  const QUEUED = { ok: true, status: 202, data: { status: "queued" } };
  const PENDING = { ok: true, status: 200, data: { status: "pending" } };
  const REJECTED = { ok: true, status: 200, data: { status: "rejected" } };
  const VERIFIED = { ok: true, status: 200, data: { status: "verified", serverElapsedSeconds: 61 } };

  const args = {
    dailyPuzzleId: "pid-1",
    token: "tok.sig",
    grid: VALID_SOLUTION,
    clientSeconds: 60,
    gameId: "stable-id",
    expectedOid: "dev-alice",
  };

  function clientWith(...responses) {
    return {
      isAvailable: () => true,
      request: vi.fn().mockImplementation(async () => responses.shift() ?? PENDING),
    };
  }
  const calls = (client) => client.request.mock.calls.map(([method, path]) => `${method} ${path}`);
  const SUBMIT = "POST /api/daily/submit";
  const STATUS = "GET /api/daily/status/stable-id";
  const submit = (client, options) =>
    submitAndPollDaily(client, args, { sleep: async () => {}, maxPolls: 2, ...options });

  it.each([
    ["Cancel", CANCELLED],
    ["a timeout", TIMED_OUT],
  ])("%s leaves the submission unconfirmed, never rejected or timed", async (_name, response) => {
    const client = clientWith(response);
    const result = await submit(client);

    expect(result).toMatchObject({ status: "unconfirmed", retryable: true, gameId: "stable-id" });
    expect(result.message).toMatch(/may already have your solution/);
    expect(result.message).not.toMatch(/recorded/i);
    expect(calls(client)).toEqual([SUBMIT]);
  });

  it("the first attempt submits at once; a retry asks for the status first", async () => {
    const first = clientWith(QUEUED, VERIFIED);
    await submit(first);
    expect(calls(first)).toEqual([SUBMIT, STATUS]);

    const retry = clientWith(VERIFIED);
    expect(await submit(retry, { checkFirst: true })).toMatchObject({
      status: "verified",
      serverElapsedSeconds: 61,
      gameId: "stable-id",
    });
    expect(calls(retry)).toEqual([STATUS]);
  });

  it("a retry submits again with the same game id only when the server does not know it", async () => {
    const client = clientWith(NOT_FOUND, QUEUED, VERIFIED);

    expect(await submit(client, { checkFirst: true })).toMatchObject({ status: "verified" });
    expect(calls(client)).toEqual([STATUS, SUBMIT, STATUS]);
    expect(client.request.mock.calls[1][2].body.gameId).toBe("stable-id");
  });

  it("a retry waits for a pending result instead of submitting again", async () => {
    const client = clientWith(PENDING, PENDING, VERIFIED);

    expect(await submit(client, { checkFirst: true })).toMatchObject({ status: "verified" });
    expect(calls(client)).toEqual([STATUS, STATUS, STATUS]);
  });

  it("a retry submits again when the result stays pending, because it may never have been queued", async () => {
    const client = clientWith(PENDING, PENDING, PENDING, QUEUED, VERIFIED);

    expect(await submit(client, { checkFirst: true })).toMatchObject({ status: "verified" });
    expect(calls(client)).toEqual([STATUS, STATUS, STATUS, SUBMIT, STATUS]);
    expect(client.request.mock.calls[3][2].body.gameId).toBe("stable-id");
  });

  it("a retry reports a rejection without submitting again", async () => {
    const client = clientWith(REJECTED);
    expect(await submit(client, { checkFirst: true })).toMatchObject({ status: "rejected" });
    expect(calls(client)).toEqual([STATUS]);
  });

  it.each([
    ["a timeout", TIMED_OUT, "unconfirmed"],
    ["Cancel", CANCELLED, "unconfirmed"],
    ["a lost connection", NO_ANSWER, "network_error"],
    ["a server error", { ok: false, status: 503, data: null }, "network_error"],
    ["a refused token", { ok: false, status: 401, data: null }, "network_error"],
    ["a missing scope", { ok: false, status: 403, data: null }, "network_error"],
  ])("a retry does not submit blindly after %s on the status check", async (_name, response, status) => {
    const client = clientWith(response);

    expect(await submit(client, { checkFirst: true })).toMatchObject({ status, retryable: true });
    expect(calls(client)).toEqual([STATUS]);
  });

  it("Cancel while waiting for the result stops the checks and never submits again", async () => {
    for (const checkFirst of [false, true]) {
      const controller = new AbortController();
      const client = clientWith(checkFirst ? PENDING : QUEUED, PENDING);
      const result = await submit(client, {
        checkFirst,
        maxPolls: 10,
        signal: controller.signal,
        sleep: async () => controller.abort(),
      });

      expect(result.status).toBe(checkFirst ? "unconfirmed" : "pending_timeout");
      expect(calls(client)).toEqual([checkFirst ? STATUS : SUBMIT, STATUS]);
    }
  });

  it("Cancel ends the pause between two checks at once", async () => {
    vi.useFakeTimers();
    const controller = new AbortController();
    const pending = submitAndPollDaily(clientWith(QUEUED), args, { signal: controller.signal });
    await vi.advanceTimersByTimeAsync(100);
    controller.abort();

    expect((await pending).status).toBe("pending_timeout");
    expect(vi.getTimerCount()).toBe(0);
  });

  it("allows time for the server to wake up and passes Cancel on", async () => {
    const { signal } = new AbortController();
    const client = clientWith(NOT_FOUND, QUEUED, VERIFIED);
    await submit(client, { checkFirst: true, signal });

    const options = client.request.mock.calls.map((call) => call[2]);
    expect(options.map((o) => o.timeoutMs)).toEqual([SERVER_WAKE_TIMEOUT_MS, SERVER_WAKE_TIMEOUT_MS, undefined]);
    expect(options.every((o) => o.signal === signal)).toBe(true);
  });

  it("reports each phase", async () => {
    const phases = [];
    await submit(clientWith(NOT_FOUND, QUEUED, VERIFIED), {
      checkFirst: true,
      onPhase: (phase) => phases.push(phase),
    });
    expect(phases).toEqual(["checking", "submitting", "verifying"]);
  });

  it("start: a timeout can be retried, and neither it nor Cancel claims that the clock is stopped", async () => {
    const timedOut = await startDailyPuzzle(clientWith(TIMED_OUT));
    expect(timedOut).toMatchObject({ ok: false, kind: "timeout", retryable: true });
    expect(timedOut.message).toMatch(/your time is running/);

    const { signal } = new AbortController();
    const client = clientWith(CANCELLED);
    const cancelled = await startDailyPuzzle(client, { signal });
    expect(cancelled).toMatchObject({ ok: false, kind: "cancelled" });
    expect(cancelled.message).toMatch(/your time is running/);
    expect(client.request.mock.calls[0][2].signal).toBe(signal);
  });
});
