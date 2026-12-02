import { expect, isoToday, test } from "./fixtures";

test("tema escuro segue a preferência do sistema", async ({ page }) => {
  await page.emulateMedia({ colorScheme: "dark" });
  await page.goto("/");
  await expect(page.locator("html")).toHaveClass(/dark/);
  await page.emulateMedia({ colorScheme: "light" });
  await expect(page.locator("html")).not.toHaveClass(/dark/);
});

test("navegação por teclado: Ctrl+K abre a paleta e leva à tela escolhida", async ({ page }) => {
  await page.goto("/");
  await page.keyboard.press("Control+k");
  await page.keyboard.type("Cartões");
  await page.keyboard.press("Enter");
  await expect(page).toHaveURL(/\/cartoes$/);
  await expect(page.getByRole("heading", { name: "Cartões" })).toBeVisible();
});

test("movimento reduzido desliga transições", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  const duration = await page.getByRole("link", { name: "Transações" }).first().evaluate((el) => getComputedStyle(el).transitionDuration);
  expect(parseFloat(duration)).toBeLessThan(0.01);
});

test("offline não exibe valores financeiros", async ({ page, context, seed }) => {
  await seed.post("/accounts", { name: "Conta", kind: "Checking", openingBalanceCents: 123456, openingDate: isoToday(-1) });
  await page.goto("/");
  await expect(page.getByText(/R\$\s1\.234,56/).first()).toBeVisible();
  await context.setOffline(true);
  await expect(page.getByRole("heading", { name: "Você está offline" })).toBeVisible();
  await expect(page.getByText(/R\$\s1\.234,56/)).toHaveCount(0);
  await context.setOffline(false);
});

test("modo privacidade mascara valores @mobile", async ({ page, seed }) => {
  await seed.post("/accounts", { name: "Conta", kind: "Checking", openingBalanceCents: 99900, openingDate: isoToday(-1) });
  await page.goto("/");
  await expect(page.getByText(/R\$\s999,00/).first()).toBeVisible();
  await page.getByRole("button", { name: "Ocultar valores" }).click();
  await expect(page.getByText(/R\$\s999,00/)).toHaveCount(0);
  await expect(page.getByText("R$ •••••").first()).toBeVisible();
  await page.getByRole("button", { name: "Mostrar valores" }).click();
});

test("mobile tem barra inferior e ação primária acessível @mobile", async ({ page }) => {
  await page.goto("/");
  const nav = page.getByRole("navigation", { name: "Navegação" });
  await expect(nav).toBeVisible();
  for (const label of ["Visão geral", "Transações", "Planejamento", "Cartões", "Mais"]) await expect(nav.getByRole("link", { name: label })).toBeVisible();
  const fab = page.getByRole("button", { name: "Nova movimentação" }).last();
  const box = await fab.boundingBox();
  expect(box!.width).toBeGreaterThanOrEqual(44);
  expect(box!.height).toBeGreaterThanOrEqual(44);
});

test("PWA publica manifest instalável", async ({ request }) => {
  const res = await request.get("/manifest.webmanifest");
  expect(res.ok()).toBeTruthy();
  const manifest = await res.json();
  expect(manifest.name).toBe("FinWell");
  expect(manifest.display).toBe("standalone");
  expect(manifest.icons.some((i: { sizes: string }) => i.sizes === "512x512")).toBeTruthy();
});
