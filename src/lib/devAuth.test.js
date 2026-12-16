import { describe, expect, it } from "vitest";
import {
  PERSONAS,
  STORAGE_KEY_DEV_PERSONA,
  authHeaderFor,
  getPersona,
  isDevAuthEnabled,
  setPersona,
} from "./devAuth.js";

function makeStorage(initial = {}) {
  const map = new Map(Object.entries(initial));
  return {
    getItem: (k) => (map.has(k) ? map.get(k) : null),
    setItem: (k, v) => map.set(k, String(v)),
    removeItem: (k) => map.delete(k),
  };
}

function makeThrowingStorage() {
  return {
    getItem: () => {
      throw new Error("denied");
    },
    setItem: () => {
      throw new Error("denied");
    },
    removeItem: () => {
      throw new Error("denied");
    },
  };
}

describe("devAuth", () => {
  it("enables dev auth only when VITE_DEV_AUTH is strictly 'true'", () => {
    expect(isDevAuthEnabled({ VITE_DEV_AUTH: "true" })).toBe(true);
    expect(isDevAuthEnabled({ VITE_DEV_AUTH: "false" })).toBe(false);
    expect(isDevAuthEnabled({ VITE_DEV_AUTH: "TRUE" })).toBe(false);
    expect(isDevAuthEnabled({})).toBe(false);
    expect(isDevAuthEnabled(null)).toBe(false);
  });

  it("exposes the three fixed personas", () => {
    expect(PERSONAS).toEqual([
      { oid: "dev-alice", displayName: "Alice" },
      { oid: "dev-bob", displayName: "Bob" },
      { oid: "dev-charlie", displayName: "Charlie" },
    ]);
  });

  it("persists, restores, and clears the active persona", () => {
    const storage = makeStorage();
    expect(getPersona(storage)).toBeNull();

    const bob = setPersona(storage, "dev-bob");
    expect(bob).toEqual({ oid: "dev-bob", displayName: "Bob" });
    expect(storage.getItem(STORAGE_KEY_DEV_PERSONA)).toBe("dev-bob");
    expect(getPersona(storage)).toEqual({ oid: "dev-bob", displayName: "Bob" });

    expect(setPersona(storage, null)).toBeNull();
    expect(storage.getItem(STORAGE_KEY_DEV_PERSONA)).toBeNull();
    expect(getPersona(storage)).toBeNull();
  });

  it("returns null for unknown stored or set oid", () => {
    const storage = makeStorage({ [STORAGE_KEY_DEV_PERSONA]: "dev-unknown" });
    expect(getPersona(storage)).toBeNull();
    expect(setPersona(storage, "dev-unknown")).toBeNull();
    expect(storage.getItem(STORAGE_KEY_DEV_PERSONA)).toBeNull();
  });

  it("tolerates null and throwing storage", () => {
    expect(getPersona(null)).toBeNull();
    expect(setPersona(null, "dev-alice")).toEqual({ oid: "dev-alice", displayName: "Alice" });
    expect(setPersona(null, null)).toBeNull();

    const throwing = makeThrowingStorage();
    expect(getPersona(throwing)).toBeNull();
    expect(setPersona(throwing, "dev-charlie")).toEqual({ oid: "dev-charlie", displayName: "Charlie" });
    expect(setPersona(throwing, null)).toBeNull();
  });

  it("formats Bearer dev headers and returns null when signed out", () => {
    expect(authHeaderFor(PERSONAS[0])).toBe("Bearer dev:dev-alice:Alice");
    expect(authHeaderFor(PERSONAS[1])).toBe("Bearer dev:dev-bob:Bob");
    expect(authHeaderFor(null)).toBeNull();
    expect(authHeaderFor(undefined)).toBeNull();
    expect(authHeaderFor({ oid: "", displayName: "Alice" })).toBeNull();
  });
});
