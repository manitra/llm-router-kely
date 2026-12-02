using System.Globalization;
using Npgsql;
using RouterKely.Core.Statistics;

namespace RouterKely.Postgres;

/// <summary>
/// Daily usage in PostgreSQL, written only from the statistics pump and never from a request. The
/// in-memory provider keeps the live counters and answers the reads; this adapter only makes them
/// survive a restart and shares them between replicas.
/// </summary>
/// <remarks>
/// One <c>INSERT ... ON CONFLICT DO UPDATE</c> per cell: totals are added, never replaced, so two
/// replicas flushing the same hour converge on the sum instead of overwriting each other.
/// </remarks>
public sealed class PostgresStatisticsProvider(NpgsqlDataSource dataSource, ILogger logger) : IStatisticsProvider
{
    private bool _writeFailing;

    /// <summary>Set by the composition root once the in-memory store exists.</summary>
    public InMemoryStatisticsProvider? Inner { get; set; }

    public ValueTask<StatisticsSnapshot> RestoreAsync(CancellationToken cancellationToken) =>
        Composed().RestoreAsync(cancellationToken);

    public async ValueTask WriteAsync(UsageBatch batch, CancellationToken cancellationToken)
    {
        if (batch.Entries.Length == 0)
            return;

        try
        {
            NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using (connection.ConfigureAwait(false))
            {
                NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
                await using (transaction.ConfigureAwait(false))
                {
                    foreach (UsageAggregate entry in batch.Entries)
                    {
                        if (entry.RequestCount == 0)
                            continue;

                        await using NpgsqlCommand command = new(PostgresConfigurationSql.UpsertUsage, connection, transaction);
                        command.Parameters.AddWithValue("day", DateOnly.FromDateTime(entry.PeriodHour.UtcDateTime));
                        command.Parameters.AddWithValue("user_id", entry.UserId);
                        command.Parameters.AddWithValue("key_id", entry.KeyId);
                        command.Parameters.AddWithValue("model_alias", entry.ModelAlias);
                        command.Parameters.AddWithValue("requests", entry.RequestCount);
                        command.Parameters.AddWithValue("input_tokens", entry.InputTokens);
                        command.Parameters.AddWithValue("cached_input_tokens", entry.CachedInputTokens);
                        command.Parameters.AddWithValue("output_tokens", entry.OutputTokens);
                        command.Parameters.AddWithValue("cost_nano_usd", entry.CostNanoUsd);
                        await command.ExecuteNonQueryAsync(cancellationToken);
                    }

                    // Retention is a day-granular concern, so prune once per flush rather than per
                    // request; the index on day keeps the delete cheap.
                    await using (NpgsqlCommand prune = new(PostgresConfigurationSql.DeleteExpiredUsage, connection, transaction))
                    {
                        prune.Parameters.AddWithValue("minimum_day", DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1));
                        await prune.ExecuteNonQueryAsync(cancellationToken);
                    }

                    await transaction.CommitAsync(cancellationToken);
                }
            }

            if (_writeFailing)
            {
                _writeFailing = false;
                logger.LogInformation("Usage statistics store is writable again.");
            }
        }
        catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException)
        {
            // Requests must never stop because a reporting store failed to write: report the
            // failure once per episode instead of once per flush.
            if (!_writeFailing)
            {
                _writeFailing = true;
                logger.LogError(
                    exception,
                    "Could not write usage statistics. Requests keep being served; usage collected since the last successful write exists only in memory.");
            }
        }
    }

    public ValueTask<StatisticsSnapshot> QueryAsync(
        DateOnly startDate,
        DateOnly endDate,
        long? userId,
        long? keyId,
        CancellationToken cancellationToken) =>
        Composed().QueryAsync(startDate, endDate, userId, keyId, cancellationToken);

    public ValueTask<UsageRowsSnapshot> QueryUsageRowsAsync(
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken cancellationToken) =>
        Composed().QueryUsageRowsAsync(startDate, endDate, cancellationToken);

    /// <summary>
    /// Restores the retained days into the in-memory provider and returns the current UTC day's cost
    /// per user, so a restart cannot hand a user back a budget already spent.
    /// </summary>
    public async ValueTask<IReadOnlyDictionary<long, long>> LoadAsync(int retentionDays, CancellationToken cancellationToken)
    {
        InMemoryStatisticsProvider inner = Composed();
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        DateOnly minimumDay = today.AddDays(-retentionDays + 1);

        var rows = new List<UsageRow>();
        NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using (connection.ConfigureAwait(false))
        {
            await using NpgsqlCommand command = new(PostgresConfigurationSql.SelectUsage, connection);
            command.Parameters.AddWithValue("minimum_day", minimumDay);
            command.Parameters.AddWithValue("maximum_day", today);
            await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new UsageRow(
                    reader.GetFieldValue<DateOnly>(0),
                    reader.GetInt64(1),
                    reader.GetInt64(2),
                    reader.GetString(3),
                    reader.GetInt64(4),
                    reader.GetInt64(5),
                    reader.GetInt64(6),
                    reader.GetInt64(7),
                    reader.GetInt64(8)));
            }
        }

        inner.InstallDailyRows(new UsageRowsSnapshot([.. rows]));
        var costByUser = new Dictionary<long, long>();
        foreach (UsageRow row in rows)
        {
            if (row.Date == today)
                costByUser[row.UserId] = costByUser.GetValueOrDefault(row.UserId) + row.CostNanoUsd;
        }

        logger.LogInformation(
            "Restored {Count} usage rows since {Day}",
            rows.Count,
            minimumDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return costByUser;
    }

    private InMemoryStatisticsProvider Composed() =>
        Inner ?? throw new InvalidOperationException("The usage store has not been composed.");
}
