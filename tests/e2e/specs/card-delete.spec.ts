import { expect, test } from "./fixtures";

test("exclui um cartão criado por engano", async ({ page, seed }) => {
  const card = await seed.post("/cards", { name: "Cartão errado", issuer: "Nubank", limitCents: 100000, closingDay: 5, dueDay: 12 });
  await page.goto(`/cartoes/${card.id}`);
  await page.getByRole("button", { name: "Excluir cartão" }).click();
  await expect(page.getByRole("alertdialog")).toContainText("Excluir Cartão errado?");
  await page.getByRole("button", { name: "Excluir", exact: true }).click();
  await expect(page.getByText("Cartão excluído.")).toBeVisible();
  await expect(page).toHaveURL(/\/cartoes$/);
  const cards = await seed.get<unknown[]>("/cards");
  expect(cards).toHaveLength(0);
});
