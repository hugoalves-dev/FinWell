# Antecipação de parcelas de financiamento Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Quitar uma ou várias parcelas futuras com um único débito pelo valor informado e mostrar a economia em Transações.

**Architecture:** Um endpoint de antecipação grava uma transação `LoanPayment`, sua entrada contábil e o vínculo com cada parcela. O vínculo existente controla projeção e estorno, enquanto `Transaction.Notes` preserva o detalhamento histórico para a tela de Transações.

**Tech Stack:** ASP.NET Core, EF Core, PostgreSQL, React, TypeScript, xUnit e Playwright.

**Spec:** [Antecipação de parcelas de financiamento](../specs/2026-12-03-antecipacao-financiamento-design.md)

## Restrições gerais

- Somente parcelas em aberto cujo vencimento seja posterior à data de pagamento podem ser antecipadas.
- O valor pago deve ser positivo e pode ser igual ao total original.
- O orçamento por categoria segue as regras atuais.
- Preservar os valores e vencimentos contratados e o fluxo de pagamento individual.

## Pontos de revisão

- Pagamentos concorrentes de uma mesma parcela devem produzir apenas um débito.
- Uma seleção que contenha parcela inexistente, repetida, quitada ou com vencimento no dia do pagamento deve ser rejeitada integralmente.
- O desconto pode atingir principal quando o total pago for menor que o principal contratual conhecido.
- O estorno deve reabrir todas as parcelas e manter o histórico do pagamento original.
- Ao trocar de financiamento, o diálogo deve limpar a seleção e o valor digitado anteriormente.

### Tarefa 1 — Registrar e estornar uma antecipação

**Arquivos:** modificar `src/FinWell.Application/Loans/LoanService.cs`, `src/FinWell.Infrastructure/Persistence/Configurations.cs` e `src/FinWell.Host/Endpoints/PlanningEndpoints.cs`. Criar `tests/FinWell.IntegrationTests/LoanPrepaymentTests.cs` com o `PostgresFixture`. Reutilizar o estorno em `src/FinWell.Application/Transactions/TransactionService.cs` e a projeção em `src/FinWell.Application/Forecast/ForecastService.cs`.

**Interface:** `PrepayLoanInstallmentsRequest(Guid FromAccountId, DateOnly PaidOn, IReadOnlyList<int> Numbers, long AmountCents)` e `Task<LoanDto> PrepayInstallmentsAsync(Guid loanId, PrepayLoanInstallmentsRequest req, CancellationToken ct = default)`. Expor `POST /api/v1/loans/{id}/installments/prepay`, com `.Idempotent()` e resposta `201` com `LoanDto`.

- [ ] Criar `Prepay_posts_one_debit_and_reversal_restores_forecast`. Selecionar parcelas 11 e 12 de R$ 1.000 em outubro e novembro de 2027, pagar R$ 1.650 e verificar um débito de −165000 centavos, as duas parcelas associadas, R$ 350,00 de economia nas notas e a retirada de ambas da projeção. Estornar e verificar o retorno dos dois valores contratados à projeção, a reversão do caixa e as notas originais preservadas.
- [ ] Criar `Prepay_rejects_invalid_selection_without_writes`. Cobrir lista vazia, número repetido, número de outro financiamento, parcela quitada ou com vencimento igual à data de pagamento, valor zero e valor superior à soma. Em cada caso, verificar ausência de débito e parcelas sem alteração. Cobrir uma parcela futura com pagamento igual ao original no teste `Prepay_accepts_zero_discount`.
- [ ] Criar `Concurrent_prepayment_does_not_charge_twice`. Executar duas confirmações com contextos independentes e seleção sobreposta. Verificar uma confirmação, um conflito e um único débito. Cobrir também reenvio HTTP com a mesma chave e disputa com o pagamento individual.
- [ ] Criar `Prepay_balances_known_and_unknown_principal`. Verificar as partidas para saldo desconhecido, saldo conhecido sem composição e composição conhecida. Para principal de 80000, juros de 15000 e encargos de 5000, testar pagamento de 85000 (principal de 80000 e encargos de 5000) e 75000 (principal de 80000 e ganho de 5000). Verificar soma zero em todos os casos.
- [ ] Rodar `dotnet test tests/FinWell.IntegrationTests/FinWell.IntegrationTests.csproj --filter FullyQualifiedName~LoanPrepaymentTests` e confirmar que os novos testes falham pela ausência da operação.
- [ ] Implementar o serviço e a rota. Validar todas as parcelas e a conta de caixa antes de gravar. Criar uma transação `LoanPayment` datada do pagamento, com competência no mês do pagamento e a descrição `Antecipação de financiamento — {nome}`. Gravar em `Notes` um resumo em português com número e mês/ano de cada parcela, total original, valor pago e desconto. Atribuir o mesmo `PaidTransactionId` e `PaidOn` às parcelas. Reutilizar o padrão de auditoria e gravar tudo em um `SaveChangesAsync`.
- [ ] Marcar `PaidTransactionId` como token de concorrência no mapeamento EF. Usar o tratamento HTTP de conflitos do projeto. Confirmar que a mudança de metadados não requer alteração de esquema.
- [ ] Contabilizar com as regras já usadas por `LoanService` quando faltar composição. Com saldo e composição conhecidos, aplicar o desconto agregado primeiro aos juros e depois aos encargos. Baixar o principal contratual até o saldo devedor. Se o pagamento for menor que o principal baixado, creditar a diferença em `SystemAccounts.UncategorizedIncome` como desconto sobre o principal, sem criar outra movimentação. Quando houver composição mista, reservar o principal conhecido até o saldo devedor e usar o saldo restante e a regra existente para a parte sem composição. Consolidar as partidas por conta.
- [ ] Rodar `dotnet test tests/FinWell.IntegrationTests/FinWell.IntegrationTests.csproj --filter 'FullyQualifiedName~LoanPrepaymentTests|FullyQualifiedName~LoanDeletionTests'`. Confirmar que os testes passam, conferir `git diff --check` e registrar um commit do backend.

### Tarefa 2 — Confirmar antecipação no diálogo de pagamento

**Arquivos:** modificar `web/src/features/settings/LoansSection.tsx`. Criar `tests/e2e/specs/loan-prepayment.spec.ts`. Reutilizar `MoneyInput`, `AccountSelect`, `useFinanceMutation` e os detalhes de `TransactionsPage.tsx`, que já exibem as notas.

**Interface:** chamar o endpoint da tarefa 1 com `{ fromAccountId, paidOn, numbers, amountCents }` e a chave de idempotência gerada por `useFinanceMutation`.

- [ ] Criar o cenário Playwright `antecipa parcelas selecionadas com um pagamento`. Verificar a ordem decrescente, selecionar duas parcelas de R$ 1.000, informar R$ 1.650 e conferir R$ 350 de economia. Confirmar um único envio e verificar o título e os dois vencimentos nos detalhes da movimentação. Cobrir confirmação desabilitada para valores fora do intervalo e limpeza da seleção e do valor ao abrir outro financiamento.
- [ ] Em `tests/e2e`, rodar `npm test -- specs/loan-prepayment.spec.ts` e confirmar a falha pela ausência do modo de antecipação.
- [ ] Adicionar **Antecipar parcelas** ao diálogo existente. Listar as parcelas elegíveis por número decrescente, mostrar número, vencimento e valor original, e recalcular a elegibilidade quando a data mudar. Remover da seleção as parcelas que ficarem inelegíveis. Calcular o total original e a economia em centavos. Desabilitar a confirmação sem conta, seleção válida ou valor no intervalo de um centavo até a soma. Exibir o resultado pelo fluxo de sucesso existente e preservar o envio atual de **Pagar próxima parcela**.
- [ ] Rodar `npm run typecheck` em `web` e `npm test -- specs/loan-prepayment.spec.ts` em `tests/e2e`. Confirmar a aprovação de ambos, conferir `git diff --check` e registrar um commit do frontend.
