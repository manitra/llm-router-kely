using DbUp;
using DbUp.Engine;
using Npgsql;

namespace RouterKely.Postgres;

/// <summary>
/// Creates the schema and applies the versioned scripts embedded in the binary. The scripts are
/// named <c>NNNN_name.sql</c>, the Flyway convention, so they can also be applied by an external
/// tool and read by an operator looking for the table's origin.
/// </summary>
public static class SchemaMigrator
{
    private const string Prefix = "RouterKely.Postgres.Migrations.";

    public static void Apply(NpgsqlDataSource dataSource, ILogger logger)
    {
        EnsureDatabase.For.PostgresqlDatabase(ConnectionString(dataSource));
        DatabaseUpgradeResult result = DeployChanges.To
            .PostgresqlDatabase(ConnectionString(dataSource))
            .WithScripts(Load())
            .LogTo(new UpgradeLog(logger))
            .Build()
            .PerformUpgrade();
        if (!result.Successful)
            throw new InvalidOperationException($"The router database schema is not usable: {result.Error}.");
    }

    private static string ConnectionString(NpgsqlDataSource dataSource) =>
        dataSource.ConnectionString
        ?? throw new InvalidOperationException("The router database connection string is not available.");

    public static IReadOnlyList<SqlScript> Load()
    {
        var scripts = new List<SqlScript>();
        foreach (string name in typeof(SchemaMigrator).Assembly.GetManifestResourceNames()
                     .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal) &&
                                    name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(name => name, StringComparer.Ordinal))
        {
            using Stream stream = typeof(SchemaMigrator).Assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            scripts.Add(new SqlScript(name[Prefix.Length..], reader.ReadToEnd()));
        }

        if (scripts.Count == 0)
            throw new InvalidOperationException("No database migration was embedded in the binary.");
        return scripts;
    }

    private sealed class UpgradeLog(ILogger logger) : DbUp.Engine.Output.IUpgradeLog
    {
        public void WriteInformation(string format, params object[] args) =>
            logger.LogInformation("schema: " + format, args);

        public void WriteWarning(string format, params object[] args) =>
            logger.LogWarning("schema: " + format, args);

        public void WriteError(string format, params object[] args) =>
            logger.LogError("schema: " + format, args);

        public void LogDebug(string format, params object[] args) =>
            logger.LogDebug("schema: " + format, args);

        public void LogInformation(string format, params object[] args) =>
            logger.LogInformation("schema: " + format, args);

        public void LogWarning(string format, params object[] args) =>
            logger.LogWarning("schema: " + format, args);

        public void LogError(string format, params object[] args) =>
            logger.LogError("schema: " + format, args);

        public void LogError(Exception exception, string format, params object[] args) =>
            logger.LogError(exception, "schema: " + format, args);

        public void LogTrace(string format, params object[] args) =>
            logger.LogTrace("schema: " + format, args);
    }
}
