# ADR 0002 — MCP grava direto, com confirmação na conversa

**Status:** aceito · **Data:** 2026-12-02 · **Substitui:** a parte "escrita por proposta" da spec §6.1 e o AC-13 (segunda metade)

## Contexto

A spec previa que as ferramentas de escrita do MCP só criassem propostas, aprovadas depois em uma tela "Aprovações". No uso real, com o ChatGPT importando extratos, essa fila virou uma quarentena: cada lançamento exigia ir até a interface aprovar, o que inviabiliza importar e revisar meses de extrato pela conversa.

## Decisão

- As ferramentas de escrita (`create_account`, `create_card`, `create_transaction`, `create_transfer`, `create_card_purchase`, `pay_statement`, `allocate_reservation`, `create_schedule`, `confirm_statement_import`, `review_imported_records`) **gravam imediatamente**.
- A confirmação acontece **na conversa**. As instruções do servidor e a descrição de cada ferramenta mandam o agente mostrar ao usuário o que será gravado (valores, datas, contas, parcelas) e só chamar a ferramenta depois da confirmação explícita. As ferramentas são anotadas como não somente-leitura, e clientes como o ChatGPT pedem confirmação antes dessas chamadas.
- As escritas usam os mesmos serviços da API REST: ledger balanceado, invariantes de cartão e deduplicação de importação. Ficam com origem `Mcp` e auditoria `mcp:<dono>`.
- Continuam proibidos: SQL, HTTP arbitrário, execução de comandos e exclusão de dados. A identidade continua vindo do JWT do Cloudflare Access (somente o dono).
- A fila de aprovações (`PendingAction`, `/api/v1/pending-actions`, tela "Aprovações") foi removida, junto com sua tabela.
- Importação de extratos (CSV e OFX) disponível pelo MCP: `preview_statement_import` → `confirm_statement_import` → `review_imported_records`.

## Consequências

- Um agente que ignore as instruções pode gravar sem perguntar. Mitigações: apenas o dono autentica; tudo é auditado; correções são feitas por estorno ou cancelamento; e a importação é idempotente.
- `Mcp:AllowWrites=false` desliga todas as ferramentas de escrita, deixando o MCP somente leitura.
