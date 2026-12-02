-- Daily usage, attributed to the user and the key, so the admin Usage page keeps its breakdown.
-- Merged on every flush; rows past the retention are deleted by the same pump.
CREATE TABLE router_kely.usage_daily (
    day date NOT NULL,
    user_id bigint NOT NULL,
    key_id bigint NOT NULL,
    model_alias text NOT NULL,
    requests bigint NOT NULL,
    input_tokens bigint NOT NULL,
    cached_input_tokens bigint NOT NULL,
    output_tokens bigint NOT NULL,
    cost_nano_usd bigint NOT NULL,
    PRIMARY KEY (day, user_id, key_id, model_alias)
);
CREATE INDEX usage_daily_retention ON router_kely.usage_daily (day);
