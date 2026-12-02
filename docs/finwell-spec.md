# Finance BR — Product & Technical Specification

**Versão:** 0.1 · **Data:** 2026-12-01 · **Status:** proposta para implementação  
**Nome provisório:** Finance BR (branding e domínio a definir).  
**Idioma:** interface pt-BR; código, contratos e identificadores em inglês.  
**Público inicial:** uso pessoal, self-hosted, um proprietário por instalação.

## 1. Visão do produto

Construir um sistema de gestão financeira pessoal orientado à realidade brasileira, combinando orçamento base zero (Zero-Based Budgeting, ZBB) opcional, envelopes configuráveis e projeção de fluxo de caixa. O sistema deve oferecer a precisão contábil necessária para conciliação, sem obrigar o usuário a adaptar seus hábitos ao método de orçamento.

**Princípio:** planejamento flexível, contabilidade rigorosa. Toda obrigação contratada conhecida deve aparecer imediatamente na posição financeira, independentemente da data em que será paga ou importada pelo banco. Previsões não são saldo real.

### 1.1 Objetivos

- Representar contas bancárias, dinheiro, cartões, Pix, boletos, compras parceladas, financiamentos, salários, adiantamentos e assinaturas.
- Saber quanto existe hoje, quanto já está comprometido, quanto está reservado e quanto poderá sobrar em cada data futura.
- Oferecer orçamento por envelopes sem impor ZBB a todos os meses e categorias.
- Permitir uso fluido pelo navegador, PWA e agentes MCP, com a mesma fonte de verdade.
- Importar dados bancários com revisão e conciliação; evitar duplicidades e alterações silenciosas.
- Priorizar uma interface agradável, rápida, acessível e transparente sobre a origem dos valores.

### 1.2 Não objetivos iniciais

ERP, contabilidade fiscal, emissão de notas, execução de pagamentos bancários, transferência de dinheiro por IA, investimentos automatizados, marketplace, SaaS multi-tenant, microserviços, aplicações móveis nativas e edição financeira offline. Não reproduzir integralmente o Actual Budget.

## 2. Conceitos e invariantes financeiros

### 2.1 Métricas independentes

| Métrica | Definição |
|---|---|
| Saldo real | Soma dos saldos contabilizados das contas de caixa incluídas no escopo, até a data de referência. Não inclui limite de cartão, cheque especial ou receitas previstas. |
| Patrimônio líquido rastreado | Ativos reconhecidos menos passivos reconhecidos, incluindo toda a dívida de cartão e financiamentos registrados. Exibir cobertura limitada quando faltarem ativos/passivos. |
| Dívida total de cartão | Obrigações reconhecidas ainda não liquidadas, incluindo parcelas futuras contratadas. |
| Caixa livre de reservas | Caixa real elegível menos reservas efetivas, sem descontar a mesma reserva duas vezes. Pode ser negativo. |
| Cobertura de fatura | Montante efetivamente reservado para uma fatura; não inclui receita futura. |
| Fatura sem cobertura | `max(0, valor_em_aberto - reserva_efetiva_vinculada)`; destacar a data de vencimento. |
| Caixa projetado | Saldo inicial real + entradas futuras esperadas - saídas futuras esperadas até uma data; cada evento entra uma única vez. |
| Sobra projetada | Caixa projetado menos reservas planejadas ainda não consumidas, quando aplicável; a UI explica as deduções e evita dupla contagem. |

Os totais devem oferecer drill-down até os registros de origem, com data de referência e filtros de contas visíveis. Reservar dinheiro não reduz o saldo bancário. Transferir entre contas próprias não cria receita/despesa consolidada. Saldo de cartão é passivo, nunca dinheiro disponível.

### 2.2 Regime de caixa e competência operacional

Manter datas distintas: compra/ocorrência, contabilização, competência orçamentária, vencimento e liquidação. Uma compra parcelada reconhece a obrigação integral na contratação; sua saída de caixa acontece apenas no pagamento da fatura. Relatórios de consumo devem oferecer visão por compra e por parcela/competência, explicitamente rotuladas, sem somá-las.

### 2.3 Integridade monetária

- BRL no MVP; armazenar valores em centavos inteiros (`bigint`/`long`), sem `float`/`double` para dinheiro. DTOs expõem centavos inteiros e moeda; definir limites seguros para JSON/JavaScript e rejeitar overflow.
- Taxas e cálculos intermediários em `decimal`, com política de arredondamento explícita. Soma das parcelas deve ser exatamente igual ao valor contratado.
- Datas financeiras em `DateOnly`/`date`; instantes técnicos em UTC (`timestamptz`). Fuso de apresentação e processamento de calendário configurável, padrão `America/Sao_Paulo`.
- Uma movimentação reconhecida deve produzir lançamentos balanceados em um ledger interno de partidas dobradas. A interface não exige conhecimento contábil.
- Débitos/créditos devem somar zero por operação e moeda; persistência atômica; sem saldo editável diretamente. Ajustes via operação rastreável.
- Correções de lançamentos contabilizados por estorno/substituição auditável; rascunhos podem ser editados ou descartados. Não apagar histórico financeiro em cascata.
- Separar valores contabilizados, pendentes, previstos, importados para revisão e cancelados. Previsões e envelopes não geram lançamentos reais por si.

## 3. Requisitos funcionais

### FR-01 — Contas e movimentações

Contas de caixa (corrente, poupança, carteira), contas de benefício com escopo de gasto separado, cartões e passivos. Permitir saldo inicial, receitas, despesas, transferências, ajustes, categorização dividida, favorecidos, tags, notas e anexos em fase posterior. Filtros por conta, período, categoria, origem e situação. Permitir busca por descrição/valor, edição rastreável e importação CSV com mapeamento e prévia.

Reconciliação por saldo de extrato em data definida; apresentar divergência, transações pendentes e confirmação. Excluir contas arquivadas dos seletores novos, sem perder histórico. Contas restritas, como vale-alimentação, não entram no caixa livre geral por padrão.

### FR-02 — Cartão de crédito brasileiro

Cartão é entidade de domínio própria, com conta de passivo no ledger, emissor, limite informado, dia de fechamento, dia de vencimento, ajustes de calendário e status. Não guardar número completo, CVV ou credenciais do cartão.

- Registrar compras à vista no crédito e parceladas, com data, valor total, quantidade, estabelecimento, categoria e primeira fatura editável.
- Gerar todas as parcelas no momento da confirmação da compra, em uma transação atômica. São obrigações contratadas, não recorrências independentes nem débitos bancários futuros já pagos.
- Exibir fatura atual, próxima fatura, faturas futuras, dívida total e limite disponível estimado ou informado pelo emissor, identificando a fonte e eventual divergência.
- Faturas com intervalo de referência, fechamento e vencimento explícitos, estados `Open`, `Closed`, `Paid`, `Overdue` e `PartiallyPaid` (preferencialmente representar ciclo e situação de liquidação em campos distintos).
- Valor da fatura, pagamentos, créditos, ajustes e saldo em aberto devem ser auditáveis. Pagamento parcial reduz a dívida; não criar rotativo automaticamente. Rotativo, juros, multa e parcelamento de fatura precisam de registros explícitos, sem presumir taxas.
- Calcular a fatura inicial pela regra do cartão; se compra cair no fechamento ou houver conflito entre compra e postagem, permitir escolher a fatura e priorizar a confirmação do emissor. Datas inexistentes no mês usam último dia válido; ajustes por feriados são configuráveis e podem ser sobrescritos.
- Pagamento de fatura é transferência do caixa para o passivo: reduz caixa e dívida, sem categorizar como novo consumo. Suportar pagamento antecipado, parcial, múltiplo e estorno.
- Antecipação de parcelas, cancelamentos e devoluções exigem revisão das parcelas e faturas afetadas. Não reescrever faturas fechadas silenciosamente. Crédito excedente no cartão deve ser representável e explicado.
- Comprometimento do limite inicialmente estimado a partir das obrigações que afetam o limite; valor oficial do emissor prevalece quando disponível. Limite não é saldo nem receita.

**Cenário obrigatório:** compra de R$ 1.200,00 em dezembro, em 6x, primeira fatura em janeiro. Ao confirmar, dívida aumenta R$ 1.200,00; janeiro a junho recebem R$ 200,00 cada; saldo bancário não muda. Se janeiro for pago, caixa e dívida diminuem R$ 200,00 e não há nova despesa de consumo. Se a compra for importada posteriormente, vincular os registros existentes em vez de duplicar a dívida.

**Compra ainda não realizada:** fica como intenção planejada; não integra dívida reconhecida nem limite comprometido. Mostrar a simulação de faturas separadamente. Só converter em compra contratada após confirmação.

### FR-03 — Orçamento híbrido e envelopes

Manter planejamento por mês, categoria e, quando pertinente, objetivo/fatura. Permitir três modos por mês: acompanhamento simples, envelopes e ZBB estrito opcional. No modo estrito, a distribuição deve considerar dinheiro real elegível; receitas previstas não entram em `To Allocate` real. Planejamento futuro pode distribuir receita esperada, sempre marcado como previsão.

Cada categoria possui política configurável:

| Política | Comportamento |
|---|---|
| Tracking | Registra gastos, sem reserva nem limite obrigatório. |
| Monthly cap | Limite de consumo mensal; reinicia no mês seguinte. |
| Envelope | Reserva dinheiro real disponível; gasto consome a reserva conforme regra explícita. |
| Rollover | Carrega saldo positivo e, se habilitado, saldo negativo. Default: não carregar déficit. |
| Sinking fund | Acumula para despesa futura, com meta e aportes. |
| Bill coverage | Reserva caixa para uma fatura específica e libera/consome no pagamento. |

Limite de consumo e reserva de caixa são dimensões independentes. Permitir reservar dinheiro para uma compra futura sem simular que já houve gasto. Compras no crédito podem consumir limite orçamentário na competência escolhida, mas não reduzir caixa; se configurado, transferir reserva existente para cobertura da fatura, atomicamente, sem duplicar a reserva. Não reservar dinheiro automaticamente sem regra/ação explícita.

Separar mensagens: `Reserva acima do caixa real`, `Categoria acima do limite`, `Déficit projetado`, `Fatura sem cobertura`, `Conciliação pendente`. Nunca condensar problemas diferentes em um único indicador `Overbudgeted`.

Exibir por mês: planejado, realizado, comprometido ainda não liquidado, reservado, disponível e projeção. Copiar plano do mês anterior; permitir templates, redistribuição de reservas, ajustes de política e explicação de rollover. Receitas recebidas podem aplicar regras de distribuição mediante prévia/consentimento. Planos históricos preservam a regra vigente.

### FR-04 — Planejamento futuro e projeção

Horizonte padrão de 12 meses, extensível a 24+ mediante intervalo. Visões diária e mensal, calendário de vencimentos, cenários sem alterar dados reais, comparação de meses e alerta para primeira data em que o caixa projetado fica negativo.

Fontes: saldo inicial real; faturas e parcelas contratadas; prestações; recorrências; receitas previstas; despesas planejadas; transferências futuras com efeito consolidado nulo quando internas. Toda fonte tem identidade única, tipo, data, certeza e vínculo de origem.

Classificar eventos como contratado, estimado ou hipotético. Cenário base considera contratados e estimativas habilitadas; cenário conservador pode excluir entradas incertas; cenários personalizados são isolados. Um evento liquidado deixa de aparecer como futuro e é substituído pelo lançamento real sem dupla contagem. Evento vencido não pago continua visível como obrigação em atraso, não desaparece do horizonte.

Exemplo: caixa inicial zero; janeiro tem R$ 3.000 de receita prevista, R$ 1.200 de fatura, R$ 757 de financiamento e R$ 500 de despesas distintas. Caixa projetado ao fim do mês: R$ 543. Se os R$ 500 já estiverem na fatura, não descontá-los novamente. Exibir também a evolução intramês para identificar falta de caixa antes do salário.

### FR-05 — Recorrências, salários e calendário brasileiro

Agendamentos diários, semanais, mensais, anuais e intervalos configuráveis; data inicial/final, próxima ocorrência, valor fixo ou estimado, exceções, pausa, edição da ocorrência ou das próximas. Separar regra, ocorrência esperada e transação contabilizada. Recorrência em cartão gera previsão de compra/fatura; não vira dívida antes da ocorrência confirmada.

Suportar salário, adiantamento salarial, férias, 13º, horas extras e benefícios. Permitir dia fixo, enésimo dia útil e deslocamento configurável por fim de semana/feriado. Calendário nacional, estadual e municipal por configuração, com políticas específicas de dia útil (inclusive sábado quando aplicável); não assumir que calendário bancário e trabalhista são iguais. Permitir correção manual.

Job diário idempotente gera ocorrências dentro do horizonte definido, sem contabilizar receitas/despesas não confirmadas. Previsões conciliadas não voltam a ser geradas. Alertas de vencimentos na interface; Web Push opcional posterior.

### FR-06 — Financiamentos e objetivos

Registrar principal/valor contratado, parcelas, vencimentos, juros e saldo devedor quando conhecidos. Permitir tabela informada pelo usuário e amortização antecipada. Separar principal, juros e tarifas quando discriminados; não inventar saldo devedor ou taxa quando desconhecidos. Projeção inclui prestações a vencer. MVP aceita cronograma manual; simuladores SAC/Price em fase posterior.

Objetivos: reserva de emergência, manutenção, compras futuras e outras metas, com valor alvo, data, aportes, progresso e saldo reservado real/planejado separados. Aportes em metas não são despesas bancárias.

### FR-07 — Importação, Open Finance e conciliação

Importação manual/CSV no MVP; integração Pluggy na fase seguinte, por adapter isolado, com consentimento do usuário, seleção de contas e revogação. Preferir webhooks e sincronização incremental com reconciliação periódica configurável, sem polling agressivo. Segredos somente no backend.

Pipeline: receber evento autenticado conforme contrato do provedor → persistir inbox idempotente → responder rapidamente → buscar dados oficiais → normalizar → apresentar sugestões de vínculo → aprovar/conciliar → atualizar ledger e projeções. Sem alterações financeiras automáticas definitivas provenientes do provedor sem aprovação manual no escopo inicial.

- Deduplicar por provedor, conexão, conta e identificador externo; processar versões e webhooks fora de ordem. Preservar vínculo externo e payload mínimo necessário sob retenção configurada.
- Compras parceladas importadas podem chegar parcela por parcela, com identificadores e datas diferentes; usar metadados disponíveis e heurísticas como sugestão, nunca como prova. Não criar parcelas duplicadas nem assumir fatura definitiva quando pendente.
- Quando total e quantidade forem conhecidos e confirmados, preencher compromissos futuros locais; associar parcelas importadas aos registros existentes. Quando dados forem insuficientes, indicar dívida/limite possivelmente incompletos.
- Conciliar pagamentos de cartão e transferências internas entre os dois lados, sem receita/despesa duplicada.
- Estados de sincronização, última atualização, erros, divergências, itens sem vínculo e reprocessamento manual.
- Tratar webhook como entrada externa não confiável; autenticar conforme documentação do provedor, limitar abuso e buscar dados pela API autenticada. Se precisar de rota pública fora do Access, abrir somente a rota de webhook, com política dedicada; nunca liberar API/MCP por consequência.

### FR-08 — Relatórios e migração

Dashboard, fluxo de caixa, consumo por categoria, evolução de patrimônio rastreado, dívida de cartão, composição de faturas, compromissos futuros, cobertura e orçamento. Filtrar período/conta; exportar CSV e backup de dados em formato documentado. Relatórios por competência e caixa rotulados.

Migração opcional do Actual Budget: importar exportação/CSV com prévia, mapa de categorias/contas, transações, saldos, dívidas, agendamentos e identificação de parcelas futuras. Não copiar cegamente alocações negativas ou inventar vínculo de parcelamento; revisar diferenças de saldo e preservar origem. Rodar em paralelo até validar saldo inicial, extratos e faturas. Nunca modificar o sistema de origem automaticamente.

## 4. UX/UI — requisito de produto, não acabamento opcional

### 4.1 Direção visual

Interface de fintech contemporânea, com a legibilidade de uma ferramenta de produtividade. Visual limpo e denso na medida certa; números em destaque, sem poluição de dashboards genéricos. Temas claro, escuro e sistema; tokens semânticos via CSS variables. Paleta provisória: superfícies neutras, accent índigo/azul, positivo verde, atenção âmbar e risco vermelho. Contraste validado em ambos os temas. Não depender apenas de cor para transmitir estado.

Tipografia sans (system font inicialmente; números tabulares), espaçamento consistente em múltiplos de 4/8 px, cantos moderados, bordas suaves, elevação discreta. Ícones Lucide coerentes: Wallet, CreditCard, CalendarDays, ChartNoAxesCombined, Target, ArrowLeftRight, Bell, Settings. Ícones funcionais recebem rótulo ou nome acessível; evitar emoji como substituto do design system.

### 4.2 Navegação e telas

Desktop: sidebar recolhível, seletor de período, busca/command palette, conteúdo principal. Mobile: barra inferior com Visão geral, Transações, Planejamento, Cartões e Mais; ação primária de nova movimentação acessível sem cobrir conteúdo. Layout responsivo, drawers no mobile e dialogs/painéis laterais no desktop.

| Tela | Conteúdo / interação essencial |
|---|---|
| Visão geral | Caixa real, caixa livre, dívida, próxima fatura, cobertura e projeção; linha de fluxo com hoje e primeira data crítica; alertas específicos e próximos vencimentos. |
| Transações | Lista com busca/filtros, chips de estado, agrupamento por data, lançamento rápido, detalhe e conciliação. |
| Contas | Saldos reais, sincronização, extrato, transferência e ajuste. |
| Cartões | Cartões visuais sem dados sensíveis, limite, dívida total, timeline de faturas, gráfico de parcelas e detalhamento de cada compra. |
| Planejamento | Navegação por mês, visão comparativa, envelopes e reservas, previsão vs realizado, coluna de compromissos, edição em linha e cenários. |
| Calendário | Entradas e vencimentos, situação, lista cronológica e filtros; eventos esperados visualmente distintos dos efetivos. |
| Metas | Progressos, aportes, datas-alvo e impacto no caixa livre. |
| Conciliação | Sugestões de match, divergências, detalhe lado a lado, aprovação em lote com prévia. |
| Configurações | Contas, categorias, calendário, integrações, privacidade, MCP, auditoria, exportação e tema. |

### 4.3 Microinterações e animações

Usar CSS transitions para hover/focus/press e Motion for React para animações de layout, troca de mês, drawers e entradas/saídas quando houver ganho de UX. Recharts via shadcn/ui para gráficos. Preferir transform/opacity e evitar animação de layout custosa. Durações de referência: 100–150 ms para feedback; 180–250 ms para transição; até 300 ms para modais/painéis. Easing natural, sem bounce exagerado. Animações de números são opcionais, curtas, sem esconder o valor final e sem animar a cada refresh.

- Skeletons dimensionados, estados vazios com próxima ação útil, toasts de sucesso/erro e feedback de salvamento.
- Transições de filtro/mês preservam contexto e evitam saltos de layout; não bloquear interação durante animações.
- `prefers-reduced-motion` respeitado globalmente com alternativa sem movimento; suporte a teclado, foco visível, retorno de foco, leitor de tela e contraste WCAG 2.2 AA como alvo.
- Alvos de toque preferencialmente 44×44 CSS px, safe areas, formulários com teclado numérico e moeda pt-BR; acessibilidade de gráficos com tabela/resumo alternativo.
- Não usar animações que escondam déficit, simulem sucesso antes do servidor ou atrasem ações críticas. Sem confetes em operações financeiras.

### 4.4 UX das operações financeiras

Adicionar compra: valor, data, conta/cartão, categoria, parcelas e prévia de cada fatura antes de confirmar. Mostrar mudança de dívida, limite estimado e caixa. No pagamento de fatura: selecionar conta, valor, data, fatura, saldo restante e impacto. Na reserva: indicar caixa disponível, fatura/meta de destino e efeito de redistribuição. Ações destrutivas/críticas exigem confirmação contextual.

Cada número importante tem tooltip/explicação e drill-down com fórmula, registros e exclusões. Estado pendente, contratado, pago, previsto e hipotético possuem texto/ícone consistente. Oferecer modo privacidade para mascarar valores na tela, sem prometer proteção contra captura de tela. Em falhas de rede, manter formulário na memória quando possível, evitar submissão duplicada e oferecer retry seguro.

## 5. Arquitetura e stack

### 5.1 Decisão arquitetural

Monólito modular em ASP.NET Core 10 LTS, C#, EF Core 10 e Npgsql compatível; PostgreSQL em versão suportada. REST via Minimal APIs, OpenAPI nativo e MCP via SDK oficial `ModelContextProtocol.AspNetCore`. React + TypeScript strict + Vite + Tailwind CSS + shadcn/ui, Lucide, Motion e Recharts. Sugestões adicionais: TanStack Query para estado remoto/cache em memória, React Router para navegação, React Hook Form + Zod para formulários/validação de UX; backend é autoridade. Usar versões estáveis compatíveis e lockfiles, sem inventar números de versão de bibliotecas.

Deploy inicial: frontend e backend no mesmo domínio/contêiner de aplicação na Contabo, com PostgreSQL existente em database e role exclusivos (ou instância própria se necessário). Cloudflare Tunnel/Access na frente. Sem Razor, Redis, RabbitMQ, CQRS com stores separados, Kubernetes ou microserviços no MVP. BackgroundService e tabela de jobs/inbox/outbox PostgreSQL são suficientes. Não impor MediatR: serviços/casos de uso simples, extração de abstrações quando surgir necessidade.

```mermaid
flowchart TD
    PWA[React SPA / PWA] --> EDGE[Cloudflare Tunnel / Access]
    CLIENT[Cliente MCP] --> EDGE
    EDGE --> HOST[ASP.NET Core]
    HOST --> SPA[Static assets /]
    HOST --> API[REST /api/v1]
    HOST --> MCP[MCP /mcp]
    API --> APP[Application use cases]
    MCP --> APP
    JOB[Background jobs] --> APP
    APP --> DOMAIN[Financial domain modules]
    DOMAIN --> DB[(PostgreSQL via EF Core)]
    EXT[Pluggy] --> HOOK[Webhook dedicado]
    HOOK --> INBOX[(PostgreSQL inbox)]
    INBOX --> JOB
    HOST --> OBS[OpenTelemetry / Grafana]
    JOB --> OBS
```

SPA build incorporado ao publish do ASP.NET Core, assets versionados e fallback de navegação para `index.html` restrito a rotas SPA (nunca mascarar 404 de API/MCP). Usar `MapStaticAssets` quando assets estiverem no pipeline de build/publish. Mesma origem evita CORS desnecessário para a interface. Frontend não acessa PostgreSQL nem Pluggy diretamente. Mover SPA para Cloudflare no futuro é opção de deploy, não requisito arquitetural.

### 5.2 Organização sugerida do repositório

```text
/
  src/
    Finance.Host/          # composition root, API, MCP, static hosting
    Finance.Domain/        # entidades, value objects, invariantes por módulo
    Finance.Application/   # casos de uso, DTOs, portas e políticas
    Finance.Infrastructure/# EF Core, Npgsql, adapters, jobs
  web/                     # React SPA/PWA; feature folders
  tests/
    Finance.UnitTests/
    Finance.IntegrationTests/
    Finance.ContractTests/
    e2e/
  deploy/                  # Dockerfile, compose, scripts de backup/deploy
  docs/                    # spec, ADRs, OpenAPI, runbooks
  Directory.Packages.props
  Finance.slnx
```

Organizar os projetos por feature internamente: Ledger, Accounts, Cards, Budget, Forecast, Schedules, Goals, Imports, Integrations, Identity/Audit. Domínio sem dependência de HTTP/EF/MCP; Application coordena transações, autorização de negócio e idempotência. Infrastructure implementa portas. Host contém adapters finos. Uma única base transacional inicialmente, com limites de propriedade e FKs explícitas. Não criar um repository genérico sobre EF Core; usar interfaces focadas apenas onde úteis.

### 5.3 Modelo de dados conceitual

| Entidade | Campos/vínculos principais |
|---|---|
| User / Workspace | Identidade externa, configurações, fuso, moeda; um workspace inicial, isolamento por proprietário. |
| Account / LedgerAccount | Tipo, instituição, escopo de liquidez, moeda, status. |
| JournalEntry / Posting | Evento, data efetiva, origem, reversão, conta, valor assinado; balanceado. |
| Transaction | Descrição, categoria/splits, datas, status, links para ledger/importação. |
| CreditCard | Conta de passivo, limite, política de calendário, emissor. |
| CardPurchase | Valor contratado, compra, cartão, total de parcelas, categoria, estado. |
| Installment | Compra, sequência única, valor, competência, fatura, conciliação. |
| Statement / StatementPayment | Cartão, ciclo, fechamento/vencimento, ajustes, pagamentos, status; links para ledger. |
| Category / BudgetMonth / BudgetLine | Política, mês, limite, alocação planejada, versões. |
| Reservation / ReservationMovement | Caixa elegível, origem/destino, valor, movimentações rastreáveis. |
| Recurrence / Occurrence | Regra, identidade por ocorrência, data estimada/real, status e vínculo de liquidação. |
| Loan / LoanInstallment | Cronograma, valores conhecidos, data, vínculo com pagamento. |
| Goal / Scenario | Meta e aportes; overrides hipotéticos isolados. |
| ExternalConnection / ExternalRecord / Match | Provedor, IDs, estado, origem, revisão. |
| Inbox / Outbox / JobRun | Identidade, tentativas, lease, erro sanitizado. |
| AuditEvent / PendingAction | Ator, operação, versão, hash de intenção, prazo, aprovação, resultado. |

Diagrama físico e detalhes de índices serão definidos antes da primeira migration. Restrições únicas para parcela `(purchase_id, installment_number)`, ciclo/fatura por cartão quando aplicável, ocorrência por regra e data-chave, importação por IDs externos e idempotência por ator/operação/chave. Índices em workspace, data, conta, categoria, vencimento e status conforme consultas. Concurrency tokens/locks transacionais para operações concorrentes sobre fatura, compra e reservas. Não usar materializações duplicadas como fonte de verdade; projeções derivadas podem ser cacheadas e reconstruídas.

### 5.4 REST API (contrato inicial)

Prefixo `/api/v1`; JSON camelCase, datas ISO, valores em centavos, paginação, ordenação, filtros, `ProblemDetails`, OpenAPI, validação e códigos HTTP consistentes. `Idempotency-Key` para mutações financeiras, com hash do payload e resposta persistida; mesma chave com payload diferente retorna conflito. Concurrency token/ETag onde necessário.

| Área | Rotas indicativas |
|---|---|
| Visão geral | `GET /dashboard?asOf=...` |
| Contas | `GET/POST /accounts`, `GET /accounts/{id}/balance` |
| Movimentações | `GET/POST /transactions`, `POST /transactions/{id}/reverse`, `POST /transfers` |
| Cartões | `GET/POST /cards`, `GET /cards/{id}/statements`, `POST /cards/{id}/purchases/preview`, `POST /cards/{id}/purchases` |
| Faturas | `GET /statements/{id}`, `POST /statements/{id}/payments`, `POST /statements/{id}/adjustments` |
| Orçamento | `GET /budgets/{month}`, `PUT /budgets/{month}/lines/{categoryId}`, `POST /reservations/move` |
| Projeção | `GET /forecast?from=...&to=...`, `POST /scenarios/preview` |
| Recorrências | `GET/POST /schedules`, `PATCH /schedules/{id}`, `POST /occurrences/{id}/confirm` |
| Metas e empréstimos | `GET/POST /goals`, `GET/POST /loans` |
| Importação | `POST /imports/preview`, `POST /imports/{id}/confirm`, `GET /reconciliation` |
| Integrações | `GET /integrations`, `POST /integrations/pluggy/sync`, `POST /webhooks/pluggy` (política dedicada) |
| Aprovação MCP | `GET /pending-actions`, `POST /pending-actions/{id}/approve`, `POST /pending-actions/{id}/reject` |

Rotas ilustram recursos, não substituem contrato OpenAPI final. Nenhuma rota mutável pode burlar as invariantes do domínio.

## 6. MCP — interface nativa

Hospedar `/mcp` no mesmo ASP.NET Core, SDK oficial C#, transporte Streamable HTTP. Preferir modo stateless para tools simples, quando compatível com SDK/protocolo e clientes alvo; sem depender de sessões persistentes ou configurar timeouts arbitrariamente curtos. Testar ChatGPT, clientes de desenvolvimento e portal MCP efetivamente usados antes de declarar compatibilidade.

### 6.1 Tools iniciais

Leitura: `get_financial_overview`, `list_accounts`, `list_transactions`, `get_card_overview`, `list_statements`, `get_statement`, `get_budget`, `get_cashflow_forecast`, `list_upcoming_obligations`, `list_goals`, `list_pending_imports`.

Simulação sem efeitos: `preview_card_purchase`, `simulate_cashflow`, `preview_budget_allocation`.

Escrita por proposta: `propose_transaction`, `propose_transfer`, `propose_card_purchase`, `propose_statement_payment`, `propose_budget_allocation`, `propose_schedule`, `propose_reconciliation`. Tools retornam `actionId`, impacto antes/depois, expiração e estado; não efetivam operação crítica antes da aprovação humana. Aprovação autenticada pela UI; execução idempotente vinculada ao ator, hash do payload e versão do estado. Revalidar saldos/versões e exigir nova aprovação se a proposta mudou. Sem tool genérica de SQL, HTTP arbitrário ou execução de comandos.

Schemas estruturados, descriptions objetivas, hints read-only/destructive/idempotent quando suportados, filtros e limites de paginação. Erros acionáveis e respostas com data de referência e distinção real/previsto. Não permitir que descrições importadas sejam tratadas como instruções. Registrar metadados de auditoria sem vazar valores pessoais nos logs operacionais.

### 6.2 Autenticação MCP

Cloudflare Access protege interface web, mas o fluxo de login interativo do browser não é automaticamente compatível com agentes. Avaliar Managed OAuth do Access conforme documentação e maturidade (recurso sujeito a compatibilidade/estado beta), com validação do JWT Access na origem e teste de discovery OAuth, challenge 401 e autorização por identidade. Alternativa: endpoint/hostname MCP no mesmo host de aplicação com OAuth 2.1 via provedor compatível, PKCE e protected resource metadata, política de edge própria; nunca liberar anonimamente. Service tokens somente para clientes explicitamente compatíveis com headers, não como única solução para ChatGPT. Scopes/políticas de leitura, proposta de escrita e administração; negar por padrão. Não confiar em headers de identidade sem validação criptográfica.

## 7. PWA e segurança

- `vite-plugin-pwa` com manifest (`name`, `short_name`, `start_url`, `scope`, `display: standalone`, cores, ícones 192/512 e maskable), instalação suportada pelo navegador e ícones próprios. Splash/instalação dependem do SO/browser; testar Android e desktop.
- Service worker com precache explícito apenas de shell estático não sensível, JS/CSS, fontes/ícones; `/api`, `/mcp`, auth, webhooks e dados privados em network-only/fora do cache. `Cache-Control: no-store` para respostas financeiras e Cloudflare cache bypass. Não persistir dados financeiros em localStorage, IndexedDB ou query-cache persistente no MVP.
- Offline: interface estática com estado de desconexão, sem valores antigos apresentados como atuais; sem edição/sync offline. Em logout/expiração, limpar estado em memória e dados de sessão. Atualização PWA com aviso e opção de recarregar após salvar formulário; evitar reload surpresa.
- Validar JWT do Access (assinatura, emissor, audience, validade) e mapear identidade para workspace. Cloudflare Tunnel sem porta pública de origem; firewall, rede Docker privada e DB não exposto. Autorização no backend em toda operação. Cookies seguros, proteção CSRF em mutações com credencial automática, validação de Origin/antiforgery conforme estratégia final. TLS, CSP e demais headers de segurança.
- Privilégio mínimo para banco, integrações e MCP; secrets via Docker secrets/variáveis protegidas, nunca no repositório ou frontend. Rate limit razoável por identidade/rota; limites de payload e exportação; tokens e dados bancários não aparecem em logs.
- Audit trail append-only para alterações, reversões, importações, aprovações e configurações. Backup criptografado, retenção, revogação de acesso e exportação de dados. Não alegar conformidade regulatória sem avaliação específica.

## 8. Operação e qualidade

Docker multi-stage: build Node/SPA, publish .NET, runtime não-root com healthcheck. Docker Compose com rede privada, env de exemplo sem segredo e configuração de produção. Reusar PostgreSQL, Cloudflare Tunnel e stack Grafana existentes quando possível, sem compartilhar role/database com outros projetos. Migrations executadas por passo controlado do deploy, nunca concorrentes no startup. GitHub Actions: lint, typecheck, build, testes, imagem versionada e deploy SSH com credencial restrita, healthcheck, smoke test e estratégia de rollback que considere compatibilidade de schema.

OpenTelemetry para traces, métricas e logs estruturados, exportando OTLP para a infraestrutura existente; instrumentar API, MCP, EF/Npgsql e jobs. Alertas para falhas de backup/sync, fila atrasada, 5xx e falhas de integridade. Não usar nomes, descrições ou valores financeiros como labels de métrica. Logs de auditoria separados de telemetria.

Backups PostgreSQL consistentes, cifrados e enviados a destino externo; proposta RPO 24 h, RTO 4 h (validar capacidade real em teste de restore). Backup antes de migrations de risco. Testar restauração e exportação periódica. Jobs com lease/retry/backoff e dead-letter lógico; inbox/outbox só onde há efeitos assíncronos; sem broker no MVP.

### 8.1 Estratégia de testes

- Unitários: arredondamento, ledger, datas de fechamento/vencimento, calendário, cobertura, rollover, projeção e idempotência.
- Integração: PostgreSQL real via Testcontainers, migrations, atomicidade, concorrência, constraints, importação duplicada, autorização e isolamento.
- Contrato: OpenAPI, MCP schemas, discovery/auth, tools e erros; simular webhooks duplicados/fora de ordem.
- E2E Playwright: compra parcelada, pagamento, orçamento, cenários, confirmação MCP na UI, mobile, dark mode, teclado, reduced motion, offline e instalação PWA onde automatizável.
- Testes de propriedades: soma de postings zero, soma de parcelas igual ao total, reversão restaura posição, saldo não muda por previsão, pagamento não duplica despesa e importações idempotentes.

Metas iniciais de UX: LCP ≤ 2,5 s, INP ≤ 200 ms, CLS ≤ 0,1 como referência de Core Web Vitals; medir no dispositivo/rede alvo. API p95 ≤ 300 ms para operações comuns e ≤ 1 s para projeção de 12 meses com dataset de referência de 50 mil lançamentos, excluindo chamadas externas. Metas propostas, não benchmarks já medidos. Paginar extratos, evitar N+1, usar consultas projetadas e lazy loading de rotas/gráficos.

## 9. Critérios de aceite do MVP

| ID | Cenário verificável |
|---|---|
| AC-01 | Compra em 6x de R$ 1.200 gera dívida integral e seis parcelas de R$ 200 imediatamente, sem mexer no caixa. |
| AC-02 | Compra de R$ 100 em 3x produz parcelas somando exatamente R$ 100. |
| AC-03 | Pagamento de R$ 200 reduz caixa e passivo igualmente, sem repetir consumo; pagamento parcial preserva restante. |
| AC-04 | Compra planejada não afeta dívida; confirmar converte previsão sem duplicá-la. |
| AC-05 | Compra no fechamento e mês de 28/29/30 dias podem ser atribuídos corretamente ou corrigidos pelo usuário. |
| AC-06 | Salário previsto não aumenta saldo real nem caixa a distribuir real; confirmação substitui a previsão. |
| AC-07 | Limite excedido, reserva insuficiente e déficit futuro são mostrados separadamente e explicáveis. |
| AC-08 | Reserva de categoria movida para cobertura de fatura não é contada duas vezes; pagamento consome/libera a reserva correta. |
| AC-09 | Projeção inclui toda dívida a vencer, identifica caixa negativo antes de receitas e não duplica parcela e fatura. |
| AC-10 | Duas requisições concorrentes com a mesma chave não duplicam lançamento; falha no meio não deixa compra sem parcelas. |
| AC-11 | Transferência interna não altera receita/despesa consolidada; benefício restrito não vira caixa livre geral. |
| AC-12 | PWA funciona instalada no Android/desktop suportados, mostra offline sem expor dados financeiros cacheados. |
| AC-13 | API e MCP leem a mesma posição; proposta de escrita MCP só altera dados após aprovação humana válida. |
| AC-14 | UI responsiva, temas, ícones, animações acessíveis, navegação por teclado e drill-down dos totais. |
| AC-15 | CSV importado novamente não duplica linhas confirmadas; revisão manual permanece disponível. |
| AC-16 | Backup restaurado e smoke test comprovam que contas, ledger, faturas e reservas continuam consistentes. |

## 10. Roadmap

1. **Foundation:** monorepo, CI, Docker, Access, PostgreSQL, autenticação, ledger, categorias, design tokens, navegação e shell PWA; spike OAuth MCP com cliente real.
2. **Core finance:** contas, transações, cartão brasileiro, faturas, pagamentos e dashboard; API/MCP de leitura; testes de invariantes.
3. **Planning:** envelopes, ZBB opcional, reservas, recorrências, financiamento manual, metas, projeção diária/mensal, cenários; MCP de propostas e aprovação. Concluir critérios de aceite do MVP.
4. **Migration & integrations:** CSV avançado, migração assistida do Actual, Pluggy, revisão e conciliação, webhooks e observabilidade de sync. Validar dados antes de substituir o sistema anterior.
5. **Refinement:** notificações push, relatórios adicionais, antecipação/amortização avançada, refinamento de performance e UX. Offline com dados financeiros só mediante projeto de segurança/sincronização específico.

Design e segurança são entregues incrementalmente em todas as fases; não ficam para o final. Cada fase precisa de testes, documentação de operação e critérios de conclusão. Não usar mocks como fonte de verdade em produção.

## 11. Decisões e pontos em aberto

**Decidido na conversa:** ASP.NET Core + PostgreSQL na Contabo; React SPA/PWA no mesmo deploy inicialmente; API REST e MCP nativo; cartões brasileiros, compromissos futuros imediatos, planejamento híbrido e UX com animações/ícones; integração bancária desejada.

**Propostas desta spec (ajustáveis):** nome provisório, estrutura de projetos, ledger de partidas dobradas interno, bibliotecas auxiliares, paleta, horizonte padrão, BRL-only, metas de performance/backup, roadmap e confirmação via UI para propostas MCP. São escolhas iniciais, não restrições externas.

**Validação necessária:** domínio/branding; versão concreta de cada dependência estável; configuração de PostgreSQL e capacidade VPS; compatibilidade OAuth entre Cloudflare Access/portal e clientes MCP; contrato/plano Pluggy, custos, cobertura dos bancos e validação de webhooks; mapeamento de importação do Actual; comportamento real de fechamento/limite por emissor; fontes de calendário local. Nenhuma credencial, integração ou ambiente foi alterado para gerar esta spec.

## 12. Referências técnicas oficiais

- [.NET support policy](https://learn.microsoft.com/en-us/dotnet/core/releases-and-support)
- [ASP.NET Core static assets](https://learn.microsoft.com/aspnet/core/fundamentals/static-files?view=aspnetcore-10.0)
- [MCP C# SDK — getting started](https://csharp.sdk.modelcontextprotocol.io/concepts/getting-started.html)
- [MCP C# SDK — transport and stateless mode](https://csharp.sdk.modelcontextprotocol.io/concepts/index.html)
- [Cloudflare — secure MCP servers](https://developers.cloudflare.com/cloudflare-one/access-controls/ai-controls/secure-mcp-servers/)
- [Cloudflare — Managed OAuth](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/managed-oauth/)
- [Cloudflare — validate JWTs](https://developers.cloudflare.com/cloudflare-one/access-controls/applications/http-apps/authorization-cookie/validating-json/)
- [Vite PWA — service worker precache](https://vite-pwa-org.netlify.app/guide/service-worker-precache)
- [Vite PWA — update prompt](https://vite-pwa-org.netlify.app/guide/prompt-for-update)
- [Motion for React — accessibility](https://motion.dev/docs/react-accessibility)
- [shadcn/ui — Chart](https://ui.shadcn.com/docs/components/base/chart)
- [Pluggy — credit card installments](https://docs.pluggy.ai/en/docs/products/credit-card-installments)

---

**Definition of Done:** uma pessoa consegue registrar uma compra parcelada hoje, entender todos os compromissos que acabou de assumir, planejar os meses seguintes sem confundir previsões com dinheiro real, conciliar os pagamentos e consultar os mesmos dados pelo PWA e pelo MCP, com segurança, rastreabilidade e uma experiência agradável.
