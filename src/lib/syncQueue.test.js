import { describe, expect, it, vi } from "vitest";
import { SERVER_WAKE_TIMEOUT_MS } from "./apiClient.js";
import {
  STORAGE_KEY_ACTIVE_GAME,
  STORAGE_KEY_SYNC_QUEUE,
  abandonLeftoverActiveGame,
  completeActiveGame,
  createGameOwner,
  createSyncFlusher,
  enqueueRecord,
  generateGameId,
  readActiveGame,
  readQueue,
  startActiveGame,
  updateActiveGame,
} from "./syncQueue.js";

function makeStorage(initial = {}) {
  const map = new Map(Object.entries(initial));
  return {
    getItem: (k) => (map.has(k) ? map.get(k) : null),
    setItem: (k, v) => map.set(k, String(v)),
    removeItem: (k) => map.delete(k),
    size: () => map.size,
  };
}

function makeThrowingStorage() {
  return {
    getItem: () => {
      throw new Error("denied");
    },
    setItem: () => {
      throw new Error("denied");
    },
    removeItem: () => {
      throw new Error("denied");
    },
  };
}

describe("syncQueue: active game & enqueueing", () => {
  it("generates UUIDs via randomUUID or getRandomValues v4 fallback", () => {
    const uuidRe = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
    expect(generateGameId()).toMatch(uuidRe);

    const fallbackCrypto = {
      getRandomValues: (arr) => {
        for (let i = 0; i < arr.length; i++) arr[i] = i + 1;
        return arr;
      },
    };
    expect(generateGameId(fallbackCrypto)).toMatch(uuidRe);
  });

  it("creates active game idempotently only when signed in, updates it, and enqueues Won/Abandoned", () => {
    const storage = makeStorage();

    // Signed out -> writes nothing
    expect(startActiveGame(storage, { ownerOid: null, difficulty: "Easy" })).toBeNull();
    expect(storage.size()).toBe(0);

    const first = startActiveGame(storage, {
      ownerOid: "dev-alice",
      difficulty: "Hard",
      nowUtc: "2026-12-16T10:00:00Z",
      id: "11111111-1111-4111-8111-111111111111",
    });
    expect(first).toEqual({
      id: "11111111-1111-4111-8111-111111111111",
      ownerOid: "dev-alice",
      difficulty: "Hard",
      startedAtUtc: "2026-12-16T10:00:00.000Z",
      seconds: 0,
      mistakes: 0,
      hintsUsed: 0,
    });

    // Second startActiveGame while active keeps original id & startedAtUtc
    const second = startActiveGame(storage, {
      ownerOid: "dev-alice",
      difficulty: "Easy",
      nowUtc: "2026-12-16T10:05:00Z",
    });
    expect(second).toEqual(first);

    const updated = updateActiveGame(storage, { seconds: 42, mistakes: 2, hintsUsed: 1 });
    expect(updated).toMatchObject({ seconds: 42, mistakes: 2, hintsUsed: 1 });

    const won = completeActiveGame(storage, {
      result: "Won",
      seconds: 45,
      mistakes: 2,
      hintsUsed: 2,
      nowUtc: "2026-12-16T10:00:45Z",
    });
    expect(won).toEqual({
      id: "11111111-1111-4111-8111-111111111111",
      ownerOid: "dev-alice",
      difficulty: "Hard",
      result: "Won",
      startedAtUtc: "2026-12-16T10:00:00.000Z",
      finishedAtUtc: "2026-12-16T10:00:45.000Z",
      seconds: 45,
      mistakes: 2,
      hintsUsed: 2,
    });
    expect(readActiveGame(storage)).toBeNull();
    expect(readQueue(storage)).toEqual([won]);
  });

  it("handles launch-time abandon idempotently under StrictMode double invocation", () => {
    const storage = makeStorage();
    startActiveGame(storage, {
      ownerOid: "dev-alice",
      difficulty: "Medium",
      nowUtc: "2026-12-16T10:00:00Z",
      id: "22222222-2222-4222-8222-222222222222",
    });
    updateActiveGame(storage, { seconds: 19, mistakes: 1, hintsUsed: 0 });

    const first = abandonLeftoverActiveGame(storage, { nowUtc: "2026-12-16T10:03:00Z" });
    const second = abandonLeftoverActiveGame(storage, { nowUtc: "2026-12-16T10:03:01Z" });

    expect(first).toMatchObject({
      id: "22222222-2222-4222-8222-222222222222",
      ownerOid: "dev-alice",
      result: "Abandoned",
      seconds: 19,
      mistakes: 1,
      hintsUsed: 0,
      finishedAtUtc: "2026-12-16T10:03:00.000Z",
    });
    expect(second).toBeNull();
    expect(readQueue(storage)).toHaveLength(1);
  });

  it("clamps finishedAtUtc >= startedAtUtc, deduplicates by id, and caps queue size by dropping oldest", () => {
    const storage = makeStorage();
    startActiveGame(storage, {
      ownerOid: "dev-alice",
      difficulty: "Easy",
      nowUtc: "2026-12-16T12:00:00Z",
      id: "id-0",
    });
    const clamped = completeActiveGame(storage, {
      result: "Abandoned",
      nowUtc: "2026-12-16T11:59:00Z",
    });
    expect(clamped.finishedAtUtc).toBe("2026-12-16T12:00:00.000Z");

    // Duplicate id ignored
    enqueueRecord(storage, clamped);
    expect(readQueue(storage)).toHaveLength(1);

    // Cap at 3 -> drops oldest
    for (let i = 1; i <= 4; i++) {
      enqueueRecord(
        storage,
        {
          ...clamped,
          id: `id-${i}`,
        },
        { maxSize: 3 }
      );
    }
    expect(readQueue(storage).map((r) => r.id)).toEqual(["id-2", "id-3", "id-4"]);
  });

  it("limits the queue per account, so one player's games never push out another's", () => {
    const storage = makeStorage();
    const add = (id, ownerOid) =>
      enqueueRecord(
        storage,
        {
          id,
          ownerOid,
          difficulty: "Easy",
          result: "Won",
          startedAtUtc: "2026-12-16T10:00:00.000Z",
          finishedAtUtc: "2026-12-16T10:01:00.000Z",
          seconds: 60,
          mistakes: 0,
          hintsUsed: 0,
        },
        { maxSize: 2 }
      );

    ["a-1", "a-2"].forEach((id) => add(id, "dev-alice"));
    ["b-1", "b-2", "b-3"].forEach((id) => add(id, "dev-bob"));

    expect(readQueue(storage).map((r) => r.id)).toEqual(["a-1", "a-2", "b-2", "b-3"]);
  });

  it("fixes a game's owner at the first move", () => {
    const owner = createGameOwner();
    expect(owner.get()).toBeNull();

    // Started signed out: signing in later does not claim it.
    expect(owner.claim(null)).toBeNull();
    expect(owner.claim("dev-alice")).toBeNull();
    expect(owner.get()).toBeNull();

    // Started by Alice: a later switch does not move it to Bob.
    owner.reset();
    expect(owner.claim("dev-alice")).toBe("dev-alice");
    expect(owner.claim("dev-bob")).toBe("dev-alice");
    expect(owner.get()).toBe("dev-alice");

    owner.reset();
    expect(owner.get()).toBeNull();
  });

  it("tolerates null, throwing, and corrupt storage cleanly", () => {
    expect(readActiveGame(null)).toBeNull();
    expect(readQueue(null)).toEqual([]);
    expect(startActiveGame(null, { ownerOid: "dev-alice", difficulty: "Easy" })).toBeNull();

    const throwing = makeThrowingStorage();
    expect(readActiveGame(throwing)).toBeNull();
    expect(readQueue(throwing)).toEqual([]);
    expect(abandonLeftoverActiveGame(throwing)).toBeNull();

    const corrupt = makeStorage({
      [STORAGE_KEY_ACTIVE_GAME]: "{bad-json",
      [STORAGE_KEY_SYNC_QUEUE]: JSON.stringify([
        "junk",
        { id: "bad-only-id" },
        {
          id: "good-id",
          ownerOid: "dev-bob",
          difficulty: "Easy",
          result: "Won",
          startedAtUtc: "2026-12-16T10:00:00Z",
          finishedAtUtc: "2026-12-16T10:01:00Z",
          seconds: 60,
          mistakes: 0,
          hintsUsed: 0,
        },
      ]),
    });
    expect(readActiveGame(corrupt)).toBeNull();
    expect(readQueue(corrupt).map((r) => r.id)).toEqual(["good-id"]);
  });
});

describe("syncQueue: createSyncFlusher", () => {
  function seedRecord(storage, id, ownerOid) {
    enqueueRecord(storage, {
      id,
      ownerOid,
      difficulty: "Easy",
      result: "Won",
      startedAtUtc: "2026-12-16T10:00:00.000Z",
      finishedAtUtc: "2026-12-16T10:01:00.000Z",
      seconds: 60,
      mistakes: 0,
      hintsUsed: 1,
    });
  }

  it("sends only the current persona's records and strips ownerOid from the POST body", async () => {
    const storage = makeStorage();
    seedRecord(storage, "a-1", "dev-alice");
    seedRecord(storage, "b-1", "dev-bob");

    const client = {
      isAvailable: () => true,
      request: vi.fn().mockResolvedValue({ ok: true, status: 201, data: { id: "b-1", status: "created" } }),
    };
    const flusher = createSyncFlusher({ storage, client, getCurrentOid: () => "dev-bob" });

    const res = await flusher.flush();

    expect(res).toEqual({ sent: 1, dropped: 0, remaining: 1 });
    expect(client.request).toHaveBeenCalledTimes(1);
    const [method, path, opts] = client.request.mock.calls[0];
    expect(method).toBe("POST");
    expect(path).toBe("/api/games");
    expect(opts.auth).toBe(true);
    expect(opts.expectedOid).toBe("dev-bob");
    expect(opts.body).toEqual({
      id: "b-1",
      difficulty: "Easy",
      result: "Won",
      startedAtUtc: "2026-12-16T10:00:00.000Z",
      finishedAtUtc: "2026-12-16T10:01:00.000Z",
      seconds: 60,
      mistakes: 0,
      hintsUsed: 1,
    });
    expect(opts.body).not.toHaveProperty("ownerOid");
    expect(opts.body).not.toHaveProperty("puzzleId");
    // Alice's record stays queued
    expect(readQueue(storage).map((r) => r.id)).toEqual(["a-1"]);
  });

  it("handles 201, 200 duplicate, 400 drop, 409 drop, 401 keep, 5xx keep, and unavailable keep", async () => {
    const storage = makeStorage();
    seedRecord(storage, "g-201", "dev-alice");
    seedRecord(storage, "g-200", "dev-alice");
    seedRecord(storage, "g-400", "dev-alice");
    seedRecord(storage, "g-409", "dev-alice");
    seedRecord(storage, "g-503", "dev-alice");
    seedRecord(storage, "g-after", "dev-alice");

    const responses = [
      { ok: true, status: 201, data: { status: "created" }, unavailable: false },
      { ok: true, status: 200, data: { status: "duplicate" }, unavailable: false },
      { ok: false, status: 400, data: { title: "Bad Request" }, unavailable: false },
      { ok: false, status: 409, data: { title: "Conflict" }, unavailable: false },
      { ok: false, status: 503, data: null, unavailable: false },
    ];
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockImplementation(async () => responses.shift()),
    };
    const warn = vi.fn();
    const flusher = createSyncFlusher({ storage, client, getCurrentOid: () => "dev-alice", warn });

    const r1 = await flusher.flush();
    expect(r1).toEqual({ sent: 2, dropped: 2, remaining: 2 });
    expect(warn).toHaveBeenCalledTimes(2);
    // Stopped at 503 so g-503 and g-after stay queued
    expect(readQueue(storage).map((r) => r.id)).toEqual(["g-503", "g-after"]);

    // 401 keeps records
    client.request.mockResolvedValueOnce({ ok: false, status: 401, data: null, unavailable: false });
    const r2 = await flusher.flush();
    expect(r2).toEqual({ sent: 0, dropped: 0, remaining: 2 });
    expect(readQueue(storage).map((r) => r.id)).toEqual(["g-503", "g-after"]);

    // Network error / unavailable keeps records
    client.request.mockResolvedValueOnce({ ok: false, status: 0, data: null, unavailable: true });
    const r3 = await flusher.flush();
    expect(r3).toEqual({ sent: 0, dropped: 0, remaining: 2 });
    expect(readQueue(storage).map((r) => r.id)).toEqual(["g-503", "g-after"]);
  });

  it.each([
    ["401", { ok: false, status: 401, data: null, unavailable: false }],
    ["403", { ok: false, status: 403, data: null, unavailable: false }],
    ["an account change", { ok: false, status: 0, data: null, unavailable: false, accountChanged: true }],
  ])("keeps every record after %s and sends them when the server accepts again", async (_name, refusal) => {
    const storage = makeStorage();
    seedRecord(storage, "g-1", "dev-alice");
    seedRecord(storage, "g-2", "dev-alice");
    const warn = vi.fn();
    const client = {
      isAvailable: () => true,
      request: vi
        .fn()
        .mockResolvedValueOnce(refusal)
        .mockResolvedValue({ ok: true, status: 201, data: null, unavailable: false }),
    };
    const flusher = createSyncFlusher({ storage, client, getCurrentOid: () => "dev-alice", warn });

    expect(await flusher.flush()).toEqual({ sent: 0, dropped: 0, remaining: 2 });
    expect(client.request).toHaveBeenCalledTimes(1);
    expect(warn).not.toHaveBeenCalled();

    expect(await flusher.flush()).toEqual({ sent: 2, dropped: 0, remaining: 0 });
  });

  it("makes no requests when client is unavailable or user is signed out", async () => {
    const storage = makeStorage();
    seedRecord(storage, "g-1", "dev-alice");

    const clientOffline = { isAvailable: () => false, request: vi.fn() };
    const f1 = createSyncFlusher({ storage, client: clientOffline, getCurrentOid: () => "dev-alice" });
    expect(await f1.flush()).toEqual({ sent: 0, dropped: 0, remaining: 1 });
    expect(clientOffline.request).not.toHaveBeenCalled();

    const clientOnline = { isAvailable: () => true, request: vi.fn() };
    const f2 = createSyncFlusher({ storage, client: clientOnline, getCurrentOid: () => null });
    expect(await f2.flush()).toEqual({ sent: 0, dropped: 0, remaining: 1 });
    expect(clientOnline.request).not.toHaveBeenCalled();
  });

  it("serializes concurrent flush calls (StrictMode-safe) so a record is never POSTed twice in parallel", async () => {
    const storage = makeStorage();
    seedRecord(storage, "g-1", "dev-alice");

    let resolveFirst;
    const firstPromise = new Promise((r) => {
      resolveFirst = r;
    });
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockReturnValueOnce(firstPromise),
    };
    const flusher = createSyncFlusher({ storage, client, getCurrentOid: () => "dev-alice" });

    const p1 = flusher.flush();
    const p2 = flusher.flush();
    expect(p1).toBe(p2);
    expect(client.request).toHaveBeenCalledTimes(1);

    resolveFirst({ ok: true, status: 201, data: { status: "created" }, unavailable: false });
    const result = await p1;
    expect(result).toEqual({ sent: 1, dropped: 0, remaining: 0 });
    expect(client.request).toHaveBeenCalledTimes(1);
  });

  describe("while a request waits for a paused server", () => {
    const CREATED = { ok: true, status: 201, data: null, unavailable: false };
    const TIMED_OUT = { ok: false, status: 0, data: null, unavailable: true, timedOut: true };

    // A client whose answers the test gives one by one.
    function setup(...ids) {
      const storage = makeStorage();
      ids.forEach((id) => seedRecord(storage, id, "dev-alice"));
      const answers = [];
      const client = {
        isAvailable: () => true,
        request: vi.fn(() => new Promise((resolve) => answers.push(resolve))),
      };
      const flusher = createSyncFlusher({ storage, client, getCurrentOid: () => "dev-alice" });
      return {
        storage,
        client,
        flusher,
        finishGame(id) {
          seedRecord(storage, id, "dev-alice");
          flusher.flush();
        },
        async answer(response) {
          answers.shift()(response);
          await new Promise((resolve) => setTimeout(resolve, 0));
        },
        sent: () => client.request.mock.calls.map((call) => call[2].body.id),
      };
    }

    it("gives the server time to wake up", () => {
      const t = setup("old-1");
      t.flusher.flush();
      expect(t.client.request.mock.calls[0][2].timeoutMs).toBe(SERVER_WAKE_TIMEOUT_MS);
    });

    it("finishing a game returns at once and does not start a second request", () => {
      const t = setup("old-1");
      t.flusher.flush();
      t.finishGame("new-1");

      expect(t.sent()).toEqual(["old-1"]);
      expect(readQueue(t.storage).map((r) => r.id)).toEqual(["old-1", "new-1"]);
    });

    it.each([
      ["succeeds", CREATED],
      ["times out", TIMED_OUT],
      ["is refused", { ok: false, status: 401, data: null, unavailable: false }],
    ])("a game finished meanwhile goes next when the request %s", async (_name, response) => {
      const t = setup("old-1", "old-2", "old-3");
      t.flusher.flush();
      t.finishGame("new-1");
      await t.answer(response);

      expect(t.sent()).toEqual(["old-1", "new-1"]);
    });

    it("sends the older games once the new one shows that the server is awake", async () => {
      const t = setup("old-1", "old-2");
      const done = t.flusher.flush();
      t.finishGame("new-1");
      await t.answer(TIMED_OUT);
      await t.answer(CREATED);
      await t.answer(CREATED);
      await t.answer(CREATED);

      expect(await done).toEqual({ sent: 3, dropped: 0, remaining: 0 });
      expect(t.sent()).toEqual(["old-1", "new-1", "old-2", "old-1"]);
    });

    it("stops when the server stays silent, and keeps every game", async () => {
      const t = setup("old-1", "old-2");
      const done = t.flusher.flush();
      await t.answer(TIMED_OUT);

      expect(await done).toEqual({ sent: 0, dropped: 0, remaining: 2 });
      expect(t.sent()).toEqual(["old-1"]);
    });

    it("a game from another account is not sent, however long the wait was", async () => {
      const t = setup("old-1");
      const done = t.flusher.flush();
      seedRecord(t.storage, "bob-1", "dev-bob");
      await t.answer(CREATED);

      expect(await done).toEqual({ sent: 1, dropped: 0, remaining: 1 });
      expect(t.sent()).toEqual(["old-1"]);
    });
  });

  it("aborts mid-flush if another tab switches persona so no record is sent under the wrong oid", async () => {
    const storage = makeStorage();
    seedRecord(storage, "a-1", "dev-alice");
    seedRecord(storage, "a-2", "dev-alice");

    let activeOid = "dev-alice";
    const sentWithOid = [];
    const client = {
      isAvailable: () => true,
      request: vi.fn().mockImplementation(async (_method, _path, { body }) => {
        sentWithOid.push({ id: body.id, oidAtSend: activeOid });
        // Simulate another tab switching localStorage to Bob while the first POST is in flight.
        activeOid = "dev-bob";
        return { ok: true, status: 201, data: { id: body.id, status: "created" }, unavailable: false };
      }),
    };

    const flusher = createSyncFlusher({
      storage,
      client,
      getCurrentOid: () => activeOid,
    });

    const result = await flusher.flush();

    expect(result).toEqual({ sent: 1, dropped: 0, remaining: 1 });
    expect(client.request).toHaveBeenCalledTimes(1);
    expect(sentWithOid).toEqual([{ id: "a-1", oidAtSend: "dev-alice" }]);
    // Alice's second record remains queued and was never sent under Bob.
    expect(readQueue(storage).map((r) => ({ id: r.id, ownerOid: r.ownerOid }))).toEqual([
      { id: "a-2", ownerOid: "dev-alice" },
    ]);

    // A follow-up flush while Bob is active still sends nothing for Alice's remaining record.
    const second = await flusher.flush();
    expect(second).toEqual({ sent: 0, dropped: 0, remaining: 1 });
    expect(client.request).toHaveBeenCalledTimes(1);
  });
});
