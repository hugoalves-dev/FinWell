import { Capacitor, registerPlugin } from "@capacitor/core";

/**
 * Cloudflare Access session state. The page shell comes from the service worker cache, so an expired Access session
 * never shows the sign-in page by itself: only API calls fail. Once one does, the app stops showing data errors,
 * starts the sign-in on its own and keeps a "sign in again" screen up until it succeeds (which reloads the page).
 */
interface AccessLoginPlugin {
  signIn(): Promise<void>;
}

const AccessLogin = registerPlugin<AccessLoginPlugin>("AccessLogin");

const REAUTH_KEY = "finwell.reauth-at";
const REAUTH_COOLDOWN_MS = 30_000;

let expired = false;
const listeners = new Set<() => void>();

export function isSessionExpired(): boolean {
  return expired;
}

export function subscribeSession(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Called by the API client when Access redirected a call to sign-in or the API answered 401. */
export function sessionExpired(): void {
  if (!expired) {
    expired = true;
    listeners.forEach((l) => l());
  }
  // Automatic attempts are throttled so a failing sign-in never turns into a redirect loop.
  const last = Number(sessionStorage.getItem(REAUTH_KEY) ?? 0);
  if (Date.now() - last < REAUTH_COOLDOWN_MS) return;
  void signInAgain();
}

/** Starts the sign-in now (the button on the expired-session screen). */
export async function signInAgain(): Promise<void> {
  sessionStorage.setItem(REAUTH_KEY, String(Date.now()));
  // The Android app opens the Access login in a Custom Tab itself, without depending on the WebView seeing the
  // Access redirect of a navigation. Older app versions lack the method and fall back to the navigation below.
  if (Capacitor.isPluginAvailable("AccessLogin")) {
    try {
      await AccessLogin.signIn();
      return;
    } catch {
      /* fall through */
    }
  }
  // A real navigation to a protected server route lets Access sign the user in and then returns to the same page.
  window.location.assign(`/api/v1/auth/return?to=${encodeURIComponent(window.location.pathname + window.location.search)}`);
}

export function resetSessionForTests(): void {
  expired = false;
  listeners.clear();
}
