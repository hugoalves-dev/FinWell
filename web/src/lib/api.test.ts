import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { api, ApiError } from "./api";

describe("api client when Cloudflare Access redirects to sign-in", () => {
  const assign = vi.fn();

  beforeEach(() => {
    sessionStorage.clear();
    assign.mockReset();
    vi.stubGlobal("location", { ...window.location, pathname: "/cartoes", search: "?mes=2027-01", assign });
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue({ type: "opaqueredirect", status: 0, ok: false, text: async () => "" }));
  });

  afterEach(() => vi.unstubAllGlobals());

  it("navigates through the protected return route so Access can sign in again, keeping the page", async () => {
    await expect(api.get("/dashboard")).rejects.toMatchObject({ status: 401 } satisfies Partial<ApiError>);
    expect(assign).toHaveBeenCalledWith("/api/v1/auth/return?to=%2Fcartoes%3Fmes%3D2027-01");
    expect(fetch).toHaveBeenCalledWith("/api/v1/dashboard", expect.objectContaining({ redirect: "manual" }));
  });

  it("does not loop when sign-in keeps failing", async () => {
    await expect(api.get("/dashboard")).rejects.toBeInstanceOf(ApiError);
    await expect(api.get("/dashboard")).rejects.toBeInstanceOf(ApiError);
    expect(assign).toHaveBeenCalledTimes(1);
  });
});
