import { describe, expect, it } from "vitest";
import { parseGrid, serializeGrid } from "./gridFormat.js";

const SAMPLE_CLUES =
  "530070000600195000098000060800060003400803001700020006060000280000419005000080079";

describe("gridFormat", () => {
  it("round-trips an 81-char clue string through parseGrid and serializeGrid", () => {
    const grid = parseGrid(SAMPLE_CLUES);
    expect(grid).toHaveLength(9);
    for (const row of grid) {
      expect(row).toHaveLength(9);
    }
    expect(grid[0]).toEqual([5, 3, 0, 0, 7, 0, 0, 0, 0]);
    expect(grid[8]).toEqual([0, 0, 0, 0, 8, 0, 0, 7, 9]);
    expect(serializeGrid(grid)).toBe(SAMPLE_CLUES);
  });

  it("rejects strings that are not 81 digits 0-9", () => {
    expect(() => parseGrid("")).toThrow();
    expect(() => parseGrid(SAMPLE_CLUES.slice(0, 80))).toThrow();
    expect(() => parseGrid(`${SAMPLE_CLUES}0`)).toThrow();
    expect(() => parseGrid(SAMPLE_CLUES.replace("5", "."))).toThrow();
    expect(() => parseGrid(SAMPLE_CLUES.replace("5", "a"))).toThrow();
    expect(() => parseGrid(null)).toThrow();
    expect(() => parseGrid(123)).toThrow();
  });

  it("rejects malformed 2D grids in serializeGrid", () => {
    expect(() => serializeGrid(null)).toThrow();
    expect(() => serializeGrid([])).toThrow();

    const shortRow = parseGrid(SAMPLE_CLUES);
    shortRow[4] = [1, 2, 3];
    expect(() => serializeGrid(shortRow)).toThrow();

    const outOfRange = parseGrid(SAMPLE_CLUES);
    outOfRange[0][0] = 10;
    expect(() => serializeGrid(outOfRange)).toThrow();

    const negative = parseGrid(SAMPLE_CLUES);
    negative[0][0] = -1;
    expect(() => serializeGrid(negative)).toThrow();

    const nonInt = parseGrid(SAMPLE_CLUES);
    nonInt[0][0] = "5";
    expect(() => serializeGrid(nonInt)).toThrow();
  });
});
