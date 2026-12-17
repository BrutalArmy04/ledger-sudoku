import { describe, expect, test } from "vitest";
import { evaluatePlacement, showMistakesInStatusBar } from "./mistakes.js";

describe("evaluatePlacement", () => {
  test("correct placement is neither a mistake nor flashed", () => {
    expect(evaluatePlacement({ placed: 5, expected: 5, autoCheck: true })).toEqual({
      isMistake: false,
      shouldFlash: false,
    });
    expect(evaluatePlacement({ placed: 5, expected: 5, autoCheck: false })).toEqual({
      isMistake: false,
      shouldFlash: false,
    });
  });

  test("wrong placement with autoCheck on counts a mistake and flashes", () => {
    expect(evaluatePlacement({ placed: 4, expected: 5, autoCheck: true })).toEqual({
      isMistake: true,
      shouldFlash: true,
    });
  });

  test("wrong placement with autoCheck off still counts a mistake without flashing", () => {
    expect(evaluatePlacement({ placed: 4, expected: 5, autoCheck: false })).toEqual({
      isMistake: true,
      shouldFlash: false,
    });
  });

  test("missing expected solution never counts or flashes", () => {
    expect(evaluatePlacement({ placed: 4, expected: null, autoCheck: true })).toEqual({
      isMistake: false,
      shouldFlash: false,
    });
    expect(evaluatePlacement({ placed: 4, expected: undefined, autoCheck: false })).toEqual({
      isMistake: false,
      shouldFlash: false,
    });
  });
});

describe("showMistakesInStatusBar", () => {
  test("visible when autoCheck is on, hidden when autoCheck is off", () => {
    expect(showMistakesInStatusBar(true)).toBe(true);
    expect(showMistakesInStatusBar(false)).toBe(false);
  });
});
