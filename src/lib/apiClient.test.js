import { describe, expect, it, vi } from "vitest";
import { createApiClient } from "./apiClient.js";
import { PERSONAS, authHeaderFor } from "./devAuth.js";

describe("apiClient", () => {
  it("reports unavailable and never calls fetch when neither baseUrl nor bridge is set", async () => {
    const fetchImpl = vi.fn();
    const client = createApiClient({ baseUrl: "", bridge: null, fetchImpl });

    expect(client.isAvailable()).toBe(false);
    const result = await client.request("GET", "/api/daily");

    expect(result).toEqual({ ok: false, status: 0, data: null, unavailable: true });
    expect(fetchImpl).not.toHaveBeenCalled();
  });

  it("uses bridge when present even if baseUrl is also set", async () => {
    const fetchImpl = vi.fn();
    const bridge = {
      request: vi.fn().mockResolvedValue({
        status: 200,
        body: JSON.stringify({ status: "healthy" }),
      }),
    };
    const client = createApiClient({
      baseUrl: "http://localhost:5100",
      bridge,
      fetchImpl,
      getAuthHeader: () => authHeaderFor(PERSONAS[0]),
    });

    expect(client.isAvailable()).toBe(true);
    const result = await client.request("POST", "/api/games", {
      body: { id: "g1" },
      auth: true,
      timeoutMs: 2500,
    });

    expect(fetchImpl).not.toHaveBeenCalled();
    expect(bridge.request).toHaveBeenCalledWith({
      method: "POST",
      path: "/api/games",
      headers: {
        Authorization: "Bearer dev:dev-alice:Alice",
        "Content-Type": "application/json",
      },
      body: JSON.stringify({ id: "g1" }),
      timeoutMs: 2500,
    });
    expect(result).toEqual({
      ok: true,
      status: 200,
      data: { status: "healthy" },
      unavailable: false,
    });
  });

  it("maps bridge status 0 / error or bridge rejection to unavailable", async () => {
    const bridgeError = {
      request: vi.fn().mockResolvedValue({ status: 0, error: "unavailable" }),
    };
    const c1 = createApiClient({ bridge: bridgeError });
    expect(await c1.request("GET", "/api/daily")).toEqual({
      ok: false,
      status: 0,
      data: null,
      unavailable: true,
    });

    const bridgeThrow = {
      request: vi.fn().mockRejectedValue(new Error("ipc closed")),
    };
    const c2 = createApiClient({ bridge: bridgeThrow });
    expect(await c2.request("GET", "/api/daily")).toEqual({
      ok: false,
      status: 0,
      data: null,
      unavailable: true,
    });
  });

  it("uses fetch with normalized baseUrl, sends JSON body, and parses JSON response", async () => {
    const fetchImpl = vi.fn().mockResolvedValue({
      status: 201,
      text: async () => JSON.stringify({ id: "abc", status: "created" }),
    });
    const client = createApiClient({
      baseUrl: "http://localhost:5100/",
      fetchImpl,
      getAuthHeader: () => authHeaderFor(PERSONAS[1]),
    });

    expect(client.isAvailable()).toBe(true);
    const result = await client.request("POST", "/api/games", {
      body: { id: "abc" },
      auth: true,
    });

    expect(fetchImpl).toHaveBeenCalledTimes(1);
    const [url, init] = fetchImpl.mock.calls[0];
    expect(url).toBe("http://localhost:5100/api/games");
    expect(init.method).toBe("POST");
    expect(init.headers).toEqual({
      Authorization: "Bearer dev:dev-bob:Bob",
      "Content-Type": "application/json",
    });
    expect(init.body).toBe(JSON.stringify({ id: "abc" }));
    expect(init.signal).toBeInstanceOf(AbortSignal);
    expect(result).toEqual({
      ok: true,
      status: 201,
      data: { id: "abc", status: "created" },
      unavailable: false,
    });
  });

  it("short-circuits with 401 unauthenticated when auth is required and no persona is active", async () => {
    const fetchImpl = vi.fn();
    const client = createApiClient({
      baseUrl: "http://localhost:5100",
      fetchImpl,
      getAuthHeader: () => null,
    });

    const result = await client.request("POST", "/api/daily/start", { auth: true });

    expect(result).toEqual({
      ok: false,
      status: 401,
      data: null,
      unavailable: false,
      unauthenticated: true,
    });
    expect(fetchImpl).not.toHaveBeenCalled();
  });

  it("does not attach Authorization header on anonymous requests even when a persona exists", async () => {
    const fetchImpl = vi.fn().mockResolvedValue({
      status: 200,
      text: async () => JSON.stringify({ difficulty: "Hard" }),
    });
    const client = createApiClient({
      baseUrl: "http://localhost:5100",
      fetchImpl,
      getAuthHeader: () => authHeaderFor(PERSONAS[0]),
    });

    await client.request("GET", "/api/daily");

    const [, init] = fetchImpl.mock.calls[0];
    expect(init.headers).toEqual({});
  });

  it("returns data null for non-JSON or empty response bodies", async () => {
    const fetchNonJson = vi.fn().mockResolvedValue({
      status: 502,
      text: async () => "<html>Bad Gateway</html>",
    });
    const c1 = createApiClient({ baseUrl: "http://localhost:5100", fetchImpl: fetchNonJson });
    expect(await c1.request("GET", "/api/daily")).toEqual({
      ok: false,
      status: 502,
      data: null,
      unavailable: false,
    });

    const fetchEmpty = vi.fn().mockResolvedValue({
      status: 204,
      text: async () => "",
    });
    const c2 = createApiClient({ baseUrl: "http://localhost:5100", fetchImpl: fetchEmpty });
    expect(await c2.request("GET", "/api/daily")).toEqual({
      ok: true,
      status: 204,
      data: null,
      unavailable: false,
    });
  });

  it("aborts and returns unavailable on timeout or network failure", async () => {
    const fetchSlow = vi.fn(
      (_url, { signal }) =>
        new Promise((_resolve, reject) => {
          signal.addEventListener("abort", () => {
            reject(new DOMException("Aborted", "AbortError"));
          });
        })
    );
    const c1 = createApiClient({ baseUrl: "http://localhost:5100", fetchImpl: fetchSlow });
    const timedOut = await c1.request("GET", "/api/puzzles/Easy", { timeoutMs: 25 });
    expect(timedOut).toEqual({ ok: false, status: 0, data: null, unavailable: true });

    const fetchFail = vi.fn().mockRejectedValue(new TypeError("Failed to fetch"));
    const c2 = createApiClient({ baseUrl: "http://localhost:5100", fetchImpl: fetchFail });
    const failed = await c2.request("GET", "/api/puzzles/Easy");
    expect(failed).toEqual({ ok: false, status: 0, data: null, unavailable: true });
  });
});
