<div align="center">

<img src="frontend/electron/icon.png" alt="Ícone do Controle de Gastos" width="96" height="96" />

# Controle de Gastos

Finanças pessoais na web e no desktop, com dados em PostgreSQL e sincronização opcional com o Notion.

[![Versão](https://img.shields.io/github/v/release/Caio-Mizohata/Controle-Gastos-Notion?style=flat-square&label=vers%C3%A3o)](https://github.com/Caio-Mizohata/Controle-Gastos-Notion/releases/latest)
![.NET 11](https://img.shields.io/badge/.NET-11-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![Angular 22](https://img.shields.io/badge/Angular-22-DD0031?style=flat-square&logo=angular&logoColor=white)
![Electron 45](https://img.shields.io/badge/Electron-45-47848F?style=flat-square&logo=electron&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-4169E1?style=flat-square&logo=postgresql&logoColor=white)

[Como usar](#como-usar) • [Notion](#conectar-o-notion) • [App desktop](#app-desktop) • [Detalhes](#detalhes) • [Arquitetura](#arquitetura)

</div>

## Como usar

Você precisa do [.NET 11 SDK](https://dotnet.microsoft.com/download), do [Node.js](https://nodejs.org/) (22.22.3+, 24.15+ ou 26+) e do [PostgreSQL](https://www.postgresql.org/download/).

**1. Baixe o projeto e crie o banco**

```bash
git clone https://github.com/Caio-Mizohata/Controle-Gastos-Notion.git
cd Controle-Gastos-Notion
createdb -U postgres controle_gastos
psql -U postgres -d controle_gastos -f backend/database/schema.sql
cp backend/.env.example backend/.env
```

**2. Edite o `backend/.env`**

Use `DB_NAME=controle_gastos` e `DB_USER=postgres` (o usuário do passo 1), preencha `DB_PASSWORD` com a senha dele e mude `Auth__AllowRegistration` para `true`.

**3. Inicie a API**

```bash
cd backend/src/ControleGastos.Api
dotnet run
```

**4. Em outro terminal, inicie o app**

```bash
cd frontend
npm install
npm start
```

**5. Crie a sua conta**

Abra `http://localhost:4200` e clique em **Criar conta**. Depois, volte `Auth__AllowRegistration` para `false` e reinicie a API.

### Conectar o Notion

1. Crie uma integração interna em [notion.so/my-integrations](https://www.notion.so/my-integrations) e copie o token.
2. Na sua base do Notion, abra **`...` → Conexões** e adicione a integração.
3. No app, em **Configurações → Integração com o Notion**, cole o token e clique em **Conectar**. Depois, escolha e salve a base, revise o mapeamento de colunas e clique em **Salvar mapeamento**.
4. Clique em **Sincronizar agora** para importar. Para também gravar no Notion as transações do app, clique em **Ativar envio**.
5. Para os empréstimos, use uma segunda base, compartilhada com a mesma integração: selecione **Empréstimos** no topo desse quadro e repita os passos 3 e 4.

### App desktop

Baixe o instalador na [página de releases](https://github.com/Caio-Mizohata/Controle-Gastos-Notion/releases/latest): `.exe` (Windows), `.dmg` (macOS com Apple Silicon) ou `.deb` (Linux `amd64`).

> **Importante:** O app desktop precisa da API em execução. Ele usa `http://localhost:5130`; para outro endereço, com HTTPS, defina `CONTROLE_GASTOS_API_URL`.

No macOS, a primeira abertura é bloqueada porque o app não tem certificado da Apple. Libere em **Ajustes do Sistema → Privacidade e Segurança → Abrir Mesmo Assim**.

## Detalhes

### Limitações

- A importação traz só páginas novas. Edições e exclusões feitas depois no Notion não chegam ao app.
- O envio vale só para transações, não para empréstimos.
- Transferências entre contas próprias contam como receita e despesa.

### Docker

Para testar tudo em um só computador, com banco e HTTPS incluídos, siga o guia [Simulando um homelab](deploy/homelab/README.md). Se você já tem um PostgreSQL e um proxy, siga os passos abaixo.

Antes, crie o banco com o `schema.sql`, como no passo 1 de [Como usar](#como-usar). Depois, na raiz do projeto:

```bash
docker network create server_network
cd deploy/homelab
cp .env.example .env
```

Edite o `.env`:

| Variável | Valor |
|---|---|
| `GASTOS_HOST` | endereço do app, sem `https://` |
| `DB_HOST` | endereço do PostgreSQL visto pelos containers (`localhost` não funciona) |
| `DB_NAME`, `DB_USER`, `DB_PASSWORD` | nome e credenciais do banco |
| `ALLOW_REGISTRATION` | `true` só para criar a sua conta |
| `NOTION_SYNC_WORKER` | `true` para enviar transações ao Notion |

Inicie os containers e confira se a resposta traz `"database":"connected"`:

```bash
docker compose up -d --build
docker exec controle-gastos-web wget -qO- http://127.0.0.1/api/health
```

O Compose não publica portas. Para abrir o app, use um proxy com HTTPS ligado à `server_network`, apontando para `controle-gastos-web:80`. Depois de mudar o `.env`, rode `docker compose up -d`.

> **Atenção:** Não deixe duas cópias do mesmo banco com o envio ao Notion ativado: os lançamentos podem ficar duplicados. E não use `docker compose down -v`, que apaga as chaves do token do Notion.

### Backup e senha

Faça backup do banco e da pasta `~/.controle-gastos/keys` (no Docker, o volume `controle_gastos_keys`). Sem essas chaves, é preciso reconectar o Notion.

Para redefinir uma senha esquecida, em `backend/src/ControleGastos.Api`:

```bash
dotnet run -- reset-password voce@exemplo.com
```

### Atualizando de uma versão anterior

Pare a API, faça backup do banco e rode `git pull`. Depois aplique com `psql -U <usuário> -v ON_ERROR_STOP=1 -d <banco> -f <arquivo>`, em ordem e com o usuário dono das tabelas, só as migrações de `backend/database/migrations/` que faltam:

| Migração | Já foi aplicada se existir |
|---|---|
| `001_auth.sql` | a tabela `money_os.usuarios` |
| `002_user_isolation.sql` | a coluna `user_id` em `money_os.ccn_transacoes` |
| `003_notion_outbox.sql` | a tabela `money_os.notion_outbox` |
| `004_notion_loans.sql` | a coluna `entity` em `money_os.notion_outbox` |

A `002` exige exatamente uma conta, que ficará com os dados existentes. Se ainda não houver nenhuma, aplique a `001`, inicie a API com `Auth__AllowRegistration=true` e crie a sua no app. Depois, pare a API, volte a opção para `false` e aplique a `002`, a `003` e a `004`.

### Testes

```bash
cd backend
dotnet test

cd ../frontend
npm test
```

Os testes que precisam de PostgreSQL só rodam com `TEST_POSTGRES` definida.

> **Atenção:** Esses testes apagam o schema `money_os`. Use um banco separado, com nome terminado em `_teste`.

### Publicar uma versão desktop

Atualize `version` em `frontend/package.json`, faça o commit e envie uma tag igual a ela, com `v` na frente (`vX.Y.Z`). O workflow [`release-desktop.yml`](.github/workflows/release-desktop.yml) gera os instaladores e publica a release.

## Arquitetura

```mermaid
flowchart LR
    Web["Web<br/>Angular"] -->|/api| API["API<br/>ASP.NET Core + Dapper"]
    Desktop["Desktop<br/>Electron + Angular"] -->|/api| API
    API --> DB[("PostgreSQL")]
    API <-->|importação e envio| Notion["Notion API"]
```

O backend segue **Vertical Slice Architecture**, com o código organizado por funcionalidade. O envio ao Notion passa por uma fila no banco, por isso salvar uma transação não depende de o Notion estar disponível.

```text
backend/
├── database/                    # schema inicial e migrações
├── src/ControleGastos.Api/      # API, com uma pasta por feature
└── tests/
frontend/
├── electron/                    # app desktop
└── src/app/                     # telas, stores e componentes
deploy/homelab/                  # execução com Docker
```
