import { mkdirSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import {
  SIZE,
  DIFFICULTY_TARGETS,
  cloneGrid,
  countSolutions,
  generatePuzzle,
  gradeDifficulty,
  isValidPlacement,
  logicalSolve,
  solveBoard,
} from "../src/lib/sudoku.js";

const __dirname = dirname(fileURLToPath(import.meta.url));
const REPO_ROOT = resolve(__dirname, "..");
const OUTPUT_DIR = resolve(REPO_ROOT, "tests", "Fixtures", "engine-parity");
const PUZZLES_PATH = resolve(OUTPUT_DIR, "puzzles.json");
const EDGE_CASES_PATH = resolve(OUTPUT_DIR, "edge-cases.json");

const GENERATOR_ID = "scripts/export-engine-fixtures.mjs";
const SCHEMA_VERSION = 1;
const DIFFICULTIES = Object.keys(DIFFICULTY_TARGETS); // ["Easy", "Medium", "Hard", "Expert", "Master"]
const PER_DIFFICULTY = 40;
const CLUE_BOUNDARIES = [38, 37, 32, 31, 28, 27, 24, 23];

// Fixed 17-clue puzzle from src/lib/sudoku.test.js:147
const FIXED_17_CLUE_PUZZLE =
  "000000010400000000020000000000050407008000300001090000300400200050100000000806000";

function formatGrid(grid) {
  let out = "";
  for (let r = 0; r < SIZE; r++) {
    for (let c = 0; c < SIZE; c++) {
      out += String(grid[r][c]);
    }
  }
  return out;
}

function parseGrid(str) {
  if (str.length !== 81) {
    throw new Error(`Expected 81-char grid string, got length ${str.length}`);
  }
  return Array.from({ length: SIZE }, (_, r) =>
    Array.from({ length: SIZE }, (_, c) => Number(str[r * SIZE + c]))
  );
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

function clueDifficultyForCount(clueCount) {
  for (const diff of DIFFICULTIES) {
    if (clueCount >= DIFFICULTY_TARGETS[diff].minClues) return diff;
  }
  return "Master";
}

function buildEntry(id, grid) {
  const puzzle = formatGrid(grid);
  const clueCount = countClues(grid);
  const solutionCount = countSolutions(grid, 2);
  const solution = solutionCount >= 1 ? formatGrid(solveBoard(grid)) : null;
  const { solved: logicalSolved, techniques } = logicalSolve(grid);
  const sortedTechniques = [...techniques].sort();
  const difficulty = gradeDifficulty(grid);

  if (puzzle.length !== 81 || !/^[0-9]{81}$/.test(puzzle)) {
    throw new Error(`Invalid puzzle string for ${id}`);
  }
  if (![0, 1, 2].includes(solutionCount)) {
    throw new Error(`Unexpected solutionCount ${solutionCount} for ${id}`);
  }
  if (solutionCount === 0 && solution !== null) {
    throw new Error(`Expected null solution for 0-solution entry ${id}`);
  }
  if (solutionCount >= 1) {
    if (!solution || solution.length !== 81 || !/^[1-9]{81}$/.test(solution)) {
      throw new Error(`Invalid solution string for ${id}`);
    }
    for (let i = 0; i < 81; i++) {
      if (puzzle[i] !== "0" && solution[i] !== puzzle[i]) {
        throw new Error(`Solution does not preserve clue at index ${i} for ${id}`);
      }
    }
  }
  if (!DIFFICULTIES.includes(difficulty)) {
    throw new Error(`Unexpected difficulty "${difficulty}" for ${id}`);
  }

  return {
    id,
    puzzle,
    clueCount,
    solutionCount,
    solution,
    logicalSolved,
    techniques: sortedTechniques,
    difficulty,
  };
}

function formatId(prefix, index) {
  return `${prefix}-${String(index).padStart(3, "0")}`;
}

function generatePuzzlePool() {
  const buckets = Object.fromEntries(DIFFICULTIES.map((d) => [d, []]));
  const seen = new Set();
  const pool = [];

  const maxAttempts = 1500;
  let attempts = 0;

  while (DIFFICULTIES.some((d) => buckets[d].length < PER_DIFFICULTY)) {
    for (const requested of DIFFICULTIES) {
      if (buckets[requested].length >= PER_DIFFICULTY) continue;
      if (++attempts > maxAttempts) {
        const counts = DIFFICULTIES.map((d) => `${d}=${buckets[d].length}`).join(", ");
        throw new Error(`Exceeded ${maxAttempts} generation attempts (${counts})`);
      }

      const generated = generatePuzzle(requested);
      const puzzleStr = formatGrid(generated.puzzle);
      if (seen.has(puzzleStr)) continue;
      seen.add(puzzleStr);

      const entry = buildEntry("tmp", generated.puzzle);
      if (entry.solutionCount !== 1) {
        throw new Error(`Generated puzzle is not unique (solutionCount=${entry.solutionCount})`);
      }

      const item = {
        puzzle: generated.puzzle,
        solved: generated.solved,
        puzzleStr,
        entry,
      };
      pool.push(item);

      if (buckets[entry.difficulty].length < PER_DIFFICULTY) {
        buckets[entry.difficulty].push(item);
      }
    }
  }

  const puzzleFixtures = [];
  for (const diff of DIFFICULTIES) {
    const items = buckets[diff];
    if (items.length !== PER_DIFFICULTY) {
      throw new Error(`Bucket ${diff} has ${items.length} entries, expected ${PER_DIFFICULTY}`);
    }
    items.forEach((item, idx) => {
      puzzleFixtures.push({
        ...item.entry,
        id: formatId(diff.toLowerCase(), idx + 1),
      });
    });
  }

  return { puzzleFixtures, pool, seen };
}

function topUpPool(pool, seen, requestedDiff, count, predicate, maxExtraAttempts = 120) {
  let matches = pool.filter((item) => predicate(item.entry));
  let attempts = 0;
  while (matches.length < count && attempts < maxExtraAttempts) {
    attempts++;
    const generated = generatePuzzle(requestedDiff);
    const puzzleStr = formatGrid(generated.puzzle);
    if (seen.has(puzzleStr)) continue;
    seen.add(puzzleStr);

    const entry = buildEntry("tmp", generated.puzzle);
    if (entry.solutionCount !== 1) continue;
    const item = { puzzle: generated.puzzle, solved: generated.solved, puzzleStr, entry };
    pool.push(item);
    if (predicate(entry)) {
      matches.push(item);
    }
  }
  return matches;
}

function buildMultiCases(pool, targetCount = 5) {
  const results = [];
  const usedPuzzles = new Set();

  // Spread base puzzles across difficulties
  for (const item of pool) {
    if (results.length >= targetCount) break;
    const base = item.puzzle;

    let found = null;
    for (let r = 0; r < SIZE && !found; r++) {
      for (let c = 0; c < SIZE && !found; c++) {
        if (base[r][c] === 0) continue;
        const candidate = cloneGrid(base);
        candidate[r][c] = 0;
        if (countSolutions(candidate, 2) === 2) {
          const str = formatGrid(candidate);
          if (!usedPuzzles.has(str)) {
            usedPuzzles.add(str);
            found = candidate;
          }
        }
      }
    }

    if (found) {
      const entry = buildEntry(formatId("multi", results.length + 1), found);
      if (entry.solutionCount !== 2 || entry.solution === null) {
        throw new Error(`Invalid multi-solution entry ${entry.id}`);
      }
      results.push(entry);
    }
  }

  if (results.length < targetCount) {
    throw new Error(`Only constructed ${results.length}/${targetCount} multi-* edge cases`);
  }
  return results;
}

function buildUnsolvableCases(pool, targetCount = 5) {
  const results = [];
  const usedPuzzles = new Set();

  // Start partway through pool to diversify base grids from multi-*
  const ordered = [...pool.slice(10), ...pool.slice(0, 10)];

  for (const item of ordered) {
    if (results.length >= targetCount) break;
    const base = item.puzzle;
    const solved = item.solved;

    let found = null;
    for (let r = 0; r < SIZE && !found; r++) {
      for (let c = 0; c < SIZE && !found; c++) {
        if (base[r][c] !== 0) continue;
        for (let d = 1; d <= 9 && !found; d++) {
          if (d === solved[r][c]) continue;
          if (!isValidPlacement(base, r, c, d)) continue;
          const candidate = cloneGrid(base);
          candidate[r][c] = d;
          if (countSolutions(candidate, 2) === 0) {
            const str = formatGrid(candidate);
            if (!usedPuzzles.has(str)) {
              usedPuzzles.add(str);
              found = candidate;
            }
          }
        }
      }
    }

    if (found) {
      const entry = buildEntry(formatId("unsolvable", results.length + 1), found);
      if (entry.solutionCount !== 0 || entry.solution !== null) {
        throw new Error(`Invalid unsolvable entry ${entry.id}`);
      }
      results.push(entry);
    }
  }

  if (results.length < targetCount) {
    throw new Error(`Only constructed ${results.length}/${targetCount} unsolvable-* edge cases`);
  }
  return results;
}

function addCluesToCount(basePuzzle, solvedGrid, targetClues) {
  const grid = cloneGrid(basePuzzle);
  let clues = countClues(grid);
  if (clues >= targetClues) return null;

  for (let r = 0; r < SIZE && clues < targetClues; r++) {
    for (let c = 0; c < SIZE && clues < targetClues; c++) {
      if (grid[r][c] === 0) {
        grid[r][c] = solvedGrid[r][c];
        clues++;
      }
    }
  }
  return clues === targetClues ? grid : null;
}

function buildClueBoundaryCases(pool, fixed17Item) {
  const results = [];
  const usedPuzzles = new Set();
  const sources = [fixed17Item, ...pool];

  for (const target of CLUE_BOUNDARIES) {
    const id = `clues-${target}`;
    const expectedClueDiff = clueDifficultyForCount(target);
    let ideal = null;
    let fallback = null;

    for (const item of sources) {
      if (item.entry.clueCount >= target) continue;
      const candidate = addCluesToCount(item.puzzle, item.solved, target);
      if (!candidate) continue;
      const str = formatGrid(candidate);
      if (usedPuzzles.has(str)) continue;

      const entry = buildEntry(id, candidate);
      if (entry.clueCount !== target || entry.solutionCount !== 1) continue;

      if (!fallback) fallback = entry;
      if (entry.logicalSolved && entry.difficulty === expectedClueDiff) {
        ideal = entry;
        break;
      }
    }

    const chosen = ideal ?? fallback;
    if (!chosen) {
      throw new Error(`Failed to construct boundary fixture ${id}`);
    }
    usedPuzzles.add(chosen.puzzle);
    results.push(chosen);
  }

  return results;
}

function selectFilteredCases(prefix, candidates, minCount, usedEdgePuzzles) {
  const selected = [];
  for (const item of candidates) {
    if (selected.length >= minCount) break;
    if (usedEdgePuzzles.has(item.puzzleStr)) continue;
    usedEdgePuzzles.add(item.puzzleStr);
    selected.push({
      ...item.entry,
      id: formatId(prefix, selected.length + 1),
    });
  }
  // If dedup across edge-case categories prevented reaching minCount, allow reuse across categories
  if (selected.length < minCount) {
    const selectedSet = new Set(selected.map((e) => e.puzzle));
    for (const item of candidates) {
      if (selected.length >= minCount) break;
      if (selectedSet.has(item.puzzleStr)) continue;
      selectedSet.add(item.puzzleStr);
      selected.push({
        ...item.entry,
        id: formatId(prefix, selected.length + 1),
      });
    }
  }
  if (selected.length < minCount) {
    throw new Error(`Only found ${selected.length}/${minCount} entries for ${prefix}-*`);
  }
  return selected;
}

function buildEdgeCases(pool, seen) {
  const fixed17Grid = parseGrid(FIXED_17_CLUE_PUZZLE);
  const fixed17Solved = solveBoard(fixed17Grid);
  const fixed17Entry = buildEntry("master-clues-001", fixed17Grid);
  if (
    fixed17Entry.clueCount !== 17 ||
    fixed17Entry.solutionCount !== 1 ||
    !fixed17Entry.logicalSolved ||
    fixed17Entry.difficulty !== "Master"
  ) {
    throw new Error(
      `Fixed 17-clue puzzle did not match expected properties: ${JSON.stringify(fixed17Entry)}`
    );
  }
  const fixed17Item = {
    puzzle: fixed17Grid,
    solved: fixed17Solved,
    puzzleStr: FIXED_17_CLUE_PUZZLE,
    entry: fixed17Entry,
  };

  const multi = buildMultiCases(pool, 5);
  const unsolvable = buildUnsolvableCases(pool, 5);
  const clueBoundaries = buildClueBoundaryCases(pool, fixed17Item);

  const usedEdgePuzzles = new Set([
    ...multi.map((e) => e.puzzle),
    ...unsolvable.map((e) => e.puzzle),
    ...clueBoundaries.map((e) => e.puzzle),
    FIXED_17_CLUE_PUZZLE,
  ]);

  const masterStuckCandidates = topUpPool(
    pool,
    seen,
    "Master",
    3,
    (e) => !e.logicalSolved
  );
  const masterStuck = selectFilteredCases("master-stuck", masterStuckCandidates, 3, usedEdgePuzzles);

  const masterCluesPool = topUpPool(
    pool,
    seen,
    "Master",
    3,
    (e) => e.logicalSolved && e.clueCount <= 23 && e.puzzle !== FIXED_17_CLUE_PUZZLE
  );
  const extraMasterClues = selectFilteredCases("master-clues", masterCluesPool, 2, usedEdgePuzzles).map(
    (entry, idx) => ({ ...entry, id: formatId("master-clues", idx + 2) })
  );
  const masterClues = [fixed17Entry, ...extraMasterClues];

  const expertCandidates = topUpPool(pool, seen, "Expert", 3, (e) => e.difficulty === "Expert");
  const expert = selectFilteredCases("expert-edge", expertCandidates, 3, usedEdgePuzzles);

  const pairsCandidates = topUpPool(
    pool,
    seen,
    "Hard",
    3,
    (e) => e.techniques.includes("Naked Pairs")
  );
  const pairs = selectFilteredCases("pairs", pairsCandidates, 3, usedEdgePuzzles);

  const pointingCandidates = topUpPool(
    pool,
    seen,
    "Hard",
    3,
    (e) => e.techniques.includes("Pointing Pairs")
  );
  const pointing = selectFilteredCases("pointing", pointingCandidates, 3, usedEdgePuzzles);

  const edgeCaseFixtures = [
    ...multi,
    ...unsolvable,
    ...clueBoundaries,
    ...masterStuck,
    ...masterClues,
    ...expert,
    ...pairs,
    ...pointing,
  ];

  // Final validation: unique IDs
  const ids = new Set();
  for (const e of edgeCaseFixtures) {
    if (ids.has(e.id)) throw new Error(`Duplicate edge-case id: ${e.id}`);
    ids.add(e.id);
  }

  return edgeCaseFixtures;
}

function main() {
  const started = Date.now();
  const { puzzleFixtures, pool, seen } = generatePuzzlePool();
  const edgeCaseFixtures = buildEdgeCases(pool, seen);

  mkdirSync(OUTPUT_DIR, { recursive: true });

  const puzzlesDoc = {
    schemaVersion: SCHEMA_VERSION,
    generatedBy: GENERATOR_ID,
    fixtures: puzzleFixtures,
  };
  const edgeCasesDoc = {
    schemaVersion: SCHEMA_VERSION,
    generatedBy: GENERATOR_ID,
    fixtures: edgeCaseFixtures,
  };

  writeFileSync(PUZZLES_PATH, `${JSON.stringify(puzzlesDoc, null, 2)}\n`, "utf8");
  writeFileSync(EDGE_CASES_PATH, `${JSON.stringify(edgeCasesDoc, null, 2)}\n`, "utf8");

  const elapsedSec = ((Date.now() - started) / 1000).toFixed(1);
  console.log(
    `Exported ${puzzleFixtures.length} puzzles and ${edgeCaseFixtures.length} edge cases in ${elapsedSec}s`
  );
}

main();
