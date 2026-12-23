import { createDevAuth, isDevAuthEnabled } from "./devAuth.js";

function normalizeBaseUrl(baseUrl) {
  if (typeof baseUrl !== "string") return "";
  return baseUrl.trim().replace(/\/+$/, "");
}

function parseJsonBody(text) {
  if (typeof text !== "string" || text.trim().length === 0) return null;
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}

function safeLocalStorage() {
  try {
    return typeof localStorage === "undefined" ? null : localStorage;
  } catch {
    return null;
  }
}

const UNAVAILABLE = Object.freeze({ ok: false, status: 0, data: null, unavailable: true });
const UNAUTHENTICATED = Object.freeze({
  ok: false,
  status: 401,
  data: null,
  unavailable: false,
  unauthenticated: true,
});
const ACCOUNT_CHANGED = Object.freeze({
  ok: false,
  status: 0,
  data: null,
  unavailable: false,
  accountChanged: true,
});

// Returns { header } for the expected account, or { failure } if nothing may be sent.
// `unauthenticated` means that nobody is signed in here. A 401 from the server does not mean that:
// the API also answers 401 while it cannot reach the sign-in service.
async function authorize(auth, expectedOid) {
  const oid = auth?.getCurrentOid() ?? null;
  if (!oid) return { failure: UNAUTHENTICATED };
  if (expectedOid && oid !== expectedOid) return { failure: ACCOUNT_CHANGED };

  let authorization;
  try {
    authorization = await auth.getAuthorization(oid);
  } catch {
    return { failure: UNAVAILABLE };
  }

  // Getting a token can take a while, and the account may have changed meanwhile.
  const oidNow = auth.getCurrentOid();
  if (!authorization) return { failure: oidNow === oid ? UNAUTHENTICATED : ACCOUNT_CHANGED };
  if (authorization.oid !== oid || oidNow !== oid) return { failure: ACCOUNT_CHANGED };
  return { header: authorization.header };
}

export function createApiClient({
  baseUrl = "",
  bridge = null,
  fetchImpl = globalThis.fetch,
  auth: authProvider = null,
} = {}) {
  const normalizedBaseUrl = normalizeBaseUrl(baseUrl);
  const hasBridge = Boolean(bridge && typeof bridge.request === "function");

  function isAvailable() {
    return hasBridge || normalizedBaseUrl.length > 0;
  }

  async function request(method, path, { body, auth = false, expectedOid = null, timeoutMs = 5000 } = {}) {
    if (!isAvailable()) {
      return { ok: false, status: 0, data: null, unavailable: true };
    }

    const headers = {};
    if (auth) {
      const { header, failure } = await authorize(authProvider, expectedOid);
      if (failure) return { ...failure };
      headers.Authorization = header;
    }

    let serializedBody;
    if (body !== undefined) {
      serializedBody = typeof body === "string" ? body : JSON.stringify(body);
      headers["Content-Type"] = "application/json";
    }

    if (hasBridge) {
      try {
        const res = await bridge.request({
          method,
          path,
          headers,
          body: serializedBody,
          timeoutMs,
        });
        if (!res || typeof res.status !== "number" || res.status === 0) {
          return { ok: false, status: 0, data: null, unavailable: true };
        }
        const data = parseJsonBody(res.body);
        return {
          ok: res.status >= 200 && res.status < 300,
          status: res.status,
          data,
          unavailable: false,
        };
      } catch {
        return { ok: false, status: 0, data: null, unavailable: true };
      }
    }

    if (typeof fetchImpl !== "function") {
      return { ok: false, status: 0, data: null, unavailable: true };
    }

    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    try {
      const response = await fetchImpl(`${normalizedBaseUrl}${path}`, {
        method,
        headers,
        body: serializedBody,
        signal: controller.signal,
      });
      const text = await response.text();
      const data = parseJsonBody(text);
      return {
        ok: response.status >= 200 && response.status < 300,
        status: response.status,
        data,
        unavailable: false,
      };
    } catch {
      return { ok: false, status: 0, data: null, unavailable: true };
    } finally {
      clearTimeout(timer);
    }
  }

  return { isAvailable, request };
}

// Who is signed in: { getCurrentOid(), getAuthorization(oid) }, or null when sign-in is off.
export function getDefaultAuth() {
  return isDevAuthEnabled(import.meta.env || {}) ? createDevAuth(safeLocalStorage) : null;
}

export function getDefaultApiClient(auth = null) {
  const env = import.meta.env || {};
  const bridge = typeof window !== "undefined" && window.ledgerApi ? window.ledgerApi : null;

  return createApiClient({
    baseUrl: env.VITE_API_URL || "",
    bridge,
    auth,
  });
}
