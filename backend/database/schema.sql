-- Schema inicial do Controle-Gastos (PostgreSQL)
-- Executar em um banco novo e vazio: psql -d <seu_banco> -f backend/database/schema.sql

CREATE SCHEMA IF NOT EXISTS money_os;

CREATE TABLE IF NOT EXISTS money_os.usuarios (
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
    notion_push_enabled BOOLEAN NOT NULL DEFAULT FALSE,
    notion_loan_database_id TEXT,
    notion_loan_database_name TEXT,
    notion_loan_column_mapping JSONB,
    notion_loan_push_enabled BOOLEAN NOT NULL DEFAULT FALSE,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_usuarios_email
    ON money_os.usuarios (LOWER(TRIM(email)));

-- token_hash = SHA-256 do token; o token em si nunca é gravado.
CREATE TABLE IF NOT EXISTS money_os.sessoes (
    token_hash TEXT PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES money_os.usuarios(id) ON DELETE CASCADE,
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    expira_em TIMESTAMPTZ NOT NULL,
    expira_max_em TIMESTAMPTZ NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_sessoes_user_id ON money_os.sessoes (user_id);
CREATE INDEX IF NOT EXISTS idx_sessoes_expira_em ON money_os.sessoes (expira_em);

CREATE TABLE IF NOT EXISTS money_os.ccn_transacoes (
    id BIGSERIAL PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES money_os.usuarios(id) ON DELETE RESTRICT,
    notion_page_id UUID,
    data_transacao DATE NOT NULL,
    descricao TEXT NOT NULL,
    tipo TEXT NOT NULL,
    valor NUMERIC(14, 2) NOT NULL,
    banco TEXT NOT NULL DEFAULT 'Não informado',
    categoria TEXT NOT NULL DEFAULT 'Sem categoria',
    origem TEXT NOT NULL DEFAULT 'app',
    notion_created_at TIMESTAMPTZ,
    notion_last_edited_at TIMESTAMPTZ,
    synced_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_ccn_transacoes_notion_page_id
    ON money_os.ccn_transacoes (user_id, notion_page_id)
    WHERE notion_page_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_ccn_transacoes_user_data
    ON money_os.ccn_transacoes (user_id, data_transacao DESC, id DESC);

CREATE INDEX IF NOT EXISTS idx_ccn_transacoes_user_categoria
    ON money_os.ccn_transacoes (user_id, categoria);

CREATE TABLE IF NOT EXISTS money_os.ccn_sync_logs (
    id BIGSERIAL PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES money_os.usuarios(id) ON DELETE RESTRICT,
    modo TEXT NOT NULL,
    lidos_fonte INTEGER NOT NULL DEFAULT 0,
    inseridos_banco INTEGER NOT NULL DEFAULT 0,
    ignorados_existentes INTEGER NOT NULL DEFAULT 0,
    executado_em TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_ccn_sync_logs_user_executado_em
    ON money_os.ccn_sync_logs (user_id, executado_em DESC);

CREATE TABLE IF NOT EXISTS money_os.emprestimos (
    id BIGSERIAL PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES money_os.usuarios(id) ON DELETE RESTRICT,
    notion_id UUID,
    despesa TEXT NOT NULL,
    data DATE NOT NULL,
    valor NUMERIC(14, 2) NOT NULL,
    categoria TEXT,
    tipo_pagamento TEXT,
    banco TEXT,
    pessoa TEXT,
    situacao TEXT NOT NULL DEFAULT 'Não Pago',
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    CONSTRAINT emprestimos_user_notion_id_key UNIQUE (user_id, notion_id)
);

CREATE INDEX IF NOT EXISTS idx_emprestimos_user_data
    ON money_os.emprestimos (user_id, data DESC, id DESC);

CREATE TABLE IF NOT EXISTS money_os.categorias (
    user_id UUID NOT NULL REFERENCES money_os.usuarios(id) ON DELETE RESTRICT,
    id TEXT NOT NULL,
    nome TEXT NOT NULL,
    scope TEXT NOT NULL CHECK (scope IN ('transaction', 'loan')),
    kind TEXT NOT NULL CHECK (kind IN ('income', 'expense', 'both')),
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    PRIMARY KEY (user_id, id, scope)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_categorias_nome_scope
    ON money_os.categorias (user_id, LOWER(TRIM(nome)), scope);

-- Fila de envio ao Notion. transaction_id é o id da transação ou do empréstimo, conforme entity.
-- Não tem FK: o job de exclusão sobrevive à linha excluída.
CREATE TABLE IF NOT EXISTS money_os.notion_outbox (
    id BIGSERIAL PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES money_os.usuarios(id) ON DELETE CASCADE,
    entity TEXT NOT NULL DEFAULT 'transaction' CHECK (entity IN ('transaction', 'loan')),
    transaction_id BIGINT NOT NULL,
    notion_page_id UUID,
    notion_database_id TEXT NOT NULL,
    operation TEXT NOT NULL CHECK (operation IN ('create', 'update', 'delete')),
    status TEXT NOT NULL DEFAULT 'pending' CHECK (status IN
        ('pending', 'processing', 'paused', 'conflict', 'failed', 'done', 'cancelled')),
    expected_valor NUMERIC(14, 2),
    changed_fields TEXT[] NOT NULL DEFAULT '{}',
    force_overwrite BOOLEAN NOT NULL DEFAULT FALSE,
    sent_at TIMESTAMPTZ,
    sent_snapshot JSONB,
    attempts INTEGER NOT NULL DEFAULT 0,
    next_attempt_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    last_error TEXT,
    created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    updated_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_notion_outbox_due
    ON money_os.notion_outbox (next_attempt_at, id)
    WHERE status IN ('pending', 'processing');

CREATE INDEX IF NOT EXISTS idx_notion_outbox_user_tx
    ON money_os.notion_outbox (user_id, entity, transaction_id, id)
    WHERE status NOT IN ('done', 'cancelled');

CREATE INDEX IF NOT EXISTS idx_notion_outbox_deleted_pages
    ON money_os.notion_outbox (user_id, notion_page_id)
    WHERE operation = 'delete' AND status <> 'done';

CREATE UNIQUE INDEX IF NOT EXISTS ux_notion_outbox_processing
    ON money_os.notion_outbox (user_id, entity, transaction_id)
    WHERE status = 'processing';

CREATE OR REPLACE VIEW money_os.vw_resumo_mensal AS
SELECT
    DATE_TRUNC('month', data_transacao)::DATE AS mes_referencia,
    COALESCE(
        SUM(ABS(valor)) FILTER (WHERE LOWER(TRIM(tipo)) IN ('receita', 'entrada', 'income')),
        0
    ) AS total_receitas,
    COALESCE(
        SUM(ABS(valor)) FILTER (WHERE LOWER(TRIM(tipo)) NOT IN ('receita', 'entrada', 'income')),
        0
    ) AS total_despesas,
    user_id
FROM money_os.ccn_transacoes
GROUP BY user_id, DATE_TRUNC('month', data_transacao)::DATE;
