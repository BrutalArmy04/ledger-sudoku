import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  DAILY_RESERVE_MS,
  SESSION_KEY_SIGN_IN,
  SESSION_LIFETIME_MS,
  SIGN_IN_TIMEOUT_MS,
  STORAGE_KEY_ACCOUNT,
  createWebAuth,
} from "./webAuth.js";

const TENANT = "9188040d-6c67-4c5b-b112-36a304b66dad";
const ALICE = "00000000-0000-0000-4a1b-2c3d4e5f6071";
const BOB = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";
const SCOPE = "api://22222222-2222-4222-8222-222222222222/games.access";
const RESPONSE = "#code=secret-code&state=secret-state";
const NOW = Date.parse("2026-12-23T12:00:00.000Z");
const QUEUE_KEY = "sudoku_sync_queue_v1";

const accountOf = (oid) => ({ homeAccountId: `${oid}.${TENANT}`, localAccountId: oid, tenantId: TENANT });
const resultOf = (oid, claims = {}) => ({
  account: accountOf(oid ?? "some-sub"),
  accessToken: `token-of-${oid}`,
  idTokenClaims: { oid, tid: TENANT, ...claims },
});
const interactionRequired = () =>
  Object.assign(new Error("alice@example.com must sign in"), { name: "InteractionRequiredAuthError" });

function createStorage(initial = {}) {
  const items = new Map(Object.entries(initial));
  return {
    items,
    getItem: (key) => items.get(key) ?? null,
    setItem: (key, value) => void items.set(key, value),
    removeItem: (key) => void items.delete(key),
  };
}

const marker = (oid, signedInAt = NOW) =>
  JSON.stringify({ oid, signedInAtUtc: new Date(signedInAt).toISOString() });

// A page with a fake MSAL. `accounts` is what MSAL has stored, `response` what the sign-in page sent back.
function setup({
  hash = "",
  signedInAs = null,
  signedInAt = NOW,
  leftFrom = null,
  accounts = signedInAs ? [accountOf(signedInAs)] : [],
  response = async () => null,
  provider = "microsoft",
} = {}) {
  const localStorage = createStorage({
    [QUEUE_KEY]: "unsent games",
    ...(signedInAs ? { [STORAGE_KEY_ACCOUNT]: marker(signedInAs, signedInAt) } : {}),
  });
  const sessionStorage = createStorage(leftFrom ? { [SESSION_KEY_SIGN_IN]: leftFrom } : {});
  const handlers = {};
  const win = {
    localStorage,
    sessionStorage,
    location: { href: `https://games.example.test/sudoku/index.html?a=1${hash}`, hash, reload: vi.fn() },
    history: { replaceState: vi.fn() },
    addEventListener: (type, handler) => (handlers[type] = handler),
  };
  let answer = null; // MSAL reads the response once per page.
  const app = {
    accounts: [...accounts],
    initialize: vi.fn(async () => {}),
    handleRedirectPromise: vi.fn(() => (answer ??= response())),
    getAllAccounts: () => [...app.accounts],
    clearCache: vi.fn(async ({ account } = {}) => {
      app.accounts = account ? app.accounts.filter((a) => a.homeAccountId !== account.homeAccountId) : [];
    }),
    acquireTokenSilent: vi.fn(async ({ account }) => resultOf(account.localAccountId)),
    loginRedirect: vi.fn(() => new Promise(() => {})),
    logoutRedirect: vi.fn(async () => {}),
  };
  const PublicClientApplication = vi.fn(function PublicClientApplication() {
    return app;
  });
  const loadMsal = vi.fn(async () => ({
    PublicClientApplication,
    CacheLookupPolicy: { AccessTokenAndRefreshToken: 2, RefreshToken: 3 },
  }));
  const auth = createWebAuth({
    config: {
      provider,
      authority: "https://login.example.test/consumers",
      knownAuthorities: ["login.example.test"],
      tenantId: TENANT,
      clientId: "client",
      apiScope: SCOPE,
    },
    loadMsal,
    win,
    now: () => NOW,
  });
  return { auth, app, win, handlers, loadMsal, PublicClientApplication, localStorage, sessionStorage };
}

const signedInWith = (app, oid, claims) => async () => {
  const result = resultOf(oid, claims);
  app().accounts.push(result.account);
  return result;
};

describe("createWebAuth", () => {
  let consoleSpies;
  beforeEach(() => {
    consoleSpies = ["log", "info", "warn", "error", "debug"].map((name) =>
      vi.spyOn(console, name).mockImplementation(() => {})
    );
  });
  afterEach(() => {
    for (const spy of consoleSpies) expect(spy).not.toHaveBeenCalled();
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  describe("start", () => {
    it("does not download MSAL for a signed-out player", async () => {
      const { auth, loadMsal } = setup();
      await auth.start();
      expect(auth.getState()).toEqual({ status: "signedOut", oid: null, message: null });
      expect(loadMsal).not.toHaveBeenCalled();
    });

    it("knows a signed-in player at once and keeps them", async () => {
      const { auth, app } = setup({ signedInAs: ALICE });
      expect(auth.getState()).toEqual({ status: "signedIn", oid: ALICE, message: null });
      await auth.start();
      expect(auth.getState().status).toBe("signedIn");
      expect(app.loginRedirect).not.toHaveBeenCalled();
    });

    it("signs out a player whose tokens are gone, for example after the browser was closed", async () => {
      const { auth, localStorage } = setup({ signedInAs: ALICE, accounts: [] });
      await auth.start();
      expect(auth.getState()).toMatchObject({ status: "signedOut", oid: null, message: expect.stringMatching(/ended/) });
      expect(localStorage.getItem(STORAGE_KEY_ACCOUNT)).toBeNull();
      expect(localStorage.getItem(QUEUE_KEY)).toBe("unsent games");
    });

    it("keeps the player when MSAL cannot be loaded", async () => {
      const { auth, loadMsal } = setup({ signedInAs: ALICE });
      loadMsal.mockRejectedValue(new Error("offline"));
      await auth.start();
      expect(auth.getState()).toMatchObject({ status: "signedIn", oid: ALICE });
      await expect(auth.getAuthorization(ALICE)).rejects.toThrow();
      expect(auth.getCurrentOid()).toBe(ALICE);
    });

    it("sends MSAL the settings, a clean address and no logger", async () => {
      const { auth, PublicClientApplication } = setup({ signedInAs: ALICE });
      await auth.start();
      expect(PublicClientApplication).toHaveBeenCalledTimes(1);
      const options = PublicClientApplication.mock.calls[0][0];
      expect(options.auth).toEqual({
        clientId: "client",
        authority: "https://login.example.test/consumers",
        knownAuthorities: ["login.example.test"],
        redirectUri: "https://games.example.test/sudoku/",
        postLogoutRedirectUri: "https://games.example.test/sudoku/",
      });
      expect(options.cache).toEqual({ cacheLocation: "localStorage" });
      expect(options.system.allowPlatformBroker).toBe(false);
      expect(options.system.loggerOptions.piiLoggingEnabled).toBe(false);
      options.system.loggerOptions.loggerCallback(0, "alice@example.com");
    });
  });

  describe("coming back from the sign-in page", () => {
    it("signs the player in and removes the code from the address", async () => {
      const page = setup({ hash: RESPONSE, leftFrom: "signedOut", response: (...a) => respond(...a) });
      const respond = signedInWith(() => page.app, ALICE.toUpperCase());
      expect(page.auth.getState().status).toBe("finishing");
      await page.auth.start();
      expect(page.auth.getState()).toEqual({ status: "signedIn", oid: ALICE, message: null });
      expect(JSON.parse(page.localStorage.getItem(STORAGE_KEY_ACCOUNT))).toEqual({
        oid: ALICE,
        signedInAtUtc: "2026-12-23T12:00:00.000Z",
      });
      expect(page.win.history.replaceState).toHaveBeenCalledWith(null, "", "https://games.example.test/sudoku/");
      expect(page.sessionStorage.getItem(SESSION_KEY_SIGN_IN)).toBeNull();
      expect(page.app.handleRedirectPromise).toHaveBeenCalledWith({ navigateToLoginRequestUrl: false });
    });

    it("removes the tokens of the earlier account", async () => {
      const page = setup({ hash: RESPONSE, signedInAs: ALICE, leftFrom: "expired", response: (...a) => respond(...a) });
      const respond = signedInWith(() => page.app, BOB);
      await page.auth.start();
      expect(page.auth.getCurrentOid()).toBe(BOB);
      expect(page.app.accounts.map((a) => a.localAccountId)).toEqual([BOB]);
    });

    it.each([
      ["no oid", undefined, {}],
      ["an oid that is not a GUID", "alice", {}],
      ["another tenant", ALICE, { tid: BOB }],
      ["no tenant", ALICE, { tid: undefined }],
    ])("refuses an account with %s", async (_, oid, claims) => {
      const page = setup({ hash: RESPONSE, leftFrom: "signedOut", response: (...a) => respond(...a) });
      const respond = signedInWith(() => page.app, oid, claims);
      await page.auth.start();
      expect(page.auth.getState()).toMatchObject({
        status: "signedOut",
        oid: null,
        message: expect.stringMatching(/cannot be used here/),
      });
      expect(page.app.accounts).toEqual([]);
    });

    it("says so when the browser does not allow storage", async () => {
      const page = setup({ hash: RESPONSE, leftFrom: "signedOut", response: (...a) => respond(...a) });
      const respond = signedInWith(() => page.app, ALICE);
      page.localStorage.setItem = () => {
        throw new Error("blocked");
      };
      await page.auth.start();
      expect(page.auth.getState()).toMatchObject({ status: "signedOut", message: expect.stringMatching(/storage/) });
      expect(page.app.accounts).toEqual([]);
    });

    it.each([
      ["Back", "", async () => null, /cancelled/],
      ["Cancel", "#error=access_denied&state=s", async () => {
        throw Object.assign(new Error("alice@example.com declined"), { errorCode: "access_denied" });
      }, /cancelled/],
      ["an error", "#error=server_error&state=s", async () => {
        throw Object.assign(new Error("alice@example.com failed"), { errorCode: "server_error" });
      }, /did not work/],
    ])("%s returns to the menu with a message and does not try again", async (_, hash, response, message) => {
      const page = setup({ hash, leftFrom: "signedOut", response });
      await page.auth.start();
      await page.auth.start();
      expect(page.auth.getState()).toMatchObject({ status: "signedOut", oid: null, message: expect.stringMatching(message) });
      expect(page.auth.getState().message).not.toContain("alice");
      expect(page.app.loginRedirect).not.toHaveBeenCalled();
      expect(page.win.location.reload).not.toHaveBeenCalled();
      expect(page.sessionStorage.getItem(SESSION_KEY_SIGN_IN)).toBeNull();
      expect(page.localStorage.getItem(QUEUE_KEY)).toBe("unsent games");
    });

    it("keeps a player whose session had ended when they cancel", async () => {
      const { auth } = setup({ signedInAs: ALICE, leftFrom: "expired" });
      await auth.start();
      expect(auth.getState()).toMatchObject({ status: "expired", oid: ALICE, message: expect.stringMatching(/cancelled/) });
    });

    it("ignores a made-up response in a link", async () => {
      const signedOut = setup({ hash: RESPONSE });
      await signedOut.auth.start();
      expect(signedOut.auth.getState()).toEqual({ status: "signedOut", oid: null, message: null });

      const signedIn = setup({ hash: RESPONSE, signedInAs: ALICE });
      await signedIn.auth.start();
      expect(signedIn.auth.getState()).toEqual({ status: "signedIn", oid: ALICE, message: null });
      expect(signedIn.win.history.replaceState).toHaveBeenCalled();
    });

    it("stops waiting for a silent service, but accepts a late answer", async () => {
      vi.useFakeTimers();
      let answer;
      const page = setup({
        hash: RESPONSE,
        leftFrom: "signedOut",
        response: () => new Promise((resolve) => (answer = resolve)),
      });
      const started = page.auth.start();
      await vi.advanceTimersByTimeAsync(SIGN_IN_TIMEOUT_MS);
      await started;
      expect(page.auth.getState()).toMatchObject({ status: "signedOut", message: expect.stringMatching(/did not work/) });

      page.app.accounts.push(accountOf(ALICE));
      answer(resultOf(ALICE));
      await vi.advanceTimersByTimeAsync(0);
      expect(page.auth.getState()).toEqual({ status: "signedIn", oid: ALICE, message: null });
    });
  });

  describe("signIn", () => {
    it("opens the sign-in page once, with the account picker and nothing about the player", async () => {
      const { auth, app, sessionStorage } = setup();
      const seen = [];
      auth.subscribe(() => seen.push(auth.getState().status));
      auth.signIn();
      auth.signIn();
      await vi.waitFor(() => expect(app.loginRedirect).toHaveBeenCalled());
      expect(app.loginRedirect).toHaveBeenCalledTimes(1);
      expect(app.loginRedirect).toHaveBeenCalledWith({ scopes: [SCOPE], prompt: "select_account" });
      expect(app.handleRedirectPromise.mock.invocationCallOrder[0]).toBeLessThan(
        app.loginRedirect.mock.invocationCallOrder[0]
      );
      expect(sessionStorage.getItem(SESSION_KEY_SIGN_IN)).toBe("signedOut");
      expect(seen).toEqual(["opening"]);
    });

    it("returns to the menu with a message when the page does not open, and can be tried again", async () => {
      const { auth, app, loadMsal, sessionStorage } = setup();
      loadMsal.mockRejectedValueOnce(new Error("offline"));
      await auth.signIn();
      expect(auth.getState()).toMatchObject({ status: "signedOut", message: expect.stringMatching(/could not be opened/) });

      app.loginRedirect.mockRejectedValueOnce(new Error("alice@example.com"));
      await auth.signIn();
      expect(auth.getState()).toMatchObject({ status: "signedOut", message: expect.stringMatching(/could not be opened/) });
      expect(sessionStorage.getItem(SESSION_KEY_SIGN_IN)).toBeNull();
      expect(app.loginRedirect).toHaveBeenCalledTimes(1);
    });

    it("does not wait forever for the page to open", async () => {
      vi.useFakeTimers();
      const { auth } = setup();
      const attempt = auth.signIn();
      await vi.advanceTimersByTimeAsync(SIGN_IN_TIMEOUT_MS);
      await attempt;
      expect(auth.getState().status).toBe("signedOut");
    });

    it("reloads when Back restores the page as it was left", async () => {
      const { auth, app, win, handlers } = setup();
      await auth.start();
      handlers.pageshow({ persisted: true });
      expect(win.location.reload).not.toHaveBeenCalled();
      auth.signIn();
      await vi.waitFor(() => expect(app.loginRedirect).toHaveBeenCalled());
      handlers.pageshow({ persisted: false });
      expect(win.location.reload).not.toHaveBeenCalled();
      handlers.pageshow({ persisted: true });
      expect(win.location.reload).toHaveBeenCalledTimes(1);
    });
  });

  describe("signOut", () => {
    it("leaves the Microsoft session alone and says so", async () => {
      const { auth, app, localStorage } = setup({ signedInAs: ALICE });
      await auth.signOut();
      expect(auth.getState()).toMatchObject({
        status: "signedOut",
        oid: null,
        message: expect.stringMatching(/still be signed in to Microsoft/),
      });
      expect(app.accounts).toEqual([]);
      expect(app.logoutRedirect).not.toHaveBeenCalled();
      expect(localStorage.getItem(QUEUE_KEY)).toBe("unsent games");
    });

    it("also ends an External ID session, without naming the player", async () => {
      const { auth, app } = setup({ signedInAs: ALICE, provider: "externalId" });
      await auth.signOut();
      expect(auth.getState()).toMatchObject({ status: "signedOut", oid: null });
      expect(app.accounts).toEqual([]);
      expect(app.logoutRedirect).toHaveBeenCalledTimes(1);
      expect(app.logoutRedirect).toHaveBeenCalledWith();
    });

    it("does not claim to have signed out when the tokens are still there", async () => {
      const { auth, app } = setup({ signedInAs: ALICE });
      app.clearCache.mockRejectedValue(new Error("failed"));
      await auth.signOut();
      expect(auth.getState()).toMatchObject({ status: "signedIn", oid: ALICE, message: expect.stringMatching(/Could not sign out/) });
    });
  });

  describe("getAuthorization", () => {
    it("returns the token of that account, without a hidden frame", async () => {
      const { auth, app } = setup({ signedInAs: ALICE, accounts: [accountOf(BOB), accountOf(ALICE)] });
      expect(await auth.getAuthorization(ALICE)).toEqual({ oid: ALICE, header: `Bearer token-of-${ALICE}` });
      expect(app.acquireTokenSilent).toHaveBeenCalledWith({
        scopes: [SCOPE],
        account: accountOf(ALICE),
        cacheLookupPolicy: 2,
      });
    });

    it.each([
      ["interaction is required", interactionRequired()],
      ["the refresh token has ended", Object.assign(new Error(), { errorCode: "invalid_grant" })],
    ])("keeps the player known when %s", async (_, error) => {
      const { auth, app } = setup({ signedInAs: ALICE });
      app.acquireTokenSilent.mockRejectedValue(error);
      expect(await auth.getAuthorization(ALICE)).toBeNull();
      expect(auth.getState()).toMatchObject({ status: "expired", oid: ALICE, message: expect.stringMatching(/ended/) });
      expect(auth.getCurrentOid()).toBe(ALICE);
      expect(app.loginRedirect).not.toHaveBeenCalled();
    });

    it("rejects, and changes nothing, when the service cannot be reached", async () => {
      const { auth, app } = setup({ signedInAs: ALICE });
      app.acquireTokenSilent.mockRejectedValue(new Error("network"));
      await expect(auth.getAuthorization(ALICE)).rejects.toThrow("network");
      expect(auth.getState().status).toBe("signedIn");
    });

    it("waits until a sign-in is complete", async () => {
      const page = setup({ hash: RESPONSE, leftFrom: "signedOut", response: (...a) => respond(...a) });
      const respond = signedInWith(() => page.app, ALICE);
      expect(await page.auth.getAuthorization(ALICE)).toMatchObject({ oid: ALICE });
    });
  });

  describe("ensureSession", () => {
    it("renews the token and asks for two more hours", async () => {
      const { auth, app } = setup({ signedInAs: ALICE });
      expect(await auth.ensureSession()).toEqual({ ok: true });
      expect(app.acquireTokenSilent).toHaveBeenCalledWith({
        scopes: [SCOPE],
        account: accountOf(ALICE),
        cacheLookupPolicy: 3,
        refreshTokenExpirationOffsetSeconds: 7200,
      });
    });

    it.each([
      ["just enough time is left", 0, true],
      ["less than two hours are left", 1, false],
    ])("counts from the sign-in itself: %s", async (_, extraMs, ok) => {
      const signedInAt = NOW - SESSION_LIFETIME_MS + DAILY_RESERVE_MS - extraMs;
      const { auth, app } = setup({ signedInAs: ALICE, signedInAt });
      const session = await auth.ensureSession();
      expect(session.ok).toBe(ok);
      expect(app.acquireTokenSilent).toHaveBeenCalledTimes(ok ? 1 : 0);
      expect(auth.getState().status).toBe(ok ? "signedIn" : "expired");
      if (!ok) expect(session.message).toMatch(/Sign in again before you open the Daily/);
    });

    it("asks to sign in again when the session has ended", async () => {
      const { auth, app } = setup({ signedInAs: ALICE });
      app.acquireTokenSilent.mockRejectedValue(interactionRequired());
      expect(await auth.ensureSession()).toMatchObject({ ok: false, kind: "session_too_short" });
      expect(auth.getState()).toEqual({ status: "expired", oid: ALICE, message: null });
    });

    it("offers a retry when the service cannot be reached", async () => {
      const { auth, app } = setup({ signedInAs: ALICE });
      app.acquireTokenSilent.mockRejectedValue(new Error("network"));
      expect(await auth.ensureSession()).toMatchObject({ ok: false, retryable: true });
      expect(auth.getState().status).toBe("signedIn");
    });

    it("stops at once on Cancel", async () => {
      const { auth, app } = setup({ signedInAs: ALICE });
      app.acquireTokenSilent.mockReturnValue(new Promise(() => {}));
      const controller = new AbortController();
      const waiting = auth.ensureSession({ signal: controller.signal });
      controller.abort();
      expect(await waiting).toMatchObject({ ok: false, kind: "cancelled" });
    });
  });

  describe("other tabs", () => {
    it("follows a sign-in, a new session and a sign-out", async () => {
      const { auth, app, localStorage, handlers } = setup();
      await auth.start();
      const tell = () => handlers.storage({ key: STORAGE_KEY_ACCOUNT });

      localStorage.setItem(STORAGE_KEY_ACCOUNT, marker(ALICE));
      tell();
      expect(auth.getState()).toEqual({ status: "signedIn", oid: ALICE, message: null });

      app.accounts.push(accountOf(ALICE));
      app.acquireTokenSilent.mockRejectedValueOnce(interactionRequired());
      await auth.getAuthorization(ALICE);
      expect(auth.getState().status).toBe("expired");
      tell();
      expect(auth.getState().status).toBe("signedIn");

      localStorage.removeItem(STORAGE_KEY_ACCOUNT);
      handlers.storage({ key: "something else" });
      expect(auth.getState().oid).toBe(ALICE);
      tell();
      expect(auth.getState()).toMatchObject({ status: "signedOut", oid: null, message: expect.stringMatching(/another tab/) });
    });
  });
});
