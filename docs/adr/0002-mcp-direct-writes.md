# ADR 0002 — MCP grava direto, com confirmação na conversa

**Status:** aceito · **Data:** 2026-12-02 · **Substitui:** a parte "escrita por proposta" da spec §6.1 e o AC-13 (segunda metade)

## Contexto

A spec previa que as ferramentas de escrita do MCP só criassem propostas, aprovadas depois em uma tela "Aprovações". No uso real, com o ChatGPT importando extratos, essa fila virou uma quarentena: cada lançamento exigia ir até a interface aprovar, o que inviabiliza importar e revisar meses de extrato pela conversa.

## Decisão

- As ferramentas de escrita (na versão inicial: `create_account`, `create_card`, `create_transaction`, `create_transfer`, `create_card_purchase`, `pay_statement`, `allocate_reservation`, `create_schedule`, `confirm_statement_import`, `review_imported_records`) **gravam imediatamente**.
- A confirmação acontece **na conversa**. As instruções do servidor e a descrição de cada ferramenta mandam o agente mostrar ao usuário o que será gravado (valores, datas, contas, parcelas) e só chamar a ferramenta depois da confirmação explícita. As ferramentas são anotadas como não somente-leitura, e clientes como o ChatGPT pedem confirmação antes dessas chamadas.
- As escritas usam os mesmos serviços da API REST: ledger balanceado, invariantes de cartão e deduplicação de importação. Ficam com origem `Mcp` e auditoria `mcp:<dono>`.
- Continuam proibidos: SQL, HTTP arbitrário, execução de comandos e exclusão de dados. A identidade continua vindo do JWT do Cloudflare Access (somente o dono).
- A fila de aprovações (`PendingAction`, `/api/v1/pending-actions`, tela "Aprovações") foi removida, junto com sua tabela.
- Importação de extratos (CSV e OFX) disponível pelo MCP: `preview_statement_import` → `confirm_statement_import` → `review_imported_records`.

## Atualização (2026-12-09): paridade com a API REST

O MCP passou a cobrir o uso comum da API, para o agente não travar em tarefas como estornar um lançamento, lançar IOF na fatura, confirmar o salário previsto ou movimentar metas. A lista completa está no [README](../../README.md#ferramentas-mcp).

- **Novas leituras:** `get_account_balance`, `get_transaction`, `list_card_purchases`, `get_card_purchase`, `list_schedules`, `list_occurrences`, `list_reservations`, `list_loans`, `get_loan`, `get_income_expense_report`, `get_spending_by_category` e `reconcile_account_balance`, que compara o saldo do extrato com o do FinWell sem gravar nada. `list_occurrences` não estava no pedido original, mas é ela que dá os ids usados em `confirm_occurrence`, `skip_occurrence` e `update_occurrence`.
- **Correções:** `reverse_transaction`, `cancel_card_purchase`, `adjust_account_balance` e `add_statement_adjustment`. `reverse_transaction`, `cancel_card_purchase` e `archive_account` levam `destructiveHint`, e a descrição deixa claro que nada é apagado: a correção é um novo lançamento auditado.
- **Planejamento e rotina:** ocorrências, recorrências, compra planejada, reservas, orçamento, metas, categorias, cartão, limite informado pelo banco, arquivamento de conta e financiamentos. As ferramentas `update_*` recebem só os campos que mudam; os omitidos ficam como estão.
- Estorno, cancelamento, ajuste de saldo, ajuste de fatura, confirmação de ocorrência e pagamento de parcela gravam com origem `Mcp`. Antes, esses serviços fixavam `Manual`; a API REST continua gravando `Manual`, e a confirmação de ocorrência pela API ou pela importação continua com `Schedule`.
- **`list_alerts` não foi criada:** `get_financial_overview` já devolve os mesmos alertas (`AlertService` na data de hoje). Uma ferramenta a mais custaria contexto ao agente sem trazer informação nova.
- **Continuam fora do MCP, de propósito:**
  - excluir cartão, financiamento ou feriado: o MCP não exclui dados;
  - integração Pluggy: envolve tokens de conexão bancária e consentimento;
  - exportação completa: evita copiar a base inteira para o provedor do assistente;
  - `/auth/*`, `/me` e `/audit`: são infraestrutura de login e de auditoria.
- **Idempotência:** o MCP não recebe `Idempotency-Key`. Repetir uma chamada é barrado pelos próprios serviços quando a operação não pode acontecer duas vezes (lançamento já estornado, compra já cancelada, parcela já paga, ocorrência já confirmada). Operações aditivas, como aporte ou ajuste de fatura, dependem da confirmação na conversa.

## Consequências

- Um agente que ignore as instruções pode gravar sem perguntar. Mitigações: apenas o dono autentica; tudo é auditado; correções são feitas por estorno ou cancelamento; e a importação é idempotente.
- `Mcp:AllowWrites=false` desliga todas as ferramentas de escrita, deixando o MCP somente leitura.
