-- 004: envio dos empréstimos ao Notion, em uma base separada das movimentações.
-- Pré-requisitos: backup e 003 aplicada. Aplicar antes de publicar o backend que a usa.
-- Tudo roda em uma transação: qualquer erro desfaz a migração inteira.

BEGIN;

ALTER TABLE money_os.usuarios
    ADD COLUMN notion_loan_database_id TEXT,
    ADD COLUMN notion_loan_database_name TEXT,
    ADD COLUMN notion_loan_column_mapping JSONB,
    ADD COLUMN notion_loan_push_enabled BOOLEAN NOT NULL DEFAULT FALSE;

-- Transações e empréstimos podem ter o mesmo id.
ALTER TABLE money_os.notion_outbox
    ADD COLUMN entity TEXT NOT NULL DEFAULT 'transaction'
        CHECK (entity IN ('transaction', 'loan'));

DROP INDEX money_os.idx_notion_outbox_user_tx;
CREATE INDEX idx_notion_outbox_user_tx
    ON money_os.notion_outbox (user_id, entity, transaction_id, id)
    WHERE status NOT IN ('done', 'cancelled');

DROP INDEX money_os.ux_notion_outbox_processing;
CREATE UNIQUE INDEX ux_notion_outbox_processing
    ON money_os.notion_outbox (user_id, entity, transaction_id)
    WHERE status = 'processing';

COMMIT;
