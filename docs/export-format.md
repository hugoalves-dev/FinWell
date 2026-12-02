# Formato de exportação `finwell-export/v1`

`GET /api/v1/export` devolve um objeto JSON com toda a workspace. Regras gerais:

- Valores monetários: inteiros em **centavos** (`amountCents`, `totalCents` etc.), moeda `BRL`.
- Datas financeiras: `yyyy-MM-dd`; instantes técnicos: ISO-8601 em UTC.
- Enums: texto (ex.: `"CreditCard"`, `"Posted"`).
- Identificadores: UUID v7.

| Chave | Conteúdo |
|---|---|
| `format`, `exportedAt`, `currency` | Metadados. |
| `ledgerAccounts` | Plano de contas interno (ativo, passivo, patrimônio, receita, despesa). |
| `journalEntries` | Lançamentos com `postings` (débito positivo, crédito negativo; a soma de cada lançamento é zero). **Fonte de verdade dos saldos.** |
| `accounts` | Contas visíveis ao usuário, cada uma ligada a uma `ledgerAccount`. |
| `categories` | Categorias e políticas de orçamento. |
| `transactions` | Movimentações (com `splits`), ligadas a `journalEntryId`; estornos apontam para o original. |
| `creditCards`, `cardPurchases` (com `installments`), `statements`, `statementPayments`, `statementAdjustments` | Cartões, compras, parcelas e faturas. O total de uma fatura é a soma das parcelas não canceladas e dos ajustes; o valor em aberto é esse total menos os pagamentos não estornados. |
| `budgetMonths`, `budgetLines` | Modo e valores planejados por mês e categoria. |
| `reservationBuckets`, `reservationMovements` | Reservas. O saldo de cada uma é a soma das entradas menos as saídas. |
| `schedules`, `occurrences` | Recorrências e ocorrências previstas, confirmadas ou ignoradas. |
| `loans` (com `installments`), `goals`, `holidays` | Financiamentos, metas e feriados personalizados. |

Para reconstruir o saldo de uma conta numa data, some `postings[].amountCents` das entradas com `effectiveDate <= data` cuja `ledgerAccountId` seja a da conta.

`GET /api/v1/export/transactions.csv` exporta as movimentações em CSV (`;`, UTF-8 com BOM, valores em pt-BR). Campos que começam com `= + - @` recebem um prefixo `'` para neutralizar fórmulas em planilhas.
