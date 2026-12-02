using Npgsql;
using RouterKely.Configuration;
using RouterKely.Core.Identity;
using RouterKely.Core.Storage;

namespace RouterKely.Postgres;

/// <summary>
/// Reads and writes the scalar rows. Kept apart from the transactional orchestration so the column
/// order lives in one function per table and a schema change is one edit.
/// </summary>
internal static class ConfigurationRows
{
    public static async Task<long> ReadVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(PostgresConfigurationSql.SelectVersion, connection, transaction);
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        if (value is long version)
            return version;
        await using NpgsqlCommand insert = new(PostgresConfigurationSql.InsertVersion, connection, transaction);
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return (long)(await new NpgsqlCommand(PostgresConfigurationSql.SelectVersion, connection, transaction)
            .ExecuteScalarAsync(cancellationToken) ?? throw new InvalidOperationException("The router configuration version row is missing."));
    }

    public static async Task<long> LockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = new(PostgresConfigurationSql.LockVersion, connection, transaction);
        object? value = await command.ExecuteScalarAsync(cancellationToken);
        if (value is long version)
            return version;
        await using NpgsqlCommand insert = new(PostgresConfigurationSql.InsertVersion, connection, transaction);
        await insert.ExecuteNonQueryAsync(cancellationToken);
        return 0;
    }

    public static async Task<(StoredConfiguration? Stored, IdentitySnapshot? Identities)> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        StoredConfiguration stored = new();

        await using (NpgsqlCommand command = new(PostgresConfigurationSql.SelectUpstream, connection, transaction))
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                return (null, null);
            stored.UpstreamBaseUrl = reader.GetString(0);
            stored.UpstreamApiKey = reader.GetString(1);
            stored.UpstreamAllowInsecureLoopback = reader.GetBoolean(2);
        }

        await using (NpgsqlCommand command = new(PostgresConfigurationSql.SelectSettings, connection, transaction))
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                return (null, null);
            stored.ListenUrl = reader.GetString(0);
            stored.ClientApiKey = reader.GetString(1);
            stored.DailyQuotaNanoUsd = reader.IsDBNull(2) ? null : reader.GetInt64(2);
            stored.MaxRequestBodyBytes = reader.GetInt32(3);
            stored.MaxModelPrefixBytes = reader.GetInt32(4);
            stored.MaxConcurrentRequests = reader.IsDBNull(5) ? null : reader.GetInt32(5);
            stored.MaxConcurrentRequestsPerUser = reader.IsDBNull(6) ? null : reader.GetInt32(6);
            stored.IdentityMaxUsers = reader.GetInt32(7);
            stored.IdentityMaxKeys = reader.GetInt32(8);
            stored.EnvironmentAdminUserId = reader.GetInt64(9);
            stored.EnvironmentAdminKeyId = reader.GetInt64(10);
            stored.EnvironmentAdminName = reader.GetString(11);
            stored.EnvironmentAdminEmail = reader.GetString(12);
            stored.FlushIntervalMilliseconds = reader.GetInt32(13);
            stored.HourlyRetentionHours = reader.GetInt32(14);
            stored.DailyRetentionDays = reader.GetInt32(15);
        }

        var models = new List<StoredModelRoute>();
        await using (NpgsqlCommand command = new(PostgresConfigurationSql.SelectModels, connection, transaction))
        await using (NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                models.Add(new StoredModelRoute
                {
                    StatisticsIndex = reader.GetInt32(0),
                    Alias = reader.GetString(1),
                    UpstreamModel = reader.GetString(2),
                    InputNanoUsdPerMillion = reader.GetInt64(3),
                    CachedInputNanoUsdPerMillion = reader.GetInt64(4),
                    OutputNanoUsdPerMillion = reader.GetInt64(5),
                    MaxContextTokens = reader.IsDBNull(6) ? null : reader.GetInt32(6),
                    MaxInputTokens = reader.IsDBNull(7) ? null : reader.GetInt32(7),
                    MaxOutputTokens = reader.IsDBNull(8) ? null : reader.GetInt32(8),
                    SupportsReasoning = reader.GetBoolean(9),
                    SupportsVision = reader.GetBoolean(10),
                    ReasoningEffortLevelsText = reader.IsDBNull(11) ? null : reader.GetString(11)
                });
            }
        }

        stored.Models = [.. models];
        return (stored, await ReadIdentitiesAsync(connection, transaction, cancellationToken));
    }

    public static async Task<IdentitySnapshot> ReadIdentitiesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var users = new List<IdentityUser>();
        var keys = new List<IdentityKey>();
        await using NpgsqlCommand command = new(PostgresConfigurationSql.SelectIdentities, connection, transaction);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            long userId = reader.GetInt64(0);
            if (users.Count == 0 || users[^1].Id != userId)
            {
                users.Add(new IdentityUser(
                    userId,
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3) == "admin" ? IdentityRole.Admin : IdentityRole.User,
                    reader.GetBoolean(4),
                    reader.IsDBNull(5) ? null : reader.GetInt64(5)));
            }

            if (!reader.IsDBNull(6))
            {
                keys.Add(new IdentityKey(
                    reader.GetInt64(6),
                    reader.GetInt64(7),
                    reader.GetString(8),
                    reader.GetString(9),
                    reader.GetString(10),
                    reader.GetString(11),
                    reader.GetBoolean(12)));
            }
        }

        // The version only orders the snapshots the admin UI shows; the configuration version
        // already tells every replica that something changed.
        return new IdentitySnapshot(0, [.. users], [.. keys]);
    }

    /// <summary>Rewrites every configuration row and bumps the version exactly once.</summary>
    public static async Task WriteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        StoredConfiguration stored,
        IdentitySnapshot identities,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, transaction, PostgresConfigurationSql.UpsertUpstream, cancellationToken,
            ("base_url", stored.UpstreamBaseUrl),
            ("api_key", stored.UpstreamApiKey),
            ("allow_insecure_loopback", stored.UpstreamAllowInsecureLoopback));
        await ExecuteAsync(connection, transaction, PostgresConfigurationSql.UpsertSettings, cancellationToken,
            ("listen_url", stored.ListenUrl),
            ("client_api_key", stored.ClientApiKey),
            ("daily_quota_nano_usd", stored.DailyQuotaNanoUsd),
            ("max_request_body_bytes", stored.MaxRequestBodyBytes),
            ("max_model_prefix_bytes", stored.MaxModelPrefixBytes),
            ("max_concurrent_requests", stored.MaxConcurrentRequests),
            ("max_concurrent_requests_per_user", stored.MaxConcurrentRequestsPerUser),
            ("identity_max_users", stored.IdentityMaxUsers),
            ("identity_max_keys", stored.IdentityMaxKeys),
            ("environment_admin_user_id", stored.EnvironmentAdminUserId),
            ("environment_admin_key_id", stored.EnvironmentAdminKeyId),
            ("environment_admin_name", stored.EnvironmentAdminName),
            ("environment_admin_email", stored.EnvironmentAdminEmail),
            ("flush_interval_ms", stored.FlushIntervalMilliseconds),
            ("hourly_retention_hours", stored.HourlyRetentionHours),
            ("daily_retention_days", stored.DailyRetentionDays));

        await ExecuteAsync(connection, transaction, PostgresConfigurationSql.DeleteModels, cancellationToken);
        foreach (StoredModelRoute model in stored.Models)
        {
            await ExecuteAsync(connection, transaction, PostgresConfigurationSql.InsertModel, cancellationToken,
                ("statistics_index", model.StatisticsIndex),
                ("alias", model.Alias),
                ("upstream_model", model.UpstreamModel),
                ("input_nano_usd_per_million", model.InputNanoUsdPerMillion),
                ("cached_input_nano_usd_per_million", model.CachedInputNanoUsdPerMillion),
                ("output_nano_usd_per_million", model.OutputNanoUsdPerMillion),
                ("max_context_tokens", model.MaxContextTokens),
                ("max_input_tokens", model.MaxInputTokens),
                ("max_output_tokens", model.MaxOutputTokens),
                ("supports_reasoning", model.SupportsReasoning),
                ("supports_vision", model.SupportsVision),
                ("reasoning_effort_levels", model.ReasoningEffortLevelsText));
        }

        await WriteIdentitiesAsync(connection, transaction, identities, cancellationToken);
    }

    /// <summary>Rewrites the identity rows and bumps the version exactly once.</summary>
    public static async Task WriteIdentitiesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IdentitySnapshot identities,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, transaction, PostgresConfigurationSql.DeleteKeys, cancellationToken);
        await ExecuteAsync(connection, transaction, PostgresConfigurationSql.DeleteUsers, cancellationToken);
        foreach (IdentityUser user in identities.Users)
        {
            await ExecuteAsync(connection, transaction, PostgresConfigurationSql.UpsertUser, cancellationToken,
                ("id", user.Id),
                ("name", user.Name),
                ("email", user.Email),
                ("role", user.Role == IdentityRole.Admin ? "admin" : "user"),
                ("enabled", user.Enabled),
                ("quota_nano_usd", user.QuotaNanoUsd));
        }

        foreach (IdentityKey key in identities.Keys)
        {
            await ExecuteAsync(connection, transaction, PostgresConfigurationSql.UpsertKey, cancellationToken,
                ("id", key.Id),
                ("user_id", key.UserId),
                ("name", key.Name),
                ("sha256", key.Sha256),
                ("display_prefix", key.DisplayPrefix),
                ("last_four", key.LastFour),
                ("enabled", key.Enabled));
        }

        await ExecuteAsync(connection, transaction, PostgresConfigurationSql.BumpVersion, cancellationToken);
    }

    public static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using NpgsqlCommand command = new(sql, connection, transaction);
        foreach ((string name, object? value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
