import { describe, expect, test, vi } from "vitest";
import {
  DEFAULT_MAX_ATTEMPTS,
  difficultyFallbackNotice,
  generateExact,
} from "./generateExact.js";

function fakeResult(difficulty, tag) {
  return {
    puzzle: [[tag]],
    solved: [[tag]],
    difficulty,
    clueCount: 28,
  };
}

describe("generateExact", () => {
  test("matches on 1st try with exactly 1 call", () => {
    const expected = fakeResult("Expert", 1);
    const generate = vi.fn(() => expected);

    const res = generateExact("Expert", { generate });

    expect(generate).toHaveBeenCalledTimes(1);
    expect(generate).toHaveBeenCalledWith("Expert");
    expect(res).toEqual({
      ...expected,
      requested: "Expert",
      attempts: 1,
      matched: true,
    });
  });

  test("matches on 3rd try and returns the matching result", () => {
    const seq = [
      fakeResult("Master", 1),
      fakeResult("Hard", 2),
      fakeResult("Expert", 3),
    ];
    let i = 0;
    const generate = vi.fn(() => seq[i++]);

    const res = generateExact("Expert", { generate });

    expect(generate).toHaveBeenCalledTimes(3);
    expect(res).toEqual({
      ...seq[2],
      requested: "Expert",
      attempts: 3,
      matched: true,
    });
  });

  test("when never matching, makes 3 calls and returns the closest difficulty (not just the last)", () => {
    // Requesting Hard: distances are Easy=2, Medium=1, Master=2 -> Medium must win.
    const seq = [
      fakeResult("Easy", 1),
      fakeResult("Medium", 2),
      fakeResult("Master", 3),
    ];
    let i = 0;
    const generate = vi.fn(() => seq[i++]);

    const res = generateExact("Hard", { generate });

    expect(generate).toHaveBeenCalledTimes(DEFAULT_MAX_ATTEMPTS);
    expect(res).toEqual({
      ...seq[1],
      requested: "Hard",
      attempts: 3,
      matched: false,
    });
  });

  test("respects custom maxAttempts", () => {
    const seq = [
      fakeResult("Master", 1),
      fakeResult("Master", 2),
      fakeResult("Master", 3),
      fakeResult("Master", 4),
      fakeResult("Expert", 5),
    ];
    let i = 0;
    const generate = vi.fn(() => seq[i++]);

    const matchedOn5 = generateExact("Expert", { maxAttempts: 5, generate });
    expect(generate).toHaveBeenCalledTimes(5);
    expect(matchedOn5.matched).toBe(true);
    expect(matchedOn5.attempts).toBe(5);

    const generateOnce = vi.fn(() => fakeResult("Master", 9));
    const cappedAt1 = generateExact("Expert", { maxAttempts: 1, generate: generateOnce });
    expect(generateOnce).toHaveBeenCalledTimes(1);
    expect(cappedAt1.matched).toBe(false);
    expect(cappedAt1.attempts).toBe(1);
  });

  test.each([0, -1, -5, 1.5, Number.NaN, Number.POSITIVE_INFINITY, "3", null])(
    "invalid maxAttempts (%p) falls back to 3",
    (badMax) => {
      const generate = vi.fn(() => fakeResult("Master", 1));

      const res = generateExact("Expert", { maxAttempts: badMax, generate });

      expect(generate).toHaveBeenCalledTimes(3);
      expect(res.attempts).toBe(3);
      expect(res.matched).toBe(false);
    }
  );
});

describe("difficultyFallbackNotice", () => {
  test("returns null when matched or when actual equals requested", () => {
    expect(
      difficultyFallbackNotice({ actual: "Expert", requested: "Expert", matched: true })
    ).toBeNull();
    expect(
      difficultyFallbackNotice({ actual: "Expert", requested: "Expert", matched: false })
    ).toBeNull();
  });

  test("formats the fallback notice when unmatched", () => {
    expect(
      difficultyFallbackNotice({ actual: "Master", requested: "Expert", matched: false })
    ).toBe("Generated as Master — no Expert puzzle found");
  });
});
