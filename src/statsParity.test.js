import { readFileSync } from "node:fs";
import { describe, test, expect } from "vitest";
import { emptyStats, recordStart, recordWin, recordAbandon } from "./stats.js";

const fixtureUrl = new URL("../tests/Fixtures/stats-parity/games.json", import.meta.url);
const { scenarios } = JSON.parse(readFileSync(fixtureUrl, "utf8"));

function replayFinishedGames(games) {
  const ordered = [...games].sort((a, b) => {
    const byFinish = Date.parse(a.finishedAtUtc) - Date.parse(b.finishedAtUtc);
    if (byFinish !== 0) return byFinish;
    const byStart = Date.parse(a.startedAtUtc) - Date.parse(b.startedAtUtc);
    if (byStart !== 0) return byStart;
    return a.id.localeCompare(b.id);
  });

  let stats = emptyStats();
  for (const game of ordered) {
    stats = recordStart(stats);
    if (game.result === "Won") {
      stats = recordWin(stats, { difficulty: game.difficulty, seconds: game.seconds });
    } else if (game.result === "Abandoned") {
      stats = recordAbandon(stats);
    } else {
      throw new Error(`Unexpected fixture result: ${game.result}`);
    }
  }

  return {
    gamesPlayed: stats.gamesPlayed,
    gamesWon: stats.gamesWon,
    currentStreak: stats.currentStreak,
    bestStreak: stats.bestStreak,
    bestTimes: stats.bestTimes,
    completions: stats.completions,
  };
}

describe("stats parity fixture (shared with /api/games/stats)", () => {
  test.each(scenarios.map((s) => [s.name, s]))("%s", (_, scenario) => {
    expect(replayFinishedGames(scenario.games)).toEqual(scenario.expected);
  });
});
