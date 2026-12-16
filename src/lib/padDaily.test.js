import { describe, expect, it } from "vitest";
import { digitPadState } from "./pad.js";
import { parseGrid } from "./gridFormat.js";

const PARTIAL_CLUES =
  "530070000600195000098000060800060003400803001700020006060000280000419005000080079";
const COMPLETE_SOLUTION =
  "534678912672195348198342567859761423426853791713924856961537284287419635345286179";

describe("pad daily mode compatibility (pad.js untouched)", () => {
  it("matches solution-backed remaining counts when solution is null and autoCheck is false on a partial grid", () => {
    const partial = parseGrid(PARTIAL_CLUES);
    const solution = parseGrid(COMPLETE_SOLUTION);

    const dailyState = digitPadState(partial, null, false);
    const classicUnchecked = digitPadState(partial, solution, false);

    expect(dailyState).toEqual(classicUnchecked);
    for (let d = 1; d <= 9; d++) {
      expect(dailyState[d].disabled).toBe(false);
    }
  });

  it("matches solution-backed remaining counts on a complete grid and never throws", () => {
    const complete = parseGrid(COMPLETE_SOLUTION);
    const solution = parseGrid(COMPLETE_SOLUTION);

    const dailyState = digitPadState(complete, null, false);
    const classicUnchecked = digitPadState(complete, solution, false);

    expect(dailyState).toEqual(classicUnchecked);
    for (let d = 1; d <= 9; d++) {
      expect(dailyState[d]).toEqual({ remaining: 0, dimmed: true, disabled: false });
    }
  });
});
