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

## Testes

```bash
dotnet test tests/FinWell.UnitTests
dotnet test tests/FinWell.IntegrationTests        # precisa do Docker (Testcontainers)
cd web && npm run lint && npm run typecheck && npm test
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
