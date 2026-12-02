-- The upstream endpoint and its credential. The credential is never shown in the admin form.
CREATE TABLE router_kely.upstreams (
    id smallint PRIMARY KEY CHECK (id = 1),
    base_url text NOT NULL,
    api_key text NOT NULL,
    allow_insecure_loopback boolean NOT NULL DEFAULT false
);
