/* ============================================================
   MISTAKE OUTCOME — pure rules for counting vs. showing mistakes
   ============================================================ */

export function evaluatePlacement({ placed, expected, autoCheck }) {
  const isMistake = expected != null && placed !== expected;
  return {
    isMistake,
    shouldFlash: isMistake && Boolean(autoCheck),
  };
}

export function showMistakesInStatusBar(autoCheck) {
  return Boolean(autoCheck);
}
