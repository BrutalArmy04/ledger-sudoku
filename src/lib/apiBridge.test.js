import { describe, expect, it, vi } from "vitest";
import { SERVER_WAKE_TIMEOUT_MS } from "./apiClient.js";
import apiBridge from "../../electron/apiBridge.cjs";

const {
  DEFAULT_DEV_API_URL,
  MAX_BODY_BYTES,
  MAX_TIMEOUT_MS,
  MIN_TIMEOUT_MS,
  createApiBridgeHandler,
  isAllowedSenderUrl,
  resolveApiBaseUrl,
  validateBridgeRequest,
} = apiBridge;

describe("electron apiBridge: resolveApiBaseUrl", () => {
  it("returns normalized origin when LEDGER_API_URL is set and valid (unpackaged and packaged)", () => {
    const warn = vi.fn();
    expect(resolveApiBaseUrl("https://api.example.com", false, warn)).toBe("https://api.example.com");
    expect(resolveApiBaseUrl("https://api.example.com/", true, warn)).toBe("https://api.example.com");
    expect(resolveApiBaseUrl("http://localhost:5100", true, warn)).toBe("http://localhost:5100");
    expect(warn).not.toHaveBeenCalled();
  });

  it("logs a warning and treats invalid LEDGER_API_URL as unset", () => {
    const invalidValues = [
      "localhost:5100",
      "ftp://localhost:5100",
      "http://localhost:5100/api",
      "http://localhost:5100/?a=1",
      "http://localhost:5100/#hash",
      "http://user:pass@localhost:5100",
      " http://localhost:5100 ",
    ];

    for (const raw of invalidValues) {
      const warnDev = vi.fn();
      expect(resolveApiBaseUrl(raw, false, warnDev)).toBe(DEFAULT_DEV_API_URL);
      expect(warnDev).toHaveBeenCalledTimes(1);

      const warnProd = vi.fn();
      expect(resolveApiBaseUrl(raw, true, warnProd)).toBeNull();
      expect(warnProd).toHaveBeenCalledTimes(1);
    }
  });

  it("defaults to http://localhost:5100 when unset and unpackaged", () => {
    const warn = vi.fn();
    expect(resolveApiBaseUrl(undefined, false, warn)).toBe("http://localhost:5100");
    expect(resolveApiBaseUrl("", false, warn)).toBe("http://localhost:5100");
    expect(resolveApiBaseUrl("   ", false, warn)).toBe("http://localhost:5100");
    expect(warn).not.toHaveBeenCalled();
  });

  it("returns null (no API) when unset and packaged", () => {
    const warn = vi.fn();
    expect(resolveApiBaseUrl(undefined, true, warn)).toBeNull();
    expect(resolveApiBaseUrl("", true, warn)).toBeNull();
    expect(warn).not.toHaveBeenCalled();
  });
});

describe("electron apiBridge: sender frame validation", () => {
  it("allows http://localhost:5173 in dev and refuses everything else", () => {
    expect(isAllowedSenderUrl("http://localhost:5173/", true)).toBe(true);
    expect(isAllowedSenderUrl("http://localhost:5173/index.html", true)).toBe(true);
    expect(isAllowedSenderUrl("file:///C:/app/dist/index.html", true)).toBe(false);
    expect(isAllowedSenderUrl("http://localhost:5174/", true)).toBe(false);
    expect(isAllowedSenderUrl("https://evil.example/", true)).toBe(false);
    expect(isAllowedSenderUrl("", true)).toBe(false);
  });

  it("allows file:// when packaged and refuses http/https", () => {
    expect(isAllowedSenderUrl("file:///C:/app/dist/index.html", false)).toBe(true);
    expect(isAllowedSenderUrl("http://localhost:5173/", false)).toBe(false);
    expect(isAllowedSenderUrl("https://evil.example/", false)).toBe(false);
    expect(isAllowedSenderUrl("about:blank", false)).toBe(false);
  });
});

describe("electron apiBridge: request validation", () => {
  it("accepts valid GET and POST requests, strips non-allowlisted headers, and clamps timeout", () => {
    const req = validateBridgeRequest({
      method: "POST",
      path: "/api/games?limit=10",
      headers: {
        authorization: "Bearer dev:dev-alice:Alice",
        "content-type": "application/json",
        "x-evil": "drop-me",
        cookie: "session=abc",
      },
      body: '{"id":"1"}',
      timeoutMs: 50,
    });

    expect(req).toEqual({
      method: "POST",
      path: "/api/games?limit=10",
      headers: {
        Authorization: "Bearer dev:dev-alice:Alice",
        "Content-Type": "application/json",
      },
      body: '{"id":"1"}',
      timeoutMs: MIN_TIMEOUT_MS,
    });

    const high = validateBridgeRequest({ method: "GET", path: "/api/daily", timeoutMs: 999999 });
    expect(high.timeoutMs).toBe(MAX_TIMEOUT_MS);

    // The renderer asks for this long when the server may be asleep.
    const waking = validateBridgeRequest({ method: "GET", path: "/api/daily", timeoutMs: SERVER_WAKE_TIMEOUT_MS });
    expect(waking.timeoutMs).toBe(SERVER_WAKE_TIMEOUT_MS);
  });

  it("rejects non-GET/POST methods", () => {
    for (const method of ["PUT", "DELETE", "PATCH", "OPTIONS", "get"]) {
      expect(() => validateBridgeRequest({ method, path: "/api/daily" })).toThrow();
    }
  });

  it("rejects paths not starting with /api/, containing .., schemes, or control chars", () => {
    const badPaths = [
      "/health",
      "api/daily",
      "http://evil.example/api/daily",
      "/api/../admin/functions/GenerateDailyPuzzle",
      "/api/%2e%2e/secret",
      "/api//evil",
      "/api/foo\\bar",
      "/api/daily\r\nX-Injected: 1",
    ];
    for (const path of badPaths) {
      expect(() => validateBridgeRequest({ method: "GET", path })).toThrow();
    }
  });

  it("rejects non-string bodies, bodies over 64 KB, and bodies on GET", () => {
    expect(() => validateBridgeRequest({ method: "POST", path: "/api/games", body: { a: 1 } })).toThrow();
    expect(() =>
      validateBridgeRequest({ method: "POST", path: "/api/games", body: "a".repeat(MAX_BODY_BYTES + 1) })
    ).toThrow();
    expect(() =>
      validateBridgeRequest({ method: "POST", path: "/api/games", body: "a".repeat(MAX_BODY_BYTES) })
    ).not.toThrow();
    expect(() => validateBridgeRequest({ method: "GET", path: "/api/daily", body: "{}" })).toThrow();
  });
});

describe("electron apiBridge: createApiBridgeHandler", () => {
  const devEvent = { senderFrame: { url: "http://localhost:5173/" } };

  it("refuses requests from disallowed sender frames without calling fetch", async () => {
    const fetchImpl = vi.fn();
    const handler = createApiBridgeHandler({
      baseUrl: "http://localhost:5100",
      isDev: true,
      fetchImpl,
    });

    await expect(
      handler({ senderFrame: { url: "https://evil.example/" } }, { method: "GET", path: "/api/daily" })
    ).rejects.toThrow(/Forbidden sender/);
    expect(fetchImpl).not.toHaveBeenCalled();
  });

  it("forwards validated requests to fetchImpl and returns status + body", async () => {
    const fetchImpl = vi.fn().mockResolvedValue({
      status: 201,
      text: async () => '{"status":"created"}',
    });
    const handler = createApiBridgeHandler({
      baseUrl: "http://localhost:5100",
      isDev: true,
      fetchImpl,
    });

    const result = await handler(devEvent, {
      method: "POST",
      path: "/api/games",
      headers: { Authorization: "Bearer dev:dev-alice:Alice", "Content-Type": "application/json", "X-Other": "no" },
      body: '{"id":"g1"}',
      timeoutMs: 3000,
    });

    expect(fetchImpl).toHaveBeenCalledTimes(1);
    const [url, init] = fetchImpl.mock.calls[0];
    expect(url).toBe("http://localhost:5100/api/games");
    expect(init.method).toBe("POST");
    expect(init.headers).toEqual({
      Authorization: "Bearer dev:dev-alice:Alice",
      "Content-Type": "application/json",
    });
    expect(init.body).toBe('{"id":"g1"}');
    expect(result).toEqual({ status: 201, body: '{"status":"created"}' });
  });

  it("returns { status: 0, error: 'unavailable' } on network error or timeout", async () => {
    const fetchFail = vi.fn().mockRejectedValue(new TypeError("ECONNREFUSED"));
    const h1 = createApiBridgeHandler({ baseUrl: "http://localhost:5100", isDev: true, fetchImpl: fetchFail });
    expect(await h1(devEvent, { method: "GET", path: "/api/daily" })).toEqual({
      status: 0,
      error: "unavailable",
    });

    const fetchSlow = vi.fn(
      (_url, { signal }) =>
        new Promise((_resolve, reject) => {
          signal.addEventListener("abort", () => reject(new DOMException("Aborted", "AbortError")));
        })
    );
    const h2 = createApiBridgeHandler({ baseUrl: "http://localhost:5100", isDev: true, fetchImpl: fetchSlow });
    expect(await h2(devEvent, { method: "GET", path: "/api/daily", timeoutMs: 1000 })).toEqual({
      status: 0,
      error: "unavailable",
    });
  });
});
