# FinWell — Runbook de operação

## Topologia

Um contêiner (`app`) serve SPA, REST `/api/v1`, MCP `/mcp` e o webhook `/webhooks/pluggy`. Um contêiner `migrate` (mesma imagem, comando `migrate`) roda antes do app em cada deploy. O PostgreSQL usa database e role exclusivos. O Cloudflare Tunnel (`cloudflared`) publica o app sem porta pública na origem; o Cloudflare Access protege tudo, e só o webhook pode ter uma política própria de bypass.

```
Internet → Cloudflare Access → Tunnel → app:8080 ─┬─ PostgreSQL (rede interna)
                                                  └─ OTLP → Grafana (opcional)
```

## Primeira instalação (VPS)

1. Crie database e role dedicados no PostgreSQL existente:
   ```sql
   CREATE ROLE finwell LOGIN PASSWORD '...';
   CREATE DATABASE finwell OWNER finwell;
   REVOKE ALL ON DATABASE finwell FROM PUBLIC;
   ```
2. No Cloudflare Zero Trust:
   - Crie um **Tunnel** e copie o token.
   - Crie uma **Access Application** (self-hosted) para o hostname do FinWell, com política que permita só o seu e-mail. Copie o **AUD tag**.
   - Para o MCP, avalie o *Managed OAuth* do Access para clientes compatíveis (spec §6.2). Valide discovery, o challenge 401 e a autorização com o cliente real antes de declarar compatibilidade.
   - Se usar Pluggy: crie uma política de **Bypass apenas para `/webhooks/pluggy`**. Nunca libere `/api` ou `/mcp`.
3. Copie `deploy/.env.example` para `deploy/.env` e preencha (permissão `600`).
4. Ajuste `FINWELL_IMAGE` no `.env` para a imagem publicada pelo CI e rode:
   ```bash
   docker compose --env-file .env --profile prod run --rm migrate
   docker compose --env-file .env --profile prod up -d app cloudflared
   ./smoke.sh
   ```

## Deploy

```bash
deploy/deploy.sh <tag>      # backup → migrate → app → smoke test (rollback automático do app se o smoke falhar)
```

- Migrations devem ser compatíveis com a versão anterior (expand/contract). Se uma migration de risco precisar ser revertida, restaure o backup `pre-deploy-<tag>`.
- O CI (`.github/workflows/ci.yml`) testa, gera a imagem `ghcr.io/<owner>/finwell:sha-…` e, via `workflow_dispatch` com `deploy=true`, chama `deploy.sh` por SSH. Os secrets são `DEPLOY_SSH_KEY`, `DEPLOY_SSH_HOST`, `DEPLOY_SSH_USER` e `DEPLOY_SSH_KNOWN_HOSTS`. Use uma chave restrita (forced command).

## Backup e restore

- `deploy/backup.sh` gera um `pg_dump` em formato custom (snapshot consistente), cifra com `age` e envia via `rclone`, com retenção de `BACKUP_RETENTION_DAYS`.
- Agendamento sugerido (RPO 24 h): `0 3 * * * /home/<user>/finwell/deploy/backup.sh scheduled` no cron do host.
- **Teste de restore (mensal):** crie um database `finwell_restore_test` e rode `deploy/restore.sh <arquivo> <identidade-age> postgresql://…/finwell_restore_test`. Depois suba um app apontando para ele e rode `smoke.sh`. Confira contas, faturas e reservas (AC-16). Registre o tempo total para validar o RTO de 4 h.
- Exportação para o usuário: Configurações › Integrações e dados › Backup JSON (`finwell-export/v1`).

## Observabilidade

- Defina `OTEL_EXPORTER_OTLP_ENDPOINT` para enviar traces, métricas e logs (ASP.NET Core, Npgsql e jobs) ao coletor existente.
- Valores, descrições e nomes financeiros nunca viram labels ou atributos de telemetria. Erros de jobs registram só o tipo da exceção.
- Sinais para alertar:
  - 5xx em `/api` e `/mcp`
  - falha do `backup.sh` (código de saída diferente de zero)
  - `JobRuns` com `Succeeded = false`
  - fila `InboxMessages` não processada há mais de 15 minutos, ou com `DeadLetter = true`
  - healthcheck do contêiner

## Incidentes comuns

| Sintoma | Ação |
|---|---|
| 401 em tudo | Confira `Auth__TeamDomain` e `Auth__Audiences__0` (AUD da aplicação Access) e o relógio do servidor. |
| 403 "Cliente não identificado (CSRF)" | Requisições mutáveis precisam do header `X-FinWell-Client`; o SPA envia automaticamente. |
| 409 em operação financeira | Chave de idempotência reutilizada com outro conteúdo, ou estado alterado em paralelo: recarregue. |
| Proposta MCP "Desatualizada" | A posição financeira mudou desde a proposta; peça ao agente para propor de novo. |
| Webhook Pluggy 401 | Header `X-FinWell-Webhook-Secret` (ou `Pluggy__WebhookHeader`) não confere com `Pluggy__WebhookSecret`. |
| Mensagens presas na inbox | Veja `LastError`/`Attempts` em `InboxMessages`; mensagens com `DeadLetter` exigem reprocessamento manual (zere `DeadLetter`, `Attempts` e `LockedUntil`). |

## Itens que exigem validação externa (spec §11)

- Contrato Pluggy (endpoints, formato do webhook e autenticação customizada), custos e cobertura dos bancos. O adapter segue a API pública, mas não foi testado com credenciais reais.
- Compatibilidade entre o OAuth do Cloudflare Access e os clientes MCP efetivamente usados.
- Regras reais de fechamento e de limite por emissor (a fatura inicial pode ser corrigida manualmente).
- Feriados estaduais e municipais: cadastre-os em Configurações › Calendário.
