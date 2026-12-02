# ADR 0001 — Monólito modular com ledger interno e MCP por propostas

**Status:** aceito · **Data:** 2026-12-02

## Contexto

Uso pessoal, self-hosted, um proprietário. Precisão contábil (conciliação, estorno, auditoria) sem exigir conhecimento contábil na interface. A mesma fonte de verdade deve servir a SPA/PWA e agentes MCP.

## Decisão

- **Monólito modular** (ASP.NET Core 10): Domain (regras puras), Application (casos de uso sobre `IFinWellDb`, sem repository genérico), Infrastructure (EF Core/PostgreSQL, jobs, Pluggy) e Host (REST, MCP, SPA). Uma única base transacional. Sem broker, Redis ou CQRS: inbox e jobs ficam no PostgreSQL.
- **Ledger de partidas dobradas interno**: saldos são sempre derivados dos postings. Faturas, reservas e orçamento são derivados de registros rastreáveis, nunca de colunas de saldo editáveis.
- **Cartão como passivo**: a compra parcelada credita o passivo pelo total e debita a categoria; as parcelas são registros de alocação às faturas. O pagamento debita o passivo e credita o caixa.
- **Reservas fora do ledger**: reservar não move dinheiro do banco. Movimentações entre "baldes" garantem que cada real reservado seja contado uma única vez.
- **Projeção como função pura** (`ForecastEngine`) sobre eventos com identidade única. Faturas carregam suas parcelas, então parcelas nunca aparecem como eventos separados.
- **Idempotência transacional**: a chave é reservada na mesma transação da operação. Requisições concorrentes esperam no índice único e reenviam a resposta gravada.
- **MCP por propostas**: as ferramentas de escrita criam `PendingAction`. A aprovação só ocorre pela UI, com hash do payload, prazo e revalidação da posição financeira (caixa, caixa livre e dívida).

## Consequências

- Relatórios por competência e por caixa são calculados a partir das mesmas fontes, com rótulos distintos.
- Correções são sempre feitas por estorno; nenhum histórico financeiro é apagado.
- Integrações externas só produzem registros para revisão; nada é contabilizado sem aprovação.
