using Dapper;
using Npgsql;

namespace ControleGastos.Api.Tests;

[Collection(PostgresCollection.Name)]
public sealed class MigrationTests(PostgresFixture db)
{
    private const string OwnerId = "aaaaaaaa-0000-0000-0000-000000000001";

    private const string SeedSql = """
        INSERT INTO money_os.ccn_transacoes (notion_page_id, data_transacao, descricao, tipo, valor)
        VALUES
            (gen_random_uuid(), '2026-11-10', 'Mercado', 'Despesa', 123.45),
            (NULL, '2026-12-05', 'Salário', 'Receita', 5000.10);
        INSERT INTO money_os.emprestimos (despesa, data, valor) VALUES ('Almoço', '2026-12-01', 32.90);
        INSERT INTO money_os.ccn_sync_logs (modo) VALUES ('pull');
        """;

    private const string OwnerSql = $"""
        INSERT INTO money_os.usuarios (id, nome, email, senha_hash)
        VALUES ('{OwnerId}', 'Dono', 'dono@exemplo.com', 'x');
        """;

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Migrations_KeepDataAndMatchFreshSchema(bool categoriesTableExists)
    {
        await db.ExecuteAsync(PostgresFixture.DropSchemaSql + PostgresFixture.ReadSql("schema_v0.sql") + SeedSql);
        await db.ExecuteAsync(categoriesTableExists
            ? "INSERT INTO money_os.categorias (id, nome, scope, kind) VALUES ('cat-casa', 'Casa', 'transaction', 'expense')"
            : "DROP TABLE money_os.categorias");
        await db.ExecuteAsync(PostgresFixture.ReadSql("001_auth.sql"));
        await db.ExecuteAsync(OwnerSql);

        await db.ExecuteAsync(ReadIsolationMigration());
        await db.ExecuteAsync(PostgresFixture.ReadSql("003_notion_outbox.sql"));
        await db.ExecuteAsync(PostgresFixture.ReadSql("004_notion_loans.sql"));

        await using (var connection = await db.OpenConnectionAsync())
        {
            Assert.Equal(5123.55m, await connection.ExecuteScalarAsync<decimal>(
                "SELECT SUM(valor) FROM money_os.ccn_transacoes WHERE user_id = @Id", new { Id = Guid.Parse(OwnerId) }));
            Assert.Equal(1, await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM money_os.emprestimos WHERE user_id = @Id", new { Id = Guid.Parse(OwnerId) }));
            Assert.Equal(categoriesTableExists ? 1 : 0, await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM money_os.categorias WHERE user_id = @Id", new { Id = Guid.Parse(OwnerId) }));
        }

        var migrated = await DescribeSchemaAsync();
        await db.ResetAsync();
        Assert.Equal(await DescribeSchemaAsync(), migrated);
    }

    [PostgresFact]
    public async Task IsolationMigration_WithUnknownOwner_ChangesNothing()
    {
        await db.ExecuteAsync(PostgresFixture.DropSchemaSql + PostgresFixture.ReadSql("schema_v0.sql") + SeedSql);
        await db.ExecuteAsync(PostgresFixture.ReadSql("001_auth.sql"));
        var before = await DescribeSchemaAsync();

        await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(ReadIsolationMigration()));

        Assert.Equal(before, await DescribeSchemaAsync());
    }

    [PostgresFact]
    public async Task IsolationMigration_WithUnexpectedGlobalUniqueIndex_Aborts()
    {
        await db.ExecuteAsync(PostgresFixture.DropSchemaSql + PostgresFixture.ReadSql("schema_v0.sql"));
        await db.ExecuteAsync("CREATE UNIQUE INDEX outro_nome ON money_os.emprestimos (notion_id)");
        await db.ExecuteAsync(PostgresFixture.ReadSql("001_auth.sql"));
        await db.ExecuteAsync(OwnerSql);

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(ReadIsolationMigration()));

        Assert.Contains("outro_nome", error.MessageText);
    }

    private static string ReadIsolationMigration() =>
        PostgresFixture.ReadSql("002_user_isolation.sql");

    /// <summary>Columns, constraints, indexes and views, ignoring column order.</summary>
    private async Task<List<string>> DescribeSchemaAsync()
    {
        const string sql = """
            SELECT 'column ' || table_name || '.' || column_name || ' ' || data_type || ' ' || is_nullable
                || ' ' || COALESCE(column_default, '')
            FROM information_schema.columns WHERE table_schema = 'money_os'
            UNION ALL
            SELECT 'constraint ' || conrelid::regclass || ' ' || pg_get_constraintdef(oid)
            FROM pg_constraint WHERE connamespace = 'money_os'::regnamespace
            UNION ALL
            SELECT 'index ' || indexdef FROM pg_indexes WHERE schemaname = 'money_os'
            UNION ALL
            SELECT 'view ' || viewname || ' ' || definition FROM pg_views WHERE schemaname = 'money_os'
            ORDER BY 1
            """;
        await using var connection = await db.OpenConnectionAsync();
        return (await connection.QueryAsync<string>(sql)).ToList();
    }
}
