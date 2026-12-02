import { expect, test } from "./fixtures";

// Regression: an installed service worker must never answer Cloudflare Access or OAuth discovery
// navigations with the cached SPA shell (that broke the Access login redirect in production).
test.describe("service worker habilitado", () => {
  test.use({ serviceWorkers: "allow" });

  async function installServiceWorker(page: import("@playwright/test").Page) {
    await page.goto("/");
    await page.evaluate(async () => {
      await navigator.serviceWorker.register("/sw.js", { scope: "/" });
      await navigator.serviceWorker.ready;
    });
    // clientsClaim: the active worker controls the page without a manual update click.
    await page.reload();
    await expect.poll(() => page.evaluate(() => Boolean(navigator.serviceWorker.controller))).toBe(true);
  }

  for (const path of ["/cdn-cgi/access/authorized?token=x", "/cdn-cgi/access/login/finwell", "/.well-known/oauth-protected-resource", "/.well-known/oauth-authorization-server"]) {
    test(`navegação para ${path} vai para a rede, não para o shell em cache`, async ({ page }) => {
      await installServiceWorker(page);
      const response = await page.goto(path);
      expect(response, "navigation response").not.toBeNull();
      expect(response!.fromServiceWorker()).toBe(false);
      expect(response!.status()).toBe(404);
      expect(response!.headers()["content-type"] ?? "").not.toContain("text/html");
    });
  }

  test("rotas da SPA continuam funcionando com o worker ativo", async ({ page }) => {
    await installServiceWorker(page);
    const response = await page.goto("/contas");
    expect(response!.ok()).toBeTruthy();
    await expect(page.getByRole("heading", { name: "Contas" })).toBeVisible();
  });

  test("chamadas de API nunca são servidas pelo worker", async ({ page }) => {
    await installServiceWorker(page);
    const fromWorker = page.waitForResponse((r) => r.url().includes("/api/v1/dashboard"));
    await page.goto("/");
    expect((await fromWorker).fromServiceWorker()).toBe(false);
  });
});
