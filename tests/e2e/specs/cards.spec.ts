import { expect, isoToday, test } from "./fixtures";

test("compra parcelada gera dívida integral, seis faturas e pagamento reduz caixa e dívida", async ({ page, seed }) => {
  await seed.post("/accounts", { name: "Conta E2E", kind: "Checking", openingBalanceCents: 500000, openingDate: isoToday(-1) });
  const card = await seed.post("/cards", { name: "Cartão E2E", issuer: "Banco", limitCents: 500000, closingDay: 3, dueDay: 10 });

  await page.goto(`/cartoes/${card.id}`);
  await page.getByRole("button", { name: "Nova compra" }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel("Valor total").fill("1.200,00");
  await dialog.getByLabel("Parcelas").fill("6");
  await dialog.getByLabel("Descrição").fill("Notebook E2E");
  await dialog.getByRole("combobox", { name: "Categoria" }).click();
  await page.getByRole("option", { name: "Compras" }).first().click();

  // Preview shows each statement before confirming; cash does not change.
  await expect(dialog.getByText("1/6")).toBeVisible();
  await expect(dialog.getByText("6/6")).toBeVisible();
  await expect(dialog.getByText("sem mudança")).toBeVisible();
  await dialog.getByRole("button", { name: "Confirmar compra" }).click();
  await expect(page.getByText("Compra registrada em 6x.")).toBeVisible();

  const statements = page.getByRole("list", { name: "Linha do tempo de faturas" }).getByRole("listitem");
  await expect(statements).toHaveCount(6);
  const overview = await seed.get<{ debtCents: number }>(`/cards/${card.id}`);
  expect(overview.debtCents).toBe(120000);

  await statements.first().click();
  await page.getByRole("button", { name: "Pagar fatura" }).click();
  const pay = page.getByRole("dialog");
  await pay.getByRole("combobox", { name: "Conta de origem" }).click();
  await page.getByRole("option", { name: "Conta E2E" }).first().click();
  await pay.getByRole("button", { name: "Confirmar pagamento" }).click();
  await expect(page.getByText("Pagamento registrado")).toBeVisible();
  await expect(page.getByText("Paga", { exact: true })).toBeVisible();

  const after = await seed.get<{ debtCents: number }>(`/cards/${card.id}`);
  expect(after.debtCents).toBe(100000);
  const cash = await seed.get<{ realCashCents: number }>("/accounts/cash?asOf=2099-12-31");
  expect(cash.realCashCents).toBe(480000);
});
