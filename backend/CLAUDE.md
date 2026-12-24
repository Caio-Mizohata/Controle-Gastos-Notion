# Backend — regras e domínio

Complementa o mapa da raiz (`../CLAUDE.md`: endpoints, arquivos, comandos).

## Segurança: o banco é real

`Notion_Financeiro` guarda dados reais, e `dotnet run` com `.env` preenchido aponta para ele.

- **Zero credenciais no repositório**: connection string fica em `backend/.env` (não versionado), `dotnet user-secrets` ou variáveis de ambiente (`ConnectionStrings__NotionFinanceiro`).
- **Sem DDL automático no startup**: zero migrações automáticas; queries apenas sobre as tabelas existentes.
- **Inspeção somente leitura primeiro**: antes de escrever queries novas, consultar `information_schema.tables`, `information_schema.columns` e `pg_indexes` (somente `SELECT`).
- **Índices e tabelas novas apenas sob aprovação**: apresentar o SQL explícito antes de aplicar.
- **Testes 100% isolados**: `dotnet test` nunca se conecta ao banco real.
- `POST/PUT/DELETE /api/transactions` e `POST /api/sync/notion/pull` alteram dados reais. Não os chame para "testar" sem o usuário pedir.
- **Toda rota exige sessão** (`FallbackPolicy` em `Program.cs`); rota pública precisa de `AllowAnonymous` e de entrada em `RoutesCatalogTests`.
- **Todo SQL de domínio filtra `user_id = @UserId`**, e o repositório recebe `Guid userId` como primeiro parâmetro. Condições com `OR` ficam entre parênteses: sem eles, o filtro não vale para o segundo lado. Rota ou query nova precisa de caso em `UserIsolationTests`.

## Autenticação (`Features/Auth/`)

- Cookie `__Host-cg_session` (`cg_session` sem `Secure` em Development); o banco guarda só o SHA-256 do token. 7 dias com renovação diária, máximo de 30.
- Toda escrita exige o cabeçalho `X-CG-Client`; `Origin`, se enviado, precisa estar em `Auth:AllowedOrigins`.
- `user_id` vem de `HttpContext.User.GetRequiredUserId()`, nunca do body ou da query.
- Fora de `localhost`, configurar `AllowedHosts`, `Auth:AllowedOrigins` e, atrás de proxy, `Auth:KnownProxies` (sem ele, todos os clientes dividem o mesmo limite por IP).
- Senha esquecida: `dotnet run -- reset-password <email>` (pede a senha no terminal). **Altera o banco configurado.**
- O banco precisa das migrações `001_auth.sql` e `002_user_isolation.sql`, aplicadas manualmente. Mudança no schema: nova migração **e** `schema.sql`; `MigrationTests` compara os dois.
- Chaves que cifram o token do Notion: `DataProtection:KeysPath` (padrão `~/.controle-gastos/keys`). Perdê-las obriga a reconectar o Notion. Só no Windows elas são cifradas em disco (DPAPI); em outros sistemas, restringir o acesso à pasta.

## Testes

- Todo teste com `WebApplicationFactory<Program>` deve substituir `IDatabaseConnectionFactory` (`RemoveAll` + fake). `Program.cs` carrega `backend/.env` também nos testes; sem o fake, o teste acessa o banco real.
- Rotas autenticadas: `services.AddTestSession()` + `factory.CreateAuthenticatedClient()` (`TestAuth.cs`).
- Configurações sem banco: `InMemoryUserSettingsStore` no lugar de `IUserSettingsStore`.
- Testes de SQL (`[PostgresFact]`) usam `TEST_POSTGRES`, da variável de ambiente ou de `backend/.env.test` (não versionado). **Apagam o schema `money_os`** e recusam bancos cujo nome não termine em `_teste`. Sem essa configuração, aparecem como ignorados.
- Exemplo completo de fakes: `tests/ControleGastos.Api.Tests/SettingsAndNotionEndpointsTests.cs`.

## Banco (schema `money_os`)

| Objeto | Uso |
|---|---|
| `ccn_transacoes` | única tabela de movimentações: `id, notion_page_id, data_transacao, descricao, tipo, valor, banco, categoria, origem, notion_created_at, notion_last_edited_at, synced_at, created_at` |
| `ccn_sync_logs` | `modo, lidos_fonte, inseridos_banco, ignorados_existentes, executado_em` |
| `emprestimos` | `id, notion_id, despesa, data, valor, categoria, tipo_pagamento, banco, pessoa, situacao, criado_em` (`situacao`: `Pago`/`Não Pago`) |
| `usuarios` | conta, `senha_hash` (Argon2id), preferências e conexão com o Notion (token cifrado) |
| `sessoes` | `token_hash, user_id, criado_em, expira_em, expira_max_em` |
| `vw_resumo_mensal` | `mes_referencia, total_receitas, total_despesas`; usada pelo dashboard só quando `monthStartDay == 1` |

## Banco ↔ API (`DomainMappers`, em `Common/Data/DomainMappers.cs`)

- `valor` é decimal em **reais**; a API usa **centavos** (`ToCents`, sempre positivo). Na escrita: `AmountCents / 100m`.
- `tipo`: `Receita`/`Despesa` no banco, `income`/`expense` na API. Na leitura, `receita|entrada|income` é receita; o resto é despesa.
- Não há tabela de categorias: elas são os valores distintos de `categoria`. Id = `cat-<slug sem acento>`.
- `Transferência` é gravada sem acento (`Transferencia`) pelo CRUD e reacentuada na leitura.
- Na escrita, um `categoryId` que não casa com id nem nome existente é gravado **literalmente** como nome de categoria.

## Notion e estado local

- `NotionSyncService` só faz pull: insere páginas cujo `notion_page_id` ainda não existe. Não atualiza nem remove.
- Páginas sem descrição, sem data ou com valor zero ou negativo são ignoradas e contadas na mensagem final.
- Base consultada: a que o usuário escolheu em Configurações. Sem ela, a sincronização devolve erro.
- Colunas (`Features/Notion/NotionPageParser.cs`): com mapeamento salvo, `ParsePage` lê as propriedades pelo ID e `IncomeTypeValues` define o que é receita. Sem mapeamento, reconhece pelo nome/tipo e ignora fórmulas e "Valor Efetivo". `SuggestMapping` gera a sugestão mostrada na tela.
- Perfil, preferências, token do Notion (cifrado), base escolhida e mapeamento de colunas ficam em `money_os.usuarios` (`UserSettingsStore`). O antigo `~/.controle-gastos/app-state.json` não é mais lido.

## Logs de requisição (`Common/Logging/RequestLoggingMiddleware.cs`)

Uma linha JSON por requisição no console (`AddJsonConsole` com timestamp UTC): `Method`, `Route` (template da rota ou `(sem rota)`), `StatusCode`, `ElapsedMs` e `TraceId`. Nível `Information` até 499, `Error` a partir de 500.

**Nunca registrar**: query string (`search` tem texto do usuário), corpo da requisição (tokens do Notion e senhas), cabeçalhos ou caminho real com valores de parâmetros.

## Armadilha de build

`Directory.Build.targets` anula o `IncrementalClean` porque o caminho do projeto tem acento (macOS NFC/NFD). Não remover.
