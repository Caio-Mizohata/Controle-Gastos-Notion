# Simulando um homelab

Este guia monta em um só computador, com Docker, o que um homelab teria: uma rede compartilhada, um PostgreSQL, um proxy com HTTPS e o Controle de Gastos.

```text
Navegador ──HTTPS──> Caddy-Server
    └──> controle-gastos-web (nginx: Angular e /api)
             └──> controle-gastos-api ──> Postgres-Server
```

Você precisa do [Docker](https://docs.docker.com/get-started/get-docker/) com Compose e da porta `443` livre.

> **Atenção:** não rode este guia em um servidor que já tenha o app ou containers com esses nomes.

## 1. Baixar o projeto

```bash
git clone https://github.com/Caio-Mizohata/Controle-Gastos-Notion.git
cd Controle-Gastos-Notion
```

## 2. Criar a rede e o banco

Troque `troque_esta_senha` por uma senha sua:

```bash
docker network create --subnet 172.20.0.0/16 server_network
docker run -d --name Postgres-Server --network server_network -e POSTGRES_USER=controle_gastos -e POSTGRES_PASSWORD=troque_esta_senha -e POSTGRES_DB=Notion_Financeiro -v homelab_postgres:/var/lib/postgresql/data postgres:17
```

Espere alguns segundos até o banco iniciar e crie as tabelas:

```bash
docker cp backend/database/schema.sql Postgres-Server:/tmp/schema.sql
docker exec Postgres-Server psql -v ON_ERROR_STOP=1 -U controle_gastos -d Notion_Financeiro -f /tmp/schema.sql
```

## 3. Configurar

```bash
cd deploy/homelab
cp .env.example .env
```

No `.env`, altere estes valores e mantenha os outros:

```text
GASTOS_HOST=gastos.localhost
DB_PASSWORD=troque_esta_senha
ALLOW_REGISTRATION=true
```

A senha é a mesma do passo 2.

## 4. Subir o app

```bash
docker compose up -d --build
docker exec controle-gastos-web wget -qO- http://127.0.0.1/api/health
```

A resposta deve trazer `"database":"connected"`. Se o comando falhar, espere alguns segundos e tente de novo.

## 5. Ligar o HTTPS

```bash
docker run -d --name Caddy-Server --network server_network -p 127.0.0.1:443:443 caddy:2 caddy reverse-proxy --from https://gastos.localhost --to controle-gastos-web:80 --internal-certs --disable-redirects
```

Abra `https://gastos.localhost`. O navegador avisa que o certificado não é confiável, porque ele foi gerado pelo próprio Caddy: nesta simulação, pode continuar.

## 6. Criar a conta

1. Clique em **Criar conta**.
2. Volte `ALLOW_REGISTRATION` para `false` no `.env`.
3. Rode `docker compose up -d` para aplicar.

Para conectar o Notion, siga o [README principal](../../README.md#conectar-o-notion). O envio de transações e empréstimos também exige `NOTION_SYNC_WORKER=true` no `.env`.

> **Atenção:** duas cópias do mesmo banco com o envio ligado podem duplicar lançamentos no Notion.

## Manutenção

Execute em `deploy/homelab`.

| Tarefa | Comando |
|---|---|
| Ver os logs da API | `docker logs --tail 50 controle-gastos-api` |
| Aplicar mudanças do `.env` | `docker compose up -d` |
| Redefinir uma senha esquecida | `docker exec -it controle-gastos-api dotnet ControleGastos.Api.dll reset-password <email>` |

- **Atualizar:** faça backup, rode `git pull`, aplique as [migrações novas](../../README.md#atualizando-de-uma-versão-anterior) e rode `docker compose up -d --build`.
- **Backup:** copie o banco e as chaves que cifram o token do Notion:

  ```bash
  docker exec Postgres-Server pg_dump -U controle_gastos -Fc -f /tmp/gastos.dump Notion_Financeiro
  docker cp Postgres-Server:/tmp/gastos.dump ../../../gastos.dump
  docker cp controle-gastos-api:/keys ../../../gastos-keys
  ```

  Os dois ficam ao lado da pasta do projeto, fora do repositório. Guarde-os em local seguro.

## Encerrar a simulação

Para parar sem perder os dados:

```bash
docker compose stop
docker stop Caddy-Server Postgres-Server
```

Para voltar, use `docker start Postgres-Server Caddy-Server` e `docker compose start`.

Para apagar tudo, **inclusive os dados**:

```bash
docker compose down -v
docker rm -f Caddy-Server Postgres-Server
docker volume rm homelab_postgres
docker network rm server_network
```

## Em um homelab de verdade

O app só funciona com HTTPS. Troque o Caddy local por um proxy com certificado válido, ligado à `server_network`, e use o endereço real em `GASTOS_HOST`. Se a sua `server_network` não usar a faixa `172.20.0.0/16`, ajuste `set_real_ip_from` em `frontend/nginx.conf`. Se a faixa `172.30.50.0/24` já estiver em uso, troque-a no `compose.yaml`, junto com `ipv4_address` e `Auth__KnownProxies__0`.
