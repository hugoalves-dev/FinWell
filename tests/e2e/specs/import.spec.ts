import { expect, isoToday, test } from "./fixtures";

const ofx = `OFXHEADER:100
DATA:OFXSGML
VERSION:102

<OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS><BANKTRANLIST>
<STMTTRN><TRNTYPE>DEBIT<DTPOSTED>20261201<TRNAMT>-45.90<FITID>e2e-1<MEMO>Mercado E2E</STMTTRN>
<STMTTRN><TRNTYPE>CREDIT<DTPOSTED>20261202<TRNAMT>3000.00<FITID>e2e-2<MEMO>Salário E2E</STMTTRN>
</BANKTRANLIST></STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>`;

test("importa extrato OFX pela interface e envia para revisão sem duplicar", async ({ page, seed }) => {
  await seed.post("/accounts", { name: "Conta OFX", kind: "Checking", openingBalanceCents: 0, openingDate: isoToday(-1) });
  await page.goto("/conciliacao");
  await page.getByRole("tab", { name: "Importar CSV" }).click();
  await page.getByRole("combobox", { name: "Conta" }).click();
  await page.getByRole("option", { name: "Conta OFX" }).first().click();
  await page.locator('input[type="file"]').setInputFiles({ name: "extrato.ofx", mimeType: "application/x-ofx", buffer: Buffer.from(ofx) });
  await expect(page.getByText("OFX detectado")).toBeVisible();
  await page.getByRole("button", { name: "Pré-visualizar" }).click();
  await expect(page.getByText("2 novos")).toBeVisible();
  await page.getByRole("button", { name: /Enviar 2 para revisão/ }).click();
  await expect(page.getByText(/2 registro\(s\) enviados para revisão/)).toBeVisible();

  const pending = await seed.get<{ pendingCount: number }>("/reconciliation");
  expect(pending.pendingCount).toBe(2);

  // Same file again: nothing new.
  await page.locator('input[type="file"]').setInputFiles({ name: "extrato.ofx", mimeType: "application/x-ofx", buffer: Buffer.from(ofx) });
  await page.getByRole("button", { name: "Pré-visualizar" }).click();
  await expect(page.getByText("0 novos")).toBeVisible();
});
