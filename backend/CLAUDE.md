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
- **Todo SQL de domínio filtra `user_id = @UserId`**, e o repositório recebe `Guid userId` como primeiro parâmetro. Únicas exceções: `ListUsersWithWorkAsync` e `CleanUpAsync` em `NotionOutboxRepository`, usadas só pelo worker. Condições com `OR` ficam entre parênteses: sem eles, o filtro não vale para o segundo lado. Rota ou query nova precisa de caso em `UserIsolationTests`.

## Autenticação (`Features/Auth/`)

- Cookie `__Host-cg_session` (`cg_session` sem `Secure` em Development); o banco guarda só o SHA-256 do token. 7 dias com renovação diária, máximo de 30.
- Toda escrita exige o cabeçalho `X-CG-Client`; `Origin`, se enviado, precisa estar em `Auth:AllowedOrigins`.
- `user_id` vem de `HttpContext.User.GetRequiredUserId()`, nunca do body ou da query.
- Fora de `localhost`, configurar `AllowedHosts`, `Auth:AllowedOrigins` e, atrás de proxy, `Auth:KnownProxies` (sem ele, todos os clientes dividem o mesmo limite por IP).
- Senha esquecida: `dotnet run -- reset-password <email>` (pede a senha no terminal). **Altera o banco configurado.**
- O banco precisa das migrações `001_auth.sql`, `002_user_isolation.sql`, `003_notion_outbox.sql` e `004_notion_loans.sql`, aplicadas manualmente **antes** de rodar o backend que as usa. Mudança no schema: nova migração **e** `schema.sql`; `MigrationTests` compara os dois.
- Chaves que cifram o token do Notion: `DataProtection:KeysPath` (padrão `~/.controle-gastos/keys`). Perdê-las obriga a reconectar o Notion. Só no Windows elas são cifradas em disco (DPAPI); em outros sistemas, restringir o acesso à pasta.

## Testes

- Todo teste com `WebApplicationFactory<Program>` deve substituir `IDatabaseConnectionFactory` (`RemoveAll` + fake). `Program.cs` carrega `backend/.env` também nos testes; sem o fake, o teste acessa o banco real.
- O worker de envio fica desligado nos testes (`Notion__SyncWorkerEnabled=false` em `TestAuth.cs`). Quem precisa da fila executa `NotionOutboxProcessor.RunAsync`.
- Rotas autenticadas: `services.AddTestSession()` + `factory.CreateAuthenticatedClient()` (`TestAuth.cs`).
- Configurações sem banco: `InMemoryUserSettingsStore` no lugar de `IUserSettingsStore`.
- Testes de SQL (`[PostgresFact]`) usam `TEST_POSTGRES`, da variável de ambiente ou de `backend/.env.test` (não versionado). **Apagam o schema `money_os`** e recusam bancos cujo nome não termine em `_teste`. Sem essa configuração, aparecem como ignorados.
- Exemplo completo de fakes: `tests/ControleGastos.Api.Tests/SettingsAndNotionEndpointsTests.cs`.

## Banco (schema `money_os`)

Todas as tabelas de domínio e a view têm também `user_id` (omitido abaixo).

| Objeto | Uso |
|---|---|
| `ccn_transacoes` | única tabela de movimentações: `id, notion_page_id, data_transacao, descricao, tipo, valor, banco, categoria, origem, notion_created_at, notion_last_edited_at, synced_at, created_at` |
| `ccn_sync_logs` | `modo, lidos_fonte, inseridos_banco, ignorados_existentes, executado_em` |
| `emprestimos` | `id, notion_id, despesa, data, valor, categoria, tipo_pagamento, banco, pessoa, situacao, criado_em` (`situacao`: `Pago`/`Não Pago`) |
| `categorias` | `id, nome, scope, kind, criado_em` (`scope`: `transaction`/`loan`; `kind`: `income`/`expense`/`both`); chave `(user_id, id, scope)` |
| `notion_outbox` | fila de envio ao Notion: `entity` (`transaction`/`loan`), `transaction_id` (id da transação ou do empréstimo, sem FK), `operation`, `status`, `expected_valor`, `changed_fields`, `sent_at`, `sent_snapshot` |
| `usuarios` | conta, `senha_hash` (Argon2id), preferências e conexão com o Notion (token cifrado) |
| `sessoes` | `token_hash, user_id, criado_em, expira_em, expira_max_em` |
| `vw_resumo_mensal` | `mes_referencia, total_receitas, total_despesas`; usada pelo dashboard só quando `monthStartDay == 1` |

## Banco ↔ API (`DomainMappers`, em `Common/Data/DomainMappers.cs`)

- `valor` é decimal em **reais**; a API usa **centavos** (`ToCents`, sempre positivo). Na escrita: `AmountCents / 100m`.
- `tipo`: `Receita`/`Despesa` no banco, `income`/`expense` na API. Na leitura, `receita|entrada|income` é receita; o resto é despesa.
- Categorias vêm de `categorias` unidas aos valores distintos de `categoria` em transações e empréstimos. As que só existem nesses valores têm id `cat-<slug sem acento>`.
- `Transferência` é gravada sem acento (`Transferencia`) pelo CRUD e reacentuada na leitura.
- Na escrita, `CategoryResolver` busca o `categoryId` primeiro por id e depois por nome. Um id `cat-…` inexistente é recusado (`400`); qualquer outro texto sem correspondência é gravado como nome de categoria.

## Notion e estado local

- `NotionSyncService` só faz pull: insere páginas cujo `notion_page_id` ainda não existe. Não atualiza nem remove. Ignora páginas com `delete` não concluído na fila e as que podem ser de um `create` sem resposta.
- Páginas sem descrição, sem data ou com valor zero ou negativo são ignoradas e contadas na mensagem final.
- Base consultada: a que o usuário escolheu em Configurações. Sem ela, a sincronização devolve erro.
- Colunas (`Features/Notion/NotionPageParser.cs`): com mapeamento salvo, `ParsePage` lê as propriedades pelo ID e `IncomeTypeValues` define o que é receita. Sem mapeamento, reconhece pelo nome/tipo e ignora fórmulas e "Valor Efetivo". `SuggestMapping` gera a sugestão mostrada na tela.
- Perfil, preferências, token do Notion (cifrado), base escolhida e mapeamento de colunas ficam em `money_os.usuarios` (`UserSettingsStore`). O antigo `~/.controle-gastos/app-state.json` não é mais lido.

## Envio ao Notion (`notion_outbox`)

- Opção por usuário (`notion_push_enabled`), desligada por padrão. Desligada, nada é enfileirado. Trocar de base desliga o envio.
- Empréstimos usam a mesma fila (`entity = 'loan'`), com base, mapeamento e opção próprios (`notion_loan_*` em `usuarios`, `NotionState.Binding`). Uma base só pertence a um lado: escolhê-la no outro a transfere e pausa a fila de quem a perdeu. `PullAsync` com `entity = loan` importa para `emprestimos`. Os ids das duas tabelas se repetem: todo SQL da fila por `transaction_id` filtra também `entity`.
- Coluna Situação sem as opções Pago/Não Pago faz o envio falhar com aviso, em vez de ignorar o campo.
- Toda escrita em `ccn_transacoes` ou `emprestimos` feita pelo usuário chama `INotionOutboxRepository.EnqueueAsync` **na mesma transação SQL**, com a linha já bloqueada (`FOR UPDATE`), e `NotionOutboxSignal.Notify()` só depois do commit. Ordem dos bloqueios: linha da transação, depois os jobs.
- `expected_valor` é o valor que o Notion ainda tem; ao agrupar edições, vale o mais antigo. Valor diferente vira `conflict`, e o usuário decide.
- Worker, pull, resolução de conflito e aplicação de nomes usam a mesma trava por usuário (`NotionUserLock`). O CRUD nunca a usa nem espera o Notion.
- `create` com `sent_at` e sem resposta é incerto: o worker procura a página antes de criar outra. Só uma recusa do Notion (4xx) limpa `sent_at`.
- Categoria, banco e tipo reutilizam a opção existente no Notion (`MatchOption`): nome idêntico, depois sem diferenciar maiúsculas, depois sem acentos. Assim `Transferência` usa a opção `Transferencia`, e uma renomeação que só muda o acento não altera a opção no Notion.
- Ícone da página (`NotionTypeIcon.cs`): `arrow-down` vermelho para despesa e `arrow-up` verde para receita, ao criar e ao editar o tipo. Ícone escolhido pelo usuário não é trocado. `POST /api/sync/notion/icons` enfileira as páginas antigas com `changed_fields = {icone}`, que não verifica conflito de valor.
- `Notion:SyncWorkerEnabled` (`true` por padrão) liga o worker. **`dotnet run` com o envio ativado altera a base real do Notion.**
- Log: só `JobId`, `UserId`, operação, status HTTP, tentativa e nomes de campos.

## Logs de requisição (`Common/Logging/RequestLoggingMiddleware.cs`)

Uma linha JSON por requisição no console (`AddJsonConsole` com timestamp UTC): `Method`, `Route` (template da rota ou `(sem rota)`), `StatusCode`, `ElapsedMs` e `TraceId`. Nível `Information` até 499, `Error` a partir de 500.

**Nunca registrar**: query string (`search` tem texto do usuário), corpo da requisição (tokens do Notion e senhas), cabeçalhos ou caminho real com valores de parâmetros.

## Armadilha de build

`Directory.Build.targets` anula o `IncrementalClean` porque o caminho do projeto tem acento (macOS NFC/NFD). Não remover.
