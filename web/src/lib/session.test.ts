import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

const native = vi.hoisted(() => ({ available: false, signIn: vi.fn() }));
vi.mock("@capacitor/core", () => ({
  Capacitor: { isPluginAvailable: (name: string) => name === "AccessLogin" && native.available },
  registerPlugin: () => ({ signIn: native.signIn }),
}));

import { api, ApiError } from "./api";
import { isSessionExpired, resetSessionForTests, signInAgain, subscribeSession } from "./session";

const RETURN_URL = "/api/v1/auth/return?to=%2Fcartoes%3Fmes%3D2027-01";

describe("session expiry", () => {
  const assign = vi.fn();

  beforeEach(() => {
    sessionStorage.clear();
    resetSessionForTests();
    assign.mockReset();
    native.available = false;
    native.signIn.mockReset();
    vi.stubGlobal("location", { ...window.location, pathname: "/cartoes", search: "?mes=2027-01", assign });
  });

  afterEach(() => vi.unstubAllGlobals());

  const respond = (response: Partial<Response>) => vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ ok: false, text: async () => "", ...response }));

  it("a 401 from the API is treated like an Access redirect: session marked expired and sign-in started", async () => {
    respond({ type: "basic", status: 401 });
    await expect(api.get("/dashboard")).rejects.toMatchObject({ status: 401 } satisfies Partial<ApiError>);
    expect(isSessionExpired()).toBe(true);
    expect(assign).toHaveBeenCalledWith(RETURN_URL);
  });

  it("notifies subscribers once when the session expires", async () => {
    respond({ type: "opaqueredirect", status: 0 });
    const listener = vi.fn();
    subscribeSession(listener);
    await api.get("/a").catch(() => {});
    await api.get("/b").catch(() => {});
    expect(listener).toHaveBeenCalledTimes(1);
  });

  it("signing in again by hand ignores the automatic cooldown", async () => {
    respond({ type: "opaqueredirect", status: 0 });
    await api.get("/dashboard").catch(() => {});
    await signInAgain();
    expect(assign).toHaveBeenCalledTimes(2);
  });

  it("in the Android app, asks the native login directly instead of relying on navigation", async () => {
    native.available = true;
    native.signIn.mockResolvedValue(undefined);
    respond({ type: "opaqueredirect", status: 0 });
    await api.get("/dashboard").catch(() => {});
    expect(native.signIn).toHaveBeenCalledTimes(1);
    expect(assign).not.toHaveBeenCalled();
  });

  it("falls back to navigation when an older app has no native sign-in", async () => {
    native.available = true;
    native.signIn.mockRejectedValue(new Error("not implemented"));
    await signInAgain();
    expect(assign).toHaveBeenCalledWith(RETURN_URL);
  });
});
