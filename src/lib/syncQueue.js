import { SERVER_WAKE_TIMEOUT_MS } from "./apiClient.js";

export const STORAGE_KEY_ACTIVE_GAME = "sudoku_active_game_v1";
export const STORAGE_KEY_SYNC_QUEUE = "sudoku_sync_queue_v1";
export const MAX_QUEUE_SIZE = 200;

const VALID_DIFFICULTIES = new Set(["Easy", "Medium", "Hard", "Expert", "Master"]);
const VALID_RESULTS = new Set(["Won", "Abandoned"]);

export function generateGameId(cryptoObj = globalThis.crypto) {
  if (cryptoObj && typeof cryptoObj.randomUUID === "function") {
    return cryptoObj.randomUUID();
  }
  if (cryptoObj && typeof cryptoObj.getRandomValues === "function") {
    const bytes = new Uint8Array(16);
    cryptoObj.getRandomValues(bytes);
    bytes[6] = (bytes[6] & 0x0f) | 0x40;
    bytes[8] = (bytes[8] & 0x3f) | 0x80;
    const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("");
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
  }
  throw new Error("Secure random UUID generator is unavailable.");
}

function isNonNegInt(v) {
  return Number.isInteger(v) && v >= 0;
}

function clampNonNegInt(v, fallback = 0) {
  if (typeof v !== "number" || !Number.isFinite(v)) return fallback;
  return Math.max(0, Math.trunc(v));
}

function toIsoUtc(nowUtc) {
  if (typeof nowUtc === "string") {
    const ms = Date.parse(nowUtc);
    if (!Number.isNaN(ms)) return new Date(ms).toISOString();
  }
  if (nowUtc instanceof Date && !Number.isNaN(nowUtc.getTime())) {
    return nowUtc.toISOString();
  }
  return new Date().toISOString();
}

function isValidIso(s) {
  return typeof s === "string" && s.length > 0 && !Number.isNaN(Date.parse(s));
}

function safeReadJson(storage, key) {
  if (!storage) return null;
  try {
    const raw = storage.getItem(key);
    return raw ? JSON.parse(raw) : null;
  } catch {
    return null;
  }
}

function safeWriteJson(storage, key, value) {
  if (!storage) return false;
  try {
    storage.setItem(key, JSON.stringify(value));
    return true;
  } catch {
    return false;
  }
}

function safeRemove(storage, key) {
  if (!storage) return;
  try {
    storage.removeItem(key);
  } catch {
    // ignore storage removal failures
  }
}

function isValidActiveGame(obj) {
  return (
    obj !== null &&
    typeof obj === "object" &&
    !Array.isArray(obj) &&
    typeof obj.id === "string" &&
    obj.id.length > 0 &&
    typeof obj.ownerOid === "string" &&
    obj.ownerOid.length > 0 &&
    VALID_DIFFICULTIES.has(obj.difficulty) &&
    isValidIso(obj.startedAtUtc) &&
    isNonNegInt(obj.seconds) &&
    isNonNegInt(obj.mistakes) &&
    isNonNegInt(obj.hintsUsed)
  );
}

function isValidQueueRecord(obj) {
  return (
    isValidActiveGame(obj) &&
    VALID_RESULTS.has(obj.result) &&
    isValidIso(obj.finishedAtUtc) &&
    Date.parse(obj.finishedAtUtc) >= Date.parse(obj.startedAtUtc)
  );
}

// Decides once, at the first move, who a game belongs to. A game that was started
// signed out belongs to nobody, even if someone signs in before it ends.
export function createGameOwner() {
  let owner;
  return {
    reset: () => {
      owner = undefined;
    },
    claim: (currentOid) => {
      if (owner === undefined) owner = currentOid || null;
      return owner;
    },
    get: () => owner ?? null,
  };
}

export function readActiveGame(storage) {
  const raw = safeReadJson(storage, STORAGE_KEY_ACTIVE_GAME);
  return isValidActiveGame(raw) ? raw : null;
}

export function clearActiveGame(storage) {
  safeRemove(storage, STORAGE_KEY_ACTIVE_GAME);
}

export function startActiveGame(storage, { ownerOid, difficulty, nowUtc, id } = {}) {
  if (!storage || typeof ownerOid !== "string" || !ownerOid.trim()) return null;
  if (!VALID_DIFFICULTIES.has(difficulty)) return null;

  const existing = readActiveGame(storage);
  if (existing) return existing;

  const snapshot = {
    id: typeof id === "string" && id.length > 0 ? id : generateGameId(),
    ownerOid: ownerOid.trim(),
    difficulty,
    startedAtUtc: toIsoUtc(nowUtc),
    seconds: 0,
    mistakes: 0,
    hintsUsed: 0,
  };
  safeWriteJson(storage, STORAGE_KEY_ACTIVE_GAME, snapshot);
  return snapshot;
}

export function updateActiveGame(storage, { seconds, mistakes, hintsUsed } = {}) {
  const existing = readActiveGame(storage);
  if (!existing) return null;

  const updated = {
    ...existing,
    seconds: seconds === undefined ? existing.seconds : clampNonNegInt(seconds, existing.seconds),
    mistakes: mistakes === undefined ? existing.mistakes : clampNonNegInt(mistakes, existing.mistakes),
    hintsUsed: hintsUsed === undefined ? existing.hintsUsed : clampNonNegInt(hintsUsed, existing.hintsUsed),
  };
  safeWriteJson(storage, STORAGE_KEY_ACTIVE_GAME, updated);
  return updated;
}

export function readQueue(storage) {
  const raw = safeReadJson(storage, STORAGE_KEY_SYNC_QUEUE);
  if (!Array.isArray(raw)) return [];
  const seen = new Set();
  const valid = [];
  for (const item of raw) {
    if (isValidQueueRecord(item) && !seen.has(item.id)) {
      seen.add(item.id);
      valid.push(item);
    }
  }
  return valid;
}

export function enqueueRecord(storage, record, { maxSize = MAX_QUEUE_SIZE } = {}) {
  if (!storage || !isValidQueueRecord(record)) return readQueue(storage);

  const current = readQueue(storage);
  if (current.some((r) => r.id === record.id)) {
    return current;
  }

  const next = [...current, record];
  const cap = isNonNegInt(maxSize) && maxSize > 0 ? maxSize : MAX_QUEUE_SIZE;
  // The limit is per account, so one player's games cannot push out another's unsent ones.
  let excess = next.filter((r) => r.ownerOid === record.ownerOid).length - cap;
  const trimmed = next.filter((r) => r.ownerOid !== record.ownerOid || excess-- <= 0);
  safeWriteJson(storage, STORAGE_KEY_SYNC_QUEUE, trimmed);
  return trimmed;
}

function removeRecordById(storage, id) {
  const current = readQueue(storage);
  const next = current.filter((r) => r.id !== id);
  if (next.length !== current.length) {
    safeWriteJson(storage, STORAGE_KEY_SYNC_QUEUE, next);
  }
  return next;
}

export function completeActiveGame(
  storage,
  { result, seconds, mistakes, hintsUsed, nowUtc, maxSize = MAX_QUEUE_SIZE } = {}
) {
  if (!VALID_RESULTS.has(result)) return null;
  const active = readActiveGame(storage);
  if (!active) return null;

  // Read-and-remove in one synchronous step so StrictMode double effects
  // cannot enqueue a second record for the same game.
  clearActiveGame(storage);

  const rawFinished = toIsoUtc(nowUtc);
  const finishedAtUtc =
    Date.parse(rawFinished) < Date.parse(active.startedAtUtc) ? active.startedAtUtc : rawFinished;

  const record = {
    id: active.id,
    ownerOid: active.ownerOid,
    difficulty: active.difficulty,
    result,
    startedAtUtc: active.startedAtUtc,
    finishedAtUtc,
    seconds: seconds === undefined ? active.seconds : clampNonNegInt(seconds, active.seconds),
    mistakes: mistakes === undefined ? active.mistakes : clampNonNegInt(mistakes, active.mistakes),
    hintsUsed: hintsUsed === undefined ? active.hintsUsed : clampNonNegInt(hintsUsed, active.hintsUsed),
  };

  enqueueRecord(storage, record, { maxSize });
  return record;
}

export function abandonLeftoverActiveGame(storage, { nowUtc, maxSize = MAX_QUEUE_SIZE } = {}) {
  return completeActiveGame(storage, { result: "Abandoned", nowUtc, maxSize });
}

export function createSyncFlusher({
  storage,
  client,
  getCurrentOid,
  warn = console.warn,
} = {}) {
  let inFlight = null;
  let rerunRequested = false;

  async function runOnce(knownIds) {
    if (!client || typeof client.isAvailable !== "function" || !client.isAvailable()) {
      return { sent: 0, dropped: 0, remaining: readQueue(storage).length };
    }

    const startOid = typeof getCurrentOid === "function" ? getCurrentOid() : null;
    if (!startOid) {
      return { sent: 0, dropped: 0, remaining: readQueue(storage).length };
    }

    // A request can wait minutes for a paused server, so the queue is read again before each one.
    // A game that finished meanwhile goes next, even if an older one just failed.
    const attempted = new Set();
    let stopped = false;
    const nextRecord = () => {
      const waiting = readQueue(storage).filter((r) => r.ownerOid === startOid && !attempted.has(r.id));
      return waiting.find((r) => !knownIds.has(r.id)) ?? (stopped ? undefined : waiting[0]);
    };
    let sent = 0;
    let dropped = 0;

    for (let record = nextRecord(); record; record = nextRecord()) {
      attempted.add(record.id);
      knownIds.add(record.id);
      const payload = {
        id: record.id,
        difficulty: record.difficulty,
        result: record.result,
        startedAtUtc: record.startedAtUtc,
        finishedAtUtc: record.finishedAtUtc,
        seconds: record.seconds,
        mistakes: record.mistakes,
        hintsUsed: record.hintsUsed,
      };

      // Stop early if another tab switched accounts. This check alone is not enough,
      // because getting a token can take a while: expectedOid below makes apiClient
      // check the account again right before it sends.
      const currentOid = typeof getCurrentOid === "function" ? getCurrentOid() : null;
      if (!currentOid || currentOid !== startOid || currentOid !== record.ownerOid) {
        break;
      }

      const res = await client.request("POST", "/api/games", {
        body: payload,
        auth: true,
        expectedOid: record.ownerOid,
        timeoutMs: SERVER_WAKE_TIMEOUT_MS,
      });

      if (res && (res.status === 201 || res.status === 200)) {
        removeRecordById(storage, record.id);
        sent += 1;
        stopped = false;
        continue;
      }

      if (res && (res.status === 400 || res.status === 409)) {
        if (typeof warn === "function") {
          warn(`[syncQueue] Dropping game ${record.id} after HTTP ${res.status}.`, res.data);
        }
        removeRecordById(storage, record.id);
        dropped += 1;
        continue;
      }

      // 401, network error / timeout (status 0 / unavailable), 5xx, or other transient error:
      // stop flushing and keep remaining records for the next retry trigger.
      stopped = true;
    }

    return { sent, dropped, remaining: readQueue(storage).length };
  }

  function flush() {
    if (inFlight) {
      rerunRequested = true;
      return inFlight;
    }

    inFlight = (async () => {
      let totalSent = 0;
      let totalDropped = 0;
      let remaining = 0;
      const knownIds = new Set(readQueue(storage).map((r) => r.id));
      try {
        do {
          rerunRequested = false;
          const res = await runOnce(knownIds);
          totalSent += res.sent;
          totalDropped += res.dropped;
          remaining = res.remaining;
        } while (rerunRequested);
        return { sent: totalSent, dropped: totalDropped, remaining };
      } finally {
        inFlight = null;
      }
    })();

    return inFlight;
  }

  return { flush };
}
