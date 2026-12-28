import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SERVER_WAKE_TIMEOUT_MS, createApiClient, getDefaultAuth } from "./apiClient.js";
import { PERSONAS, STORAGE_KEY_DEV_PERSONA, authHeaderFor, createDevAuth } from "./devAuth.js";

function authFor(persona) {
  return {
    getCurrentOid: () => persona?.oid ?? null,
    getAuthorization: async () => ({ oid: persona.oid, header: authHeaderFor(persona) }),
  };
}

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
      auth: authFor(PERSONAS[0]),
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
      auth: authFor(PERSONAS[1]),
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
      auth: authFor(null),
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
      auth: authFor(PERSONAS[0]),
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
    expect(timedOut).toEqual({ ok: false, status: 0, data: null, unavailable: true, timedOut: true });

    const fetchFail = vi.fn().mockRejectedValue(new TypeError("Failed to fetch"));
    const c2 = createApiClient({ baseUrl: "http://localhost:5100", fetchImpl: fetchFail });
    const failed = await c2.request("GET", "/api/puzzles/Easy");
    expect(failed).toEqual({ ok: false, status: 0, data: null, unavailable: true });
  });
});

describe("apiClient: account binding", () => {
  const ok = () => vi.fn().mockResolvedValue({ status: 200, text: async () => "{}" });
  const send = (client, expectedOid) =>
    client.request("POST", "/api/games", { body: { id: "g1" }, auth: true, expectedOid });

  it("sends when the signed-in account is the expected one", async () => {
    const fetchImpl = ok();
    const client = createApiClient({ baseUrl: "https://api.test", fetchImpl, auth: authFor(PERSONAS[0]) });

    expect((await send(client, "dev-alice")).ok).toBe(true);
    expect(fetchImpl.mock.calls[0][1].headers.Authorization).toBe("Bearer dev:dev-alice:Alice");
  });

  it("sends nothing and asks for no token when another account is signed in", async () => {
    const fetchImpl = ok();
    const auth = { getCurrentOid: () => "dev-bob", getAuthorization: vi.fn() };
    const client = createApiClient({ baseUrl: "https://api.test", fetchImpl, auth });

    expect(await send(client, "dev-alice")).toMatchObject({ ok: false, status: 0, accountChanged: true });
    expect(auth.getAuthorization).not.toHaveBeenCalled();
    expect(fetchImpl).not.toHaveBeenCalled();
  });

  it.each([
    ["another account signs in", "dev-bob"],
    ["the account signs out", null],
  ])("sends nothing when %s while the token is being fetched", async (_name, nextOid) => {
    for (const withBridge of [false, true]) {
      let current = "dev-alice";
      const fetchImpl = ok();
      const bridge = withBridge ? { request: vi.fn() } : null;
      const auth = {
        getCurrentOid: () => current,
        getAuthorization: async (oid) => {
          current = nextOid;
          return { oid, header: "Bearer alice" };
        },
      };
      const client = createApiClient({ baseUrl: "https://api.test", fetchImpl, bridge, auth });

      expect(await send(client, "dev-alice")).toMatchObject({ status: 0, accountChanged: true });
      expect(fetchImpl).not.toHaveBeenCalled();
      if (bridge) expect(bridge.request).not.toHaveBeenCalled();
    }
  });

  it("sends nothing when the token belongs to another account", async () => {
    const fetchImpl = ok();
    const auth = {
      getCurrentOid: () => "dev-alice",
      getAuthorization: async () => ({ oid: "dev-bob", header: "Bearer bob" }),
    };
    const client = createApiClient({ baseUrl: "https://api.test", fetchImpl, auth });

    expect(await send(client, "dev-alice")).toMatchObject({ accountChanged: true });
    expect(await send(client, undefined)).toMatchObject({ accountChanged: true });
    expect(fetchImpl).not.toHaveBeenCalled();
  });

  it("tells an account change apart from being signed out when there is no token", async () => {
    let current = "dev-alice";
    let nextOid = "dev-bob";
    const auth = {
      getCurrentOid: () => current,
      getAuthorization: async () => {
        current = nextOid;
        return null;
      },
    };
    const client = createApiClient({ baseUrl: "https://api.test", fetchImpl: ok(), auth });
    expect(await send(client, "dev-alice")).toMatchObject({ status: 0, accountChanged: true });

    current = nextOid = "dev-alice";
    expect(await send(client, "dev-alice")).toMatchObject({ status: 401, unauthenticated: true });
  });

  it("treats a failed token request as unavailable, not as signed out", async () => {
    const fetchImpl = ok();
    const auth = {
      getCurrentOid: () => "dev-alice",
      getAuthorization: async () => {
        throw new Error("network");
      },
    };
    const client = createApiClient({ baseUrl: "https://api.test", fetchImpl, auth });

    const res = await send(client, "dev-alice");
    expect(res).toMatchObject({ status: 0, unavailable: true });
    expect(res.unauthenticated).toBeUndefined();
    expect(fetchImpl).not.toHaveBeenCalled();
  });

  it.each([401, 403])("reports a %i from the server without calling the user signed out", async (status) => {
    const fetchImpl = vi.fn().mockResolvedValue({ status, text: async () => "" });
    const client = createApiClient({ baseUrl: "https://api.test", fetchImpl, auth: authFor(PERSONAS[0]) });

    const res = await send(client, "dev-alice");
    expect(res.status).toBe(status);
    expect(res.unauthenticated).toBeUndefined();
  });

  it("follows a persona switch made in another tab", async () => {
    const values = new Map([[STORAGE_KEY_DEV_PERSONA, "dev-alice"]]);
    const auth = createDevAuth(() => ({ getItem: (key) => values.get(key) ?? null }));
    expect(auth.getCurrentOid()).toBe("dev-alice");

    values.set(STORAGE_KEY_DEV_PERSONA, "dev-bob");
    expect(auth.getCurrentOid()).toBe("dev-bob");
    expect(await auth.getAuthorization()).toEqual({ oid: "dev-bob", header: "Bearer dev:dev-bob:Bob" });

    values.clear();
    expect(auth.getCurrentOid()).toBeNull();
    expect(await auth.getAuthorization()).toBeNull();
  });
});

describe("apiClient: limits and Cancel", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  const never = () => new Promise(() => {});
  const hangingFetch = () => vi.fn(never);

  // Every place where a request can hang: the token, the network and the Electron bridge.
  const hangingClients = () => {
    const signedIn = authFor(PERSONAS[0]);
    return {
      token: createApiClient({
        baseUrl: "https://api.test",
        fetchImpl: hangingFetch(),
        auth: { ...signedIn, getAuthorization: never },
      }),
      network: createApiClient({ baseUrl: "https://api.test", fetchImpl: hangingFetch(), auth: signedIn }),
      bridge: createApiClient({ bridge: { request: vi.fn(never) }, auth: signedIn }),
    };
  };

  it.each(["token", "network", "bridge"])("ends at the limit while the %s hangs", async (where) => {
    vi.useFakeTimers();
    let result = null;
    hangingClients()
      [where].request("POST", "/api/games", { auth: true, timeoutMs: SERVER_WAKE_TIMEOUT_MS })
      .then((res) => {
        result = res;
      });

    await vi.advanceTimersByTimeAsync(119_999);
    expect(result).toBeNull();
    await vi.advanceTimersByTimeAsync(1);
    expect(result).toMatchObject({ ok: false, status: 0, unavailable: true, timedOut: true });
    expect(vi.getTimerCount()).toBe(0);
  });

  it.each(["token", "network", "bridge"])("ends at once on Cancel while the %s hangs", async (where) => {
    const controller = new AbortController();
    const pending = hangingClients()[where].request("POST", "/api/games", {
      auth: true,
      timeoutMs: SERVER_WAKE_TIMEOUT_MS,
      signal: controller.signal,
    });
    controller.abort();

    const result = await pending;
    expect(result).toMatchObject({ ok: false, status: 0, cancelled: true });
    expect(result.timedOut).toBeUndefined();
  });

  it("sends nothing if the token arrives after Cancel", async () => {
    let giveToken;
    const fetchImpl = hangingFetch();
    const controller = new AbortController();
    const client = createApiClient({
      baseUrl: "https://api.test",
      fetchImpl,
      auth: {
        getCurrentOid: () => "dev-alice",
        getAuthorization: () => new Promise((resolve) => (giveToken = resolve)),
      },
    });

    const pending = client.request("POST", "/api/daily/submit", { auth: true, signal: controller.signal });
    controller.abort();
    await pending;
    giveToken({ oid: "dev-alice", header: "Bearer late" });
    await new Promise((resolve) => setTimeout(resolve, 0));

    expect(fetchImpl).not.toHaveBeenCalled();
  });

  it("aborts the network request on Cancel and sends nothing when already cancelled", async () => {
    const fetchImpl = hangingFetch();
    const client = createApiClient({ baseUrl: "https://api.test", fetchImpl });
    const controller = new AbortController();
    const pending = client.request("GET", "/api/daily", { signal: controller.signal });
    controller.abort();
    await pending;
    expect(fetchImpl.mock.calls[0][1].signal.aborted).toBe(true);

    expect(await client.request("GET", "/api/daily", { signal: controller.signal })).toMatchObject({
      cancelled: true,
    });
    expect(fetchImpl).toHaveBeenCalledTimes(1);
  });

  it("fails at once when the network fails, without waiting for the limit", async () => {
    vi.useFakeTimers();
    const fetchImpl = vi.fn().mockRejectedValue(new TypeError("Failed to fetch"));
    const client = createApiClient({ baseUrl: "https://api.test", fetchImpl });

    const result = await client.request("GET", "/api/daily", { timeoutMs: SERVER_WAKE_TIMEOUT_MS });
    expect(result).toEqual({ ok: false, status: 0, data: null, unavailable: true });
    expect(vi.getTimerCount()).toBe(0);
  });
});

describe("getDefaultAuth", () => {
  const CLIENT = "22222222-2222-4222-8222-222222222222";
  const settings = {
    VITE_API_URL: "https://api.example.test",
    VITE_DEV_AUTH: "",
    VITE_ENTRA_AUTHORITY: "https://login.microsoftonline.com/consumers/v2.0",
    VITE_ENTRA_TENANT_ID: "9188040d-6c67-4c5b-b112-36a304b66dad",
    VITE_ENTRA_CLIENT_ID: CLIENT,
    VITE_ENTRA_API_SCOPE: `api://${CLIENT}/games.access`,
  };
  const useSettings = (changes = {}) =>
    Object.entries({ ...settings, ...changes }).forEach(([name, value]) => vi.stubEnv(name, value));
  const usePage = (page = {}) =>
    vi.stubGlobal("window", { location: { href: "https://games.example.test/", protocol: "https:", hash: "" }, ...page });
  let warn;

  beforeEach(() => {
    warn = vi.spyOn(console, "warn").mockImplementation(() => {});
  });
  afterEach(() => {
    vi.unstubAllEnvs();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("offers web sign-in when everything is configured", () => {
    useSettings();
    usePage();
    expect(getDefaultAuth()).toMatchObject({ provider: "microsoft", signIn: expect.any(Function) });
    expect(warn).not.toHaveBeenCalled();
  });

  it("is off, with one warning, when a setting is missing or conflicts", () => {
    usePage();
    useSettings({ VITE_ENTRA_API_SCOPE: "" });
    expect(getDefaultAuth()).toBeNull();
    useSettings({ VITE_DEV_AUTH: "true" });
    expect(getDefaultAuth()).toBeNull();
    expect(warn).toHaveBeenCalledTimes(2);
    expect(warn.mock.calls.flat().join()).not.toContain(CLIENT);
  });

  it("stays off in the desktop app", () => {
    useSettings();
    usePage({ ledgerApi: { request: vi.fn() } });
    expect(getDefaultAuth()).toBeNull();
    usePage({ location: { href: "file:///app/index.html", protocol: "file:", hash: "" } });
    expect(getDefaultAuth()).toBeNull();
    expect(warn).not.toHaveBeenCalled();
  });

  it("keeps the dev personas", () => {
    usePage();
    useSettings({
      VITE_DEV_AUTH: "true",
      VITE_ENTRA_AUTHORITY: "",
      VITE_ENTRA_TENANT_ID: "",
      VITE_ENTRA_CLIENT_ID: "",
      VITE_ENTRA_API_SCOPE: "",
    });
    const auth = getDefaultAuth();
    expect(auth).toMatchObject({ getCurrentOid: expect.any(Function) });
    expect(auth.signIn).toBeUndefined();
  });
});
