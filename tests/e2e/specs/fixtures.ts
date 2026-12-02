import { test as base, expect, type APIRequestContext } from "@playwright/test";
import { randomUUID } from "node:crypto";

export interface Seed {
  email: string;
  api: APIRequestContext;
  post: <T = { id: string }>(url: string, body: unknown) => Promise<T>;
  get: <T>(url: string) => Promise<T>;
}

/** Each test gets an isolated workspace (Development auth reads X-Dev-User). */
export const test = base.extend<{ seed: Seed }>({
  seed: async ({ playwright, baseURL }, use) => {
    const email = `e2e-${randomUUID()}@finwell.test`;
    const api = await playwright.request.newContext({ baseURL, extraHTTPHeaders: { "X-Dev-User": email, "X-FinWell-Client": "web" } });
    const post = async <T,>(url: string, body: unknown) => {
      const res = await api.post(`/api/v1${url}`, { data: body, headers: { "Idempotency-Key": randomUUID() } });
      expect(res.ok(), `${url}: ${await res.text()}`).toBeTruthy();
      return (await res.json()) as T;
    };
    const get = async <T,>(url: string) => (await (await api.get(`/api/v1${url}`)).json()) as T;
    await use({ email, api, post, get });
    await api.dispose();
  },
  page: async ({ page, seed }, use) => {
    await page.setExtraHTTPHeaders({ "X-Dev-User": seed.email });
    await use(page);
  },
});

export { expect };

export function isoToday(offsetDays = 0): string {
  const d = new Date(new Intl.DateTimeFormat("en-CA", { timeZone: "America/Sao_Paulo" }).format(new Date()) + "T12:00:00Z");
  d.setUTCDate(d.getUTCDate() + offsetDays);
  return d.toISOString().slice(0, 10);
}
