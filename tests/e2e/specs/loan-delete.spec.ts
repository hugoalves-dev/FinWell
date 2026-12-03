import { expect, test } from "./fixtures";

test("exclui um financiamento cadastrado por engano", async ({ page, seed }) => {
  await seed.post("/loans", {
    name: "Carro errado",
    startDate: "2026-12-01",
    installments: [{ number: 1, dueDate: "2027-12-01", amountCents: 75590 }],
  });
  await page.goto("/configuracoes");
  await page.getByRole("tab", { name: "Financiamentos" }).click();
  await page.getByRole("button", { name: "Excluir financiamento" }).click();
  await expect(page.getByRole("alertdialog")).toContainText("Excluir Carro errado?");
  await page.getByRole("button", { name: "Excluir", exact: true }).click();
  await expect(page.getByText("Financiamento excluído.")).toBeVisible();
  expect(await seed.get<unknown[]>("/loans")).toHaveLength(0);
});
