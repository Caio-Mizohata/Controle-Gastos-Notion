-- Schema inicial do Controle-Gastos (PostgreSQL)
-- Executar em um banco novo e vazio: psql -d <seu_banco> -f backend/database/schema.sql

CREATE SCHEMA IF NOT EXISTS money_os;

CREATE TABLE IF NOT EXISTS money_os.ccn_transacoes (
    id BIGSERIAL PRIMARY KEY,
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
    ON money_os.ccn_transacoes (notion_page_id)
    WHERE notion_page_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_ccn_transacoes_data_id
    ON money_os.ccn_transacoes (data_transacao DESC, id DESC);

CREATE INDEX IF NOT EXISTS idx_ccn_transacoes_categoria
    ON money_os.ccn_transacoes (categoria);

CREATE TABLE IF NOT EXISTS money_os.ccn_sync_logs (
    id BIGSERIAL PRIMARY KEY,
    modo TEXT NOT NULL,
    lidos_fonte INTEGER NOT NULL DEFAULT 0,
    inseridos_banco INTEGER NOT NULL DEFAULT 0,
    ignorados_existentes INTEGER NOT NULL DEFAULT 0,
    executado_em TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_ccn_sync_logs_executado_em
    ON money_os.ccn_sync_logs (executado_em DESC);

CREATE TABLE IF NOT EXISTS money_os.emprestimos (
    id BIGSERIAL PRIMARY KEY,
    notion_id UUID,
    despesa TEXT NOT NULL,
    data DATE NOT NULL,
    valor NUMERIC(14, 2) NOT NULL,
    categoria TEXT,
    tipo_pagamento TEXT,
    banco TEXT,
    pessoa TEXT,
    situacao TEXT NOT NULL DEFAULT 'Não Pago',
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS money_os.categorias (
    id TEXT NOT NULL,
    nome TEXT NOT NULL,
    scope TEXT NOT NULL CHECK (scope IN ('transaction', 'loan')),
    kind TEXT NOT NULL CHECK (kind IN ('income', 'expense', 'both')),
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    PRIMARY KEY (id, scope)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_categorias_nome_scope
    ON money_os.categorias (LOWER(TRIM(nome)), scope);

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
    ) AS total_despesas
FROM money_os.ccn_transacoes
GROUP BY DATE_TRUNC('month', data_transacao)::DATE;
