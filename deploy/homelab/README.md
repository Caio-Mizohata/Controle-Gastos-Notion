# Controle de Gastos no homelab

```text
Dispositivo na tailnet ──HTTPS──> Tailscale Service (svc:gastos)
    └──> controle-gastos-web (nginx: Angular e /api)
             └──> controle-gastos-api (API + envio ao Notion) ──> Postgres-Server
```

Nada é publicado no host, e o Nginx compartilhado do servidor não muda. Execute os comandos no servidor.

## 1. Banco

No `Postgres-Server`, crie um usuário e um banco só para o app (o `\password` pede a senha sem gravá-la no histórico):

```bash
docker exec -it Postgres-Server sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
```

```sql
CREATE ROLE controle_gastos LOGIN;
\password controle_gastos
CREATE DATABASE "Notion_Financeiro" OWNER controle_gastos;
```

- **Banco novo:** aplique o schema a partir da raiz do repositório:

  ```bash
  docker exec -i Postgres-Server psql -v ON_ERROR_STOP=1 -U controle_gastos -d Notion_Financeiro < backend/database/schema.sql
  ```

- **Dados existentes:** não aplique o schema. Pare a API antiga, faça um `pg_dump` do schema `money_os` com `--no-owner --no-privileges`, restaure como `controle_gastos` e compare a contagem de linhas de cada tabela. O servidor usa PostgreSQL 14: ensaie antes em um banco de teste se a origem for mais nova.

## 2. Configuração

```bash
cd deploy/homelab
cp .env.example .env && chmod 600 .env
```

Preencha o `.env`. Deixe `NOTION_SYNC_WORKER=false` por enquanto.

## 3. Subir

```bash
docker compose up -d --build
docker compose ps
```

`controle-gastos-web` deve ficar `healthy`. Isso não garante o banco; confira se aparece `"database":"connected"`:

```bash
docker exec controle-gastos-web wget -qO- http://127.0.0.1/api/health
```

Se a sub-rede `172.30.50.0/24` já existir no servidor, troque-a no `compose.yaml` junto com `ipv4_address` e `Auth__KnownProxies__0`.

## 4. HTTPS pelo Tailscale

O login exige HTTPS. No painel do Tailscale, ative **HTTPS Certificates** (em DNS) e crie o Service `gastos` com a porta `tcp:443`. Depois:

```bash
docker exec Tailscale-Server tailscale serve --service=svc:gastos --https=443 http://controle-gastos-web:80
```

Aprove o host no painel, se for pedido, e libere o Service nas regras de acesso. O app fica em `https://gastos.<sua-tailnet>.ts.net`, o mesmo endereço de `GASTOS_HOST`.

## 5. Conta e Notion

1. **Banco novo:** use `ALLOW_REGISTRATION=true`, rode `docker compose up -d`, crie a conta e volte para `false`.
2. Reconecte o Notion em Configurações. O token salvo em outra máquina não pode ser lido aqui, porque as chaves são outras.
3. Encerre de vez a API antiga. Só então use `NOTION_SYNC_WORKER=true` e rode `docker compose up -d`. **Duas cópias do banco com o envio ligado gravam em dobro no Notion.**

App desktop: defina `CONTROLE_GASTOS_API_URL=https://gastos.<sua-tailnet>.ts.net`.

## Manutenção

- **Atualizar:** faça backup, `git pull`, aplique as migrações novas e rode `docker compose up -d --build`.
- **Uma instância só da API:** o limite de tentativas de login e o aviso ao worker ficam na memória dela.
- **Backup:** copie para fora do servidor o banco e o volume `controle_gastos_keys`. Nunca use `docker compose down -v`: ele apaga as chaves.

  ```bash
  docker exec Postgres-Server pg_dump -U controle_gastos -Fc Notion_Financeiro > gastos-$(date +%F).dump
  ```

- **Senha esquecida:** `docker exec -it controle-gastos-api dotnet ControleGastos.Api.dll reset-password <email>`
