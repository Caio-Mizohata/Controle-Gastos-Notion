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
- A API **não tem autenticação**: a senha de `/settings/password` é só armazenada (hash), nenhuma rota a exige.

## Testes

- Todo teste com `WebApplicationFactory<Program>` deve substituir `IDatabaseConnectionFactory` (`RemoveAll` + fake). `Program.cs` carrega `backend/.env` também nos testes; sem o fake, o teste acessa o banco real.
- Se o teste grava configurações, substitua também `IAppStateStore` (o padrão escreve em `~/.controle-gastos/app-state.json`).
- Exemplo completo de fakes: `tests/ControleGastos.Api.Tests/SettingsAndNotionEndpointsTests.cs`.

## Banco (schema `money_os`)

| Objeto | Uso |
|---|---|
| `ccn_transacoes` | única tabela de movimentações: `id, notion_page_id, data_transacao, descricao, tipo, valor, banco, categoria, origem, notion_created_at, notion_last_edited_at, synced_at, created_at` |
| `ccn_sync_logs` | `modo, lidos_fonte, inseridos_banco, ignorados_existentes, executado_em` |
| `emprestimos` | `id, notion_id, despesa, data, valor, categoria, tipo_pagamento, banco, pessoa, situacao, criado_em` (`situacao`: `Pago`/`Não Pago`) |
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
- Base consultada: a escolhida em Configurações; sem ela, `NOTION_DATABASE_ID` do `.env`. Sem nenhuma das duas, a sincronização devolve erro.
- Colunas (`Features/Notion/NotionPageParser.cs`): com mapeamento salvo, `ParsePage` lê as propriedades pelo ID e `IncomeTypeValues` define o que é receita. Sem mapeamento, reconhece pelo nome/tipo e ignora fórmulas e "Valor Efetivo". `SuggestMapping` gera a sugestão mostrada na tela.
- Perfil, preferências, hash de senha, token do Notion (cifrado), base escolhida e mapeamento de colunas ficam no arquivo do `FileAppStateStore` (`AppState:Path`), não no Postgres.

## Logs de requisição (`Common/Logging/RequestLoggingMiddleware.cs`)

Uma linha JSON por requisição no console (`AddJsonConsole` com timestamp UTC): `Method`, `Route` (template da rota ou `(sem rota)`), `StatusCode`, `ElapsedMs` e `TraceId`. Nível `Information` até 499, `Error` a partir de 500.

**Nunca registrar**: query string (`search` tem texto do usuário), corpo da requisição (tokens do Notion e senhas), cabeçalhos ou caminho real com valores de parâmetros.

## Armadilha de build

`Directory.Build.targets` anula o `IncrementalClean` porque o caminho do projeto tem acento (macOS NFC/NFD). Não remover.
