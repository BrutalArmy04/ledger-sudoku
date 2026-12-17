import { boardIsComplete, peers } from "./sudoku.js";

export function hasPeerConflict(grid, r, c) {
  if (!grid || !grid[r]) return false;
  const val = grid[r][c];
  if (!val) return false;
  for (const [pr, pc] of peers(r, c)) {
    if (grid[pr][pc] === val) return true;
  }
  return false;
}

export function isSolvedWithoutSolution(grid, puzzle) {
  if (!Array.isArray(grid) || grid.length !== 9) return false;
  if (!Array.isArray(puzzle) || puzzle.length !== 9) return false;
  if (!boardIsComplete(grid)) return false;

  for (let r = 0; r < 9; r++) {
    let rowMask = 0;
    let colMask = 0;
    for (let c = 0; c < 9; c++) {
      const clue = puzzle[r][c];
      const v = grid[r][c];
      if (!Number.isInteger(v) || v < 1 || v > 9) return false;
      if (clue !== 0 && v !== clue) return false;

      const cv = grid[c][r];
      if (!Number.isInteger(cv) || cv < 1 || cv > 9) return false;

      const rBit = 1 << v;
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
          const v = grid[br + dr][bc + dc];
          const bit = 1 << v;
          if ((boxMask & bit) !== 0) return false;
          boxMask |= bit;
        }
      }
    }
  }

  return true;
}

export function computeServerElapsedSeconds(startedAtUtc, nowMs = Date.now()) {
  if (typeof startedAtUtc !== "string") return 0;
  const startedMs = Date.parse(startedAtUtc);
  if (Number.isNaN(startedMs)) return 0;
  return Math.max(0, Math.floor((nowMs - startedMs) / 1000));
}
