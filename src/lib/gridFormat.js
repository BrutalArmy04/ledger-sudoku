const GRID_SIZE = 9;
const GRID_LENGTH = 81;
const GRID_STRING_RE = /^[0-9]{81}$/;

export function parseGrid(str) {
  if (typeof str !== "string" || !GRID_STRING_RE.test(str)) {
    throw new Error("Grid string must be exactly 81 characters of digits '0'-'9'.");
  }

  const grid = [];
  for (let r = 0; r < GRID_SIZE; r++) {
    const row = [];
    const offset = r * GRID_SIZE;
    for (let c = 0; c < GRID_SIZE; c++) {
      row.push(str.charCodeAt(offset + c) - 48);
    }
    grid.push(row);
  }
  return grid;
}

export function serializeGrid(grid) {
  if (!Array.isArray(grid) || grid.length !== GRID_SIZE) {
    throw new Error("Grid must be a 9x9 array of integers 0-9.");
  }

  let out = "";
  for (let r = 0; r < GRID_SIZE; r++) {
    const row = grid[r];
    if (!Array.isArray(row) || row.length !== GRID_SIZE) {
      throw new Error("Grid must be a 9x9 array of integers 0-9.");
    }
    for (let c = 0; c < GRID_SIZE; c++) {
      const v = row[c];
      if (!Number.isInteger(v) || v < 0 || v > 9) {
        throw new Error("Grid cells must be integers between 0 and 9.");
      }
      out += String(v);
    }
  }

  if (out.length !== GRID_LENGTH) {
    throw new Error("Serialized grid must be exactly 81 characters.");
  }
  return out;
}
