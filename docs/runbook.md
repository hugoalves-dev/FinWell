# FinWell — Runbook de operação

## Topologia (VPS)

O app roda em `/docker/finwell` (`compose.yaml` + `.env`, dono `deploy`) e é publicado só em `127.0.0.1:18190`. O `cloudflared` roda como serviço systemd no host e encaminha `https://finwell.hugojava.dev` para essa porta, protegido pelo Cloudflare Access. Não há proxy reverso. O PostgreSQL é o container compartilhado `postgres`; o FinWell usa database e role exclusivos (`finwell`) pela rede Docker interna `finwell_net`.

```
Internet → Cloudflare Access → Tunnel (cloudflared/systemd) → 127.0.0.1:18190 → finwell-app
                                                                                    │ finwell_net
                                                                                    └→ postgres:5432
```

## Primeira instalação (já feita em 2026-12-02)

1. Rede e banco (usuário `deploy`):
   - `docker network create finwell_net`
   - `docker network connect finwell_net postgres`
   - role e database `finwell` com senha aleatória
2. Com sudo:
   - `install -d -o deploy -g deploy /docker/finwell`
   - acrescentar `finwell_net` (external) ao `/docker/postgres/compose.override.yaml`, para a conexão sobreviver à recriação do container
3. `.env` em `/docker/finwell/.env` (modelo: `deploy/.env.example`, `chmod 600`).
4. O CI copia `compose.yaml` e os scripts e roda `deploy.sh` a cada push no `master`.

## Deploy

Automático: push no `master`, depois testes, imagem `ghcr.io/hugoalves-dev/finwell:{latest,sha-…}` e o job `deploy-vps`. O job copia `deploy/compose.yaml` e os scripts para `/docker/finwell` e executa `deploy.sh`: pull → `migrate` (one-shot) → `up -d --no-deps app` → smoke test. O postgres compartilhado nunca é recriado.

Secrets do repositório: `SSH_KEY`, `SSH_PORT`, `VPS_IP`, `VPS_USER` e `SSH_KNOWN_HOSTS`. O login no GHCR usa o `GITHUB_TOKEN` do workflow, passado por stdin, com logout ao fim.

Rollback manual: `cd /docker/finwell && FINWELL_IMAGE=ghcr.io/hugoalves-dev/finwell:sha-<anterior> ./deploy.sh`. As migrations devem ser compatíveis com a versão anterior (expand/contract).

Depois de configurar o Cloudflare Access, edite no `.env` `CF_ACCESS_TEAM_DOMAIN`, `CF_ACCESS_AUD` e `OWNER_EMAIL` e rode `docker compose up -d --no-deps app`.

## Backup e restore

- `deploy/backup.sh` (em `/docker/finwell`) gera um `pg_dump` em formato custom (snapshot consistente), cifra com `age` e envia via `rclone`, com retenção de `BACKUP_RETENTION_DAYS`.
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
