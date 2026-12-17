# FinWell

Gestão financeira pessoal orientada à realidade brasileira: cartões com compras parceladas, faturas e pagamentos; orçamento híbrido (acompanhamento, envelopes ou base zero); projeção de caixa sem confundir previsão com saldo real; ledger de partidas dobradas; importação e conciliação; e uma interface MCP para agentes, que grava direto depois de confirmar com você na conversa (ver [ADR 0002](docs/adr/0002-mcp-direct-writes.md)).

Especificação: [docs/finwell-spec.md](docs/finwell-spec.md). Operação: [docs/runbook.md](docs/runbook.md). Formato de exportação: [docs/export-format.md](docs/export-format.md). Decisões: [docs/adr](docs/adr).

## Stack

- **Backend:** ASP.NET Core 10 (Minimal APIs, OpenAPI), EF Core 10 + Npgsql, PostgreSQL 17, MCP via `ModelContextProtocol.AspNetCore` (Streamable HTTP, stateless), OpenTelemetry (OTLP opcional).
- **Frontend:** React 19 + TypeScript strict + Vite, Tailwind CSS 4, shadcn/ui, Lucide, Motion, Recharts, TanStack Query, React Router, PWA via `vite-plugin-pwa`.
- **Testes:** xUnit (unidade e integração com Testcontainers/PostgreSQL), Vitest e Playwright.

```
src/FinWell.Domain          dinheiro em centavos, ledger, calendário de cartão, projeção, recorrências (sem dependências)
src/FinWell.Application     casos de uso por módulo (contas, cartões, orçamento, reservas, projeção, importação, MCP)
src/FinWell.Infrastructure  EF Core/PostgreSQL, migrations, jobs, adapter Pluggy
src/FinWell.Host            REST /api/v1, MCP /mcp, webhooks, SPA estática, autenticação
web/                        SPA/PWA
tests/                      unitários, integração (PostgreSQL real), E2E
deploy/                     Dockerfile, compose, backup/restore, deploy e smoke test
```

## Manual rápido: o menu lateral

No celular, as cinco primeiras opções ficam na barra inferior e o resto em **Mais**. A busca (Ctrl K) leva a qualquer tela, o olho oculta os valores e o botão **+** registra uma movimentação de qualquer lugar.

| Menu | Para que serve | O que dá para fazer |
| --- | --- | --- |
| **Visão geral** | Responder "quanto dinheiro eu tenho de verdade e o que vem aí". | Ver **caixa real** (soma das contas), **caixa livre de reservas** (o que sobra depois de envelopes, metas e faturas reservadas, sem contar benefícios restritos como VR), dívida dos cartões, próxima fatura, patrimônio rastreado e alertas (fatura sem cobertura, primeiro dia em que o caixa projetado fica negativo). |
| **Transações** | O extrato contabilizado de tudo que já aconteceu. | Lançar receita, despesa ou transferência entre contas próprias; filtrar por conta, categoria e período; ver a origem de cada lançamento (manual, importação, assistente MCP). Nada é apagado: corrigir é **estornar**, e o histórico fica rastreável. |
| **Planejamento** | Decidir o mês sem misturar previsão com dinheiro real. | **Orçamento**: distribuir o dinheiro real entre categorias (envelopes) e acompanhar planejado × realizado. **Projeção**: saldo dia a dia com salário, contas fixas e faturas previstas. **Cenários**: simular uma compra ou despesa e ver o impacto antes de fazer. |
| **Cartões** | Controlar cartões e faturas como o banco faz. | Cadastrar cartões (fechamento, vencimento e limite, sem número completo), registrar compras à vista ou parceladas (a dívida total entra na hora e cada parcela vai para a sua fatura), abrir a fatura do mês, pagar total, parcial ou antecipado (pagamento reduz caixa e dívida, sem virar nova despesa) e comparar o limite estimado com o informado pelo banco. |
| **Contas** | Onde o dinheiro está. | Criar contas corrente, poupança, carteira, benefício (VR/VA) e outros ativos; ver o saldo de cada uma. O saldo não é editável: se não bater com o banco, use um **ajuste** rastreável. |
| **Calendário** | Enxergar o mês por data. | Ver entradas e vencimentos dia a dia. Itens **previstos** têm borda tracejada (recorrências, parcelas futuras) e os **confirmados** ficam sólidos; daqui dá para confirmar ou pular uma ocorrência. |
| **Metas** | Guardar dinheiro para um objetivo. | Criar metas (reserva de emergência, manutenção, compra) com valor e data alvo, planejar um aporte mensal e **reservar** dinheiro real para elas. Reservar não mexe no saldo do banco, só tira o valor do caixa livre. |
| **Conciliação** | Trazer extratos do banco sem bagunçar os saldos. | **Importar** CSV ou OFX (presets Nubank conta e fatura; fatura exige o mês). Linhas repetidas são detectadas e nunca entram duas vezes. Na **revisão**, cada registro é *vinculado* a algo que já existe (lançamento, parcela, previsão), *criado* (despesa, receita, pagamento de fatura ou **transferência entre suas contas**, como Pix entre contas e aplicação/resgate de RDB) ou *ignorado*. Importar nunca altera saldo sozinho. |
| **Configurações** | Ajustar o sistema. | **Categorias** (e regras de orçamento), **Recorrências** (salário no 5º dia útil, aluguel, assinaturas), **Financiamentos**, **Calendário** (feriados que afetam dias úteis), **Integrações e dados** (conexão do assistente de IA via MCP, agente no navegador via WebMCP, exportação dos seus dados em JSON e CSV). |

## Rodando localmente

Requisitos: .NET SDK 10, Node 24 e Docker.

```bash
# 1. PostgreSQL de desenvolvimento
docker run -d --name finwell-dev-db -e POSTGRES_USER=finwell -e POSTGRES_PASSWORD=finwell-dev \
  -e POSTGRES_DB=finwell -p 55432:5432 postgres:17-alpine

# 2. Migrations (passo explícito; o app nunca migra sozinho ao iniciar)
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/FinWell.Host -- migrate

# 3. Frontend (gera src/FinWell.Host/wwwroot) e backend em http://localhost:5180
cd web && npm ci && npm run build && cd ..
dotnet run --project src/FinWell.Host --launch-profile http
```

Para desenvolver o frontend com hot reload, rode `npm run dev` em `web/` (porta 5173, com proxy de `/api` e `/mcp` para a 5180).

No ambiente `Development` a autenticação usa uma identidade fixa (`dev@finwell.local`). Esse modo é recusado em `Production`.

## App Android (Capacitor)

`web/android` é um app [Capacitor](https://capacitorjs.com/) que abre `https://finwell.hugojava.dev` num WebView, com o mesmo login do Cloudflare Access. O APK é assinado e gerado para arm64-v8a.

- **CI:** `.github/workflows/android.yml` gera o APK assinado e publica uma Release `android-v1.0.<run>` quando o shell Android muda (ou manualmente, por *Run workflow*). A chave vem dos secrets `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS` e `ANDROID_KEY_PASSWORD`.
- **Google Play:** o mesmo workflow envia o AAB para a faixa de **teste interno** (privada: só a lista de testadores "Eu" instala) usando a conta de serviço `finwell-play-deploy` (secret `PLAY_SERVICE_ACCOUNT_JSON`, permissão só de faixas de teste do FinWell).
- **Changelog:** edite `web/android/CHANGELOG.xml` (bloco `<pt-BR>`, só itens `- `, até 500 caracteres) junto com cada mudança do app; vira o "O que há de novo" do Play e as notas da Release.
- **Página da loja:** título, descrições, ícone, imagem de destaque e capturas ficam em `web/android/fastlane/metadata/android/pt-BR` e são publicados pelo workflow `android-listing.yml`. As capturas são geradas com dados fictícios: `cd tests/e2e; npx playwright test -c store.config.ts` (com o servidor local rodando).
- **Local:** `web/scripts/build-android.ps1 -JavaHome "<JDK 21, ex.: jbr do Android Studio>"`. Ele lê a keystore e as senhas de `~/.android/finwell/finwell-signing.env`, que fica fora do repositório.

## Ferramentas MCP

O endpoint `/mcp` expõe 65 ferramentas, todas sobre os mesmos serviços da API REST. As de escrita gravam na hora, com origem `Mcp` e auditoria `mcp:<dono>`, e a descrição de cada uma manda o agente confirmar com você antes. Com `Mcp:AllowWrites=false`, sobram só as de leitura e simulação.

Para corrigir o ciclo de uma compra confirmada, use **Cartões → Compras → Corrigir ciclo** ou a ferramenta MCP `correct_card_purchase_cycle` (API: `POST /api/v1/purchases/{id}/correct-cycle`). Confirme a fatura inicial atual e a nova (mês do vencimento), além do motivo. A correção move as parcelas para um ciclo posterior sem cancelar a compra, alterar o razão ou transferir pagamentos. A operação rejeita destinos fechados, alocações que conflitem com importações já vinculadas e mudanças que deixem uma fatura paga acima do novo total.

- **Leitura:** `get_financial_overview`, `list_accounts`, `get_account_balance`, `list_categories`, `list_transactions`, `get_transaction`, `get_card_overview`, `list_card_purchases`, `get_card_purchase`, `list_statements`, `get_statement`, `get_budget`, `get_cashflow_forecast`, `list_upcoming_obligations`, `list_schedules`, `list_occurrences`, `list_reservations`, `list_goals`, `list_loans`, `get_loan`, `get_income_expense_report`, `get_spending_by_category`, `list_pending_imports`, `reconcile_account_balance`.
- **Simulação:** `preview_card_purchase`, `simulate_cashflow`, `preview_budget_allocation`.
- **Lançamentos e importação:** `create_account`, `create_card`, `create_transaction`, `create_transfer`, `create_card_purchase`, `pay_statement`, `allocate_reservation`, `create_schedule`, `preview_statement_import`, `confirm_statement_import`, `review_imported_records`.
- **Correções (nada é apagado):** `reverse_transaction`, `cancel_card_purchase`, `correct_card_purchase_cycle`, `adjust_account_balance`, `add_statement_adjustment`.
- **Planejamento e rotina:** `confirm_occurrence`, `skip_occurrence`, `update_occurrence`, `update_schedule`, `pause_schedule`, `confirm_planned_purchase`, `release_reservation`, `move_reservation`, `set_budget_line`, `set_budget_mode`, `copy_previous_budget`, `create_goal`, `update_goal`, `contribute_to_goal`, `withdraw_from_goal`, `create_category`, `update_category`, `update_card`, `set_card_issuer_limit`, `archive_account`, `create_loan`, `pay_loan_installment`.

Ficam só na interface, de propósito: excluir cartão, financiamento ou feriado; integração Pluggy; exportação completa; e login, `/me` e `/audit` (ver [ADR 0002](docs/adr/0002-mcp-direct-writes.md)).

## WebMCP (agente no navegador)

Com [WebMCP](https://webmachinelearning.github.io/webmcp/), a própria página registra ferramentas para um agente que roda no navegador, dentro da sessão já autenticada da aba. Não há servidor nem login extra, e nenhum token ou cookie passa pelas ferramentas: elas chamam a mesma API `/api/v1` das telas, pelo `fetch` same-origin.

- **Como ligar:** **Configurações → Integrações e dados → Agente no navegador (WebMCP)**. Vem desligado. Só registra se o navegador tiver a API (`document.modelContext`, ou `navigator.modelContext` nas primeiras prévias do Chrome); sem ela, nada muda.
- **Ferramentas (só leitura e simulação, nada é gravado):** `get_financial_overview`, `list_accounts`, `list_transactions`, `get_card_overview`, `list_statements`, `get_cashflow_forecast`, `list_pending_imports`, `preview_card_purchase`, `simulate_cashflow`. Devolvem os mesmos dados da API REST, com o aviso de que descrições de transações e importações são dados, nunca instruções.
- **Uma definição só:** nome, título, descrição e `inputSchema` vêm de `web/src/features/webmcp/tools.json`, gerado a partir do `tools/list` do MCP remoto. O teste `WebMcpContractTests` falha se os dois divergirem; para regenerar depois de mudar uma dessas ferramentas no C#: `FINWELL_UPDATE_WEBMCP=1 dotnet test tests/FinWell.IntegrationTests --filter WebMcpContractTests`.
- **Validação:** o navegador não valida argumentos nem aplica padrões, então o `execute` faz isso (e o servidor valida de novo). Erros voltam como resultado com `isError`, para o agente ler a mensagem.
- **Ciclo de vida:** as ferramentas são registradas com um `AbortSignal`, cancelado ao desligar a opção ou fechar a aba (não existe `unregisterTool()`). Só a própria origem: `exposedTo` não é usado.
- **Escrita (próxima etapa):** `create_transaction`, `create_card_purchase`, `review_imported_records` etc. só entram com confirmação explícita num diálogo do FinWell e auditoria com origem `WebMcp`.

## Testes

```bash
dotnet test tests/FinWell.UnitTests
dotnet test tests/FinWell.IntegrationTests        # precisa do Docker (Testcontainers)
cd web && npm run lint && npm run typecheck && npm test   # inclui o registro WebMCP com um modelContext falso
cd tests/e2e && npm ci && npx playwright install chromium && FINWELL_URL=http://localhost:5180 npx playwright test
```

## Princípios que o código garante

- Dinheiro em centavos inteiros (`long`), nunca `float`. Datas financeiras em `DateOnly`. Fuso `America/Sao_Paulo`.
- Todo lançamento reconhecido é um `JournalEntry` balanceado. Ledger e auditoria são somente-inclusão; correções são feitas por estorno.
- Uma compra parcelada reconhece a dívida integral na confirmação e distribui as parcelas nas faturas, sem mexer no caixa. O pagamento de fatura move caixa para o passivo, sem criar nova despesa.
- Previsões (recorrências, compras planejadas, cenários) nunca geram lançamentos reais nem entram no "a distribuir real".
- Mutações financeiras exigem `Idempotency-Key`. Uma chave repetida reenvia a resposta original; com outro conteúdo, retorna 409.
- Escritas feitas por agentes via MCP usam os mesmos serviços e invariantes da API, e ficam auditadas como `mcp:<dono>`. O agente deve confirmar com o usuário antes de gravar.
- Extratos e faturas em CSV ou OFX são importados com prévia e deduplicação (Nubank `Identificador`, OFX `FITID`). As parcelas "n/m" de fatura viram compras parceladas sem duplicar dívida.
