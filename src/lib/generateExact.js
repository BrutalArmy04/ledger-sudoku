import { generatePuzzle } from "./sudoku.js";

export const DEFAULT_MAX_ATTEMPTS = 3;

const DIFFICULTY_ORDER = ["Easy", "Medium", "Hard", "Expert", "Master"];

function normalizeMaxAttempts(value) {
  return Number.isInteger(value) && value >= 1 ? value : DEFAULT_MAX_ATTEMPTS;
}

function difficultyDistance(actual, requested) {
  const aIdx = DIFFICULTY_ORDER.indexOf(actual);
  const rIdx = DIFFICULTY_ORDER.indexOf(requested);
  if (aIdx === -1 || rIdx === -1) return Number.POSITIVE_INFINITY;
  return Math.abs(aIdx - rIdx);
}

export function generateExact(
  diff,
  { maxAttempts = DEFAULT_MAX_ATTEMPTS, generate = generatePuzzle } = {}
) {
  const limit = normalizeMaxAttempts(maxAttempts);
  let best = null;
  let bestDist = Number.POSITIVE_INFINITY;

  for (let attempt = 1; attempt <= limit; attempt++) {
    const candidate = generate(diff);
    if (candidate.difficulty === diff) {
      return {
        ...candidate,
        requested: diff,
        attempts: attempt,
        matched: true,
      };
    }

    const dist = difficultyDistance(candidate.difficulty, diff);
    if (best === null || dist < bestDist) {
      best = candidate;
      bestDist = dist;
    }
  }

  return {
    ...best,
    requested: diff,
    attempts: limit,
    matched: false,
  };
}

export function difficultyFallbackNotice({ actual, requested, matched }) {
  if (matched || !actual || !requested || actual === requested) return null;
  return `Generated as ${actual} — no ${requested} puzzle found`;
}
