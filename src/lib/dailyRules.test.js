import { describe, expect, it } from "vitest";
import { parseGrid } from "./gridFormat.js";
import {
  computeServerElapsedSeconds,
  hasPeerConflict,
  isSolvedWithoutSolution,
} from "./dailyRules.js";

const VALID_CLUES =
  "530070000600195000098000060800060003400803001700020006060000280000419005000080079";
const VALID_SOLUTION =
  "534678912672195348198342567859761423426853791713924856961537284287419635345286179";

describe("dailyRules: hasPeerConflict", () => {
  it("returns false for empty cells and valid non-conflicting placements", () => {
    const grid = parseGrid(VALID_CLUES);
    expect(hasPeerConflict(grid, 0, 2)).toBe(false);
    expect(hasPeerConflict(grid, 0, 0)).toBe(false);
    expect(hasPeerConflict(null, 0, 0)).toBe(false);
  });

  it("detects row, column, and 3x3 box peer conflicts", () => {
    // Row conflict: put 5 at (0,2) when (0,0) is 5
    const rowGrid = parseGrid(VALID_CLUES);
    rowGrid[0][2] = 5;
    expect(hasPeerConflict(rowGrid, 0, 2)).toBe(true);
    expect(hasPeerConflict(rowGrid, 0, 0)).toBe(true);

    // Col conflict: put 6 at (2,0) when (1,0) is 6
    const colGrid = parseGrid(VALID_CLUES);
    colGrid[2][0] = 6;
    expect(hasPeerConflict(colGrid, 2, 0)).toBe(true);

    // Box conflict: put 9 at (0,2) when (2,1) is 9 (same top-left 3x3 box)
    const boxGrid = parseGrid(VALID_CLUES);
    boxGrid[0][2] = 9;
    expect(hasPeerConflict(boxGrid, 0, 2)).toBe(true);
  });
});

describe("dailyRules: isSolvedWithoutSolution", () => {
  it("returns true for a complete valid grid that preserves all givens", () => {
    const puzzle = parseGrid(VALID_CLUES);
    const solved = parseGrid(VALID_SOLUTION);
    expect(isSolvedWithoutSolution(solved, puzzle)).toBe(true);
  });

  it("returns false for incomplete boards", () => {
    const puzzle = parseGrid(VALID_CLUES);
    const almost = parseGrid(VALID_SOLUTION);
    almost[8][8] = 0;
    expect(isSolvedWithoutSolution(almost, puzzle)).toBe(false);
  });

  it("returns false for complete boards with row/col/box conflicts", () => {
    const puzzle = parseGrid(VALID_CLUES);
    const bad = parseGrid(VALID_SOLUTION);
    // Change a non-given cell (0,2) from 4 to 5 (conflict in row 0 / box 0)
    bad[0][2] = 5;
    expect(isSolvedWithoutSolution(bad, puzzle)).toBe(false);

    // Valid rows and cols but invalid 3x3 boxes
    const badBoxes = parseGrid(
      [
        "123456789",
        "234567891",
        "345678912",
        "456789123",
        "567891234",
        "678912345",
        "789123456",
        "891234567",
        "912345678",
      ].join("")
    );
    const emptyPuzzle = parseGrid("0".repeat(81));
    expect(isSolvedWithoutSolution(badBoxes, emptyPuzzle)).toBe(false);
  });

  it("returns false when a given clue was altered even if the grid is a valid sudoku", () => {
    const puzzle = parseGrid(VALID_CLUES);
    // Swap digits 5 and 3 globally in VALID_SOLUTION -> still a valid sudoku,
    // but alters givens (0,0)=5 and (0,1)=3.
    const swapped = parseGrid(
      VALID_SOLUTION.replace(/5/g, "X").replace(/3/g, "5").replace(/X/g, "3")
    );
    expect(isSolvedWithoutSolution(swapped, puzzle)).toBe(false);
  });
});

describe("dailyRules: computeServerElapsedSeconds", () => {
  it("computes floored non-negative elapsed seconds from startedAtUtc", () => {
    const start = "2026-12-16T20:00:00Z";
    expect(computeServerElapsedSeconds(start, Date.parse("2026-12-16T20:01:05.900Z"))).toBe(65);
    expect(computeServerElapsedSeconds(start, Date.parse("2026-12-16T19:59:50Z"))).toBe(0);
    expect(computeServerElapsedSeconds("invalid", Date.now())).toBe(0);
  });
});
