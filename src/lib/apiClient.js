import { readEntraConfig } from "./auth/entraConfig.js";
import { createWebAuth } from "./auth/webAuth.js";
import { createDevAuth, isDevAuthEnabled } from "./devAuth.js";

// A paused database needs about a minute to wake up, and the API keeps retrying for that long.
// Used by every request that may be the first one to reach it.
export const SERVER_WAKE_TIMEOUT_MS = 120_000;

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

  async function send(method, path, { body, auth, expectedOid, timeoutMs }, abortSignal) {
    const headers = {};
    if (auth) {
      const { header, failure } = await authorize(authProvider, expectedOid);
      if (failure) return { ...failure };
      headers.Authorization = header;
    }

    // Getting the token can outlast the limit or a Cancel. Then nothing may be sent any more.
    if (abortSignal.aborted) return { ...UNAVAILABLE };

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

    try {
      const response = await fetchImpl(`${normalizedBaseUrl}${path}`, {
        method,
        headers,
        body: serializedBody,
        signal: abortSignal,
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
    }
  }

  // Always settles within `timeoutMs`, or at once when `signal` aborts, whatever it waits for.
  // After that the server may still finish the request, so "no answer" never means "not done".
  async function request(
    method,
    path,
    { body, auth = false, expectedOid = null, timeoutMs = 5000, signal = null } = {}
  ) {
    if (!isAvailable()) {
      return { ok: false, status: 0, data: null, unavailable: true };
    }
    if (signal?.aborted) return { ...UNAVAILABLE, cancelled: true };

    const controller = new AbortController();
    let timer;
    let onCancel;
    const stopped = new Promise((resolve) => {
      const stop = (reason) => {
        resolve({ ...UNAVAILABLE, ...reason });
        controller.abort();
      };
      timer = setTimeout(() => stop({ timedOut: true }), timeoutMs);
      onCancel = () => stop({ cancelled: true });
      signal?.addEventListener("abort", onCancel, { once: true });
    });

    try {
      return await Promise.race([
        stopped,
        send(method, path, { body, auth, expectedOid, timeoutMs }, controller.signal),
      ]);
    } finally {
      clearTimeout(timer);
      signal?.removeEventListener("abort", onCancel);
    }
  }

  return { isAvailable, request };
}

// Without the setting, the build leaves MSAL out completely.
const loadMsal = import.meta.env.VITE_ENTRA_CLIENT_ID ? () => import("@azure/msal-browser") : null;

// Who is signed in: { getCurrentOid(), getAuthorization(oid) }, or null when sign-in is off.
// Signing in on the web adds more to it (see createWebAuth). The desktop app does not offer it yet.
export function getDefaultAuth() {
  const env = import.meta.env || {};
  const isDesktop =
    typeof window !== "undefined" && (Boolean(window.ledgerApi) || window.location?.protocol === "file:");
  if (!isDesktop) {
    const { config, problem } = readEntraConfig(env);
    if (problem) {
      console.warn(`Sign-in is turned off. ${problem}`);
      return null;
    }
    if (config) return createWebAuth({ config, loadMsal });
  }
  return isDevAuthEnabled(env) ? createDevAuth(safeLocalStorage) : null;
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
