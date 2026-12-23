import { normalizeGuid } from "./entraConfig.js";

// Who is signed in, shared by all tabs. MSAL keeps the tokens in its own storage.
export const STORAGE_KEY_ACCOUNT = "sudoku_account_v1";
// Set in this tab while the browser is away on the sign-in page.
export const SESSION_KEY_SIGN_IN = "sudoku_sign_in_v1";

const HOUR_MS = 60 * 60 * 1000;
// Fixed by Microsoft for web apps. Renewing a token does not extend it.
export const SESSION_LIFETIME_MS = 24 * HOUR_MS;
export const DAILY_RESERVE_MS = 2 * HOUR_MS;
export const SIGN_IN_TIMEOUT_MS = 45_000;

const MESSAGES = Object.freeze({
  cancelled: "Sign-in was cancelled.",
  failed: "Sign-in did not work. Please try again.",
  notOpened: "The sign-in page could not be opened. Check your connection and try again.",
  wrongAccount: "This account cannot be used here. Please sign in with another one.",
  noStorage: "Signing in needs browser storage, which is turned off for this site.",
  ended: "Your session has ended. Please sign in again.",
  otherTab: "You signed out in another tab.",
  signedOut: "You are signed out.",
  signedOutGameOnly:
    "You are signed out of the game. You may still be signed in to Microsoft in this browser.",
  signOutFailed: "Could not sign out. Check your connection and try again.",
  tooShort:
    "Your session has ended or is about to end. Sign in again before you open the Daily, so it is not cut off.",
  unreachable: "Could not reach the sign-in service. Please try again.",
});

class SignInError extends Error {}

function isSignInResponse(hash) {
  return /[#&](?:code|error)=/.test(hash) && /[#&]state=/.test(hash);
}

// Only signing in again helps. Everything else, such as a lost connection, may pass by itself.
function needsSignIn(error) {
  return error?.name === "InteractionRequiredAuthError" || error?.errorCode === "invalid_grant";
}

// Settles with `promise`, or rejects after `ms` or when `signal` aborts.
function withLimit(promise, ms, signal) {
  let timer;
  let stop;
  const limit = new Promise((_, reject) => {
    stop = () => reject(new Error("Stopped waiting."));
    timer = setTimeout(stop, ms);
    signal?.addEventListener("abort", stop, { once: true });
    if (signal?.aborted) stop();
  });
  return Promise.race([promise, limit]).finally(() => {
    clearTimeout(timer);
    signal?.removeEventListener("abort", stop);
  });
}

// Signing in on the web with MSAL. MSAL is downloaded only when someone is signed in or signs in.
// The browser leaves the page only from signIn() and signOut(), so a failed attempt cannot repeat itself.
// Errors are never logged or shown as they are, because they can contain an email address.
export function createWebAuth({ config, loadMsal, win = window, now = Date.now }) {
  const redirectUri = new URL("./", win.location.href).href;
  const listeners = new Set();
  let clientPromise = null;
  let startPromise = null;

  const readMarker = () => {
    try {
      const { oid, signedInAtUtc } = JSON.parse(win.localStorage.getItem(STORAGE_KEY_ACCOUNT)) ?? {};
      const id = normalizeGuid(oid);
      return id ? { oid: id, signedInAt: Date.parse(signedInAtUtc) } : null;
    } catch {
      return null;
    }
  };
  const writeMarker = (oid) => {
    try {
      const value = { oid, signedInAtUtc: new Date(now()).toISOString() };
      win.localStorage.setItem(STORAGE_KEY_ACCOUNT, JSON.stringify(value));
      return true;
    } catch {
      return false;
    }
  };
  const removeMarker = () => {
    try {
      win.localStorage.removeItem(STORAGE_KEY_ACCOUNT);
    } catch {
      // Without storage there is nothing to remove.
    }
  };
  // The status from which this tab left for the sign-in page, or null.
  const readLeftFrom = () => {
    try {
      return win.sessionStorage.getItem(SESSION_KEY_SIGN_IN);
    } catch {
      return null;
    }
  };
  const setLeftFrom = (status) => {
    try {
      if (status) win.sessionStorage.setItem(SESSION_KEY_SIGN_IN, status);
      else win.sessionStorage.removeItem(SESSION_KEY_SIGN_IN);
    } catch {
      // Only the message after a cancelled attempt depends on this.
    }
  };

  const getCurrentOid = () => readMarker()?.oid ?? null;

  const isReturning = () => readLeftFrom() !== null || isSignInResponse(win.location.hash);
  const firstOid = getCurrentOid();
  let state = Object.freeze({
    status: isReturning() ? "finishing" : firstOid ? "signedIn" : "signedOut",
    oid: firstOid,
    message: null,
  });
  function setState(status, message = null) {
    state = Object.freeze({ status, oid: getCurrentOid(), message });
    listeners.forEach((listener) => listener());
  }
  // After an attempt that signed nobody in, the player is who they were before it.
  const setUnchanged = (before, message) =>
    setState(!getCurrentOid() ? "signedOut" : before === "expired" ? "expired" : "signedIn", message);

  // Marks the session as ended. The player stays known, so an open Daily and the queue keep their owner.
  function expire(oid, message = MESSAGES.ended) {
    if (getCurrentOid() === oid) setState("expired", message);
  }

  function getClient() {
    clientPromise ??= (async () => {
      const msal = await loadMsal();
      const app = new msal.PublicClientApplication({
        auth: {
          clientId: config.clientId,
          authority: config.authority,
          knownAuthorities: config.knownAuthorities,
          redirectUri,
          postLogoutRedirectUri: redirectUri,
        },
        cache: { cacheLocation: "localStorage" },
        system: {
          allowPlatformBroker: false,
          loggerOptions: { loggerCallback: () => {}, piiLoggingEnabled: false },
        },
      });
      await app.initialize();
      return { app, policy: msal.CacheLookupPolicy };
    })();
    clientPromise.catch(() => {
      clientPromise = null;
    });
    return clientPromise;
  }

  // MSAL does this once per page. It also clears what an interrupted attempt left behind.
  const readResponse = (app) => app.handleRedirectPromise({ navigateToLoginRequestUrl: false });

  // `localAccountId` is the oid here: MSAL falls back to another id only when a token has no oid,
  // and such an account is refused in accept().
  const findAccount = (app, oid) =>
    app.getAllAccounts().find((a) => a.tenantId === config.tenantId && normalizeGuid(a.localAccountId) === oid);

  async function accept(app, result) {
    const { oid, tid } = result.idTokenClaims ?? {};
    const id = normalizeGuid(oid);
    if (!id || normalizeGuid(tid) !== config.tenantId) {
      await app.clearCache({ account: result.account });
      throw new SignInError(MESSAGES.wrongAccount);
    }
    if (!writeMarker(id)) {
      await app.clearCache({ account: result.account });
      throw new SignInError(MESSAGES.noStorage);
    }
    // One player at a time: the tokens of an earlier account must not stay behind.
    for (const account of app.getAllAccounts()) {
      if (account.homeAccountId !== result.account.homeAccountId) await app.clearCache({ account });
    }
    setState("signedIn");
  }

  async function finishSignIn() {
    const leftFrom = readLeftFrom();
    try {
      const finished = getClient().then(async ({ app }) => {
        const result = await readResponse(app);
        if (result) await accept(app, result);
        return Boolean(result);
      });
      const isSignedIn = await withLimit(finished, SIGN_IN_TIMEOUT_MS);
      if (!isSignedIn) setUnchanged(leftFrom, leftFrom ? MESSAGES.cancelled : null);
    } catch (error) {
      const wasCancelled = error?.errorCode === "access_denied";
      const reason = error instanceof SignInError ? error.message : MESSAGES.failed;
      setUnchanged(leftFrom, wasCancelled ? MESSAGES.cancelled : reason);
    } finally {
      setLeftFrom(null);
      // The code in the address is used up or useless now.
      if (isSignInResponse(win.location.hash)) win.history.replaceState(null, "", redirectUri);
    }
  }

  // MSAL's tokens can only be read until the browser is closed. The marker lives longer.
  async function checkMarker(oid) {
    try {
      const { app } = await withLimit(getClient(), SIGN_IN_TIMEOUT_MS);
      await readResponse(app);
      if (getCurrentOid() !== oid || findAccount(app, oid)) return;
      removeMarker();
      setState("signedOut", MESSAGES.ended);
    } catch {
      // MSAL could not be loaded, probably offline. The next request tries again.
    }
  }

  function listenToBrowser() {
    win.addEventListener("storage", (event) => {
      if (event.key !== STORAGE_KEY_ACCOUNT && event.key !== null) return;
      if (state.status === "opening" || state.status === "finishing") return;
      const wasKnown = state.oid !== null;
      if (getCurrentOid()) setState("signedIn");
      else if (wasKnown) setState("signedOut", MESSAGES.otherTab);
    });
    // "Back" from the sign-in page can bring this page back exactly as it was left.
    win.addEventListener("pageshow", (event) => {
      if (event.persisted && state.status === "opening") win.location.reload();
    });
  }

  function start() {
    startPromise ??= (async () => {
      listenToBrowser();
      if (isReturning()) await finishSignIn();
      const oid = getCurrentOid();
      if (oid) await checkMarker(oid);
    })();
    return startPromise;
  }

  // Resolves to { oid, header }, or to null if only signing in again helps. Rejects if it may work later.
  async function getAuthorization(oid) {
    await start();
    const { app, policy } = await getClient();
    const account = findAccount(app, oid);
    if (!account) {
      expire(oid);
      return null;
    }
    try {
      const result = await app.acquireTokenSilent({
        scopes: [config.apiScope],
        account,
        cacheLookupPolicy: policy.AccessTokenAndRefreshToken,
      });
      return { oid: normalizeGuid(result.account.localAccountId), header: `Bearer ${result.accessToken}` };
    } catch (error) {
      if (!needsSignIn(error)) throw error;
      expire(oid);
      return null;
    }
  }

  // A Daily is lost if the session ends before it is submitted, so check first that enough time is left.
  async function ensureSession({ signal } = {}) {
    const marker = readMarker();
    if (!marker) return { ok: true };

    const tooShort = () => {
      expire(marker.oid, null);
      return { ok: false, kind: "session_too_short", message: MESSAGES.tooShort };
    };
    if (marker.signedInAt + SESSION_LIFETIME_MS - now() < DAILY_RESERVE_MS) return tooShort();

    try {
      const renewed = getClient().then(({ app, policy }) => {
        const account = findAccount(app, marker.oid);
        return account
          ? app.acquireTokenSilent({
              scopes: [config.apiScope],
              account,
              cacheLookupPolicy: policy.RefreshToken,
              refreshTokenExpirationOffsetSeconds: DAILY_RESERVE_MS / 1000,
            })
          : null;
      });
      return (await withLimit(renewed, SIGN_IN_TIMEOUT_MS, signal)) ? { ok: true } : tooShort();
    } catch (error) {
      if (signal?.aborted) return { ok: false, kind: "cancelled", message: "Cancelled." };
      if (needsSignIn(error)) return tooShort();
      return { ok: false, kind: "sign_in_unreachable", retryable: true, message: MESSAGES.unreachable };
    }
  }

  async function signIn() {
    if (state.status === "opening" || state.status === "finishing") return;
    const before = state.status;
    setState("opening");
    try {
      const leaving = getClient().then(async ({ app }) => {
        await readResponse(app).catch(() => {});
        setLeftFrom(before);
        await app.loginRedirect({ scopes: [config.apiScope], prompt: "select_account" });
      });
      await withLimit(leaving, SIGN_IN_TIMEOUT_MS);
    } catch {
      setLeftFrom(null);
      setUnchanged(before, MESSAGES.notOpened);
    }
  }

  async function signOut() {
    if (state.status === "opening" || state.status === "finishing") return;
    const before = state.status;
    let app;
    try {
      ({ app } = await withLimit(getClient(), SIGN_IN_TIMEOUT_MS));
      await app.clearCache();
    } catch {
      setState(before, MESSAGES.signOutFailed);
      return;
    }
    removeMarker();

    if (config.provider === "microsoft") {
      // Ending the whole session could also sign the player out of their mail.
      setState("signedOut", MESSAGES.signedOutGameOnly);
      return;
    }
    setState("signedOut", MESSAGES.signedOut);
    // No account is passed, so nothing about the player goes into the address.
    await app.logoutRedirect().catch(() => {});
  }

  return {
    provider: config.provider,
    getCurrentOid,
    getAuthorization,
    getState: () => state,
    subscribe: (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    start,
    ensureSession,
    signIn,
    signOut,
  };
}
