using RouterKely.Postgres;
using Xunit;

namespace RouterKely.Unit.Postgres;

// The SQL is string-built, so these assertions are the only place its shape is checked before a
// real database sees it.
public sealed class PostgresSqlTests
{
    [Fact]
    public void EveryMigrationIsEmbeddedAndOrdered()
    {
        IReadOnlyList<DbUp.Engine.SqlScript> scripts = SchemaMigrator.Load();

        Assert.Equal(
            [
                "0001_schema.sql",
                "0002_version.sql",
                "0003_upstream.sql",
                "0004_settings.sql",
                "0005_models.sql",
                "0006_users.sql",
                "0007_keys.sql",
                "0008_usage_daily.sql"
            ],
            scripts.Select(script => script.Name));
        Assert.All(scripts, script => Assert.False(string.IsNullOrWhiteSpace(script.Contents)));
    }

    [Fact]
    public void UsageUpsertAddsToTheStoredCellInsteadOfReplacingIt()
    {
        Assert.Contains("ON CONFLICT (day, user_id, key_id, model_alias) DO UPDATE", PostgresConfigurationSql.UpsertUsage);
        Assert.Contains("requests = router_kely.usage_daily.requests + EXCLUDED.requests", PostgresConfigurationSql.UpsertUsage);
        Assert.Contains("cost_nano_usd = router_kely.usage_daily.cost_nano_usd + EXCLUDED.cost_nano_usd", PostgresConfigurationSql.UpsertUsage);
    }

    [Fact]
    public void SavingLocksTheOneVersionRowSoTwoAdministratorsSerialize()
    {
        Assert.Contains("FOR UPDATE", PostgresConfigurationSql.LockVersion);
        Assert.Contains("version = version + 1", PostgresConfigurationSql.BumpVersion);
    }

    [Fact]
    public void TheVersionReadIsASingleRowPrimaryKeyLookup()
    {
        Assert.Equal("SELECT version FROM router_kely.version WHERE id = 1", PostgresConfigurationSql.SelectVersion);
        Assert.Equal(
            [
                "router_kely.version",
                "router_kely.upstreams",
                "router_kely.settings",
                "router_kely.models",
                "router_kely.users",
                "router_kely.keys",
                "router_kely.usage_daily"
            ],
            PostgresConfigurationSql.Tables());
    }
}
