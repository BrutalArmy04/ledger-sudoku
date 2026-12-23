const DEFAULT_DEV_API_URL = 'http://localhost:5100';
const DEV_RENDERER_ORIGIN = 'http://localhost:5173';
const API_ENABLED_ARG = '--ledger-api-enabled';
const ALLOWED_METHODS = new Set(['GET', 'POST']);
const MAX_BODY_BYTES = 64 * 1024;
const MIN_TIMEOUT_MS = 1000;
const MAX_TIMEOUT_MS = 120000;
const DEFAULT_TIMEOUT_MS = 5000;

function validateBaseUrl(raw) {
  if (typeof raw !== 'string') return null;
  const trimmed = raw.trim();
  if (!trimmed || trimmed !== raw || trimmed.includes('?') || trimmed.includes('#')) {
    return null;
  }

  let url;
  try {
    url = new URL(trimmed);
  } catch {
    return null;
  }

  if (url.protocol !== 'http:' && url.protocol !== 'https:') return null;
  if (!url.hostname || url.username || url.password) return null;
  if (url.pathname !== '/' || url.search || url.hash) return null;

  return url.origin;
}

function resolveApiBaseUrl(envValue, isPackaged, onWarning = console.warn) {
  if (envValue !== undefined && envValue !== null && String(envValue).trim() !== '') {
    const raw = String(envValue);
    const validated = validateBaseUrl(raw);
    if (validated) {
      return validated;
    }
    if (typeof onWarning === 'function') {
      onWarning(
        `[ledger-api] Ignoring invalid LEDGER_API_URL '${raw}': must be an absolute http/https URL without path, query, or fragment.`
      );
    }
  }

  return isPackaged ? null : DEFAULT_DEV_API_URL;
}

function isAllowedSenderUrl(senderUrl, isDev) {
  if (typeof senderUrl !== 'string' || senderUrl.length === 0) return false;
  let url;
  try {
    url = new URL(senderUrl);
  } catch {
    return false;
  }
  return isDev ? url.origin === DEV_RENDERER_ORIGIN : url.protocol === 'file:';
}

function hasWhitespaceOrControlChar(str) {
  if (/\s/.test(str)) return true;
  for (let i = 0; i < str.length; i++) {
    const code = str.charCodeAt(i);
    if (code <= 0x1f || code === 0x7f) return true;
  }
  return false;
}

function isValidApiPath(path) {
  if (typeof path !== 'string' || !path.startsWith('/api/')) return false;
  if (path.includes('..') || path.includes('://') || path.includes('//') || path.includes('\\')) {
    return false;
  }
  if (hasWhitespaceOrControlChar(path)) return false;

  try {
    const decoded = decodeURIComponent(path);
    if (decoded.includes('..') || decoded.includes('\\')) return false;
  } catch {
    return false;
  }

  return true;
}

function filterAllowedHeaders(rawHeaders) {
  const headers = {};
  if (!rawHeaders || typeof rawHeaders !== 'object' || Array.isArray(rawHeaders)) {
    return headers;
  }

  for (const [key, value] of Object.entries(rawHeaders)) {
    if (typeof value !== 'string') continue;
    const lower = key.toLowerCase();
    if (lower === 'authorization') {
      headers.Authorization = value;
    } else if (lower === 'content-type') {
      headers['Content-Type'] = value;
    }
  }

  return headers;
}

function clampTimeoutMs(raw) {
  if (typeof raw !== 'number' || !Number.isFinite(raw)) {
    return DEFAULT_TIMEOUT_MS;
  }
  return Math.min(MAX_TIMEOUT_MS, Math.max(MIN_TIMEOUT_MS, Math.trunc(raw)));
}

function validateBridgeRequest(req) {
  if (!req || typeof req !== 'object' || Array.isArray(req)) {
    throw new Error('Bridge request must be an object.');
  }

  const { method, path, headers, body, timeoutMs } = req;

  if (typeof method !== 'string' || !ALLOWED_METHODS.has(method)) {
    throw new Error('Bridge request method must be GET or POST.');
  }

  if (!isValidApiPath(path)) {
    throw new Error('Bridge request path must start with /api/ and contain no traversal or scheme.');
  }

  let validatedBody;
  if (body !== undefined && body !== null) {
    if (method === 'GET') {
      throw new Error('GET requests must not include a body.');
    }
    if (typeof body !== 'string') {
      throw new Error('Bridge request body must be a string.');
    }
    if (Buffer.byteLength(body, 'utf8') > MAX_BODY_BYTES) {
      throw new Error(`Bridge request body exceeds ${MAX_BODY_BYTES} bytes.`);
    }
    validatedBody = body;
  }

  return {
    method,
    path,
    headers: filterAllowedHeaders(headers),
    body: validatedBody,
    timeoutMs: clampTimeoutMs(timeoutMs),
  };
}

function createApiBridgeHandler({ baseUrl, isDev, fetchImpl }) {
  return async function handleApiRequest(event, req) {
    const senderUrl = event && event.senderFrame ? event.senderFrame.url : '';
    if (!isAllowedSenderUrl(senderUrl, isDev)) {
      throw new Error('Forbidden sender frame.');
    }

    if (!baseUrl) {
      return { status: 0, error: 'unavailable' };
    }

    const validated = validateBridgeRequest(req);
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), validated.timeoutMs);

    try {
      const response = await fetchImpl(`${baseUrl}${validated.path}`, {
        method: validated.method,
        headers: validated.headers,
        body: validated.body,
        signal: controller.signal,
      });
      const text = await response.text();
      return { status: response.status, body: text };
    } catch {
      return { status: 0, error: 'unavailable' };
    } finally {
      clearTimeout(timer);
    }
  };
}

module.exports = {
  API_ENABLED_ARG,
  DEFAULT_DEV_API_URL,
  DEFAULT_TIMEOUT_MS,
  MAX_BODY_BYTES,
  MAX_TIMEOUT_MS,
  MIN_TIMEOUT_MS,
  clampTimeoutMs,
  createApiBridgeHandler,
  filterAllowedHeaders,
  isAllowedSenderUrl,
  resolveApiBaseUrl,
  validateBaseUrl,
  validateBridgeRequest,
};
