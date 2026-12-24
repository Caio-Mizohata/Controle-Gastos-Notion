-- 002: isolamento por usuário. Associa todos os dados existentes a uma conta.
-- Pré-requisitos: backup, 001 aplicada, conta do dono criada e API parada.
-- Executar com o mesmo usuário dono das tabelas:
--   psql -v ON_ERROR_STOP=1 -v owner_id=<UUID do dono> -d <banco> -f 002_user_isolation.sql
-- Tudo roda em uma transação: qualquer erro desfaz a migração inteira.

BEGIN;

-- Recente: pode ainda não existir no banco.
CREATE TABLE IF NOT EXISTS money_os.categorias (
    id TEXT NOT NULL,
    nome TEXT NOT NULL,
    scope TEXT NOT NULL CHECK (scope IN ('transaction', 'loan')),
    kind TEXT NOT NULL CHECK (kind IN ('income', 'expense', 'both')),
    criado_em TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    PRIMARY KEY (id, scope)
);

-- O DEFAULT preenche as linhas existentes e é removido em seguida, para que um
-- INSERT sem user_id falhe.
ALTER TABLE money_os.ccn_transacoes
    ADD COLUMN user_id UUID NOT NULL DEFAULT :'owner_id'
        REFERENCES money_os.usuarios(id) ON DELETE RESTRICT;
ALTER TABLE money_os.ccn_transacoes ALTER COLUMN user_id DROP DEFAULT;

ALTER TABLE money_os.ccn_sync_logs
    ADD COLUMN user_id UUID NOT NULL DEFAULT :'owner_id'
        REFERENCES money_os.usuarios(id) ON DELETE RESTRICT;
ALTER TABLE money_os.ccn_sync_logs ALTER COLUMN user_id DROP DEFAULT;

ALTER TABLE money_os.emprestimos
    ADD COLUMN user_id UUID NOT NULL DEFAULT :'owner_id'
        REFERENCES money_os.usuarios(id) ON DELETE RESTRICT;
ALTER TABLE money_os.emprestimos ALTER COLUMN user_id DROP DEFAULT;

ALTER TABLE money_os.categorias
    ADD COLUMN user_id UUID NOT NULL DEFAULT :'owner_id'
        REFERENCES money_os.usuarios(id) ON DELETE RESTRICT;
ALTER TABLE money_os.categorias ALTER COLUMN user_id DROP DEFAULT;

-- Chave primária de categorias (o nome da constraint pode variar).
DO $$
DECLARE pk TEXT;
BEGIN
    SELECT conname INTO STRICT pk
    FROM pg_constraint
    WHERE conrelid = 'money_os.categorias'::regclass AND contype = 'p';
    EXECUTE format('ALTER TABLE money_os.categorias DROP CONSTRAINT %I', pk);
END $$;
ALTER TABLE money_os.categorias ADD PRIMARY KEY (user_id, id, scope);

DROP INDEX IF EXISTS money_os.ux_categorias_nome_scope;
CREATE UNIQUE INDEX ux_categorias_nome_scope
    ON money_os.categorias (user_id, LOWER(TRIM(nome)), scope);

DROP INDEX IF EXISTS money_os.ux_ccn_transacoes_notion_page_id;
CREATE UNIQUE INDEX ux_ccn_transacoes_notion_page_id
    ON money_os.ccn_transacoes (user_id, notion_page_id)
    WHERE notion_page_id IS NOT NULL;

DROP INDEX IF EXISTS money_os.idx_ccn_transacoes_data_id;
CREATE INDEX idx_ccn_transacoes_user_data
    ON money_os.ccn_transacoes (user_id, data_transacao DESC, id DESC);

DROP INDEX IF EXISTS money_os.idx_ccn_transacoes_categoria;
CREATE INDEX idx_ccn_transacoes_user_categoria
    ON money_os.ccn_transacoes (user_id, categoria);

DROP INDEX IF EXISTS money_os.idx_ccn_sync_logs_executado_em;
CREATE INDEX idx_ccn_sync_logs_user_executado_em
    ON money_os.ccn_sync_logs (user_id, executado_em DESC);

CREATE INDEX idx_emprestimos_user_data
    ON money_os.emprestimos (user_id, data DESC, id DESC);

-- user_id fica no final: CREATE OR REPLACE só aceita colunas novas ali, e assim
-- as permissões já concedidas na view são mantidas.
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

-- Uma regra única sem user_id (além da PK por id) faria um usuário bloquear o outro.
DO $$
DECLARE sobra TEXT;
BEGIN
    SELECT string_agg(i.indexrelid::regclass::TEXT, ', ') INTO sobra
    FROM pg_index i
    JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attname = 'user_id'
    WHERE i.indrelid IN (
            'money_os.ccn_transacoes'::regclass,
            'money_os.ccn_sync_logs'::regclass,
            'money_os.emprestimos'::regclass,
            'money_os.categorias'::regclass)
        AND i.indisunique
        AND NOT i.indisprimary
        AND NOT a.attnum = ANY (i.indkey);
    IF sobra IS NOT NULL THEN
        RAISE EXCEPTION 'Índices únicos sem user_id: %. Revise antes de migrar.', sobra;
    END IF;
END $$;

-- Comparar com os valores anotados antes da migração.
SELECT 'ccn_transacoes' AS tabela, COUNT(*) AS linhas, SUM(valor) AS soma FROM money_os.ccn_transacoes
UNION ALL SELECT 'emprestimos', COUNT(*), SUM(valor) FROM money_os.emprestimos
UNION ALL SELECT 'categorias', COUNT(*), NULL FROM money_os.categorias
UNION ALL SELECT 'ccn_sync_logs', COUNT(*), NULL FROM money_os.ccn_sync_logs;

COMMIT;
