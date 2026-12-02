-- Router settings, one scalar per column. The listener, the connection pool, the process
-- concurrency limits and the statistics pump are sized at startup: changing them here takes a
-- restart, and the admin save reports that instead of leaving a stale value in place.
CREATE TABLE router_kely.settings (
    id smallint PRIMARY KEY CHECK (id = 1),
    listen_url text NOT NULL,
    client_api_key text NOT NULL,
    daily_quota_nano_usd bigint CHECK (daily_quota_nano_usd IS NULL OR daily_quota_nano_usd >= 0),
    max_request_body_bytes integer NOT NULL,
    max_model_prefix_bytes integer NOT NULL,
    max_concurrent_requests integer,
    max_concurrent_requests_per_user integer,
    identity_max_users integer NOT NULL,
    identity_max_keys integer NOT NULL,
    environment_admin_user_id bigint NOT NULL,
    environment_admin_key_id bigint NOT NULL,
    environment_admin_name text NOT NULL,
    environment_admin_email text NOT NULL,
    flush_interval_ms integer NOT NULL,
    hourly_retention_hours integer NOT NULL,
    daily_retention_days integer NOT NULL
);
