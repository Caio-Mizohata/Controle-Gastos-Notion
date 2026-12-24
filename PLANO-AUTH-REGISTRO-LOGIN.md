# Plano de Implementação — Registro, Login (Argon2id) e Isolamento por Usuário

> Revisão 2 (2026-12-24), após auditoria de segurança.
>
> **Andamento:** etapas 1 a 5 concluídas (2026-12-24), com as migrações 001 e 002 aplicadas no banco real. Falta reconectar o Notion e fazer a verificação manual (seção 7).

## Objetivo

Autenticação real (telas de **Registro** e **Login**) e **isolamento completo de dados por `user_id`** na Web e no Desktop (Electron):

- Senhas com **Argon2id** (parâmetros OWASP, formato PHC, comparação em tempo constante).
- **Sessão revogável no servidor**: token opaco em cookie `HttpOnly`, guardado no banco só como hash SHA-256.
- Cada usuário lê e altera apenas suas movimentações, empréstimos, categorias, dashboard, configurações e integração com o Notion.

## Decisões

| Tema | Decisão |
|---|---|
| Sessão | Cookie `HttpOnly; Secure; SameSite=Lax; Path=/`. O token nunca aparece no corpo da resposta nem em `localStorage`/`sessionStorage`. |
| Electron | O processo principal guarda o cookie (cifrado com `safeStorage`) e o anexa no proxy de `/api`. O renderer nunca o vê. |
| Cadastro | **Fechado por padrão** (`Auth:AllowRegistration=false`). Abrir ao público só com verificação de e-mail e reset de senha por e-mail. |
| Duração | 7 dias com renovação por uso, máximo absoluto de 30 dias. |
| Recuperação de senha (v1) | Comando administrativo local; sem fluxo por e-mail. |

## Regras invioláveis

1. **Sem DDL automático.** Todo SQL é revisado e aplicado manualmente (`backend/CLAUDE.md`), depois de `pg_dump`.
2. **`user_id` vem somente da sessão**, nunca de body, query ou rota.
3. **Todo filtro com `OR` fica entre parênteses**: `WHERE user_id = @UserId AND (A OR B)`. Sem eles, a precedência do `AND` vaza ou altera dados de outros usuários.
4. **Rotas são fechadas por padrão**; exceções usam `AllowAnonymous` explícito.
5. **Registro de outro usuário responde `404`**, igual a um registro inexistente.
6. **Nunca logar** senha, token, cookie, e-mail ou corpo de requisição.

---

## Fluxo

```mermaid
sequenceDiagram
    participant UI as Angular (Web / Electron)
    participant API as ASP.NET Core API
    participant DB as PostgreSQL (money_os)

    UI->>API: POST /api/auth/login (email, senha)
    API->>API: Rate limit por IP e por conta
    API->>DB: SELECT usuario por email normalizado
    API->>API: Argon2id verify (hash fictício se não existir)
    API->>DB: INSERT sessoes (SHA256(token), user_id, prazos)
    API-->>UI: 200 { user } + Set-Cookie HttpOnly

    UI->>API: GET /api/transactions (cookie)
    API->>DB: Valida sessão (prazo renovável e absoluto)
    API->>DB: SELECT ... WHERE user_id = @UserId
    API-->>UI: 200 [somente dados do usuário]
```

---

## 1. Banco de Dados

São **duas migrações**: o usuário dono precisa existir antes de `user_id` virar obrigatório.

### Verificação prévia (somente leitura)

Conferir em `information_schema`, `pg_indexes` e `pg_constraint`: quais tabelas existem (`categorias` é recente e pode não existir no banco real), nomes reais das constraints, contagem de linhas por tabela e objetos que dependem de `vw_resumo_mensal`. Conferir também o dono das tabelas: as migrações devem rodar com ele, e, se a API usar outro usuário, conceder a este acesso a `usuarios` e `sessoes`.

### `[NEW]` `backend/database/migrations/001_auth.sql`

Só cria tabelas novas; não toca nas existentes.

```sql
BEGIN;

CREATE TABLE money_os.usuarios (
    id UUID PRIMARY KEY,
    nome TEXT NOT NULL,
    email TEXT NOT NULL,
    senha_hash TEXT NOT NULL,
    moeda TEXT NOT NULL DEFAULT 'BRL',
    dia_inicio_mes INTEGER NOT NULL DEFAULT 1 CHECK (dia_inicio_mes BETWEEN 1 AND 28),
    encrypted_notion_token TEXT,
    notion_workspace_name TEXT,
    notion_database_id TEXT,
    notion_database_name TEXT,
    notion_column_mapping JSONB,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE UNIQUE INDEX ux_usuarios_email ON money_os.usuarios (LOWER(TRIM(email)));

CREATE TABLE money_os.sessoes (
    token_hash TEXT PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES money_os.usuarios(id) ON DELETE CASCADE,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    expira_em TIMESTAMPTZ NOT NULL,
    expira_max_em TIMESTAMPTZ NOT NULL
);

CREATE INDEX idx_sessoes_user_id ON money_os.sessoes (user_id);
CREATE INDEX idx_sessoes_expira_em ON money_os.sessoes (expira_em);

COMMIT;
```

### `[NEW]` `backend/database/migrations/002_user_isolation.sql`

Uma única transação, executada inteira no `psql` ou no DataGrip. A dona dos dados é a única conta em `usuarios`; com zero ou mais de uma, a migração aborta.

1. Cria `categorias` se ainda não existir.
2. Adiciona `user_id UUID NOT NULL` em `ccn_transacoes`, `emprestimos`, `categorias` e `ccn_sync_logs`, preenchido com o ID da conta por um `DEFAULT` temporário.
3. Aplica a FK para `usuarios(id)` com **`ON DELETE RESTRICT`**, para que apagar um usuário não destrua histórico financeiro em silêncio.
4. Recria as chaves e índices:
   - `categorias`: PK `(user_id, id, scope)` e único `(user_id, LOWER(TRIM(nome)), scope)`.
   - `ccn_transacoes`: único `(user_id, notion_page_id) WHERE notion_page_id IS NOT NULL`; índices `(user_id, data_transacao DESC, id DESC)` e `(user_id, categoria)`.
   - `emprestimos`: único `(user_id, notion_id)`; índice `(user_id, data DESC, id DESC)`.
   - `ccn_sync_logs`: `(user_id, executado_em DESC)`.
5. `CREATE OR REPLACE VIEW` de `vw_resumo_mensal`, com `user_id` como **última** coluna: preserva as permissões já concedidas na view. Onde existe `valor_efetivo` (caso do banco real), mantém também `saldo_mensal` e `qtd_lancamentos`.
6. Aborta se restar índice único sem `user_id` nessas tabelas.
7. Antes do `COMMIT`, mostra contagem e soma de `valor` por tabela para comparar com a verificação prévia.

`user_id` **não tem `DEFAULT`**: um `INSERT` que o esqueça deve falhar.

### `[MODIFY]` `backend/database/schema.sql`

Refletir o estado final (001 + 002) para bancos novos.

---

## 2. Backend — Autenticação

### `[MODIFY]` `ControleGastos.Api.csproj`

`<PackageReference Include="Konscious.Security.Cryptography.Argon2" Version="1.3.1" />`

### `[NEW]` `Common/Security/Argon2idPasswordHasher.cs` (`IPasswordHashingService`)

- `m=19456 KiB, t=2, p=1`, salt de 16 bytes, hash de 32 bytes, PHC `$argon2id$v=19$m=19456,t=2,p=1$<salt>$<hash>`.
- Comparação com `CryptographicOperations.FixedTimeEquals`; hash malformado devolve `false`.
- **Limite de cálculos simultâneos** (`SemaphoreSlim`): cada um usa cerca de 19 MiB. Fila cheia ou espera longa responde `503`.
- `VerifyDummy(password)`: mesmo custo, usado quando o e-mail não existe, para igualar o tempo de resposta.

### `[NEW]` `Features/Auth/`

- `AuthContracts.cs`: `RegisterRequest(Name, Email, Password)`, `LoginRequest(Email, Password)`, `ChangeEmailRequest(CurrentPassword, NewEmail)`, `AuthUserDto(Id, Name, Email)`.
- `AuthRepository.cs`: usuários e sessões. A colisão de e-mail é tratada pelo índice único (`23505` → `409`), não só por consulta prévia.
- `SessionAuthenticationHandler.cs`: lê o cookie, calcula o SHA-256, valida `expira_em` e `expira_max_em` e popula as claims.
- `ClaimsPrincipalExtensions.GetRequiredUserId()`.

| Endpoint | Acesso | Comportamento |
|---|---|---|
| `POST /api/auth/register` | anônimo | `403` se o cadastro estiver fechado; `409` se o e-mail existir; `201` + cookie |
| `POST /api/auth/login` | anônimo | `401` genérico em qualquer falha; sempre cria token novo; `200` + cookie |
| `POST /api/auth/logout` | autenticado | remove a sessão e expira o cookie; `204` |
| `POST /api/auth/logout-all` | autenticado | remove todas as sessões do usuário; `204` |
| `GET /api/auth/me` | autenticado | `AuthUserDto` |
| `PUT /api/auth/email` | autenticado | exige a senha atual; `409` se em uso; revoga as outras sessões |

O `409` do registro revela que uma conta existe. É risco aceito enquanto o cadastro for fechado; ao abrir, trocar por confirmação via e-mail.

**Senhas**: de 8 a 128 caracteres (recomendar 15 na tela), verificadas **antes** do hash; sem regras de composição; bloquear uma lista local de senhas comuns (ao menos as 3.000 mais usadas).

**Sessão**:
- Token de 32 bytes de `RandomNumberGenerator`, guardado como SHA-256.
- Renovar `expira_em` (e o cookie) no máximo uma vez por dia, sem passar de `expira_max_em`.
- Remover sessões expiradas no login.
- Cookie `__Host-cg_session`; em `Development`, `cg_session` sem `Secure`.

**CSRF**: toda escrita, inclusive login e registro, exige o cabeçalho `X-CG-Client`. Se houver `Origin`, ele deve estar em `Auth:AllowedOrigins`. O proxy do Electron remove `Origin`, por isso o cabeçalho é obrigatório nos dois clientes. CORS nunca libera origens arbitrárias com credenciais.

**Rate limiting** (`429` com `Retry-After`):
- Por IP em login e registro.
- Por e-mail normalizado no login (limitador particionado chamado no endpoint, com o e-mail em hash) e por `user_id` na troca de senha e e-mail.
- Espera temporária, nunca bloqueio permanente da conta.
- `ForwardedHeaders` somente para proxies conhecidos; caso contrário, o IP pode ser forjado.

**Auditoria**: eventos estruturados de login, falha, logout, troca de senha/e-mail e revogação, com `user_id` quando conhecido e `TraceId`.

### `[MODIFY]` `Program.cs`

- Registrar os serviços acima e uma **`FallbackPolicy` que exige usuário autenticado**. `AllowAnonymous` só em health, login, registro e OpenAPI (apenas em `Development`).
- Ordem: `UseForwardedHeaders` → `UseRouting` → log → `UseExceptionHandler` → `UseCors` → `ClientRequestMiddleware` → `UseRateLimiter` → `UseAuthentication` → `UseAuthorization`. O log fica **por fora** do tratador de exceções; invertido, registraria `200` em erros `500`.
- Fora de `Development`: `UseHsts` e `UseHttpsRedirection`; restringir `AllowedHosts`.
- `AddDataProtection()` com `SetApplicationName` e diretório persistente configurável, protegido em repouso (DPAPI no Windows).

### `[MODIFY]` `Common/Data/DatabaseConnectionFactory.cs`

`/api/health` devolve só o estado. A mensagem da exceção vai para o log, não para a resposta pública.

### `[NEW]` Comando administrativo `reset-password`

`dotnet run -- reset-password <email>`: pede a nova senha pelo terminal (nunca como argumento), grava o hash e revoga as sessões.

---

## 3. Backend — Isolamento por `user_id`

Todos os métodos de repositório recebem `Guid userId` **obrigatório, sem valor padrão**.

- **Transactions** e **Loans**: filtro em list, update e delete; gravação no create.
- **Categories** (`CategoriesRepository.cs`):
  - Filtro nas três consultas de `ListAsync` e em `ListSummaryAsync`.
  - Parênteses nos quatro trechos com `OR ... 'transferência'` (rename e checagem de uso).
  - `ON CONFLICT (user_id, id, scope)` e `user_id` nos dois `DELETE`.
- **Dashboard**: filtro nas consultas de totais, série (**view e intervalo**), categorias e recentes.
- **Settings**:
  - Perfil, preferências e Notion passam a ser lidos de `usuarios`; a última sincronização filtra por usuário.
  - `PUT /api/settings` **ignora e-mail e status do Notion** do body; e-mail só muda em `PUT /api/auth/email`.
  - A troca de senha **sempre** exige a senha atual (hoje é pulada se não houver hash) e revoga as outras sessões.
- **Notion**:
  - Token, base e mapeamento em `usuarios`; páginas existentes, inserções e logs filtrados por usuário.
  - `ISecretProtector` recebe `userId` no *purpose*, para que um token cifrado não funcione em outra conta.
  - Falha ao decifrar gera log e mensagem de reconexão, em vez de parecer "desconectado".
  - Remover o fallback `NOTION_DATABASE_ID`; aceitar somente GUID em `databaseId` e `{id}`.

### Estado antigo (`app-state.json`)

Nome, preferências, base e mapeamento são refeitos na tela, e o Notion é reconectado: o token antigo usa outro *purpose* e não será reaproveitado. O hash de senha antigo é descartado. Depois da validação, remover `FileAppStateStore`, `IAppStateStore`, `IPasswordHasher<string>` e apagar manualmente `~/.controle-gastos/app-state.json`.

---

## 4. Frontend e Electron

### `[NEW]` `core/models/auth.model.ts`, `core/data/auth-store.ts`
- Signals `user`, `authenticated`, `unavailable`. **Sem signal de token.**
- `bootstrap()` consulta `/api/auth/me`. `401` significa sem sessão; falha de rede mostra erro e "tentar de novo", sem deslogar.

### `[NEW]` `core/http/auth.interceptor.ts`, `core/auth/auth.guard.ts`
- O interceptor envia `X-CG-Client` só para a API própria. Em `401` fora de `/api/auth/*`, limpa a sessão e vai para `/login`.
- `apiErrorInterceptor` não mostra toast no `401` do bootstrap nem vários toasts para a mesma sessão expirada.
- `authGuard` e `guestGuard` são só experiência de uso; quem protege é a API.

### Troca de usuário
Logout e expiração cancelam requisições em andamento e limpam todos os stores, incluindo `InsightsStore` e `NotionIntegration`. Os `httpResource` só disparam com `authenticated()`, e uma resposta tardia de A não pode aparecer para B.

### `[NEW]` `features/auth/login.{ts,html}` e `register.{ts,html}`
- Signal Forms + spartan/ui, sem sidebar/header.
- `autocomplete` correto (`username`, `current-password`, `new-password`), colar permitido e botão de mostrar senha.
- O link de registro só aparece quando o cadastro estiver aberto (`registrationOpen` em `/api/health`).

### `[MODIFY]` Rotas, layout e configurações
- `app.html` com `<router-outlet />` e `<hlm-toaster />`; `/login` e `/registro` públicas; demais rotas filhas de `Shell` com `authGuard`.
- Sidebar com usuário e **Sair**. Configurações com troca de e-mail (pedindo senha) e "Sair de todos os dispositivos".

### CSP
- Enviada por cabeçalho no servidor web e no protocolo `app://`.
- Base: `default-src 'self'; script-src 'self'; connect-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'`.
- `style-src 'self' 'unsafe-inline'`, porque o Angular insere estilos de componente em `<style>`; `script-src` continua sem `unsafe-inline`, o que exigiu `inlineCritical: false` em `angular.json`.
- No app desktop já é aplicada; na web depende do servidor (cabeçalhos no `README.md`).

### `[MODIFY]` `frontend/electron/main.cjs`
- Recusar `CONTROLE_GASTOS_API_URL` que não seja HTTPS, exceto loopback.
- No proxy: capturar `Set-Cookie`, removê-lo da resposta ao renderer, guardar o valor com `safeStorage` e anexar `Cookie` nas chamadas à API. Descartar no logout e ao mudar a URL da API.
- Sem criptografia disponível no sistema, manter o cookie só em memória.
- `will-navigate`: comparar a origem com `new URL(url).origin`, não com `startsWith` (`http://localhost:4200.exemplo.com` passaria no modo dev). Para `app://`, comparar protocolo e host.
- **Validado em protótipo (Electron 45):** `net.fetch` com `credentials: 'omit'` expõe `Set-Cookie`, aceita `Cookie` manual e não grava no jar; o renderer não vê o cookie. Usar as versões `Async` do `safeStorage` (as síncronas estão obsoletas).

---

## 5. Testes

### Unitários e de endpoint
- `Argon2idPasswordHasherTests`: salt único, senha certa/errada, hash corrompido.
- `AuthEndpointsTests`: registro aberto/fechado, `409`, `401` idêntico para e-mail inexistente e senha errada, logout, expiração renovável e absoluta, troca de senha/e-mail revogando sessões, `429`, falta de `X-CG-Client`, `Origin` inválido.
- O corpo da resposta e os logs não contêm token, senha nem e-mail.
- `RoutesCatalogTests`: percorre **todas** as rotas e exige `401` sem sessão, salvo uma lista explícita de exceções.

### Isolamento em PostgreSQL real e descartável
Os testes atuais trocam os repositórios por versões em memória e **não provam** o isolamento do SQL. A suíte usa o banco `notion_financeiro_teste` (`TEST_POSTGRES` em `backend/.env.test`) e recusa qualquer banco cujo nome não termine em `_teste`. Usuários A e B com dados propositalmente iguais:

- A não lista, altera nem apaga transações, empréstimos ou categorias de B.
- **A renomeia "Transferência" e nada de B muda**; o uso por B não impede A de excluir a sua.
- A e B podem ter a mesma categoria e a mesma página do Notion.
- Totais, série (`monthStartDay` 1 e outro valor), categorias e recentes consideram só o usuário.
- Sync e última sincronização são independentes.
- `INSERT` sem `user_id` falha.
- 001 + 002 sobre o schema antigo com dados preserva contagens e somas e produz o mesmo resultado que `schema.sql`.

### Frontend
Login, registro, guardas, logout limpando stores, resposta tardia descartada, `401` com um só redirecionamento e nenhum token em `localStorage`/`sessionStorage`.

### Documentação
Atualizar `CLAUDE.md`, `backend/CLAUDE.md` (que hoje diz que a API não tem autenticação), `README.md` e `.env.example`.

---

## 6. Ordem de execução

1. ✅ Protótipo do cookie no proxy do Electron.
2. ✅ Migração 001, hasher, endpoints, sessão e `FallbackPolicy`, com testes.
3. ✅ Isolamento em todos os repositórios, migração 002 e suíte em PostgreSQL real.
4. ✅ Telas, guardas, stores, CSP e Electron.
5. ✅ Implantação no banco real, **cada passo de SQL sob aprovação**:
   1. Parar a API e copiar as tabelas para o schema `backup_antes_002` (feito no lugar do `pg_dump`; apagar depois da verificação).
   2. Aplicar a 001.
   3. Subir a nova API só em `localhost`, com `Auth:AllowRegistration=true`, e registrar o dono. As telas de dados falham até a 002; é esperado.
   4. Parar a API, voltar `AllowRegistration` para `false` e aplicar a 002.
   5. Conferir contagens e somas, subir a API e reconectar o Notion.

**Reversão**: antes de haver escritas novas, restaurar as tabelas de `backup_antes_002` e a versão anterior da API. Backend, frontend e desktop são lançados juntos; o desktop antigo não funciona com a API nova.

---

## 7. Verificação

```powershell
dotnet test backend -c Release
npm.cmd --prefix frontend test -- --watch=false
npm.cmd --prefix frontend run build
```

Manual, após a implantação:

1. Sem sessão: a UI vai para `/login` e `/api/transactions` responde `401`.
2. `senha_hash` começa com `$argon2id$v=19$`; `token_hash` é diferente do cookie.
3. Os dados antigos aparecem para o dono, com os mesmos totais.
4. O usuário B começa zerado e não acessa IDs de A (`404`).
5. Após logout, reutilizar o cookie antigo responde `401`.
6. Trocar a senha derruba a sessão em outro dispositivo.
7. Com o cadastro fechado, `/api/auth/register` responde `403`.
8. Login, reinício do app e logout funcionam no Electron, e o cookie não aparece no DevTools.

## Fora do escopo da v1

Verificação de e-mail e reset por e-mail (**pré-requisitos para cadastro público**), MFA/passkeys, Row-Level Security no PostgreSQL e exclusão/exportação de conta (necessárias para LGPD se houver outros usuários).
