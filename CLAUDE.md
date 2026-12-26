# Controle-Gastos-Notion — mapa do projeto (leia ISTO primeiro)

SaaS de finanças pessoais (valores em **centavos**, datas ISO `YYYY-MM-DD`, UI em pt-BR).
Backend ASP.NET Core minimal API + Dapper/Npgsql (Postgres `Notion_Financeiro`) · Frontend Angular 22 + Tailwind 4 + spartan/ui · Vitest.

Repositório: `https://github.com/Caio-Mizohata/Controle-Gastos-Notion` (branch `main`).

## Como economizar tokens (regras para agentes)

1. Use as tabelas abaixo para ir direto ao arquivo. **Não** liste/leia diretórios inteiros. Antes de mexer no backend leia `backend/CLAUDE.md` (**o banco tem dados reais**); no frontend, `frontend/CLAUDE.md`.
2. Nunca leia: `node_modules/`, `.nx/`, `bin/`, `obj/`, `Library/`, `backend/Library/`, `package-lock.json`, `frontend/libs/ui/**` (componentes spartan gerados; use só o `index.ts` para ver exports), `frontend/dist/`, `frontend/.angular/`, `.agents/skills/**` e `.claude/skills/**` (só abra o `SKILL.md` da skill relevante, e a `references/*.md` exata).
3. Use `grep -n` / ranges de linhas (`offset`/`limit`) em arquivos maiores (`NotionOutboxRepository.cs` ~1000 linhas, `NotionPageParser.cs` ~470, `NotionOutboxProcessor.cs` ~460, `CategoriesRepository.cs` ~440, `NotionOutboxService.cs` ~420, `NotionPagePayloadBuilder.cs` ~360, `TransactionsRepository.cs` ~340, `NotionApiClient.cs` e `NotionEndpoints.cs` ~280, `DashboardRepository.cs` ~200).
4. Mudou rota, endpoint, store ou componente compartilhado? **Atualize este mapa.**

## Comandos

| O quê | Comando |
|---|---|
| Frontend dev (proxy `/api` → `localhost:5130`) | `cd frontend && npm start` |
| Frontend desktop dev / build / dist (Electron) | `cd frontend && npm run desktop:dev` / `desktop:build` / `desktop:dist` |
| Frontend testes / build | `cd frontend && npm test` / `npm run build` · sessão do Electron: `npm run test:electron` |
| Backend run | `cd backend/src/ControleGastos.Api && dotnet run` (porta 5130) |
| Backend testes | `cd backend && dotnet test` |
| Config backend | copiar `backend/.env.example` → `backend/.env` (`DB_HOST/PORT/NAME/USER/PASSWORD` ou `ConnectionStrings__NotionFinanceiro`). Nunca commitar `.env` |

`package.json`/`tsconfig.json` na raiz e `backend/src/server.ts` (deletado) são resquício do protótipo Node/Notion; ignore.

## Backend — `backend/src/ControleGastos.Api/`

Padrão por feature: `Features/<X>/` separa `<X>Contracts.cs` (records), `<X>Repository.cs` (interface + SQL Dapper) e `<X>Endpoints.cs` (rotas); `Transactions` tem também `TransactionRequestValidator.cs`, `Categories` tem `CategoryResolver.cs` e `Notion` separa `NotionApiClient.cs`, `NotionDatabaseReader.cs`, `NotionPageParser.cs`, `NotionSyncService.cs` (pull) e a fila de envio (`NotionOutbox*.cs`, `NotionSyncWorker.cs`, `NotionPageWriter.cs`, `NotionPagePayloadBuilder.cs`, `NotionTypeIcon.cs`, `NotionLoanRow.cs` (empréstimos na fila), `NotionUserLock.cs`, `NotionSchemaCache.cs`; `NotionOutboxSignal.cs` acorda o worker). `Program.cs` (~170 linhas): logging JSON, DI (singletons: conexão, SecretProtector, `IPasswordHashingService`; scoped: repositórios, `SessionManager`, `IUserSettingsStore`, `INotionApiClient`, `INotionSyncService`, fila de envio), worker de envio (`Notion:SyncWorkerEnabled`), HttpClient `"Notion"`, CORS, `RequestLoggingMiddleware`, grupo `/api`, `/api/health`.

| Endpoint | Arquivo | Notas |
|---|---|---|
| `GET /api/health` | `Program.cs` | público; estado do banco e `registrationOpen` |
| `POST /api/auth/register`, `/login`, `/logout`, `/logout-all`, `GET /api/auth/me`, `PUT /api/auth/email` | `Features/Auth/AuthEndpoints.cs` | cookie de sessão (`SessionManager.cs`, validado em `SessionAuthenticationHandler.cs`), senha esquecida em `ResetPasswordCommand.cs`, SQL em `AuthRepository.cs`, limites em `AuthRateLimiting.cs`; só register/login são públicas |
| `GET/POST /api/transactions`, `PUT/DELETE /api/transactions/{id}` | `Features/Transactions/TransactionsEndpoints.cs` | GET filtros: `search,start,end,type,category,bank,limit,offset`; contratos em `TransactionContracts.cs`, SQL em `TransactionsRepository.cs`, validação em `TransactionRequestValidator.cs` |
| `GET/POST /api/categories`, `PUT/DELETE /api/categories/{id}`, `GET /api/categories/summary?start&end` | `Features/Categories/CategoriesEndpoints.cs` | CRUD em `money_os.categorias` + união com categorias derivadas de transações/empréstimos (`summary` ainda não é usado pelo frontend); `CategoryResolver.cs` converte `categoryId` em nome nas escritas de transações e empréstimos |
| `GET /api/dashboard/summary?referenceDate&monthStartDay` | `Features/Dashboard/DashboardEndpoints.cs` | série mensal + breakdown por categoria (`DashboardRepository.cs`) |
| `GET/POST /api/loans`, `PUT/DELETE /api/loans/{id}` | `Features/Loans/LoansEndpoints.cs` | CRUD Dapper em `money_os.emprestimos` (`LoansRepository.cs`, `LoanContracts.cs`) |
| `GET/PUT /api/settings`, `PUT /api/settings/password` | `Features/Settings/SettingsEndpoints.cs` | perfil/preferências/status Notion, em `money_os.usuarios` via `SettingsRepository.cs` e `UserSettingsStore.cs`; o e-mail do body é ignorado; a senha é tratada em `AuthEndpoints.ChangePasswordAsync` |
| `POST /api/integrations/notion/test`, `POST /api/integrations/notion/connect`, `DELETE /api/integrations/notion`, `POST /api/integrations/notion/databases`, `PUT /api/integrations/notion/database`, `GET /api/integrations/notion/databases/{id}/properties`, `PUT /api/integrations/notion/mapping`, `POST /api/sync/notion/pull` | `Features/Notion/NotionEndpoints.cs` | `NotionApiClient.cs`, `NotionDatabaseReader.cs`, `NotionPageParser.cs` (mapeamento por ID), `NotionSyncService.cs`; token protegido por `SecretProtector`; `database`, `properties`, `mapping`, `push` e `pull` aceitam `?entity=loan` (padrão `transaction`) |
| `PUT /api/integrations/notion/push`, `GET /api/sync/notion/outbox?limit&offset`, `GET /api/sync/notion/outbox/{jobId}`, `POST /api/sync/notion/outbox/retry`, `POST /api/sync/notion/outbox/{jobId}/resolve`, `GET/POST /api/sync/notion/names`, `POST /api/sync/notion/icons` | `Features/Notion/NotionOutboxEndpoints.cs` | envio app → Notion: fila em `NotionOutboxRepository.cs`, execução em `NotionOutboxProcessor.cs` (chamado por `NotionSyncWorker.cs`), conflitos e nomes em `NotionOutboxService.cs`; regras em `backend/CLAUDE.md` |

Infra compartilhada (`Common/`):
- `Data/DatabaseConnectionFactory.cs` — `IDatabaseConnectionFactory` / `NpgsqlConnectionFactory`, health.
- `Data/DatabaseUnavailableExceptionHandler.cs` — falha de conexão com o PostgreSQL vira `503`; erro de SQL continua `500`.
- `Data/DotEnvLoader.cs` — carrega `backend/.env`.
- `Data/PeriodCalculator.cs` — `PeriodRange`, período por `monthStartDay`.
- `Data/DomainMappers.cs` — mapeamento de tipos de domínio (centavos, tipo, categoria, banco).
- `Logging/RequestLoggingMiddleware.cs` — 1 linha JSON por requisição (`Method`, `Route`, `StatusCode`, `ElapsedMs`, `TraceId`).
- `Security/SecretProtector.cs` (DataProtection p/ token Notion, por usuário) · `Security/DataProtectionSetup.cs` (pasta das chaves) · `Security/Argon2idPasswordHasher.cs` · `Security/PasswordPolicy.cs` · `Security/ClientRequestMiddleware.cs` (CSRF: `X-CG-Client` + `Origin`).

Testes: `backend/tests/ControleGastos.Api.Tests/` — `HealthEndpointsTests`, `ReadEndpointsTests`, `TransactionsWriteEndpointsTests`, `CategoriesWriteEndpointsTests`, `CategoryResolverTests`, `LoansWriteEndpointsTests`, `SettingsAndNotionEndpointsTests`, `PeriodCalculatorTests`, `RoutesCatalogTests`, `NotionPullTests`, `RequestLoggingTests`, `NotionColumnMappingTests`, `AuthEndpointsTests`, `Argon2idPasswordHasherTests`, `NotionPagePayloadBuilderTests`, `NotionPageWriterTests`; sessão de teste em `TestAuth.cs`; SQL real em `UserIsolationTests`, `MigrationTests`, `NotionOutboxTests` e `NotionLoanOutboxTests` (fila completa contra o `FakeNotion.cs`) (`PostgresFixture.cs`, banco `*_teste`).
Schema inicial: `backend/database/schema.sql`; migrações manuais em `backend/database/migrations/`.
Config: `appsettings*.json`, `Properties/launchSettings.json`, `ControleGastos.Api.http` (requests de exemplo).

## Frontend — `frontend/src/app/`

Bootstrap: `main.ts` → `app.ts`/`app.html` → `app.config.ts` (providers, HttpClient + interceptor) → `app.routes.ts` (todas as rotas lazy).

| Rota | Componente (`features/<pasta>/<nome>.{ts,html,spec.ts}`) |
|---|---|
| `/login`, `/registro` | `auth/login`, `auth/register` (moldura `auth/auth-page.ts`); públicas, fora do `Shell` |
| `/` | `dashboard/dashboard` (Visão geral) |
| `/movimentacoes` | `transactions/transactions` |
| `/receitas` | `income/income` |
| `/despesas` | `expenses/expenses` |
| `/emprestimos` | `loans/loans` + `loans/components/loan-dialog` |
| `/categorias` | `categories/categories` + `categories/components/category-dialog` |
| `/configuracoes` | `settings/settings` + `settings/components/notion-push` (envio ao Notion, conflitos, nomes e ícones) |

As demais rotas são filhas do `Shell`, com `authGuard`.

**Layout** (`layout/`): `shell`, `header`, `sidebar` (usuário e **Sair**), `navigation.ts` (itens do menu).
**Shared** (`shared/`, barrel `index.ts`): `app-page-header`, `app-summary-card`, `app-transactions-table`, `app-transaction-dialog`, `app-notice-dialog`, `app-confirm-dialog` (toda exclusão passa por ele, via `pendingRemoval` na tela), `app-load-error` (falha de leitura + tentar de novo), `app-bar-chart`, `app-donut-chart` (máx. 5 fatias; o resto vira "Outras"), `app-line-chart`, `app-ranking-chart`, `app-calendar-heatmap`, `app-chart-tooltip` (mini card ao passar o mouse em barras, rosca e calendário; a linha tem o seu no próprio HTML), `app-period-picker` (mês anterior/próximo). Eixos, rótulos e largura dos gráficos SVG: `chart-utils.ts`.

**Core** (`core/`):
- `auth/` — `session.ts` (usuário atual; `end()` cancela requisições em andamento), `auth.guard.ts` (`authGuard`, `guestGuard`).
- `models/` — `auth`, `transaction`, `category`, `loan`, `settings`, `bank` (+ `index.ts`). Tipos `Create*Input` ficam aqui.
- `http/` — `api-client.ts` (escritas; 1 método por endpoint; as leituras reativas usam `httpResource` dentro dos stores), `api-config.ts` (base URL), `api-error.interceptor.ts` (`SKIP_ERROR_TOAST` quando a tela mostra o erro), `auth.interceptor.ts` (`X-CG-Client` e `401` → `/login`).
- `data/` — stores com signals, um por domínio: `auth-store` (login, registro, logout, `bootstrap`), `transactions-store` (inclui totais mensais/gasto por categoria), `categories-store`, `loans-store` (totais por pessoa, `togglePaid`), `dashboard-store` (mês exibido na Visão geral, sem alterar a data de referência global), `insights-store` (ritmo, ranking, calendário e maiores gastos da Visão geral, no mês do `dashboard-store`; cálculos puros em `insights.ts`), `settings-store` (período de referência, `monthStartDay`), `notion-integration`, `notion-outbox-store` (fila de envio ao Notion). Os `httpResource` só disparam com `Session.authenticated()`. Os de dados têm `reload()`; add/update/remove são async. Trocar a categoria de um lançamento ou excluí-lo recarrega as categorias; renomear uma categoria (tela Categorias) recarrega transações ou empréstimos.
- `format/` — `money.ts` (`formatCurrency`, máscara↔centavos, `CurrencyCentsPipe`), `date.ts` (`getPeriodRange`, `getLastNPeriods`, `listPeriodDays`, `IsoDatePipe`).

Testes: `*.spec.ts` ao lado do arquivo; helper em `testing/http-test-helpers.ts`.
Estilo/tema: `src/styles.css` (tokens de cor Tailwind), `src/index.html`.
Ícone: `public/favicon.ico` (web), `electron/icon.ico` (Windows), `electron/icon.png` (Linux) e `electron/icon.icns` (macOS — `package.json` → `build.mac.icon` e `electron/main.cjs`); manter iguais.

**Desktop** (`frontend/electron/`): `main.cjs` (janela, protocolo `app://` com CSP e proxy de `/api`, `electron-updater`), `session-cookie.cjs` (cookie de sessão só no processo principal, cifrado em disco), `api-origin.cjs` (exige HTTPS fora do loopback), `preload.cjs` (expõe `window.desktop`), `dev.cjs` (sobe Angular + Electron). A tela de atualização fica em `features/settings/settings.*` (`isDesktop`).
**Release**: tag `v*` dispara `.github/workflows/release-desktop.yml` (cria um rascunho, compila Windows, macOS só arm64 com assinatura ad-hoc e Linux `.deb` amd64, e então publica; no macOS a atualização é manual) no GitHub Releases do repositório em `frontend/package.json` → `build.publish`. Passo a passo no `README.md`.

**UI spartan/ui**: `frontend/libs/ui/<comp>/src/index.ts`, importado via alias `@spartan-ng/helm/<comp>` (em `frontend/tsconfig.json`). Instalados: badge, button, card, chart, dialog, empty, field, input, label, native-select, select, separator, sheet, sidebar, skeleton, sonner, spinner, switch, table, toggle, toggle-group, tooltip, utils. Para adicionar: `ng g @spartan-ng/cli:ui <nome>` (config `frontend/components.json`).

**Homelab (Docker)**: `deploy/homelab/` (`compose.yaml`, `.env.example`, passo a passo no `README.md`), `backend/Dockerfile`, `frontend/Dockerfile` e `frontend/nginx.conf` (Angular + proxy de `/api`). O IP fixo do nginx no compose precisa ser igual a `Auth__KnownProxies__0`.

## Convenções (resumo; detalhes só se necessário)

- Angular 22: standalone (não declarar `standalone: true`), OnPush é default, signals (`input()/output()/model()/computed()`), `@if/@for`, `inject()`, Signal Forms para forms novos, sem `ngClass/ngStyle`, sem `@HostBinding/@HostListener`, rotas lazy. Regras completas: `frontend/CLAUDE.md`.
- Skills completas: `.agents/skills/{angular-developer,spartan,frontend-design}/SKILL.md`.
- Dinheiro sempre em centavos (int); formatar só na borda (pipes/`formatCurrency`).
- Transferências entre contas próprias contam como receita/despesa em todos os totais. Excluí-las exige mudar `DashboardRepository.cs` e `core/data/insights.ts` juntos.
- Banco `Notion_Financeiro`: seguir as regras de segurança em `backend/CLAUDE.md` antes de qualquer escrita SQL.

## Onde procurar (atalhos)

| Tarefa | Comece em |
|---|---|
| Novo campo em transação | `TransactionContracts.cs` + `TransactionsRepository.cs` → `core/models/transaction.model.ts` → `transactions-store.ts` → `shared/transaction-dialog.*` |
| Nova tela | `app.routes.ts` + `layout/navigation.ts` + nova pasta em `features/` |
| Novo endpoint | `Features/<X>/…Endpoints.cs` + registrar `Map…` em `Program.cs` + método em `api-client.ts` + store |
| Bug de período/mês | `Common/Data/PeriodCalculator.cs` ↔ `core/format/date.ts` (devem ficar equivalentes) |
| Sync Notion (mapeamento de propriedades) | `Features/Notion/NotionPageParser.cs` (`SuggestMapping`, `ParsePage`) |
| Mapeamento banco ↔ API (tipo, centavos, categoria) | `backend/CLAUDE.md` → `DomainMappers` |
| Gráfico | `shared/*-chart.*`, `shared/calendar-heatmap.*`, `shared/chart-utils.ts`; cálculos em `core/data/insights.ts` |
| Release / atualização do desktop | `.github/workflows/release-desktop.yml`, `frontend/package.json` (`build`), `frontend/electron/main.cjs` (`registerUpdateHandlers`) |
| Login / sessão | `core/data/auth-store.ts`, `core/auth/`, `core/http/auth.interceptor.ts` ↔ `Features/Auth/`; desktop: `electron/session-cookie.cjs` |
| Envio ao Notion (fila, conflitos) | `Features/Notion/NotionOutboxRepository.cs` e `NotionOutboxProcessor.cs` ↔ `core/data/notion-outbox-store.ts`, `settings/components/notion-push.*` |
| Categoria gravada ou enviada com o nome errado | `Features/Categories/CategoryResolver.cs` (gravação), `MatchOption` em `Features/Notion/NotionPagePayloadBuilder.cs` (envio) |
| Ícone da página no Notion (receita/despesa) | `Features/Notion/NotionTypeIcon.cs`; páginas antigas: `QueueIconsAsync` em `NotionOutboxService.cs` |
| Config Notion | `settings/settings.*`, `core/data/notion-integration.ts`, `Features/Notion/NotionEndpoints.cs`, `Security/SecretProtector.cs` |
