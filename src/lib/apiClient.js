import { authHeaderFor, getPersona, isDevAuthEnabled } from "./devAuth.js";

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

export function createApiClient({
  baseUrl = "",
  bridge = null,
  fetchImpl = globalThis.fetch,
  getAuthHeader = () => null,
} = {}) {
  const normalizedBaseUrl = normalizeBaseUrl(baseUrl);
  const hasBridge = Boolean(bridge && typeof bridge.request === "function");

  function isAvailable() {
    return hasBridge || normalizedBaseUrl.length > 0;
  }

  async function request(method, path, { body, auth = false, timeoutMs = 5000 } = {}) {
    if (!isAvailable()) {
      return { ok: false, status: 0, data: null, unavailable: true };
    }

    const headers = {};
    if (auth) {
      const authHeader = typeof getAuthHeader === "function" ? getAuthHeader() : null;
      if (!authHeader) {
        return { ok: false, status: 401, data: null, unavailable: false, unauthenticated: true };
      }
      headers.Authorization = authHeader;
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

export function getDefaultApiClient() {
  const env = import.meta.env || {};
  const bridge = typeof window !== "undefined" && window.ledgerApi ? window.ledgerApi : null;
  const getAuthHeader = isDevAuthEnabled(env)
    ? () => authHeaderFor(getPersona(safeLocalStorage()))
    : () => null;

  return createApiClient({
    baseUrl: env.VITE_API_URL || "",
    bridge,
    getAuthHeader,
  });
}
