# Controle-Gastos-Notion

Aplicação de gerenciamento de finanças pessoais com integração ao Notion.

- **Backend:** ASP.NET Core Minimal API (.NET 11) + Dapper/Npgsql (PostgreSQL)
- **Frontend:** Angular 22 + Tailwind CSS + spartan/ui
- **Desktop:** Electron + electron-builder (Windows e macOS)

## Funcionalidades

- **Visão geral**, com navegação por mês: totais de receitas e despesas com linha de tendência, receitas × despesas dos últimos 6 meses, despesas por categoria, ritmo de gastos comparado ao mês anterior, ranking de categorias, calendário de gastos e maiores gastos do mês. Os gráficos mostram os valores ao passar o mouse.
- **Movimentações, Receitas e Despesas:** consultar, criar, editar e excluir.
- **Notion:** escolha da base, mapeamento de colunas e importação das movimentações.
- **Configurações:** perfil e dia em que o mês financeiro começa.
- **Atualização do app desktop:** verifica, baixa e instala novas versões pela tela de Configurações.

### Limitações atuais

- **Empréstimos e Categorias:** as telas existem, mas a API ainda não grava. Categorias são só leitura, tiradas das movimentações, e a lista de empréstimos vem sempre vazia.
- **Sincronização de mão única:** importa do Notion só as páginas que ainda não existem no banco. Edições e exclusões feitas no Notion depois disso não são refletidas, e nada é enviado ao Notion.
- **Transferências entre contas próprias** contam como receita e despesa nos totais e gráficos.
- **A API não tem autenticação.** A senha cadastrada em Configurações não protege as rotas; use apenas na sua máquina e não exponha a porta `5130` na rede.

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

Crie um banco novo e vazio e execute o script de schema:

```bash
createdb controle_gastos
psql -d controle_gastos -f backend/database/schema.sql
```

Use o mesmo nome de banco em `DB_NAME` no passo 4. O script cria o schema `money_os` com as tabelas `ccn_transacoes`, `ccn_sync_logs`, a view `vw_resumo_mensal` e os índices necessários.

### 3. Criar a integração no Notion

1. Acesse [notion.so/my-integrations](https://www.notion.so/my-integrations) e crie uma **integração interna** (*Internal integration*).
2. Copie o **Internal Integration Secret** (começa com `ntn_...`).
3. Abra a sua base de movimentações no Notion, clique em **`...` → Connections / Conexões** e compartilhe a base com a integração criada.

### 4. Configurar variáveis de ambiente do backend

Copie o arquivo de exemplo e preencha com suas credenciais locais:

```bash
cp backend/.env.example backend/.env
```

Variáveis esperadas em `backend/.env`:

- `DB_HOST` (padrão `localhost`), `DB_PORT`, `DB_NAME`, `DB_USER`, `DB_PASSWORD` *(ou `ConnectionStrings__NotionFinanceiro`)*
- `NOTION_DATABASE_ID` *(opcional se você escolher a base diretamente na tela de Configurações)*

> Nunca faça commit de arquivos `.env`.

### 5. Instalar dependências

```bash
# Backend
dotnet restore backend/ControleGastos.slnx

# Frontend (web + Electron)
cd frontend
npm install
```

### 6. Conectar o Notion e mapear colunas

Com o backend e o frontend rodando:

1. Abra **Configurações → Integração com o Notion**.
2. Cole o token da integração e clique em **Conectar**.
3. Clique em **Carregar bases**, escolha a sua base e clique em **Salvar base**.
4. Confira o **Mapeamento de colunas** sugerido (Descrição, Data, Valor, Tipo, Banco, Categoria e quais valores de Tipo representam receita) e clique em **Salvar mapeamento**.
5. Clique em **Sincronizar agora** para importar as movimentações.

## Executando o Projeto

> A API .NET roda separadamente na porta `5130` e precisa estar ativa tanto para a versão web quanto para a versão desktop.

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

- Abre em `http://localhost:4200` com proxy de `/api` para `http://localhost:5130`.

### Frontend Desktop (Electron)

```bash
cd frontend

# Desenvolvimento (sobe Angular + Electron com hot reload)
npm run desktop:dev

# Build desempacotado para teste rápido (gera frontend/release/)
npm run desktop:build

# Gerar instalador (Windows NSIS no Windows; macOS .dmg arm64/x64 em um Mac)
npm run desktop:dist
```

- Para apontar o app desktop para outro endereço de API, defina a variável `CONTROLE_GASTOS_API_URL` (padrão: `http://localhost:5130`).

## Publicar uma versão desktop

O workflow [`release-desktop.yml`](.github/workflows/release-desktop.yml) roda quando uma tag `v*` é enviada ao GitHub. Ele gera o instalador do **Windows** e o envia ao GitHub Releases. O `.dmg` do macOS não é gerado pelo workflow; use `npm run desktop:dist` em um Mac.

1. Atualize `version` em `frontend/package.json` e faça o commit.
2. Crie e envie a tag com o mesmo número:

   ```bash
   git tag v1.0.1
   git push origin v1.0.1
   ```

3. Quando o workflow terminar, abra a release em **Releases** no GitHub. O electron-builder a cria como rascunho por padrão: publique-a para que os apps instalados a encontrem.

O repositório que recebe as releases, e onde o app procura atualizações, é o de `build.publish` em `frontend/package.json`. No app instalado, a atualização fica em **Configurações → Atualizações do aplicativo**.

## Testes e Build

```bash
# Testes do backend
cd backend
dotnet test

# Testes e build de produção do frontend
cd frontend
npm test
npm run build
```

Os testes não acessam o banco real nem a API do Notion.

## Estrutura do projeto

```
.github/workflows/               # release do app desktop
backend/
├── database/schema.sql          # schema inicial do PostgreSQL
├── src/ControleGastos.Api/
│   ├── Features/<Nome>/         # contratos, repositório (SQL) e rotas de cada funcionalidade
│   ├── Common/                  # conexão, períodos, logs e segurança
│   └── Program.cs               # injeção de dependência e registro das rotas
└── tests/ControleGastos.Api.Tests/
frontend/
├── electron/                    # janela desktop, atualização e ícones
├── libs/ui/                     # componentes spartan/ui
└── src/app/
    ├── core/                    # modelos, chamadas HTTP, stores e formatação
    ├── features/                # uma pasta por tela
    ├── layout/                  # menu lateral e cabeçalho
    └── shared/                  # componentes e gráficos reutilizados
```

O backend segue **Vertical Slice Architecture**: o código é organizado por funcionalidade, e não por camada técnica.

## Onde ficam os dados

- **Movimentações:** no PostgreSQL.
- **Perfil, preferências, senha (hash), token do Notion (cifrado), base escolhida e mapeamento:** em `~/.controle-gastos/app-state.json`, na máquina que roda a API. O caminho pode ser alterado com a configuração `AppState:Path`.

## Documentação

- [`CLAUDE.md`](CLAUDE.md): mapa de rotas, endpoints, stores e componentes, também usado por agentes de IA.
- [`backend/CLAUDE.md`](backend/CLAUDE.md): regras do banco, conversões e sincronização.
- [`frontend/CLAUDE.md`](frontend/CLAUDE.md): convenções do Angular.
