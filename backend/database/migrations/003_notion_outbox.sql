-- 003: fila de envio das transações ao Notion.
-- Pré-requisitos: backup e 002 aplicada. Aplicar antes de publicar o backend que a usa.
-- Tudo roda em uma transação: qualquer erro desfaz a migração inteira.

BEGIN;

ALTER TABLE money_os.usuarios
    ADD COLUMN IF NOT EXISTS notion_push_enabled BOOLEAN NOT NULL DEFAULT FALSE;

-- transaction_id não tem FK: o job de exclusão sobrevive à linha excluída.
CREATE TABLE IF NOT EXISTS money_os.notion_outbox (
    id BIGSERIAL PRIMARY KEY,
    user_id UUID NOT NULL REFERENCES money_os.usuarios(id) ON DELETE CASCADE,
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
    ON money_os.notion_outbox (user_id, transaction_id, id)
    WHERE status NOT IN ('done', 'cancelled');

CREATE INDEX IF NOT EXISTS idx_notion_outbox_deleted_pages
    ON money_os.notion_outbox (user_id, notion_page_id)
    WHERE operation = 'delete' AND status <> 'done';

CREATE UNIQUE INDEX IF NOT EXISTS ux_notion_outbox_processing
    ON money_os.notion_outbox (user_id, transaction_id)
    WHERE status = 'processing';

COMMIT;
