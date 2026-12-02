import { test } from "@playwright/test";
import { randomUUID } from "node:crypto";
import { mkdirSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const out = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../../web/android/fastlane/metadata/android/pt-BR/images");
const today = () => new Date(new Intl.DateTimeFormat("en-CA", { timeZone: "America/Sao_Paulo" }).format(new Date()) + "T12:00:00Z");
const day = (offset: number) => { const d = today(); d.setUTCDate(d.getUTCDate() + offset); return d.toISOString().slice(0, 10); };

test("Play Store images: phone screenshots with demo data and feature graphic", async ({ playwright, browser, baseURL }) => {
  mkdirSync(path.join(out, "phoneScreenshots"), { recursive: true });
  const email = `store-${randomUUID()}@finwell.test`;
  const api = await playwright.request.newContext({ baseURL, extraHTTPHeaders: { "X-Dev-User": email, "X-FinWell-Client": "web" } });
  const post = async (url: string, data: unknown) => {
    const res = await api.post(`/api/v1${url}`, { data, headers: { "Idempotency-Key": randomUUID() } });
    if (!res.ok()) throw new Error(`${url}: ${res.status()} ${await res.text()}`);
    return res.json();
  };
  const categories: { id: string; name: string; kind: string }[] = await (await api.get("/api/v1/categories")).json();
  const cat = (name: RegExp) => (categories.find((c) => name.test(c.name) && c.kind === "Expense") ?? categories.find((c) => c.kind === "Expense"))!.id;

  // Demo data only: a fictitious, isolated workspace.
  const checking = await post("/accounts", { name: "Conta corrente", kind: "Checking", institution: "Banco Digital", openingBalanceCents: 642_350, openingDate: day(-40) });
  await post("/accounts", { name: "Reserva", kind: "Savings", openingBalanceCents: 1_850_000, openingDate: day(-40) });
  await post("/accounts", { name: "Vale-refeição", kind: "Benefit", openingBalanceCents: 68_000, openingDate: day(-40) });
  const card = await post("/cards", { name: "Cartão roxo", issuer: "Nubank", limitCents: 1_200_000, closingDay: 3, dueDay: 10 });
  await post(`/cards/${card.id}/purchases`, { purchasedOn: day(-6), totalCents: 359_880, installmentCount: 12, description: "Notebook", categoryId: cat(/compra|casa|outros/i) });
  await post(`/cards/${card.id}/purchases`, { purchasedOn: day(-3), totalCents: 28_790, installmentCount: 1, description: "Supermercado", categoryId: cat(/mercado|aliment/i) });
  await post(`/cards/${card.id}/purchases`, { purchasedOn: day(-2), totalCents: 5_590, installmentCount: 1, description: "Streaming", categoryId: cat(/assin|lazer/i) });
  for (const [desc, cents, offset, re] of [["Aluguel", 180_000, -12, /moradia|casa/i], ["Conta de luz", 21_460, -8, /moradia|casa|contas/i], ["Farmácia", 8_930, -5, /saúde/i], ["Padaria", 2_350, -1, /aliment|mercado/i]] as const)
    await post("/transactions", { kind: "Expense", accountId: checking.id, amountCents: cents, occurredOn: day(offset), description: desc, categoryId: cat(re) });
  await post("/schedules", { name: "Salário", kind: "Income", amountCents: 850_000, accountId: checking.id, frequency: "Monthly", interval: 1, startDate: day(-30), nthBusinessDay: 5, shift: "Next", calendar: "Labor" });
  await post("/schedules", { name: "Aluguel", kind: "Expense", amountCents: 180_000, accountId: checking.id, frequency: "Monthly", interval: 1, startDate: day(-30), dayOfMonth: 10, shift: "Next", calendar: "Banking" });
  await post("/goals", { name: "Viagem de férias", kind: "Purchase", targetCents: 1_200_000, targetDate: day(240), plannedMonthlyCents: 150_000 });

  // 360x640 CSS px at 3x = 1080x1920 (9:16), the Play phone screenshot format.
  const context = await browser.newContext({ viewport: { width: 360, height: 640 }, deviceScaleFactor: 3, isMobile: true, hasTouch: true,
    locale: "pt-BR", timezoneId: "America/Sao_Paulo", extraHTTPHeaders: { "X-Dev-User": email }, colorScheme: "light" });
  const page = await context.newPage();
  const shots: [string, string][] = [["/", "1"], ["/cartoes", "2"], ["/planejamento", "3"], ["/transacoes", "4"], ["/metas", "5"]];
  for (const [route, name] of shots) {
    await page.goto(route);
    await page.waitForLoadState("networkidle");
    await page.waitForTimeout(800);
    await page.screenshot({ path: path.join(out, "phoneScreenshots", `${name}.png`) });
  }
  await context.close();

  // Feature graphic 1024x500.
  const graphic = await browser.newPage({ viewport: { width: 1024, height: 500 } });
  await graphic.setContent(`
    <html><body style="margin:0;width:1024px;height:500px;display:flex;align-items:center;gap:56px;padding:0 80px;box-sizing:border-box;
      background:linear-gradient(135deg,#312e81 0%,#4f46e5 55%,#6366f1 100%);font-family:system-ui,'Segoe UI',Roboto,sans-serif;color:#fff">
      <img src="${baseURL}/pwa-512x512.png" style="width:200px;height:200px;border-radius:44px;box-shadow:0 20px 50px rgba(0,0,0,.35)">
      <div><div style="font-size:76px;font-weight:800;letter-spacing:-2px">FinWell</div>
      <div style="font-size:30px;line-height:1.3;margin-top:10px;opacity:.92;max-width:560px">Caixa real, cartões e projeção das suas finanças</div></div>
    </body></html>`);
  await graphic.waitForTimeout(500);
  await graphic.screenshot({ path: path.join(out, "featureGraphic.png") });
  await api.dispose();
});
