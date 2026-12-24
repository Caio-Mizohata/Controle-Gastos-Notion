-- 002: isolamento por usuário. Associa todos os dados existentes a uma conta.
-- Pré-requisitos: backup, 001 aplicada, conta do dono criada e API parada.
-- Executar o arquivo inteiro, no psql ou no DataGrip, com o usuário dono das tabelas.
-- Tudo roda em uma transação: qualquer erro desfaz a migração inteira.

BEGIN;

-- Usa a única conta cadastrada como dona dos dados; com zero ou mais de uma, para aqui.
DO $$
DECLARE dono UUID;
BEGIN
    SELECT id INTO STRICT dono FROM money_os.usuarios;
    PERFORM set_config('cg.owner_id', dono::TEXT, true);
END $$;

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
    ADD COLUMN user_id UUID NOT NULL DEFAULT current_setting('cg.owner_id')::UUID
        REFERENCES money_os.usuarios(id) ON DELETE RESTRICT;
ALTER TABLE money_os.ccn_transacoes ALTER COLUMN user_id DROP DEFAULT;

ALTER TABLE money_os.ccn_sync_logs
    ADD COLUMN user_id UUID NOT NULL DEFAULT current_setting('cg.owner_id')::UUID
        REFERENCES money_os.usuarios(id) ON DELETE RESTRICT;
ALTER TABLE money_os.ccn_sync_logs ALTER COLUMN user_id DROP DEFAULT;

ALTER TABLE money_os.emprestimos
    ADD COLUMN user_id UUID NOT NULL DEFAULT current_setting('cg.owner_id')::UUID
        REFERENCES money_os.usuarios(id) ON DELETE RESTRICT;
ALTER TABLE money_os.emprestimos ALTER COLUMN user_id DROP DEFAULT;

ALTER TABLE money_os.categorias
    ADD COLUMN user_id UUID NOT NULL DEFAULT current_setting('cg.owner_id')::UUID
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

-- Remove a unicidade global de notion_page_id, qualquer que seja o nome; ela é
-- recriada logo abaixo por usuário.
DO $$
DECLARE r RECORD;
BEGIN
    FOR r IN
        SELECT i.indexrelid::regclass::TEXT AS indice, c.conname
        FROM pg_index i
        JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attname = 'notion_page_id'
        LEFT JOIN pg_constraint c ON c.conindid = i.indexrelid AND c.contype = 'u'
        WHERE i.indrelid = 'money_os.ccn_transacoes'::regclass
            AND i.indisunique AND NOT i.indisprimary
            AND i.indnatts = 1 AND i.indkey[0] = a.attnum
    LOOP
        IF r.conname IS NOT NULL THEN
            EXECUTE 'ALTER TABLE money_os.ccn_transacoes DROP CONSTRAINT ' || quote_ident(r.conname);
        ELSE
            EXECUTE 'DROP INDEX ' || r.indice;
        END IF;
    END LOOP;
END $$;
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

-- notion_id de empréstimos: a unicidade passa a ser por usuário.
ALTER TABLE money_os.emprestimos DROP CONSTRAINT IF EXISTS emprestimos_notion_id_key;
DROP INDEX IF EXISTS money_os.emprestimos_notion_id_key;
ALTER TABLE money_os.emprestimos
    ADD CONSTRAINT emprestimos_user_notion_id_key UNIQUE (user_id, notion_id);

CREATE INDEX idx_emprestimos_user_data
    ON money_os.emprestimos (user_id, data DESC, id DESC);

-- user_id fica no final: CREATE OR REPLACE só aceita colunas novas ali, e assim
-- as permissões já concedidas na view são mantidas.
-- Bancos mais antigos têm a coluna valor_efetivo e uma view com mais colunas,
-- que precisam ser mantidas.
DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'money_os' AND table_name = 'ccn_transacoes' AND column_name = 'valor_efetivo'
    ) THEN
        CREATE OR REPLACE VIEW money_os.vw_resumo_mensal AS
        SELECT
            date_trunc('month'::text, data_transacao::timestamp with time zone)::date AS mes_referencia,
            COALESCE(sum(valor) FILTER (WHERE tipo::text = 'Receita'::text), 0::numeric)::numeric(12,2) AS total_receitas,
            COALESCE(sum(valor) FILTER (WHERE tipo::text = 'Despesa'::text), 0::numeric)::numeric(12,2) AS total_despesas,
            COALESCE(sum(valor_efetivo), 0::numeric)::numeric(12,2) AS saldo_mensal,
            count(*) AS qtd_lancamentos,
            user_id
        FROM money_os.ccn_transacoes
        GROUP BY user_id, (date_trunc('month'::text, data_transacao::timestamp with time zone)::date)
        ORDER BY (date_trunc('month'::text, data_transacao::timestamp with time zone)::date) DESC;
    ELSE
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
    END IF;
END $$;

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
