import { readFileSync } from "node:fs";
import { describe, test, expect } from "vitest";
import {
  SIZE,
  DIFFICULTY_TARGETS,
  countSolutions,
  solveBoard,
  logicalSolve,
  gradeDifficulty,
} from "./lib/sudoku.js";

const puzzlesDoc = JSON.parse(
  readFileSync(new URL("../tests/Fixtures/engine-parity/puzzles.json", import.meta.url), "utf8")
);
const edgeCasesDoc = JSON.parse(
  readFileSync(new URL("../tests/Fixtures/engine-parity/edge-cases.json", import.meta.url), "utf8")
);

function parseGrid(str) {
  return Array.from({ length: SIZE }, (_, r) =>
    Array.from({ length: SIZE }, (_, c) => Number(str[r * SIZE + c]))
  );
}

function formatGrid(grid) {
  let out = "";
  for (let r = 0; r < SIZE; r++) {
    for (let c = 0; c < SIZE; c++) {
      out += String(grid[r][c]);
    }
  }
  return out;
}

function countClues(grid) {
  let clues = 0;
  for (let r = 0; r < SIZE; r++) {
    for (let c = 0; c < SIZE; c++) {
      if (grid[r][c] !== 0) clues++;
    }
  }
  return clues;
}

function assertFixtureParity(entry) {
  const grid = parseGrid(entry.puzzle);
  expect(countClues(grid)).toBe(entry.clueCount);

  const solutionCount = countSolutions(grid, 2);
  expect(solutionCount).toBe(entry.solutionCount);

  const solution = solutionCount >= 1 ? formatGrid(solveBoard(grid)) : null;
  expect(solution).toBe(entry.solution);

  const { solved, techniques } = logicalSolve(grid);
  expect(solved).toBe(entry.logicalSolved);
  expect([...techniques].sort()).toEqual(entry.techniques);

  expect(gradeDifficulty(grid)).toBe(entry.difficulty);
}

describe("engine parity fixtures metadata", () => {
  test("puzzles.json has valid header and 40 puzzles per difficulty", () => {
    expect(puzzlesDoc.schemaVersion).toBe(1);
    expect(puzzlesDoc.generatedBy).toBe("scripts/export-engine-fixtures.mjs");
    expect(puzzlesDoc.fixtures).toHaveLength(200);

    for (const diff of Object.keys(DIFFICULTY_TARGETS)) {
      const count = puzzlesDoc.fixtures.filter((f) => f.difficulty === diff).length;
      expect(count).toBe(40);
    }
  });

  test("edge-cases.json has valid header and all required categories", () => {
    expect(edgeCasesDoc.schemaVersion).toBe(1);
    expect(edgeCasesDoc.generatedBy).toBe("scripts/export-engine-fixtures.mjs");

    const byPrefix = (prefix) => edgeCasesDoc.fixtures.filter((f) => f.id.startsWith(prefix));
    expect(byPrefix("multi-").length).toBeGreaterThanOrEqual(5);
    expect(byPrefix("unsolvable-").length).toBeGreaterThanOrEqual(5);
    expect(byPrefix("master-stuck-").length).toBeGreaterThanOrEqual(3);
    expect(byPrefix("master-clues-").length).toBeGreaterThanOrEqual(3);
    expect(byPrefix("expert-edge-").length).toBeGreaterThanOrEqual(3);
    expect(byPrefix("pairs-").length).toBeGreaterThanOrEqual(3);
    expect(byPrefix("pointing-").length).toBeGreaterThanOrEqual(3);

    for (const count of [38, 37, 32, 31, 28, 27, 24, 23]) {
      expect(edgeCasesDoc.fixtures.some((f) => f.id === `clues-${count}`)).toBe(true);
    }
  });

  test("all fixtures across both files have unique ids and valid grid/solution invariants", () => {
    const allFixtures = [...puzzlesDoc.fixtures, ...edgeCasesDoc.fixtures];
    const seenIds = new Set();

    for (const entry of allFixtures) {
      expect(seenIds.has(entry.id), `duplicate fixture id: ${entry.id}`).toBe(false);
      seenIds.add(entry.id);

      expect(entry.puzzle, `${entry.id}: invalid puzzle`).toMatch(/^[0-9]{81}$/);

      if (entry.solutionCount === 0) {
        expect(entry.solution, `${entry.id}: expected null solution`).toBeNull();
      } else {
        expect(entry.solution, `${entry.id}: invalid solution`).toMatch(/^[1-9]{81}$/);
        if (entry.solutionCount >= 1) {
          for (let i = 0; i < 81; i++) {
            if (entry.puzzle[i] !== "0") {
              expect(entry.solution[i], `${entry.id}: clue mismatch at index ${i}`).toBe(
                entry.puzzle[i]
              );
            }
          }
        }
      }
    }
  });
});

describe("engine parity: puzzles.json", () => {
  test.each(puzzlesDoc.fixtures.map((entry) => [entry.id, entry]))("%s", (_, entry) => {
    assertFixtureParity(entry);
  });
});

describe("engine parity: edge-cases.json", () => {
  test.each(edgeCasesDoc.fixtures.map((entry) => [entry.id, entry]))("%s", (_, entry) => {
    assertFixtureParity(entry);
  });
});
