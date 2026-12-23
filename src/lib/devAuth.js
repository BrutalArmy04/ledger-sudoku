export const STORAGE_KEY_DEV_PERSONA = "sudoku_dev_persona_v1";

export const PERSONAS = Object.freeze([
  Object.freeze({ oid: "dev-alice", displayName: "Alice" }),
  Object.freeze({ oid: "dev-bob", displayName: "Bob" }),
  Object.freeze({ oid: "dev-charlie", displayName: "Charlie" }),
]);

export function isDevAuthEnabled(env = import.meta.env) {
  return Boolean(env && env.VITE_DEV_AUTH === "true");
}

function findPersona(oid) {
  if (typeof oid !== "string" || oid.length === 0) return null;
  return PERSONAS.find((p) => p.oid === oid) || null;
}

export function getPersona(storage) {
  if (!storage) return null;
  try {
    const oid = storage.getItem(STORAGE_KEY_DEV_PERSONA);
    return findPersona(oid);
  } catch {
    return null;
  }
}

export function setPersona(storage, oid) {
  const persona = oid === null || oid === undefined ? null : findPersona(oid);
  if (storage) {
    try {
      if (persona) {
        storage.setItem(STORAGE_KEY_DEV_PERSONA, persona.oid);
      } else {
        storage.removeItem(STORAGE_KEY_DEV_PERSONA);
      }
    } catch {
      // ignore storage write failures
    }
  }
  return persona;
}

export function authHeaderFor(persona) {
  if (!persona || typeof persona.oid !== "string" || typeof persona.displayName !== "string") {
    return null;
  }
  const oid = persona.oid.trim();
  const displayName = persona.displayName.trim();
  if (!oid || !displayName) return null;
  return `Bearer dev:${oid}:${displayName}`;
}

// `getStorage` is read on every call, so a persona switch in another tab is seen at once.
export function createDevAuth(getStorage) {
  return {
    getCurrentOid: () => getPersona(getStorage())?.oid ?? null,
    getAuthorization: async () => {
      const persona = getPersona(getStorage());
      const header = authHeaderFor(persona);
      return header ? { oid: persona.oid, header } : null;
    },
  };
}
