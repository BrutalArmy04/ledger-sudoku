import { describe, expect, it, vi } from "vitest";
import { DIFFICULTY_TO_API, fetchBankPuzzle } from "./puzzleSource.js";
import { serializeGrid } from "./gridFormat.js";

const VALID_CLUES =
  "530070000600195000098000060800060003400803001700020006060000280000419005000080079";
const VALID_SOLUTION =
  "534678912672195348198342567859761423426853791713924856961537284287419635345286179";

function makeClient(response, available = true) {
  return {
    isAvailable: vi.fn(() => available),
    request: vi.fn().mockResolvedValue(response),
  };
}

function makeOkPayload(overrides = {}) {
  return {
    ok: true,
    status: 200,
    unavailable: false,
    data: {
      puzzleId: "01a28039-0ff2-7362-934c-16a923f11337",
      difficulty: "Hard",
      clueCount: 30,
      clues: VALID_CLUES,
      solution: VALID_SOLUTION,
      ...overrides,
    },
  };
}

describe("puzzleSource: fetchBankPuzzle", () => {
  it("returns parsed puzzle, solution, id and difficulty on a valid 200 response", async () => {
    const client = makeClient(makeOkPayload({ difficulty: "Hard" }));

    const result = await fetchBankPuzzle(client, "Hard");

    expect(result).not.toBeNull();
    expect(result.id).toBe("01a28039-0ff2-7362-934c-16a923f11337");
    expect(result.difficulty).toBe("Hard");
    expect(serializeGrid(result.puzzle)).toBe(VALID_CLUES);
    expect(serializeGrid(result.solution)).toBe(VALID_SOLUTION);
    expect(client.request).toHaveBeenCalledWith("GET", "/api/puzzles/Hard", { timeoutMs: 1500 });
  });

  it("returns null without making any request when client is unavailable", async () => {
    const client = makeClient(makeOkPayload(), false);

    const result = await fetchBankPuzzle(client, "Easy");

    expect(result).toBeNull();
    expect(client.request).not.toHaveBeenCalled();
  });

  it("returns null on 404, 503, unavailable or thrown errors", async () => {
    for (const res of [
      { ok: false, status: 404, data: null, unavailable: false },
      { ok: false, status: 503, data: { title: "Puzzle bank unavailable" }, unavailable: false },
      { ok: false, status: 0, data: null, unavailable: true },
    ]) {
      const client = makeClient(res);
      expect(await fetchBankPuzzle(client, "Hard")).toBeNull();
    }

    const throwingClient = {
      isAvailable: () => true,
      request: vi.fn().mockRejectedValue(new Error("boom")),
    };
    expect(await fetchBankPuzzle(throwingClient, "Hard")).toBeNull();
  });

  it("passes timeoutMs through as 1500 by default and respects overrides", async () => {
    const c1 = makeClient(makeOkPayload({ difficulty: "Easy" }));
    await fetchBankPuzzle(c1, "Easy");
    expect(c1.request).toHaveBeenCalledWith("GET", "/api/puzzles/Easy", { timeoutMs: 1500 });

    const c2 = makeClient(makeOkPayload({ difficulty: "Easy" }));
    await fetchBankPuzzle(c2, "Easy", { timeoutMs: 800 });
    expect(c2.request).toHaveBeenCalledWith("GET", "/api/puzzles/Easy", { timeoutMs: 800 });
  });

  it("returns null on malformed response bodies or unparseable grids", async () => {
    for (const badData of [
      null,
      "not-an-object",
      {},
      { puzzleId: "", difficulty: "Hard", clues: VALID_CLUES, solution: VALID_SOLUTION },
      { puzzleId: "p1", difficulty: "Hard", clues: "short", solution: VALID_SOLUTION },
      { puzzleId: "p1", difficulty: "Hard", clues: VALID_CLUES, solution: "short" },
    ]) {
      const client = makeClient({ ok: true, status: 200, unavailable: false, data: badData });
      expect(await fetchBankPuzzle(client, "Hard")).toBeNull();
    }
  });

  it("returns null when any non-zero clue disagrees with the solution", async () => {
    // Index 0 has clue '5' and solution '5'; change clue to '4'.
    const mismatchedClues = `4${VALID_CLUES.slice(1)}`;
    const client = makeClient(makeOkPayload({ difficulty: "Hard", clues: mismatchedClues }));

    expect(await fetchBankPuzzle(client, "Hard")).toBeNull();
  });

  it("returns null when the solution is incomplete or violates row/col/box uniqueness", async () => {
    // Contains a zero
    const withZero = `0${VALID_SOLUTION.slice(1)}`;
    expect(await fetchBankPuzzle(makeClient(makeOkPayload({ solution: withZero })), "Hard")).toBeNull();

    // Row/col/box duplicate (replace digit '3' at index 1 with '5', creating duplicate 5 in row 0 / box 0)
    const dupRow = `55${VALID_SOLUTION.slice(2)}`;
    expect(await fetchBankPuzzle(makeClient(makeOkPayload({ solution: dupRow })), "Hard")).toBeNull();

    // Valid rows 1-9 shifted by 1 each row -> each row has 1-9, each col has 1-9,
    // but 3x3 boxes have duplicates!
    const validRowsColsBadBox = [
      "123456789",
      "234567891",
      "345678912",
      "456789123",
      "567891234",
      "678912345",
      "789123456",
      "891234567",
      "912345678",
    ].join("");
    const emptyClues = "0".repeat(81);
    expect(
      await fetchBankPuzzle(
        makeClient(makeOkPayload({ clues: emptyClues, solution: validRowsColsBadBox })),
        "Hard"
      )
    ).toBeNull();
  });

  it("returns null when the response difficulty does not match the requested difficulty", async () => {
    const client = makeClient(makeOkPayload({ difficulty: "Easy" }));

    expect(await fetchBankPuzzle(client, "Hard")).toBeNull();
  });

  it("maps all five client difficulties to the exact API spelling and rejects unknown ones", async () => {
    const allFive = ["Easy", "Medium", "Hard", "Expert", "Master"];
    expect(Object.keys(DIFFICULTY_TO_API)).toEqual(allFive);

    for (const level of allFive) {
      const client = makeClient(makeOkPayload({ difficulty: level }));
      const res = await fetchBankPuzzle(client, level);
      expect(res).not.toBeNull();
      expect(res.difficulty).toBe(level);
      expect(client.request).toHaveBeenCalledWith("GET", `/api/puzzles/${level}`, { timeoutMs: 1500 });
    }

    const unknownClient = makeClient(makeOkPayload());
    expect(await fetchBankPuzzle(unknownClient, "master")).toBeNull();
    expect(await fetchBankPuzzle(unknownClient, "Unknown")).toBeNull();
    expect(unknownClient.request).not.toHaveBeenCalled();
  });
});
