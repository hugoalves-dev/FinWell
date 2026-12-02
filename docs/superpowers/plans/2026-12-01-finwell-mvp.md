# FinWell MVP Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Entregar o MVP do FinWell (roadmap fases 1–3 completas + CSV/conciliação/Pluggy-adapter da fase 4) como monólito modular ASP.NET Core 10 + PostgreSQL + React PWA + MCP.

**Architecture:** Domínio puro (dinheiro em centavos, ledger de partidas dobradas, calendário de cartão, projeção) sem dependências; Application com casos de uso sobre uma porta `IFinWellDb` (DbSets EF Core, sem repository genérico); Infrastructure com EF Core/Npgsql, jobs e adapters; Host com Minimal APIs `/api/v1`, MCP `/mcp`, SPA estática. Frontend React servido pelo mesmo host.

**Tech Stack:** .NET 10, EF Core 10 + Npgsql, xUnit + Testcontainers.PostgreSql, ModelContextProtocol.AspNetCore, OpenTelemetry; React + TS strict + Vite + Tailwind + shadcn/ui + Lucide + Motion + Recharts + TanStack Query + React Router + RHF + Zod + vite-plugin-pwa; Playwright.

**Spec:** `docs/finwell-spec.md`

## Global Constraints

- Nome do produto: **FinWell**; projetos `FinWell.*`; solução `FinWell.slnx`; UI pt-BR, código/contratos em inglês.
- Dinheiro sempre `long` centavos (`MoneyCents`), BRL; nunca `float/double`; DTOs expõem `amountCents` + `currency`; rejeitar |valor| > 9_007_199_254_740_991 (JS safe int).
- Datas financeiras `DateOnly`; instantes `DateTimeOffset` UTC (`timestamptz`); fuso padrão `America/Sao_Paulo`.
- Todo lançamento reconhecido = `JournalEntry` com postings somando zero; sem saldo editável; correção por estorno.
- Versões de pacotes: obter via `dotnet add package`/`npm install` (última estável), centralizadas em `Directory.Packages.props` e lockfiles. Nunca escrever números de versão de memória.
- Sem Redis, broker, MediatR, CQRS, repository genérico, Razor.
- `/api` e `/mcp` com `Cache-Control: no-store`; service worker nunca cacheia `/api`, `/mcp`, `/webhooks`.
- Mensagens de alerta exatas: `Reserva acima do caixa real`, `Categoria acima do limite`, `Déficit projetado`, `Fatura sem cobertura`, `Conciliação pendente`.

## Review Focus

1. Compra no próprio dia de fechamento e dias 29/30/31 inexistentes no mês → vai para a próxima fatura; dia inválido usa último dia do mês (testes em Task 2).
2. Mesma `Idempotency-Key` em duas requisições concorrentes → um único lançamento; mesma chave com payload diferente → 409 (teste de integração Task 5).
3. Reimportar o mesmo CSV (inclusive com duas linhas idênticas legítimas no mesmo dia) → nada duplicado, linhas idênticas contadas por índice de ocorrência (Task 9).
4. Fatura vencida não paga → continua no horizonte como obrigação em atraso, não some (Task 3/8).
5. Valores digitados em pt-BR (`1.234,56`, `-50`, `R$ 0,01`) → parse exato em centavos no front e no CSV (Task 9 e Task 14).

---

## File Structure

```
FinWell.slnx, Directory.Packages.props, Directory.Build.props, global.json, .editorconfig, .gitignore
src/FinWell.Domain/        Money/, Ledger/, Cards/, Calendar/, Budget/, Forecast/, Schedules/
src/FinWell.Application/   Abstractions/ (IFinWellDb, ICurrentUser, IClock), Accounts/, Transactions/, Cards/,
                           Budget/, Reservations/, Forecast/, Schedules/, Loans/, Goals/, Imports/, PendingActions/,
                           Dashboard/, Audit/, Common/ (AppException, Paging)
src/FinWell.Infrastructure/ Persistence/ (FinWellDbContext, Configurations/, Migrations/), Jobs/, Integrations/Pluggy/
src/FinWell.Host/          Program.cs, Auth/, Endpoints/ (one file per área), Mcp/ (tools por área), Http/ (Idempotency, Security)
tests/FinWell.UnitTests/   (domínio puro)
tests/FinWell.IntegrationTests/ (Testcontainers + WebApplicationFactory, API e MCP)
web/                       src/{app,components,features/<area>,lib}
tests/e2e/                 Playwright
deploy/                    Dockerfile, compose.yaml, .env.example, backup.sh, migrate.sh
.github/workflows/ci.yml
```

---

### Task 1: Scaffold do repositório

**Files:** raiz, `src/*/*.csproj`, `tests/*/*.csproj`

- [ ] `dotnet new` classlib ×3, web (empty) Host, xunit ×2; `dotnet new sln --format slnx -n FinWell`; referências Domain←Application←Infrastructure←Host.
- [ ] `Directory.Build.props`: `net10.0`, `Nullable enable`, `TreatWarningsAsErrors true`, `ImplicitUsings enable`. CPM `ManagePackageVersionsCentrally`.
- [ ] `dotnet build` → 0 erros. Commit `chore: scaffold FinWell solution`.

### Task 2: Domínio — dinheiro, ledger e calendário de cartão

**Files:** `src/FinWell.Domain/{Money,Ledger,Cards,Calendar}/*`, `tests/FinWell.UnitTests/*`

**Interfaces (Produces):**
- `readonly record struct MoneyCents(long Value)` com `+ - unary-`, `Zero`, `Validate()` (lança `DomainException` fora do limite JS-safe).
- `static IReadOnlyList<long> InstallmentSplitter.Split(long totalCents, int count)` — resto distribuído nas primeiras parcelas.
- `JournalEntry.Create(DateOnly effectiveDate, string description, IEnumerable<(Guid ledgerAccountId, long amountCents)> postings, ...)` lança se soma ≠ 0 ou < 2 postings; `JournalEntry.Reverse(DateOnly date)` → nova entry com valores negados e `ReversalOfId`.
- `BrazilianCalendar.IsBusinessDay(DateOnly, CalendarKind kind, IReadOnlySet<DateOnly> extraHolidays)`; `NationalHolidays(int year, CalendarKind)`; `Shift(DateOnly, ShiftPolicy)`. `CalendarKind { Banking, Labor }`, `ShiftPolicy { None, Previous, Next }`.
- `CardCycleRules(int closingDay, int dueDay, ShiftPolicy dueShift)`; `StatementCycle For(YearMonth dueMonth)` → `(DateOnly ClosingDate, DateOnly DueDate, DateOnly PeriodStart)`; `YearMonth StatementMonthFor(DateOnly purchaseDate)`. `readonly record struct YearMonth(int Year, int Month)` com `AddMonths`, `ToString() "yyyy-MM"`, `Parse`.

Regras: vencimento = dia `dueDay` do mês M (clamp último dia) com shift; fechamento = dia `closingDay` (clamp) do mês M se `closingDay < dueDay`, senão de M-1. Compra com data **>= fechamento** vai para o ciclo seguinte.

- [ ] Testes (escrever antes, ver falhar, implementar, ver passar):
  - `Split(120000,6)` → seis × 20000; `Split(10000,3)` → `[3334,3333,3333]`, soma == total; count ≤ 0 lança.
  - `JournalEntry` desbalanceada lança; `Reverse` soma zero e nega cada posting.
  - Cartão fecha 3 vence 10: compra 2026-12-02 → `2026-12`; 2026-12-03 → `2027-01`.
  - Cartão fecha 25 vence 5: compra 2026-12-20 → `2027-01`; 2026-12-25 → `2027-02`.
  - Cartão fecha 31 vence 10, mês fevereiro 2027: fechamento de `2027-03` = 2027-02-28.
  - Vencimento em 2026-12-25 com `Next` → 2026-12-28 (sábado/domingo pulados).
  - Feriados 2027 incluem Sexta Santa 2027-03-26; Carnaval só em `Banking`.
  - `MoneyCents(9_007_199_254_740_992).Validate()` lança.
- [ ] Commit `feat(domain): money, ledger and card cycle rules`.

### Task 3: Domínio — projeção, orçamento e recorrências

**Files:** `src/FinWell.Domain/{Forecast,Budget,Schedules}/*`

**Interfaces:**
- `enum Certainty { Contracted, Estimated, Hypothetical }`; `record ForecastEvent(string SourceId, string SourceType, DateOnly Date, long AmountCents, Certainty Certainty, string Description, bool Overdue)`.
- `ForecastResult ForecastEngine.Run(long startCashCents, DateOnly from, DateOnly to, IEnumerable<ForecastEvent> events, ForecastOptions opts)` → `Days` (data, saldo fim do dia, eventos), `Months`, `FirstNegativeDate?`, `EndBalance`. `ForecastOptions(bool IncludeEstimated, bool IncludeHypothetical, bool ExcludeUncertainIncome)`. Eventos com `SourceId` repetido lançam (`DomainException("duplicate forecast source")`). Eventos `Overdue` com data < from entram em `from`.
- `BudgetMath.Rollover(long priorAvailable, bool allowNegative)`; `CategoryPolicy { Tracking, MonthlyCap, Envelope, SinkingFund, BillCoverage }` + flag `Rollover`.
- `RecurrenceRule(Frequency, int Interval, DateOnly Start, DateOnly? End, int? DayOfMonth, int? NthBusinessDay, ShiftPolicy Shift, CalendarKind Calendar)`; `IEnumerable<DateOnly> RecurrenceRule.Occurrences(DateOnly from, DateOnly to, IReadOnlySet<DateOnly> holidays)`. `Frequency { Daily, Weekly, Monthly, Yearly }`.
- [ ] Testes: exemplo FR-04 (0 + 3000 − 1200 − 757 − 500 = 543,00, `EndBalance == 54300`); salário dia 5 e fatura dia 1 → `FirstNegativeDate` = dia 1; `ExcludeUncertainIncome` remove entradas `Estimated` positivas; overdue de mês anterior aparece em `from`; `SourceId` duplicado lança; 5º dia útil de jan/2027 (Labor) = 2027-01-08; mensal dia 31 em fevereiro → 28; rollover negativo zerado quando `allowNegative=false`.
- [ ] Commit `feat(domain): forecast engine, budget math, recurrences`.

### Task 4: Persistência e entidades

**Files:** `src/FinWell.Application/Abstractions/*`, `src/FinWell.Infrastructure/Persistence/**`, `tests/FinWell.IntegrationTests/Infrastructure/PostgresFixture.cs`

Entidades (namespace `FinWell.Application.Model`, persistidas como POCOs com `WorkspaceId` + global query filter por workspace corrente): `Workspace, Account (Kind: Checking|Savings|Wallet|Benefit|CreditCard|Loan, LiquidityScope: Free|Restricted, Archived, LedgerAccountId), LedgerAccount (Type: Asset|Liability|Equity|Income|Expense), JournalEntry, Posting, Category (Kind Income|Expense, Policy, Rollover, AllowNegativeRollover, LedgerAccountId, ParentId?), Payee, Transaction (Kind, Status Posted|Reversed, OccurredOn, PostedOn, CompetenceMonth, Description, AccountId, CounterAccountId?, JournalEntryId, ReversalTransactionId?, Splits, Tags, Notes, Source Manual|Import|Mcp|Schedule), TransactionSplit, CreditCard (AccountId, Issuer, LimitCents, IssuerLimitCents?, ClosingDay, DueDay, DueShift, Status), CardPurchase (Status Planned|Confirmed|Cancelled, PurchasedOn, TotalCents, InstallmentCount, Merchant, CategoryId, FirstStatementMonth, BudgetCompetence Purchase|Installment, JournalEntryId?), Installment (PurchaseId, Number, AmountCents, StatementId, ExternalRecordId?), Statement (CardId, Month, PeriodStart, ClosingDate, DueDate, AdjustmentsCents, RowVersion), StatementPayment (StatementId, TransactionId, AmountCents, PaidOn), StatementAdjustment, BudgetMonth (Month, Mode Simple|Envelope|StrictZbb), BudgetLine (Month, CategoryId, LimitCents, PlannedCents), ReservationBucket (Kind Category|Goal|Statement, TargetId), ReservationMovement (FromBucketId?, ToBucketId?, AmountCents, Reason, On), Schedule, Occurrence (ScheduleId, KeyDate, ExpectedOn, AmountCents, Status Expected|Confirmed|Skipped, TransactionId?), Loan, LoanInstallment, Goal, Scenario (OverridesJson), Holiday, ImportBatch, ExternalRecord (Source, ConnectionId?, AccountId, ExternalId, PostedOn, AmountCents, Description, Status PendingReview|Matched|Created|Ignored, MatchedTransactionId?, PayloadJson), InboxMessage, JobRun, IdempotencyRecord, PendingAction, AuditEvent`.

Constraints: único `(purchase_id, number)`, `(card_id, month)` em Statement, `(schedule_id, key_date)`, `(workspace_id, source, account_id, external_id)`, `(workspace_id, key)` em IdempotencyRecord, `(provider, event_id)` em Inbox. `RowVersion` = `xmin` (Npgsql) em Statement, CardPurchase, ReservationBucket, PendingAction. Money `bigint`, datas `date`. Sem cascade delete em dados financeiros (`DeleteBehavior.Restrict`).

- `interface IFinWellDb` expõe `DbSet<T>` de cada entidade + `SaveChangesAsync`, `Task<IDbContextTransaction> BeginTransactionAsync`. `ICurrentUser { Guid WorkspaceId; string Actor; }`, `IClock { DateTimeOffset UtcNow; DateOnly Today; }` (Today em `America/Sao_Paulo`).
- Fixture: `PostgresFixture` sobe `postgres:17-alpine` via Testcontainers, aplica migrations, `CreateApp()` devolve `WebApplicationFactory<Program>` com `Auth:Mode=Development`.
- [ ] Teste: migration aplica; inserir duas parcelas com mesmo número lança `DbUpdateException`; query filter isola dois workspaces.
- [ ] `dotnet ef migrations add Initial`. Commit `feat(infra): EF Core model and initial migration`.

### Task 5: Contas, transações, transferências, estorno, idempotência

**Files:** `src/FinWell.Application/{Accounts,Transactions,Common}/*`, `src/FinWell.Host/{Endpoints/AccountsEndpoints.cs,Endpoints/TransactionsEndpoints.cs,Http/IdempotencyFilter.cs}`

**Produces:** `AccountService.Create(CreateAccountRequest)`; `BalanceService.CashBalance(DateOnly asOf, Guid[]? accountIds)`, `AccountBalance(Guid id, DateOnly asOf)`; `TransactionService.Create(CreateTransactionRequest)` (Income/Expense com splits), `Transfer(TransferRequest)`, `Adjust(AdjustRequest)`, `Reverse(Guid id, ReverseRequest)`, `List(TransactionQuery) → Page<TransactionDto>`; `LedgerPoster` (único ponto que cria JournalEntry); `AuditService.Record(...)`. Saldo inicial = posting contra `Equity:Opening balances`. Categoria sem ledger → cria `LedgerAccount` Income/Expense automaticamente.

Idempotência: `IdempotencyFilter` em todas as mutações financeiras; header `Idempotency-Key` obrigatório em POST financeiros (400 se ausente); hash SHA-256 do corpo; abre transação, insere registro; violação única → ler registro: mesmo hash com resposta → reenviar resposta; hash diferente → 409; sem resposta → 409 `operation in progress`. Erros → `ProblemDetails`.

- [ ] Testes de integração: abrir conta com saldo 1000,00 → `/accounts/{id}/balance` = 100000; despesa dividida em 2 categorias; transferência entre contas próprias não altera receita/despesa consolidada (AC-11); estorno restaura saldo; 10 requisições paralelas com mesma chave → 1 transação (AC-10); mesma chave com payload diferente → 409; conta Benefit não entra no caixa livre.
- [ ] Commit `feat: accounts, transactions, transfers, idempotency`.

### Task 6: Cartões, compras parceladas, faturas e pagamentos

**Files:** `src/FinWell.Application/Cards/*`, `src/FinWell.Host/Endpoints/CardsEndpoints.cs`

**Produces:** `CardService.Create`, `PreviewPurchase(cardId, PurchaseRequest) → PurchasePreview(installments[{number, amountCents, statementMonth, dueDate}], debtBefore/After, availableLimitBefore/After, cashImpact=0)`, `ConfirmPurchase` (atômico: entry Debit Expense(categoria) / Credit Liability(cartão); Installments; Statements criados sob demanda via `GetOrCreateStatement(card, month)`), `PlanPurchase` (status Planned, sem entry), `ConfirmPlanned(id)`, `CancelPurchase(id, DateOnly on)` (estorno + remove parcelas de faturas abertas; faturas fechadas recebem `StatementAdjustment` crédito), `GetOverview(cardId) → debt, limit, availableEstimated, availableIssuer?, current/next statements`, `StatementService.Get(id) → items, payments, adjustments, totalCents, paidCents, openCents, cycleState Open|Closed (por data), settlement Unpaid|PartiallyPaid|Paid|Overdue|Credit`, `Pay(statementId, PayRequest{fromAccountId, amountCents, paidOn})` (entry Debit Liability / Credit Cash; consome reserva do bucket da fatura até min(pago, saldo)), `AddAdjustment`. Escolha manual de fatura: `PurchaseRequest.FirstStatementMonth` sobrescreve a regra.

- [ ] Testes: AC-01 (R$1.200 6x, primeira jan/2027 → dívida +120000, 6 faturas jan–jun com 20000, caixa inalterado); AC-02; AC-03 (paga 20000 → caixa −20000, dívida −20000, despesa consolidada inalterada; parcial 5000 deixa open 15000 e status PartiallyPaid); AC-04 (planejada não altera dívida; confirmar não duplica); AC-05 (compra em fechamento vai à seguinte; override respeitado); pagamento acima do saldo gera `Credit`.
- [ ] Commit `feat: brazilian credit cards, statements, payments`.

### Task 7: Orçamento, reservas, alertas

**Files:** `src/FinWell.Application/{Budget,Reservations}/*`, `src/FinWell.Host/Endpoints/BudgetEndpoints.cs`

**Produces:** `BudgetService.GetMonth(YearMonth) → BudgetMonthDto { mode, toAllocateRealCents, expectedIncomeCents (rotulado previsão), lines[{category, policy, limit, planned, spent (competência), committed (parcelas não liquidadas da categoria), reserved, available, rolloverIn, alerts[]}] , alerts[] }`; `SetLine(month, categoryId, SetLineRequest)`; `CopyFromPrevious(month)`; `SetMode`. `ReservationService.Allocate(bucketTarget, amount)`, `Release`, `Move(MoveReservationRequest{from,to,amount})`, `FreeCash(asOf)` = caixa livre elegível − Σ saldos de buckets. Despesa em categoria Envelope consome automaticamente `min(valor, saldo do bucket)`. Categoria com `MoveToBillCoverage` (flag em Category) ao confirmar compra no cartão move `min(valor, saldo)` para o bucket da fatura da 1ª parcela. `AlertService.Compute(asOf) → Alert[{code, message, severity, details}]` com as 5 mensagens exatas.

- [ ] Testes: AC-06 (salário previsto não altera `toAllocateRealCents`); AC-07 (três alertas distintos simultâneos); AC-08 (mover reserva da categoria para fatura: total reservado constante; pagar fatura consome o bucket da fatura; caixa livre não desconta duas vezes); rollover positivo carrega, negativo não por padrão.
- [ ] Commit `feat: hybrid budget, reservations and alerts`.

### Task 8: Recorrências, calendário, empréstimos, metas, projeção, cenários, dashboard

**Files:** `src/FinWell.Application/{Schedules,Loans,Goals,Forecast,Dashboard}/*`, `src/FinWell.Infrastructure/Jobs/OccurrenceGeneratorJob.cs`, Host endpoints correspondentes

**Produces:** `ScheduleService.Create/Update(scope This|Following)/Pause`; `OccurrenceService.Generate(horizonEnd)` idempotente (upsert por `(schedule_id, key_date)`, nunca recria Confirmed/Skipped); `Confirm(occurrenceId, ConfirmRequest{amountCents?, postedOn?})` → cria Transaction (ou compra de cartão) e marca Confirmed; `Skip`. `LoanService.Create(CreateLoanRequest{installments[] manual})`, `PayInstallment`. `GoalService` (bucket Goal; `Contribute` = Allocate). `ForecastService.Build(from, to, scenarioId?, opts)` monta eventos: faturas com `openCents > 0` (Contracted, data = vencimento; vencidas → Overdue), parcelas de empréstimo não pagas (Contracted), ocorrências Expected de contas de caixa (Estimated se `IsEstimate`, senão Contracted), ocorrências de cartão somadas ao evento da fatura correspondente (Estimated), compras Planned só com `IncludeHypothetical`; transferências internas excluídas. `ScenarioService.Preview(ScenarioOverrides{addEvents[], removeSourceIds[], conservative})` sem persistir dados reais. `DashboardService.Get(asOf)` → caixa real, caixa livre, patrimônio rastreado (+ `coverage: limited` se não houver contas de ativo/passivo além de caixa), dívida total de cartões, próxima fatura, cobertura, sobra projetada, primeira data crítica, alertas, próximos vencimentos (14 dias), série 90 dias.

- [ ] Testes: AC-06 (confirmar salário substitui ocorrência: forecast não conta duas vezes); AC-09 (forecast com compra 6x mostra 6 eventos de fatura, sem eventos de parcela separados, `FirstNegativeDate` antes do salário); job rodado 2× gera o mesmo número de ocorrências; empréstimo com 3 parcelas aparece no forecast; meta com aporte reduz caixa livre e não o saldo real.
- [ ] Commit `feat: schedules, loans, goals, forecast and dashboard`.

### Task 9: Importação CSV, conciliação, Pluggy adapter

**Files:** `src/FinWell.Application/Imports/*`, `src/FinWell.Infrastructure/Integrations/Pluggy/*`, `src/FinWell.Host/Endpoints/{ImportsEndpoints.cs,WebhooksEndpoints.cs}`

**Produces:** `CsvImportService.Preview(PreviewImportRequest{accountId, csvText, mapping{delimiter, hasHeader, dateColumn, dateFormat, descriptionColumn, amountColumn | debitColumn+creditColumn, decimalSeparator}, preset? "actual"})` → linhas normalizadas com `externalId = sha256(accountId|date|amount|normalizedDescription|occurrenceIndex)`, flag `alreadyImported`; `Confirm(batchId)` grava ExternalRecords `PendingReview` ignorando existentes (AC-15). `ReconciliationService.List()` → registros pendentes com sugestões (`Transaction` mesma conta, mesmo valor, ±3 dias; `Occurrence` Expected; `Installment` sem vínculo para contas de cartão) com score; `Approve(ApproveRequest{items[{recordId, action: Link|Create|Ignore, targetId?, categoryId?}]})` em lote; `ReconcileBalance(accountId, statementDate, statementBalanceCents)` → divergência. `MoneyParser.ParsePtBr(string) → long` (Domain). Pluggy: `IPluggyClient` (auth `POST /auth`, `GET /transactions`), `PluggyWebhookEndpoint` valida header secreto configurado (`Pluggy:WebhookSecret`, comparação constante), grava `InboxMessage` idempotente, responde 202; `InboxProcessorJob` busca transações e cria ExternalRecords PendingReview. Rota `/webhooks/pluggy` fora de `/api` e com rate limit dedicado.

- [ ] Testes: `ParsePtBr("1.234,56")==123456`, `("-50")==-5000`, `("R$ 0,01")==1`, `("abc")` lança; reimportar CSV → 0 novos; duas linhas idênticas no mesmo dia → 2 registros, reimport → 0; Link não cria transação nova; webhook com mesmo eventId 2× → 1 inbox; webhook sem segredo → 401.
- [ ] Commit `feat: CSV import, reconciliation, Pluggy adapter`.

### Task 10: Host — auth, segurança, OpenAPI, SPA, observabilidade, ações pendentes

**Files:** `src/FinWell.Host/{Program.cs,Auth/*,Http/*,Endpoints/PendingActionsEndpoints.cs}`, `src/FinWell.Application/PendingActions/*`

- Auth: `Auth:Mode` = `CloudflareAccess` (valida `Cf-Access-Jwt-Assertion`: assinatura via JWKS `https://{TeamDomain}/cdn-cgi/access/certs`, issuer `https://{TeamDomain}`, audience `Auth:Audience`, lifetime) ou `Development` (identidade fixa; proibido quando `ASPNETCORE_ENVIRONMENT=Production`). `Auth:OwnerEmail` mapeia ao único workspace (criado no 1º acesso); outro e-mail → 403.
- CSRF: mutações exigem header `X-FinWell-Client: web` ou `mcp` + `Origin` igual ao host quando presente.
- Headers: CSP restritiva, `X-Content-Type-Options`, `Referrer-Policy`, `no-store` em `/api` e `/mcp`. Rate limiter por identidade. Limite de corpo 1 MB (import 5 MB).
- `MapOpenApi`, health `/healthz`, OpenTelemetry (OTLP via env, sem valores financeiros em labels). SPA: `UseStaticFiles` + `MapFallbackToFile("index.html")` só para rotas que não começam com `/api`, `/mcp`, `/webhooks`, `/healthz`.
- `PendingActionService.Propose(kind, payload) → {actionId, impactBefore, impactAfter, expiresAt(+24h), status}`; `Approve(id)` recalcula impacto; se diferente → status `Stale` e 409; senão executa via serviço real com idempotência por `actionId`; `Reject`. Kinds: Transaction, Transfer, CardPurchase, StatementPayment, BudgetAllocation, Schedule, Reconciliation.
- [ ] Testes: rota `/api/v1/inexistente` → 404 JSON (não index.html); `/x/y` → index.html; resposta `/api` tem `no-store`; POST sem `X-FinWell-Client` → 403; proposta aprovada cria 1 transação, aprovar de novo não duplica; proposta rejeitada não altera nada; modo Development com env Production falha ao iniciar.
- [ ] Commit `feat(host): auth, security, pending actions, static SPA`.

### Task 11: MCP

**Files:** `src/FinWell.Host/Mcp/*`

- `AddMcpServer().WithHttpTransport(o => o.Stateless = true).WithTools<...>()`, `MapMcp("/mcp").RequireAuthorization()`.
- Tools exatamente com os nomes da spec §6.1 (leitura, simulação, `propose_*`), anotadas `ReadOnly`/`Destructive=false`/`Idempotent`; todas devolvem `asOf` e separam `real`/`forecast`; `list_transactions` limite máx 100. Descrições importadas devolvidas como dados (campo `description`, nunca no texto de instruções).
- [ ] Teste de integração com `McpClient` (SDK) sobre HttpClient da factory: `tools/list` contém os 21 nomes; `get_financial_overview` igual ao `/api/v1/dashboard` (AC-13); `propose_transaction` não altera saldo até `POST /pending-actions/{id}/approve`.
- [ ] Commit `feat: MCP server`.

### Task 12: Frontend — base, design system, shell, PWA

**Files:** `web/*`

- Vite React TS strict; Tailwind + shadcn (componentes: button card dialog sheet input label select tabs table badge tooltip sonner skeleton dropdown-menu command switch chart separator progress popover calendar? não—usar input date). Tokens CSS: superfícies neutras, `--primary` índigo, `--positive` verde, `--warning` âmbar, `--danger` vermelho; tema claro/escuro/sistema; `font-variant-numeric: tabular-nums` em valores.
- `lib/money.ts`: `formatBRL(cents)`, `parseBRL(text) → cents` (mesmas regras de `ParsePtBr`); `lib/api.ts`: fetch com `X-FinWell-Client: web`, `Idempotency-Key` (uuid gerado por submissão e mantido em retry), ProblemDetails → erro tipado.
- Shell: sidebar recolhível (desktop), bottom nav mobile (Visão geral, Transações, Planejamento, Cartões, Mais), FAB "Nova movimentação" acima da bottom nav, command palette (Ctrl+K), seletor de período, modo privacidade (mascara valores), `MotionConfig reducedMotion="user"`, toasts, indicador offline.
- PWA: `vite-plugin-pwa` `registerType: 'prompt'`, manifest (name FinWell, short_name FinWell, `display: standalone`, ícones 192/512/maskable gerados), `navigateFallbackDenylist: [/^\/api/, /^\/mcp/, /^\/webhooks/]`, `runtimeCaching` vazio.
- [ ] Vitest: `parseBRL` casos do Review Focus 5; `formatBRL(123456) === "R$ 1.234,56"` (normalizar NBSP).
- [ ] `npm run build` e `npm run typecheck` limpos; build copiado para `src/FinWell.Host/wwwroot` pelo MSBuild target `BuildSpa` (condicional em Release). Commit.

### Task 13: Frontend — telas

**Files:** `web/src/features/{overview,transactions,accounts,cards,planning,calendar,goals,reconciliation,settings}/*`

- Visão geral: KPIs (caixa real, caixa livre, dívida, próxima fatura, cobertura, sobra projetada) com tooltip de fórmula e drill-down (sheet com registros); gráfico de linha 90 dias (Recharts) com marcação de hoje e primeira data crítica + tabela alternativa; alertas; próximos vencimentos.
- Transações: lista agrupada por data, busca/filtros (conta, categoria, período, status), chips de estado, lançamento rápido (dialog/drawer), detalhe com estorno.
- Contas: saldos, criar conta, transferência, ajuste, conciliação de saldo.
- Cartões: cartão visual (emissor, final opcional nunca número completo), limite/dívida, timeline de faturas, gráfico de parcelas por mês, nova compra com prévia de faturas antes de confirmar, pagar fatura (conta, valor, data, saldo restante), compra planejada.
- Planejamento: navegação por mês com transição, modo do mês, linhas editáveis em linha, reservas (mover/alocar), comparativo previsto vs realizado, projeção mensal 12 meses, cenários (preview).
- Calendário: lista cronológica de vencimentos e entradas; previstos com borda tracejada + rótulo "Previsto".
- Metas: progresso, aportes.
- Conciliação: importar CSV (mapeamento + prévia), pendentes com sugestões lado a lado, aprovação em lote.
- Configurações: categorias e políticas, recorrências, empréstimos, feriados, ações pendentes MCP (aprovar/rejeitar com impacto), tema, exportação CSV/backup JSON (`GET /api/v1/export`).
- [ ] Typecheck/build limpos; commit por tela.

### Task 14: Deploy, CI, docs, E2E

**Files:** `deploy/*`, `.github/workflows/ci.yml`, `README.md`, `docs/runbook.md`, `tests/e2e/*`

- Dockerfile multi-stage (node build → dotnet publish → aspnet runtime, usuário não-root, `HEALTHCHECK` em `/healthz`); `compose.yaml` com rede privada, app + postgres (perfil local) + cloudflared (perfil prod); `.env.example` sem segredos; `migrate.sh` aplica bundle EF (`dotnet ef migrations bundle`) antes do start; `backup.sh` (`pg_dump -Fc | age/gpg` → destino externo, retenção).
- CI: dotnet build/test, npm ci/lint/typecheck/test/build, build de imagem; job de deploy manual com SSH comentado até configurar segredos.
- Playwright: fluxo compra 6x → ver faturas → pagar janeiro; tema escuro; viewport mobile; reduced motion.
- [ ] Rodar Playwright contra app local (Docker Postgres) e passar. Commit.

### Task 15: Verificação final

- [ ] `dotnet test` completo, `npm run test && npm run build`, Playwright; percorrer AC-01…AC-16 marcando o teste que cobre cada um (AC-12 e AC-16 parcialmente manuais — documentar no runbook).
- [ ] Revisão de código final do branch inteiro.
