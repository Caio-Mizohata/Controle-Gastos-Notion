<div align="center">

<img src="frontend/public/favicon.ico" alt="Controle de Gastos" width="72" height="72" />

# Controle de Gastos (Notion)

Aplicação de gerenciamento de finanças pessoais (Web e Desktop) com sincronização via Notion e persistência em PostgreSQL.

> **Aviso:** este projeto ainda se encontra **em desenvolvimento** e pode sofrer alterações. A **versão desktop (Electron)** não é independente: ela exige que a **API `.NET`** esteja em execução (padrão `http://localhost:5130`) e conectada a um banco **PostgreSQL**.

<p>
  <img src="https://img.shields.io/badge/.NET-11-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 11" />
  <img src="https://img.shields.io/badge/PostgreSQL-4169E1?style=for-the-badge&logo=postgresql&logoColor=white" alt="PostgreSQL" />
  <img src="https://img.shields.io/badge/Dapper-2.1-0078D4?style=for-the-badge&logo=nuget&logoColor=white" alt="Dapper" />
  <img src="https://img.shields.io/badge/Angular-22-DD0031?style=for-the-badge&logo=angular&logoColor=white" alt="Angular 22" />
  <img src="https://img.shields.io/badge/TypeScript-6-3178C6?style=for-the-badge&logo=typescript&logoColor=white" alt="TypeScript 6" />
</p>
<p>
  <img src="https://img.shields.io/badge/Tailwind_CSS-4-06B6D4?style=for-the-badge&logo=tailwindcss&logoColor=white" alt="Tailwind CSS 4" />
  <img src="https://img.shields.io/badge/Electron-45-47848F?style=for-the-badge&logo=electron&logoColor=white" alt="Electron 45" />
  <img src="https://img.shields.io/badge/Vitest-5-6E9F18?style=for-the-badge&logo=vitest&logoColor=white" alt="Vitest 5" />
  <img src="https://img.shields.io/badge/Notion_API-000000?style=for-the-badge&logo=notion&logoColor=white" alt="Notion API" />
  <img src="https://img.shields.io/badge/GitHub_Actions-2088FF?style=for-the-badge&logo=githubactions&logoColor=white" alt="GitHub Actions" />
</p>

</div>

---

## Stack

- **Backend:** ASP.NET Core Minimal API (`.NET 11`) + Dapper + Npgsql (`PostgreSQL`)
- **Frontend:** Angular `22` + Tailwind CSS `4` + spartan/ui + Vitest `5`
- **Desktop:** Electron `45` + electron-builder (`Windows` NSIS, `macOS` `.dmg` e `Linux` `.deb`)
- **Integração:** Notion API (importação, envio de transações e mapeamento dinâmico de colunas)

## Funcionalidades

- **Visão geral (navegação mensal):** totais de receitas e despesas, comparativo receitas × despesas dos últimos 6 meses, despesas por categoria, ritmo de gastos acumulado vs. mês anterior, ranking de categorias, calendário de gastos e maiores gastos do mês (todos com tooltip interativo).
- **Movimentações, Receitas e Despesas:** listagem, filtros, criação, edição e exclusão.
- **Empréstimos e Categorias:** criação, edição e exclusão.
- **Contas de usuário:** cadastro (fechado por padrão) e login na web e no desktop.
- **Integração com Notion:** seleção da base de dados, mapeamento de colunas, importação sob demanda e envio opcional das transações criadas, editadas ou excluídas no app, com resolução de conflitos.
- **Configurações:** perfil do usuário e definição do dia de início do mês financeiro.
- **Atualizações do app desktop:** verificação, download e instalação de novas versões diretamente em **Configurações**.

### Limitações atuais

- **Importação do Notion:** traz apenas páginas ainda não presentes no banco. Edições e exclusões feitas depois no Notion não chegam ao app.
- **Envio ao Notion:** só transações, desligado por padrão. Empréstimos não são enviados. Renomear uma categoria mudando só acentos ou maiúsculas não altera a opção no Notion: renomeie-a também lá.
- **Transferências entre contas próprias** contam como receita e despesa nos totais e gráficos.
- **Acesso por conta:** a API exige login, e cada conta vê só os próprios dados. Não exponha a porta `5130` na rede sem HTTPS.

## Pré-requisitos

- [.NET 11 SDK](https://dotnet.microsoft.com/)
- [Node.js](https://nodejs.org/) (com `npm`)
- PostgreSQL (local ou remoto)

## Instalação e Configuração

### 1. Clonar o repositório

```bash
git clone https://github.com/Caio-Mizohata/Controle-Gastos-Notion.git
cd Controle-Gastos-Notion
```

### 2. Criar o banco de dados PostgreSQL

Crie um banco vazio e aplique o schema inicial:

```bash
createdb controle_gastos
psql -d controle_gastos -f backend/database/schema.sql
```

Use o mesmo nome em `DB_NAME` no passo 4. O script cria o schema `money_os`, as tabelas, a view `vw_resumo_mensal` e os índices. Se você já usa uma versão anterior, siga [Atualizando de uma versão anterior](#atualizando-de-uma-versão-anterior).

### 3. Criar a integração no Notion

1. Acesse [notion.so/my-integrations](https://www.notion.so/my-integrations) e crie uma **integração interna** (*Internal integration*).
2. Copie o **Internal Integration Secret** (`ntn_...`).
3. Na sua base do Notion, abra **`...` → Connections / Conexões** e compartilhe a base com a integração.

### 4. Configurar variáveis de ambiente do backend

```bash
cp backend/.env.example backend/.env
```

Preencha em `backend/.env`:

- `DB_HOST` (padrão `localhost`), `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD` *(ou `ConnectionStrings__NotionFinanceiro`)*
- `Auth__AllowRegistration` *(`true` só para criar sua conta; depois volte para `false`)*

> **Atenção:** nunca faça commit de arquivos `.env`.

### 5. Instalar dependências

```bash
# Backend
dotnet restore backend/ControleGastos.slnx

# Frontend (web + Electron)
cd frontend
npm install
```

### 6. Criar a conta, conectar o Notion e mapear colunas

Com backend e frontend em execução:

1. Abra o app e clique em **Criar conta** (só aparece com `Auth__AllowRegistration=true`). Depois volte a opção para `false` e reinicie a API.
2. Acesse **Configurações → Integração com o Notion**.
3. Cole o token da integração e clique em **Conectar**.
4. Clique em **Carregar bases**, selecione a base e clique em **Salvar base**.
5. Revise o **Mapeamento de colunas** sugerido (Descrição, Data, Valor, Tipo, Banco, Categoria e valores de Tipo para receita) e clique em **Salvar mapeamento**.
6. Clique em **Sincronizar agora**.
7. Opcional: clique em **Ativar envio** para que as transações do app também sejam gravadas no Notion.

## Atualizando de uma versão anterior

Só para quem já tem um banco em uso. Instalações novas não precisam das migrações: o `schema.sql` já inclui tudo, mas executá-lo de novo **não** atualiza um banco existente.

1. Pare a API e faça um **backup** do banco.
2. Atualize o código com `git pull`.
3. Aplique, em ordem, só as migrações de `backend/database/migrations/` que faltam:

| Migração | Já foi aplicada se existir | Antes de aplicar |
|---|---|---|
| `001_auth.sql` | a tabela `money_os.usuarios` | — |
| `002_user_isolation.sql` | a coluna `user_id` em `money_os.ccn_transacoes` | ter exatamente **uma** conta, que ficará com os dados existentes |
| `003_notion_outbox.sql` | a tabela `money_os.notion_outbox` | — |

```bash
psql -v ON_ERROR_STOP=1 -d controle_gastos -f backend/database/migrations/003_notion_outbox.sql
```

4. Inicie a API.

Use o usuário dono das tabelas. Cada migração roda em uma transação: se der erro, nada muda.

> **Se faltar a `002`:** depois da `001`, inicie a API com `Auth__AllowRegistration=true`, crie a sua conta, pare a API, volte a opção para `false` e só então aplique a `002` e a `003`.

## Executando o Projeto

> **Importante:** a API .NET precisa estar ativa na porta `5130` tanto para a versão **web** quanto para a versão **desktop**.

### Backend (API .NET)

```bash
cd backend/src/ControleGastos.Api
dotnet run
```

- Health check: `http://localhost:5130/api/health`

### Frontend Web (Angular)

```bash
cd frontend
npm start
```

- Disponível em `http://localhost:4200` (proxy de `/api` → `http://localhost:5130`).

### Frontend Desktop (Electron)

```bash
cd frontend

# Desenvolvimento (Angular + Electron com hot reload)
npm run desktop:dev

# Build desempacotado para teste rápido (gera frontend/release/)
npm run desktop:build

# Gerar instalador (Windows NSIS no Windows; macOS .dmg arm64 em um Mac Apple Silicon; Linux .deb no Linux)
npm run desktop:dist
```

- Para apontar o app desktop para outra API, defina `CONTROLE_GASTOS_API_URL` (padrão: `http://localhost:5130`). Fora do próprio computador, o endereço precisa usar HTTPS.

### Servir a versão web em produção

Sirva o resultado de `npm run build` e o caminho `/api` na mesma origem, com HTTPS, e envie estes cabeçalhos (o app desktop já os aplica):

```text
Content-Security-Policy: default-src 'self'; script-src 'self'; connect-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'
X-Content-Type-Options: nosniff
Referrer-Policy: no-referrer
```

Inclua a origem do site em `Auth__AllowedOrigins__0` e o host da API em `AllowedHosts`.

Para rodar com Docker em um servidor próprio, atrás do Tailscale, siga [`deploy/homelab/README.md`](deploy/homelab/README.md).

## Publicar uma versão desktop

O workflow [`release-desktop.yml`](.github/workflows/release-desktop.yml) é disparado quando uma tag `v*` é enviada ao GitHub. Ele cria a release como rascunho, compila os instaladores do **Windows**, do **macOS** e do **Linux** (`.deb`), envia os arquivos a esse rascunho e só publica quando os oito estão lá. A tag precisa ser igual à versão de `frontend/package.json`. Se um build falhar, a release continua em rascunho: use **Re-run failed jobs** no Actions.

1. Atualize `version` em `frontend/package.json` e faça o commit.
2. Crie e envie a tag correspondente:

   ```bash
   git tag v1.4.2
   git push origin v1.4.2
   ```

3. Acompanhe a geração na aba **Actions → Release Desktop**.

No app instalado, as atualizações ficam em **Configurações → Atualizações do aplicativo**. No Windows o app baixa e instala; no Linux também, pedindo a senha de administrador; no macOS ele avisa da nova versão e abre a página de download.

### Instalar no macOS

1. Baixe o `.dmg`. Só há versão `arm64`, para Macs com Apple Silicon (Macs Intel não são suportados).
2. Arraste o app para **Aplicativos** e abra. O app não é assinado com certificado da Apple, então o macOS bloqueia a primeira abertura.
3. Libere em **Ajustes do Sistema → Privacidade e Segurança → Abrir Mesmo Assim**.

Depois de atualizar, o macOS pode pedir acesso às Chaves para ler a sessão salva.

Um app aberto pelo Finder não lê as variáveis do terminal. Para apontar para outra API, abra assim:

```bash
open -a "Controle de Gastos" --env CONTROLE_GASTOS_API_URL=https://sua-api.exemplo.com
```

### Instalar no Linux (Debian, Ubuntu, Linux Mint)

Só há versão `amd64` (64 bits, Intel/AMD). Baixe o `.deb` e, na pasta do download:

```bash
sudo apt install ./Controle-de-Gastos-1.4.2-amd64.deb
```

O app aparece no menu, em **Escritório**. Ele precisa da API rodando no próprio computador, ou de um endereço HTTPS em `CONTROLE_GASTOS_API_URL`. Para manter a sessão entre aberturas, o chaveiro do sistema precisa estar ativo (no Mint com Cinnamon já vem).

## Testes e Build

```bash
# Backend
cd backend
dotnet test

# Frontend
cd frontend
npm test
npm run test:electron
npm run build
```

Os testes não acessam o banco real nem a API do Notion. Os que precisam de PostgreSQL são ignorados sem `TEST_POSTGRES`, uma connection string definida como variável de ambiente ou em `backend/.env.test`.

> **Atenção:** esses testes apagam o schema `money_os`. Use um banco separado, com nome terminado em `_teste`.

## Estrutura do Projeto

```text
.github/workflows/               # release automática do app desktop
backend/
├── database/                    # schema inicial e migrações do PostgreSQL
├── src/ControleGastos.Api/
│   ├── Features/<Nome>/         # contratos, repositório (SQL) e rotas por feature
│   ├── Common/                  # conexão, períodos, logs e segurança
│   └── Program.cs               # DI e registro das rotas
└── tests/ControleGastos.Api.Tests/
frontend/
├── electron/                    # janela desktop, auto-update e ícones
├── libs/ui/                     # componentes spartan/ui
└── src/app/
    ├── core/                    # modelos, HTTP, stores e formatação
    ├── features/                # uma pasta por tela
    ├── layout/                  # menu lateral e cabeçalho
    └── shared/                  # componentes e gráficos reutilizáveis
```

O backend adota **Vertical Slice Architecture**, organizando o código por funcionalidade em vez de camadas técnicas.

## Onde ficam os dados

- **Movimentações:** PostgreSQL (`money_os`).
- **Perfil, preferências, senha (hash), token do Notion (cifrado), base selecionada e mapeamento:** tabela `money_os.usuarios`.
- **Chaves que cifram o token do Notion:** `~/.controle-gastos/keys` na máquina que executa a API (configurável via `DataProtection:KeysPath`).

## Documentação interna

- [`CLAUDE.md`](CLAUDE.md): mapa de rotas, endpoints, stores e componentes.
- [`backend/CLAUDE.md`](backend/CLAUDE.md): regras de banco, conversões e sincronização.
- [`frontend/CLAUDE.md`](frontend/CLAUDE.md): convenções do Angular.
