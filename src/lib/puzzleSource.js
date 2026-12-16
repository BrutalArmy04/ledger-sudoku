import { parseGrid } from "./gridFormat.js";

export const DIFFICULTY_TO_API = Object.freeze({
  Easy: "Easy",
  Medium: "Medium",
  Hard: "Hard",
  Expert: "Expert",
  Master: "Master",
});

function isValidCompleteSolution(solution) {
  for (let r = 0; r < 9; r++) {
    let rowMask = 0;
    let colMask = 0;
    for (let c = 0; c < 9; c++) {
      const rv = solution[r][c];
      const cv = solution[c][r];
      if (rv < 1 || rv > 9 || cv < 1 || cv > 9) return false;
      const rBit = 1 << rv;
      const cBit = 1 << cv;
      if ((rowMask & rBit) !== 0 || (colMask & cBit) !== 0) return false;
      rowMask |= rBit;
      colMask |= cBit;
    }
  }

  for (let br = 0; br < 9; br += 3) {
    for (let bc = 0; bc < 9; bc += 3) {
      let boxMask = 0;
      for (let dr = 0; dr < 3; dr++) {
        for (let dc = 0; dc < 3; dc++) {
          const v = solution[br + dr][bc + dc];
          const bit = 1 << v;
          if ((boxMask & bit) !== 0) return false;
          boxMask |= bit;
        }
      }
    }
  }

  return true;
}

function cluesMatchSolution(puzzle, solution) {
  for (let r = 0; r < 9; r++) {
    for (let c = 0; c < 9; c++) {
      const clue = puzzle[r][c];
      if (clue !== 0 && clue !== solution[r][c]) return false;
    }
  }
  return true;
}

export async function fetchBankPuzzle(client, difficulty, { timeoutMs = 1500 } = {}) {
  try {
    if (!client || typeof client.isAvailable !== "function" || !client.isAvailable()) {
      return null;
    }

    const apiDifficulty = Object.hasOwn(DIFFICULTY_TO_API, difficulty)
      ? DIFFICULTY_TO_API[difficulty]
      : null;
    if (!apiDifficulty) {
      return null;
    }

    const res = await client.request("GET", `/api/puzzles/${apiDifficulty}`, { timeoutMs });
    if (!res || !res.ok || !res.data || typeof res.data !== "object") {
      return null;
    }

    const { puzzleId, difficulty: responseDifficulty, clues, solution: solutionStr } = res.data;
    if (typeof puzzleId !== "string" || puzzleId.trim().length === 0) {
      return null;
    }
    if (responseDifficulty !== apiDifficulty) {
      return null;
    }

    const puzzle = parseGrid(clues);
    const solution = parseGrid(solutionStr);

    if (!isValidCompleteSolution(solution)) {
      return null;
    }
    if (!cluesMatchSolution(puzzle, solution)) {
      return null;
    }

    return {
      puzzle,
      solution,
      id: puzzleId,
      difficulty: responseDifficulty,
    };
  } catch {
    return null;
  }
}
