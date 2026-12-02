-- One row per advertised model. statistics_index orders them and keeps the usage counters stable
-- across a reload; alias is what a client sends.
CREATE TABLE router_kely.models (
    statistics_index integer PRIMARY KEY,
    alias text NOT NULL UNIQUE,
    upstream_model text NOT NULL,
    input_nano_usd_per_million bigint NOT NULL,
    cached_input_nano_usd_per_million bigint NOT NULL,
    output_nano_usd_per_million bigint NOT NULL,
    max_context_tokens integer,
    max_input_tokens integer,
    max_output_tokens integer,
    supports_reasoning boolean NOT NULL,
    supports_vision boolean NOT NULL,
    reasoning_effort_levels text
);
