-- 001: usuários e sessões. Só cria tabelas novas; não altera as existentes.
-- Aplicar manualmente, com backup: psql -v ON_ERROR_STOP=1 -d <banco> -f 001_auth.sql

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

CREATE UNIQUE INDEX ux_usuarios_email
    ON money_os.usuarios (LOWER(TRIM(email)));

-- token_hash = SHA-256 do token; o token em si nunca é gravado.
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
