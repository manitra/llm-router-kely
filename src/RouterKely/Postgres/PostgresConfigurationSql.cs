using RouterKely.Configuration;

namespace RouterKely.Postgres;

/// <summary>
/// Every SQL statement the store runs. Built once so the shape stays readable and testable without
/// a database: one scalar per column, one version row bumped inside the transaction that writes them.
/// </summary>
public static class PostgresConfigurationSql
{
    public const string EnsureSchema = "CREATE SCHEMA IF NOT EXISTS router_kely";

    public const string SelectUpstream =
        "SELECT base_url, api_key, allow_insecure_loopback FROM router_kely.upstreams WHERE id = 1";

    public const string SelectSettings = """
        SELECT listen_url, client_api_key, daily_quota_nano_usd, max_request_body_bytes,
               max_model_prefix_bytes, max_concurrent_requests, max_concurrent_requests_per_user,
               identity_max_users, identity_max_keys, environment_admin_user_id,
               environment_admin_key_id, environment_admin_name, environment_admin_email,
               flush_interval_ms, hourly_retention_hours, daily_retention_days
        FROM router_kely.settings WHERE id = 1
        """;

    public const string SelectModels = """
        SELECT statistics_index, alias, upstream_model, input_nano_usd_per_million,
               cached_input_nano_usd_per_million, output_nano_usd_per_million,
               max_context_tokens, max_input_tokens, max_output_tokens, supports_reasoning,
               supports_vision, reasoning_effort_levels
        FROM router_kely.models ORDER BY statistics_index
        """;

    public const string SelectVersion = "SELECT version FROM router_kely.version WHERE id = 1";

    public const string InsertVersion =
        "INSERT INTO router_kely.version (id, version) VALUES (1, 1) ON CONFLICT (id) DO NOTHING";

    public const string LockVersion = "SELECT version FROM router_kely.version WHERE id = 1 FOR UPDATE";

    public const string BumpVersion =
        "UPDATE router_kely.version SET version = version + 1, updated_at = now() WHERE id = 1";

    public const string UpsertUpstream = """
        INSERT INTO router_kely.upstreams (id, base_url, api_key, allow_insecure_loopback)
        VALUES (1, @base_url, @api_key, @allow_insecure_loopback)
        ON CONFLICT (id) DO UPDATE SET base_url = EXCLUDED.base_url, api_key = EXCLUDED.api_key,
            allow_insecure_loopback = EXCLUDED.allow_insecure_loopback
        """;

    public const string UpsertSettings = """
        INSERT INTO router_kely.settings (id, listen_url, client_api_key, daily_quota_nano_usd,
            max_request_body_bytes, max_model_prefix_bytes, max_concurrent_requests,
            max_concurrent_requests_per_user, identity_max_users, identity_max_keys,
            environment_admin_user_id, environment_admin_key_id, environment_admin_name,
            environment_admin_email, flush_interval_ms, hourly_retention_hours, daily_retention_days)
        VALUES (1, @listen_url, @client_api_key, @daily_quota_nano_usd, @max_request_body_bytes,
            @max_model_prefix_bytes, @max_concurrent_requests, @max_concurrent_requests_per_user,
            @identity_max_users, @identity_max_keys, @environment_admin_user_id,
            @environment_admin_key_id, @environment_admin_name, @environment_admin_email,
            @flush_interval_ms, @hourly_retention_hours, @daily_retention_days)
        ON CONFLICT (id) DO UPDATE SET listen_url = EXCLUDED.listen_url,
            client_api_key = EXCLUDED.client_api_key, daily_quota_nano_usd = EXCLUDED.daily_quota_nano_usd,
            max_request_body_bytes = EXCLUDED.max_request_body_bytes,
            max_model_prefix_bytes = EXCLUDED.max_model_prefix_bytes,
            max_concurrent_requests = EXCLUDED.max_concurrent_requests,
            max_concurrent_requests_per_user = EXCLUDED.max_concurrent_requests_per_user,
            identity_max_users = EXCLUDED.identity_max_users, identity_max_keys = EXCLUDED.identity_max_keys,
            environment_admin_user_id = EXCLUDED.environment_admin_user_id,
            environment_admin_key_id = EXCLUDED.environment_admin_key_id,
            environment_admin_name = EXCLUDED.environment_admin_name,
            environment_admin_email = EXCLUDED.environment_admin_email,
            flush_interval_ms = EXCLUDED.flush_interval_ms,
            hourly_retention_hours = EXCLUDED.hourly_retention_hours,
            daily_retention_days = EXCLUDED.daily_retention_days
        """;

    public const string InsertModel = """
        INSERT INTO router_kely.models (statistics_index, alias, upstream_model,
            input_nano_usd_per_million, cached_input_nano_usd_per_million, output_nano_usd_per_million,
            max_context_tokens, max_input_tokens, max_output_tokens, supports_reasoning,
            supports_vision, reasoning_effort_levels)
        VALUES (@statistics_index, @alias, @upstream_model, @input_nano_usd_per_million,
            @cached_input_nano_usd_per_million, @output_nano_usd_per_million, @max_context_tokens,
            @max_input_tokens, @max_output_tokens, @supports_reasoning, @supports_vision,
            @reasoning_effort_levels)
        """;

    public const string DeleteModels = "DELETE FROM router_kely.models";

    public const string UpsertUser = """
        INSERT INTO router_kely.users (id, name, email, role, enabled, quota_nano_usd)
        VALUES (@id, @name, @email, @role, @enabled, @quota_nano_usd)
        ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, email = EXCLUDED.email,
            role = EXCLUDED.role, enabled = EXCLUDED.enabled, quota_nano_usd = EXCLUDED.quota_nano_usd
        """;

    public const string UpsertKey = """
        INSERT INTO router_kely.keys (id, user_id, name, sha256, display_prefix, last_four, enabled)
        VALUES (@id, @user_id, @name, @sha256, @display_prefix, @last_four, @enabled)
        ON CONFLICT (id) DO UPDATE SET user_id = EXCLUDED.user_id, name = EXCLUDED.name,
            sha256 = EXCLUDED.sha256, display_prefix = EXCLUDED.display_prefix,
            last_four = EXCLUDED.last_four, enabled = EXCLUDED.enabled
        """;

    public const string DeleteKeys = "DELETE FROM router_kely.keys";

    public const string DeleteUsers = "DELETE FROM router_kely.users";

    public const string SelectIdentities = """
        SELECT u.id, u.name, u.email, u.role, u.enabled, u.quota_nano_usd,
               k.id, k.user_id, k.name, k.sha256, k.display_prefix, k.last_four, k.enabled
        FROM router_kely.users u
        LEFT JOIN router_kely.keys k ON k.user_id = u.id
        ORDER BY u.id, k.id
        """;

    public const string UpsertUsage = """
        INSERT INTO router_kely.usage_daily (day, user_id, key_id, model_alias, requests,
            input_tokens, cached_input_tokens, output_tokens, cost_nano_usd)
        VALUES (@day, @user_id, @key_id, @model_alias, @requests, @input_tokens,
            @cached_input_tokens, @output_tokens, @cost_nano_usd)
        ON CONFLICT (day, user_id, key_id, model_alias) DO UPDATE SET
            requests = router_kely.usage_daily.requests + EXCLUDED.requests,
            input_tokens = router_kely.usage_daily.input_tokens + EXCLUDED.input_tokens,
            cached_input_tokens = router_kely.usage_daily.cached_input_tokens + EXCLUDED.cached_input_tokens,
            output_tokens = router_kely.usage_daily.output_tokens + EXCLUDED.output_tokens,
            cost_nano_usd = router_kely.usage_daily.cost_nano_usd + EXCLUDED.cost_nano_usd
        """;

    public const string DeleteExpiredUsage =
        "DELETE FROM router_kely.usage_daily WHERE day < @minimum_day";

    public const string SelectUsage = """
        SELECT day, user_id, key_id, model_alias, requests, input_tokens, cached_input_tokens,
               output_tokens, cost_nano_usd
        FROM router_kely.usage_daily
        WHERE day >= @minimum_day AND day <= @maximum_day
        ORDER BY day, user_id, key_id, model_alias
        """;

    /// <summary>The fixed creation order of the tables, kept for the schema document.</summary>
    public static IReadOnlyList<string> Tables() =>
    [
        "router_kely.version",
        "router_kely.upstreams",
        "router_kely.settings",
        "router_kely.models",
        "router_kely.users",
        "router_kely.keys",
        "router_kely.usage_daily"
    ];
}
